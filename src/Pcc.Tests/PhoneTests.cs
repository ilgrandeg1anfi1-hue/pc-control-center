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

    [Theory, InlineData(0), InlineData(1_000_000)]
    public void Mic_refuses_a_rate_that_makes_no_sense(int rate) => Assert.Throws<InvalidOperationException>(() => new MicBuffer(rate));
}
