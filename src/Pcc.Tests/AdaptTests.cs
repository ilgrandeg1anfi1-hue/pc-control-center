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
}
