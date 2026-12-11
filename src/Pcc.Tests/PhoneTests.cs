using NAudio.CoreAudioApi;
using NAudio.Wave;
using Pcc.Devices;

namespace Pcc.Tests;

public class PhoneTests
{
    [Fact]
    public void Mic_starts_a_little_late_and_never_falls_far_behind()
    {
        var b = new MicBuffer(48000);
        var chunk = new byte[960 * 2]; // 20 ms
        b.Add(chunk);
        Assert.Equal(60, b.Provider.BufferedDuration.TotalMilliseconds, 1.0); // 40 lead + 20
        for (var i = 0; i < 100; i++) { b.Add(chunk); Assert.True(b.Provider.BufferedDuration.TotalMilliseconds <= 240); } // nobody reads: a stalled device
        b.Provider.ClearBuffer();
        b.Add(chunk);
        Assert.Equal(60, b.Provider.BufferedDuration.TotalMilliseconds, 1.0); // the lead again after a gap
    }

    /// On a PC with VB-CABLE: what the phone sends really comes out of the Windows microphone (elsewhere nothing to check).
    [Fact]
    public void Mic_is_heard_on_the_Windows_input()
    {
        if (MicSink.Available() is not { } name) return;
        using var en = new MMDeviceEnumerator();
        using var input = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).First(d => d.FriendlyName == name);
        var peak = 0f;
#pragma warning disable CS0618
        using var cap = new WasapiCapture(input);
        var isFloat = cap.WaveFormat.BitsPerSample == 32;
        cap.DataAvailable += (_, e) =>
        {
            for (var i = 0; isFloat && i + 4 <= e.BytesRecorded; i += 4) peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(e.Buffer, i)));
        };
        cap.StartRecording();
        using (var mic = new MicSink(24000))
            for (var c = 0; c < 50; c++) // 1 s of 440 Hz at half volume, in 20 ms chunks
            {
                var pcm = new byte[960];
                for (var i = 0; i < 480; i++) BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(16384 * Math.Sin(2 * Math.PI * 440 * (c * 480 + i) / 24000)));
                mic.Add(pcm);
                Thread.Sleep(20);
            }
        cap.StopRecording();
        Assert.InRange(peak, 0.3f, 0.7f);
    }

    [Theory, InlineData(0), InlineData(1_000_000)]
    public void Mic_refuses_a_rate_that_makes_no_sense(int rate) => Assert.Throws<InvalidOperationException>(() => new MicBuffer(rate));
}
