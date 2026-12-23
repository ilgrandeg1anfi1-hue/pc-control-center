using System.Buffers.Binary;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Runtime.InteropServices;
using Concentus;
using Concentus.Enums;

namespace Pcc.Remote;

/// What the PC is playing (WASAPI loopback of the default output): Opus packets, or 16-bit stereo PCM for browsers without an Opus decoder.
/// Follows the default output: a capture stays bound to the device it opened, so choosing another one (or unplugging it) went silent.
#pragma warning disable CS0618 // WasapiLoopbackCapture: still the simplest system-wide loopback in NAudio 3
public sealed class AudioTap : IDisposable
{
    static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");
    readonly Action<byte[]> _send;
    readonly bool _opus;
    readonly MMDeviceEnumerator _devices = new();
    readonly MMDeviceNotificationClient _watch;
    readonly AutoResetEvent _changed = new(false);
    readonly Thread _follow;
    volatile bool _closing;
    int _errors;
    WasapiLoopbackCapture? _cap; // after the constructor, only the follow thread touches it

    public AudioTap(Action<byte[]> send, bool opus)
    {
        _send = send; _opus = opus;
        _watch = _devices.CreateNotificationClient(false); // events come on a Windows audio thread that must not be blocked: they only set a flag
        _watch.DefaultDeviceChanged += (_, e) => { if (e.Flow == DataFlow.Render && e.Role == Role.Multimedia) try { _changed.Set(); } catch (ObjectDisposedException) { } };
        try { _cap = Open(); }
        catch { _watch.Dispose(); _devices.Dispose(); _changed.Dispose(); throw; }
        _follow = new Thread(Follow) { IsBackground = true, Name = "audio tap" };
        _follow.Start();
    }

    void Follow()
    {
        while (true)
        {
            // a capture that opened is left alone until something changes: with nothing playing no data arrives, so an old error is still counted
            if (_cap is not null) _changed.WaitOne();
            if (_closing) break;
            // no output device, or a capture that failed: a little longer each time
            if (Volatile.Read(ref _errors) is > 0 and var errs) _changed.WaitOne(Math.Min(5000, 250 * errs));
            if (_closing) break;
            Close();
            try { _cap = Open(); } catch { Interlocked.Increment(ref _errors); } // nothing to play on yet
        }
        Close();
    }

    void Close()
    {
        if (_cap is not { } cap) return;
        _cap = null;
        try { cap.StopRecording(); } catch { }
        cap.Dispose();
    }

    WasapiLoopbackCapture Open()
    {
        var cap = new WasapiLoopbackCapture();
        try { Start(cap); return cap; }
        catch { cap.Dispose(); throw; }
    }

    void Start(WasapiLoopbackCapture cap)
    {
        var send = _send;
        var f = cap.WaveFormat;
        int ch = f.Channels, rate = f.SampleRate;
        var isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat
            || (f is WaveFormatExtensible ext ? ext.SubFormat == IeeeFloatSubFormat : f.Encoding == WaveFormatEncoding.Extensible && f.BitsPerSample == 32);
        var bytesPerSample = f.BitsPerSample / 8;
        if (bytesPerSample is not (2 or 3 or 4) || (isFloat && bytesPerSample != 4))
            throw new NotSupportedException($"Unsupported audio format ({f.Encoding}, {f.BitsPerSample}-bit)");
        var packer = _opus ? new OpusPacker(rate, send) : null;
        cap.DataAvailable += (_, e) =>
        {
            var frames = e.BytesRecorded / (bytesPerSample * ch);
            if (frames == 0) return;
            Volatile.Write(ref _errors, 0);
            var pcm = new short[frames * 2];
            var src = e.Buffer.AsSpan(0, e.BytesRecorded);
            for (var i = 0; i < frames; i++)
                for (var c = 0; c < 2; c++)
                {
                    var o = (i * ch + Math.Min(c, ch - 1)) * bytesPerSample; // mono → both sides; >2 channels → front left/right
                    pcm[i * 2 + c] = isFloat
                        ? (BinaryPrimitives.ReadSingleLittleEndian(src[o..]) is var fv && float.IsFinite(fv) ? (short)Math.Clamp(fv * 32767f, -32768f, 32767f) : (short)0)
                        : bytesPerSample switch
                        {
                            2 => BinaryPrimitives.ReadInt16LittleEndian(src[o..]),
                            3 => (short)(src[o + 1] | (src[o + 2] << 8)), // 24-bit signed LE → top 16 bits without OOB 4-byte read
                            _ => (short)(BinaryPrimitives.ReadInt32LittleEndian(src[o..]) >> 16),
                        };
                }
            if (packer is not null) { packer.Push(pcm); return; }
            var msg = new byte[6 + pcm.Length * 2];
            msg[0] = Msg.Audio;
            BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(1), (uint)rate);
            msg[5] = 2;
            MemoryMarshal.AsBytes(pcm.AsSpan()).CopyTo(msg.AsSpan(6));
            send(msg);
        };
        cap.RecordingStopped += (_, e) => { if (e.Exception is not null) { Interlocked.Increment(ref _errors); try { _changed.Set(); } catch (ObjectDisposedException) { } } }; // unplugged, or its format changed
        cap.StartRecording();
    }

    public void Dispose()
    {
        _closing = true;
        _watch.Dispose(); // first: no more events on the handle below
        try { _changed.Set(); } catch (ObjectDisposedException) { }
        var joined = _follow.Join(2000);
        if (joined) _changed.Dispose();
        _devices.Dispose();
    }
}

