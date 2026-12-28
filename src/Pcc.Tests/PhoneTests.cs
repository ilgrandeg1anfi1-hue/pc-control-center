using NAudio.CoreAudioApi;
using NAudio.Wave;
using Pcc.Devices;

namespace Pcc.Tests;

[Collection("alone")] // real sound at its real pace: on a busy PC it has gaps
public class PhoneTests
{
    [Fact]
    public void Mic_starts_a_little_late_and_never_falls_far_behind()
    {
        var b = new MicBuffer(48000);
        var chunk = new byte[960 * 2]; // 20 ms
        b.Add(chunk, 0);
        Assert.Equal(60, b.Provider.BufferedDuration.TotalMilliseconds, 1.0); // 40 lead + 20
        for (var i = 0; i < 100; i++) { b.Add(chunk, i * 20); Assert.True(b.Provider.BufferedDuration.TotalMilliseconds <= 240); } // nobody reads: a stalled device
        b.Provider.ClearBuffer();
        b.Add(chunk, 10_000);
        Assert.Equal(60, b.Provider.BufferedDuration.TotalMilliseconds, 1.0); // the same lead after a long silence
    }

    [Fact]
    public void Mic_waits_longer_on_an_unsteady_network_but_not_without_end()
    {
        var b = new MicBuffer(48000);
        var chunk = new byte[960 * 2];
        for (var i = 0; i < 20; i++) { b.Add(chunk, i * 100); b.Provider.ClearBuffer(); } // dry every time
        b.Add(chunk, 2000);
        Assert.Equal(140, b.Provider.BufferedDuration.TotalMilliseconds, 1.0); // 120 + 20
    }

    [Fact]
    public void Mic_after_a_stall_keeps_the_voice_and_drops_the_silence()
    {
        var b = new MicBuffer(48000);
        var voice = new byte[960 * 2];
        voice.AsSpan().Fill(1);
        b.Add(voice, 0);
        b.Provider.ClearBuffer(); // played; then nothing for 300 ms, then all of it at once
        for (var i = 0; i < 15; i++) b.Add(voice, 320);
        var heard = new byte[b.Provider.BufferedBytes];
        b.Provider.Read(heard.AsSpan());
        Assert.InRange(heard.Length, 60 * 96, 220 * 96);
        Assert.All(heard, v => Assert.Equal(1, v)); // what was cut off is the lead-in, and the end is all there
    }

    /// A packet made by web/public/mic-capture.js (20 ms of 1 kHz at half volume): both sides must agree on the format.
    [Fact]
    public void Adpcm_from_the_phone_is_the_same_sound()
    {
        var packet = Convert.FromBase64String("0vY8ACQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQyQzJDISAoCpzMzLy6y7rLqaigghRERDQw==");
        var pcm = new short[960];
        Assert.Equal(960, Adpcm.Decode(packet, pcm));
        double re = 0, im = 0, all = 0;
        for (var i = 0; i < 960; i++) { re += pcm[i] * Math.Cos(2 * Math.PI * i / 48); im += pcm[i] * Math.Sin(2 * Math.PI * i / 48); all += (double)pcm[i] * pcm[i]; }
        var tone = (re * re + im * im) / 480;
        Assert.InRange(Math.Sqrt(tone / 480), 15800, 16900);
        Assert.True(10 * Math.Log10(tone / (all - tone)) > 30, "noisy");
        Assert.Equal(0, Adpcm.Decode([1, 2, 3], pcm)); // not packets
        Assert.Equal(0, Adpcm.Decode([0, 0, 200, 0, 1], pcm));
        Assert.Equal(0, Adpcm.Decode(new byte[64 * 1024], pcm));
    }

    /// On a PC with VB-CABLE: what the phone sends really comes out of the Windows microphone (elsewhere nothing to check).
    [Theory, InlineData(0, 1000), InlineData(32000, 1000), InlineData(64000, 12000), InlineData(0, 12000)]
    public void Mic_is_heard_on_the_Windows_input(int opusBitrate, int hz)
    {
        if (MicSink.Available() is not { } name) return;
        using var en = new MMDeviceEnumerator();
        using var input = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).First(d => d.FriendlyName == name);
        var heard = new List<float>();
#pragma warning disable CS0618
        using var cap = new WasapiCapture(input);
        var channels = cap.WaveFormat.Channels;
        Assert.Equal(32, cap.WaveFormat.BitsPerSample);
        cap.DataAvailable += (_, e) => { for (var i = 0; i + 4 <= e.BytesRecorded; i += 4 * channels) heard.Add(BitConverter.ToSingle(e.Buffer, i)); };
        cap.StartRecording();
        var enc = Concentus.OpusCodecFactory.CreateEncoder(48000, 1, Concentus.Enums.OpusApplication.OPUS_APPLICATION_VOIP);
        if (opusBitrate > 0) enc.Bitrate = opusBitrate;
        using (var mic = new MicSink(48000, opusBitrate > 0 ? MicCodec.Opus : MicCodec.Pcm))
        {
            mic.Add([0xff, 0xff, 0xff]); // not a packet (or an odd one): no harm
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var c = 0; c < 60; c++) // 1.2 s at half volume, in 20 ms chunks
            {
                var pcm = new short[960];
                for (var i = 0; i < 960; i++) pcm[i] = (short)(16384 * Math.Sin(2 * Math.PI * hz * (c * 960 + i) / 48000));
                var packet = new byte[1500];
                mic.Add(opusBitrate > 0 ? packet.AsSpan(0, enc.Encode(pcm, 960, packet, packet.Length)) : System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan()));
                while (clock.ElapsedMilliseconds < c * 20) Thread.Sleep(1);
            }
        }
        cap.StopRecording();
        // how strong that tone is in the middle of what was heard
        var rate = cap.WaveFormat.SampleRate;
        var on = heard.FindIndex(v => Math.Abs(v) > 0.1f) + rate / 4;
        Assert.True(on > rate / 4 && on + rate / 4 < heard.Count, "not heard");
        double re = 0, im = 0;
        for (var i = 0; i < rate / 4; i++) { re += heard[on + i] * Math.Cos(2 * Math.PI * hz * i / rate); im += heard[on + i] * Math.Sin(2 * Math.PI * hz * i / rate); }
        Assert.InRange(Math.Sqrt(re * re + im * im) * 2 / (rate / 4), hz > 8000 && opusBitrate > 0 ? 0.2 : 0.35, 0.65); // Opus may soften the top of the voice, not drop it
    }

    [Theory, InlineData(0), InlineData(1_000_000)]
    public void Mic_refuses_a_rate_that_makes_no_sense(int rate) => Assert.Throws<InvalidOperationException>(() => new MicBuffer(rate));
}
