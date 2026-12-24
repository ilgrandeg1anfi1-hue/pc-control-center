using Pcc.Remote;

public class AdaptTests
{
    const int Min = 500, Target = 5000;

    // feeds the same bitrate every 500 ms (the rate controller's decision interval) from `from` to `to` ms
    static int? Run(Adapt a, int kbps, double from, double to)
    {
        int? last = null;
        for (var t = from; t <= to; t += 500) if (a.Update(kbps, Min, Target, t) is { } l) last = l;
        return last;
    }

    [Fact]
    public void Steps_down_after_5_s_at_the_floor_and_not_before()
    {
        var a = new Adapt();
        Assert.Null(Run(a, Min, 0, 4500));
        Assert.Equal(1, Run(a, Min, 5000, 5000));
        Assert.Equal(2, Run(a, Min, 5500, 10500));
        Assert.Null(Run(a, Min, 11000, 30000)); // no level below 2
    }

    [Fact]
    public void A_bitrate_off_the_floor_resets_the_count()
    {
        var a = new Adapt();
        Run(a, Min, 0, 4000);
        a.Update(Min + 1, Min, Target, 4500);
        Assert.Null(Run(a, Min, 5000, 9000));
    }

    [Fact]
    public void Steps_up_after_30_s_of_room_and_backs_off_when_it_does_not_hold()
    {
        var a = new Adapt();
        Run(a, Min, 0, 5000);
        Assert.Equal(1, a.Level);
        Assert.Null(Run(a, Target, 5500, 35000));
        Assert.Equal(0, Run(a, Target, 35500, 35500));
        // congested again right after the step up: down, and the next step up waits 60 s instead of 30
        Run(a, Min, 36000, 41000);
        Assert.Equal(1, a.Level);
        Assert.Null(Run(a, Target, 41500, 100000));
        Assert.Equal(0, Run(a, Target, 100500, 102000));
    }

    [Fact]
    public void Apply_caps_size_and_rate_but_never_raises_them()
    {
        var hi = new StreamConfig(1920, 1080, 60, 5000);
        Assert.Equal(hi, Adapt.Apply(hi, 0));
        Assert.Equal(new StreamConfig(1280, 720, 30, 5000), Adapt.Apply(hi, 1));
        Assert.Equal(new StreamConfig(960, 540, 20, 5000), Adapt.Apply(hi, 2));
        var low = new StreamConfig(1280, 720, 30, 2000);
        Assert.Equal(low, Adapt.Apply(low, 1)); // the "Risparmio" preset is already there: no pipeline rebuild
    }

    /// With 4 for everyone, 130 ms away 30 fps came out as 23 and 60 as 23: the capture stood waiting for answers that could not be there yet.
    [Theory]
    [InlineData(20, 60, 4)] // at home
    [InlineData(130, 30, 6)]
    [InlineData(130, 60, 10)]
    [InlineData(3000, 60, 16)]
    public void Frames_on_their_way_follow_the_distance(int rtt, int fps, int frames)
    {
        var r = new RateControl(5000);
        Assert.Equal(4, r.InFlight(fps));
        r.Sample(rtt, 0);
        Assert.Equal(frames, r.InFlight(fps));
    }

    [Theory]
    [InlineData(60, 30)]
    [InlineData(60, 60)]
    [InlineData(59.94, 30)]
    [InlineData(75, 60)]
    [InlineData(144, 60)]
    public void Captures_settle_right_after_a_refresh_and_keep_the_frame_rate(double hz, int fps)
    {
        double refresh = 1000 / hz, interval = 1000.0 / fps, t = 9, late = 0;
        for (var i = 0; i < 600; i++) t += interval - Streamer.Drift(late = t % refresh, refresh);
        Assert.InRange(t / 600, interval * 0.98, interval * 1.02);
        if (hz < 61) Assert.InRange(late, 1, 3); // on the others the two paces do not meet
    }

