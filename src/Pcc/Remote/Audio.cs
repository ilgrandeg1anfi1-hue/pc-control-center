using System.Buffers.Binary;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Pcc.Remote;

/// What the PC is playing (WASAPI loopback of the default output) as 16-bit stereo PCM messages.
#pragma warning disable CS0618 // WasapiLoopbackCapture: still the simplest system-wide loopback in NAudio 3
public sealed class AudioTap : IDisposable
{
    readonly WasapiLoopbackCapture _cap;

    public AudioTap(Action<byte[]> send)
    {
        _cap = new WasapiLoopbackCapture();
        var f = _cap.WaveFormat;
        int ch = f.Channels, rate = f.SampleRate;
        var isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat || (f.Encoding == WaveFormatEncoding.Extensible && f.BitsPerSample == 32);
        var bytesPerSample = f.BitsPerSample / 8;
        _cap.DataAvailable += (_, e) =>
        {
            var frames = e.BytesRecorded / (bytesPerSample * ch);
            if (frames == 0) return;
            var msg = new byte[6 + frames * 4];
            msg[0] = Msg.Audio;
            BinaryPrimitives.WriteUInt32LittleEndian(msg.AsSpan(1), (uint)rate);
            msg[5] = 2;
            var src = e.Buffer.AsSpan(0, e.BytesRecorded);
            for (var i = 0; i < frames; i++)
                for (var c = 0; c < 2; c++)
                {
                    var o = (i * ch + Math.Min(c, ch - 1)) * bytesPerSample; // mono → both sides; >2 channels → front left/right
                    short v = isFloat
                        ? (short)Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(src[o..]) * 32767f, -32768f, 32767f)
                        : bytesPerSample == 2 ? BinaryPrimitives.ReadInt16LittleEndian(src[o..]) : (short)(BinaryPrimitives.ReadInt32LittleEndian(src[o..]) >> 16);
                    BinaryPrimitives.WriteInt16LittleEndian(msg.AsSpan(6 + (i * 2 + c) * 2), v);
                }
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
