using Pcc.Remote;
using Pcc.Remote.Control;

public class InputV15Tests
{
    [Fact]
    public void A_shortcut_is_let_go_in_reverse()
    {
        var keys = Input.Shortcut(["ControlLeft", "ArrowRight"]).Select(k => (k.u.ki.wScan, Extended: (k.u.ki.dwFlags & 1) != 0, Up: (k.u.ki.dwFlags & 2) != 0));
        Assert.Equal([(0x1D, false, false), (0x4D, true, false), (0x4D, true, true), (0x1D, false, true)], keys);
    }

    [Fact]
    public void BuildUnicodeBatches_keeps_surrogate_pair_atomic_and_filters_unsafe_chars()
    {
        // "A🚀B\r\n\t\x01" + lone high surrogate + lone low surrogate
        var text = "A🚀B\r\n\t\x01\uD83D\uDC00";
        var batches = ControlEngine.BuildUnicodeBatches(text, maxPerBatch: 6);

        Assert.NotEmpty(batches);
        // Ensure no surrogate pair is ever split across batches
        foreach (var batch in batches)
        {
            Assert.True(batch.Length <= 6);
            int highDown = 0, lowDown = 0, highUp = 0, lowUp = 0;
            foreach (var inp in batch)
            {
                Assert.Equal(1u, inp.type);
                var scan = inp.u.ki.wScan;
                var up = (inp.u.ki.dwFlags & 0x0002u) != 0;
                if (char.IsHighSurrogate((char)scan)) { if (up) highUp++; else highDown++; }
                if (char.IsLowSurrogate((char)scan)) { if (up) lowUp++; else lowDown++; }
                // No control characters sent as KEYEVENTF_UNICODE
                if ((inp.u.ki.dwFlags & 0x0004u) != 0)
                    Assert.True(scan >= 0x20 && scan != 0x7F);
            }
            Assert.Equal(highDown, lowDown);
            Assert.Equal(highUp, lowUp);
            Assert.Equal(highDown, highUp);
        }
    }

    [Fact]
    public void BuildUnicodeBatches_preserves_emoji_in_order()
    {
        var batches = ControlEngine.BuildUnicodeBatches("🚀");
        Assert.Single(batches);
        var b = batches[0];
        Assert.Equal(4, b.Length);
        Assert.Equal('\uD83D', (char)b[0].u.ki.wScan); // high down
        Assert.Equal(0x0004u, b[0].u.ki.dwFlags);
        Assert.Equal('\uDE80', (char)b[1].u.ki.wScan); // low down
        Assert.Equal(0x0004u, b[1].u.ki.dwFlags);
        Assert.Equal('\uD83D', (char)b[2].u.ki.wScan); // high up
        Assert.Equal(0x0006u, b[2].u.ki.dwFlags);
        Assert.Equal('\uDE80', (char)b[3].u.ki.wScan); // low up
        Assert.Equal(0x0006u, b[3].u.ki.dwFlags);
    }

    [Fact]
    public void RateControl_backs_off_on_packet_loss_and_drop()
    {
        var rc = new RateControl(5000);
        Assert.Equal(5000, rc.Kbps);

        // Mild loss (3%) holds bitrate steady (does not ramp)
        rc.Sample(40, 0, 3);
        Assert.Null(rc.Sample(40, 600, 3));
        Assert.Null(rc.Sample(40, 3000, 3));

        // Two probes of 40 lost (5%), which a mobile network does by itself: held, not taken to the floor
        for (var t = 4000; t <= 14000; t += 100) Assert.Null(rc.Sample(40, t, 5));

        // High loss (>= 10%) proactively drops bitrate even with low RTT
        for (var t = 14100; t <= 16000; t += 100) rc.Sample(40, t, 20);
        Assert.InRange(rc.Kbps, rc.Min, 4500);

        // Explicit video frame drop backs off immediately
        var before = rc.Kbps;
        int? afterDrop = rc.OnDrop(16100);
        Assert.NotNull(afterDrop);
        Assert.True(afterDrop < before);
    }
}