/// Interleaved stereo 16-bit PCM at any rate → 20 ms Opus packets at 48 kHz ([Msg.Opus][packet]), about 96 kbps instead of 1.5 Mbps.
public sealed class OpusPacker
{
    public const int Rate = 48000, Frame = 960; // 20 ms per channel
    readonly IOpusEncoder _enc;
    readonly IResampler? _rs;
    readonly Action<byte[]> _send;
    short[] _pending = new short[Frame * 2 * 4];
    int _count;
    readonly byte[] _out = new byte[4000];

    public OpusPacker(int inputRate, Action<byte[]> send)
    {
        _send = send;
        _enc = OpusCodecFactory.CreateEncoder(Rate, 2, OpusApplication.OPUS_APPLICATION_AUDIO);
        _enc.Bitrate = 96000;
        if (inputRate != Rate) _rs = ResamplerFactory.CreateResampler(2, inputRate, Rate, 5);
    }

    public void Push(short[] pcm)
    {
        var input = pcm;
        if (_rs is not null)
        {
            var inLen = pcm.Length / 2; // samples per channel
            var buf = new short[inLen * 6 * 2 + 64]; // room for any rate up to 48000/8000
            var outLen = buf.Length / 2;
            _rs.ProcessInterleaved(pcm, ref inLen, buf, ref outLen);
            input = buf[..(outLen * 2)];
        }
        if (_count + input.Length > _pending.Length) Array.Resize(ref _pending, (_count + input.Length) * 2);
        input.CopyTo(_pending, _count);
        _count += input.Length;
        var used = 0;
        while (_count - used >= Frame * 2)
        {
            var n = _enc.Encode(_pending.AsSpan(used, Frame * 2), Frame, _out, _out.Length);
            used += Frame * 2;
            if (n <= 0) continue;
            var msg = new byte[1 + n];
            msg[0] = Msg.Opus;
            _out.AsSpan(0, n).CopyTo(msg.AsSpan(1));
            _send(msg);
        }
        Array.Copy(_pending, used, _pending, 0, _count - used);
        _count -= used;
    }
}

/// Master volume of the default output device.
public static class Volume
{
    public record State(int Level, bool Muted, string Device);

    static T With<T>(Func<MMDevice, T> f)
    {
        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return f(dev);
    }

    public static State? Get()
    {
        try { return With(d => new State((int)Math.Round(d.AudioEndpointVolume.MasterVolumeLevelScalar * 100), d.AudioEndpointVolume.Mute, d.FriendlyName)); }
        catch { return null; } // no output device
    }

    public static State? Set(int? level, bool? muted)
    {
        try
        {
            With(d =>
            {
                if (level is { } l) d.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(l, 0, 100) / 100f;
                if (muted is { } m) d.AudioEndpointVolume.Mute = m;
                return 0;
            });
            return Get();
        }
        catch { return null; }
    }
}
