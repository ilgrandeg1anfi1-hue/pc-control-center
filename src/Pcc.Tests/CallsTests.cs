using Pcc.Devices;

public class CallsTests
{
    long _now = 1_000_000;
    Calls Make() => new(() => _now);

    [Fact]
    public void Only_the_other_side_answers_and_only_once()
    {
        var c = Make();
        Assert.True(c.Ring("a", fromPc: false, "offer"));
        Assert.Equal("offer", c.Ringing!.Sdp);
        Assert.False(c.Answer("a", fromPc: false, "answer")); // the caller itself, or a second phone
        Assert.False(c.Answer("b", fromPc: true, "answer"));
        Assert.True(c.Answer("a", fromPc: true, "answer"));
        Assert.False(c.Answer("a", fromPc: true, "answer"));
        Assert.Null(c.Ringing);
        Assert.Equal(("a", "answer"), c.Answered); // for a caller that was reconnecting when it was said
        Assert.True(c.Active);
        Assert.False(c.Ring("b", true, "offer")); // busy
        Assert.False(c.End("b"));
        Assert.True(c.End("a"));
        Assert.Null(c.Answered);
        Assert.False(c.Active);
    }

    [Fact]
    public void A_ring_nobody_answers_ends_and_a_new_one_replaces_it()
    {
        var c = Make();
        c.Ring("a", false, "1");
        Assert.True(c.Ring("b", false, "2"));
        Assert.Equal("b", c.Ringing!.Id);
        _now += Calls.RingMs;
        Assert.Null(c.Ringing);
        Assert.False(c.Answer("b", true, "answer"));
    }

    /// A revoked or vanished phone must not keep the PC's microphone open: both sides have to report.
    [Fact]
    public void A_call_ends_when_either_side_goes_silent()
    {
        var c = Make();
        c.Ring("a", false, "1");
        c.Answer("a", true, "answer");
        for (var i = 0; i < 2; i++) { _now += 15_000; Assert.True(c.Alive("a", true)); Assert.True(c.Alive("a", false)); }
        for (var i = 0; i < 2; i++) { _now += 15_000; Assert.True(c.Alive("a", true)); }
        _now += 15_000;
        Assert.False(c.Alive("a", true));
        Assert.False(c.Active);
    }
}