    [Fact]
    public void Two_pages_in_a_row_that_take_long_make_a_slow_link()
    {
        var r = new RateControl(Target);
        r.Sample(130, 0);
        Assert.False(r.Arrived(30_000, 30_000, 900)); // a small one, late behind something else: says nothing
        Assert.False(r.Arrived(400_000, 400_000, 130 + 640)); // a document at 5 Mbit/s
        Assert.False(r.Arrived(400_000, 400_000, 130 + 100)); // a moment later there is room: it was a hiccup
        Assert.False(r.Arrived(400_000, 400_000, 130 + 640));
        r.Sample(770, 15_000); // the first after a still screen: nothing to compare it with, and it does not undo the one before
        Assert.False(r.Arrived(400_000, 400_000, 770));
        r.Sample(130, 16_000);
        Assert.Equal(0, r.Page);
        Assert.True(r.Arrived(130_000, 130_000, 130 + 3000)); // caught in a gap of the network: the better of the two counts
        Assert.InRange(r.Page, 120_000, 130_000); // a fifth of a second at 5 Mbit/s, whatever the bitrate is by now
    }

    [Fact]
    public void A_burst_at_home_is_not_a_slow_link()
    {
        var r = new RateControl(Target);
        r.Sample(30, 0);
        for (var i = 1; i <= 6; i++) Assert.False(r.Arrived(150_000, 150_000 * i, 30 + 25 * i)); // each waits for those before it
        Assert.Equal(0, r.Page);
    }

    /// The stream over a link that changes after 12 s, driven as Streamer does. Returns the lowest bitrate after the change, the last one and the mean delay of the last 5 s.
    /// page: bytes of a page that changes every 3 s; like NVENC, the frames after it are nearly empty until it is paid back.
    static (int Low, int Last, double Delay) Link(int rtt, int kbps, int rtt2, int kbps2, int page = 0)
    {
        var r = new RateControl(Target);
        var way = new Queue<(double Sent, double Back, int Size, int Burst)>(); // frames on their way
        var owed = 0;
        double free = 0, probe = 0, second = 0, held = 0, sum = 0;
        int low = Target, n = 0, bitrate = Target;
        for (double t = 0; t < 32_000; t += 4)
        {
            while (way.Count > 0 && way.Peek().Back <= t)
            {
                var f = way.Dequeue();
                if (r.Sample(f.Back - f.Sent, t, 0, f.Burst) is { } k) bitrate = k;
                if (t > 27_000) { sum += f.Back - f.Sent; n++; }
            }
            if (t >= 12_000) low = Math.Min(low, bitrate);
            if (t - second >= 1000) { if (r.Probe(held / 1000, t) is > 0 and var ms) probe = t + ms; second = t; held = 0; }
            if (t % 32 != 0) continue; // 31 fps
            if (way.Count >= (t < probe ? 1 : r.InFlight(30))) { held += 32; continue; }
            int share = bitrate * 4, size = Math.Max(100, share - owed);
            if (page > 0 && t % 3008 == 0) size = page;
            owed = Math.Max(0, owed + size - share);
            int Over(int bytes) => Math.Max(0, bytes - 2 * share);
            free = Math.Max(free, t) + size * 8.0 / (t < 12_000 ? kbps : kbps2);
            way.Enqueue((t, free + (t < 12_000 ? rtt : rtt2), size, Over(size) + way.Sum(f => Over(f.Size))));
        }
        return (low, bitrate, sum / n);
    }

    /// Wi-Fi to 4G in the middle of a session: the round trip was compared with that of the Wi-Fi for 10 s, and the picture went to the lowest bitrate there is.
    [Fact]
    public void A_longer_path_is_not_taken_for_a_queue()
    {
        var (low, last, _) = Link(30, 50_000, 150, 50_000);
        Assert.InRange(low, 1500, Target);
        Assert.InRange(last, Target * 0.9, Target);
    }

    /// It is late because it is large: every page took 30% off the bitrate of a link that carried it, and the text on the next ones was softer.
    [Fact]
    public void A_large_page_is_not_taken_for_a_queue()
    {
        var (low, last, _) = Link(60, Target * 11 / 10, 60, Target * 11 / 10, page: 300_000);
        Assert.InRange(low, Target * 0.9, Target);
        Assert.InRange(last, Target * 0.9, Target);
    }

    [Theory]
    [InlineData(30, 30, 0)]
    [InlineData(30, 150, 0)] // and farther away too
    [InlineData(60, 60, 200_000)] // and with pages, late by nature here
    public void A_slower_link_still_brings_the_bitrate_down(int rtt, int rtt2, int page)
    {
        var (_, last, delay) = Link(rtt, 50_000, rtt2, 1500, page);
        Assert.InRange(last, Min, 1800);
        if (page == 0) Assert.InRange(delay, rtt2, rtt2 + 200);
    }
}
