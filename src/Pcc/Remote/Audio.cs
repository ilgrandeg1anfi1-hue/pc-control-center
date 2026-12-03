using System.Buffers.Binary;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using System.Runtime.InteropServices;
using Concentus;
using Concentus.Enums;

namespace Pcc.Remote;

/// What the PC is playing (WASAPI loopback of the default output): Opus packets, or 16-bit stereo PCM for browsers without an Opus decoder.
#pragma warning disable CS0618 // WasapiLoopbackCapture: still the simplest system-wide loopback in NAudio 3
public sealed class AudioTap : IDisposable
{
    readonly WasapiLoopbackCapture _cap;

    public AudioTap(Action<byte[]> send, bool opus)
    {
        _cap = new WasapiLoopbackCapture();
        var f = _cap.WaveFormat;
        int ch = f.Channels, rate = f.SampleRate;
        var isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat || (f.Encoding == WaveFormatEncoding.Extensible && f.BitsPerSample == 32);
        var bytesPerSample = f.BitsPerSample / 8;
        var packer = opus ? new OpusPacker(rate, send) : null;
        _cap.DataAvailable += (_, e) =>
        {
            var frames = e.BytesRecorded / (bytesPerSample * ch);
            if (frames == 0) return;
            var pcm = new short[frames * 2];
            var src = e.Buffer.AsSpan(0, e.BytesRecorded);
            for (var i = 0; i < frames; i++)
                for (var c = 0; c < 2; c++)
                {
                    var o = (i * ch + Math.Min(c, ch - 1)) * bytesPerSample; // mono → both sides; >2 channels → front left/right
                    pcm[i * 2 + c] = isFloat
                        ? (short)Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(src[o..]) * 32767f, -32768f, 32767f)
                        : bytesPerSample == 2 ? BinaryPrimitives.ReadInt16LittleEndian(src[o..]) : (short)(BinaryPrimitives.ReadInt32LittleEndian(src[o..]) >> 16);
                }
            if (packer is not null) { packer.Push(pcm); return; }
            var msg = new byte[6 + pcm.Length * 2];
            msg[0] = Msg.Audio;
            BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(1), (uint)rate);
            msg[5] = 2;
            MemoryMarshal.AsBytes(pcm.AsSpan()).CopyTo(msg.AsSpan(6));
            send(msg);
        };
        _cap.StartRecording();
    }

    public void Dispose()
    {
        try { _cap.StopRecording(); } catch { }
        _cap.Dispose();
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
