using System.Globalization;
using Pcc.Auth;
using Pcc.Core;
using Pcc.Jobs;

namespace Pcc.Tests;

/// A clock that was wrong for a while and has been put right.
public sealed class ClockTests
{
    static Db NewDb() => new(Path.Combine(Directory.CreateTempSubdirectory("pcc-test-clock-").FullName, "pcc.db"));

    [Fact]
    public void A_routine_that_ran_while_the_clock_was_ahead_goes_on_at_its_time()
    {
        var db = NewDb();
        var now = DateTime.Now;
        var ahead = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeMilliseconds();
        db.Exec("insert into routines(name,trig,steps,last_run,changed) values('x',$t,'[{\"kind\":\"wait\",\"seconds\":1}]',$a,$a)",
            ("$t", "daily " + now.ToString("HH:mm", CultureInfo.InvariantCulture)), ("$a", ahead));
        var r = Routines.List(db).Single();
        Assert.Null(r.Changed); // A110: put aside for this very reason
        Assert.True(Routines.Due(r.Trigger, Routines.Later(r.LastRun, r.Changed), now), "its time is now, and it is not due: it will not run for 30 days");
    }

    [Fact]
    public void A_password_confirmation_does_not_outlive_a_clock_put_back()
    {
        var now = DateTime.UtcNow;
        var sessions = new Sessions(NewDb(), () => now);
        var token = sessions.Create("127.0.0.1", "test", "local");
        sessions.Confirm(Passwords.Sha256(token));
        now -= TimeSpan.FromHours(3); // the clock was three hours ahead, Windows puts it right
        now += TimeSpan.FromMinutes(20);
        Assert.False(sessions.IsConfirmed(sessions.Validate(token)!), "20 minutes later the password still counts as just entered");
    }

    [Fact]
    public void A_full_disk_is_told_again_after_a_clock_that_was_ahead()
    {
        var db = NewDb();
        var hub = new Hub();
        void Full(DateTime at) // half a minute with 1% free, after a start of the service
        {
            var now = at;
            var alerts = new Pcc.Monitoring.Alerts(new Events(db, hub), () => now, db);
            for (var i = 0; i <= 31; i++, now = now.AddSeconds(1))
                alerts.Check(new(0, 0, new("c", 1, 0, null, null, null), new(100, 10), [], [], [new("C:", "", 100, 1)], [], [], new("x", "ok", null)), new());
        }
        var real = DateTime.UtcNow;
        Full(real.AddYears(2)); // the clock is wrong, and the phone rings
        Full(real.AddDays(10)); // it was put right; ten days later the disk is still full
        Assert.True(long.Parse(db.Get("said_disk.C:")!) < real.AddDays(11).Ticks, "the phone will not ring again for two years");
    }
}
