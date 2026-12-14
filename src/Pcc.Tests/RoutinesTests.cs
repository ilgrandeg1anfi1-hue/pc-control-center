using System.Text.Json.Nodes;
using Pcc.Jobs;

public class RoutinesTests
{
    static readonly DateTime Wed = new(2026, 12, 2, 10, 0, 0); // a Wednesday

    [Fact]
    public void Daily_trigger_next_run()
    {
        Assert.Equal(new DateTime(2026, 12, 2, 18, 30, 0), Routines.Next("daily 18:30", Wed));
        Assert.Equal(new DateTime(2026, 12, 3, 7, 0, 0), Routines.Next("daily 07:00", Wed)); // already past today
    }

    [Fact]
    public void Weekly_trigger_next_run()
    {
        Assert.Equal(new DateTime(2026, 12, 6, 9, 0, 0), Routines.Next("weekly 0 09:00", Wed)); // Sunday
        Assert.Equal(new DateTime(2026, 12, 9, 9, 0, 0), Routines.Next("weekly 3 09:00", Wed)); // Wednesday, already past
    }

    [Fact]
    public void Invalid_or_manual_triggers_have_no_next_run()
    {
        foreach (var t in new[] { "manual", "boot", "daily", "daily 25:00", "weekly 7 09:00", "weekly x 09:00", "hourly 10:00", "" })
            Assert.Null(Routines.Next(t, Wed));
    }

    [Fact]
    public void Due_once_and_skipped_when_missed_by_more_than_five_minutes()
    {
        var at = new DateTime(2026, 12, 2, 18, 30, 0);
        Assert.True(Routines.Due("daily 18:30", null, at.AddSeconds(10)));
        Assert.False(Routines.Due("daily 18:30", at.AddSeconds(10), at.AddSeconds(30)));      // already ran this time
        Assert.False(Routines.Due("daily 18:30", at.AddDays(-1), at.AddMinutes(20)));        // PC was off at 18:30
        Assert.True(Routines.Due("daily 18:30", at.AddDays(-1).AddSeconds(5), at.AddMinutes(2)));
    }

    [Fact]
    public void Cleanup_step_id_is_a_plain_name()
    {
        foreach (var ok in new[] { "temp", "recycle", "wintemp", "a_b-1" }) Assert.True(Routines.CleanupId(ok), ok);
        foreach (var bad in new[] { "", "../../events/clear", "temp/x", "temp?x=1", "a b", "%2e%2e" }) Assert.False(Routines.CleanupId(bad), bad);
    }

    [Fact]
    public void Boot_routines_detect_user_scoped_steps()
    {
        JsonArray Steps(string json) => JsonNode.Parse(json)!.AsArray();
        Assert.False(Routines.NeedsUser(Steps("""[{"kind":"updates"},{"kind":"cleanup","scope":"system","id":"wintemp"},{"kind":"defender"}]""")));
        Assert.True(Routines.NeedsUser(Steps("""[{"kind":"launch","id":"app1"}]""")));
        Assert.True(Routines.NeedsUser(Steps("""[{"kind":"action","id":1}]""")));
        Assert.True(Routines.NeedsUser(Steps("""[{"kind":"cleanup","scope":"user","id":"temp"}]""")));
        Assert.True(Routines.NeedsUser(Steps("""[{"kind":"power","action":"lock"}]""")));
    }
}