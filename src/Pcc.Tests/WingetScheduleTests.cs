using Pcc.Apps;
using Pcc.Core;

public class WingetScheduleTests
{
    [Fact]
    public void Normalizes_schedule_and_filters_invalid_package_ids()
    {
        var norm = Winget.NormalizeSchedule(new Winget.ScheduleConfig(
            Enabled: true,
            DayOfWeek: 99,
            Hour: -3,
            Allowlist: ["  Mozilla.Firefox ", "mozilla.firefox", "--evil", "bad id", "7zip.7zip", ""],
            SkipRunning: true));

        Assert.True(norm.Enabled);
        Assert.Equal(6, norm.DayOfWeek);
        Assert.Equal(0, norm.Hour);
        Assert.Equal(2, norm.Allowlist!.Count);
        Assert.Contains("Mozilla.Firefox", norm.Allowlist);
        Assert.Contains("7zip.7zip", norm.Allowlist);
    }

    [Fact]
    public void Schedule_due_checks_day_hour_allowlist_and_weekly_cooldown()
    {
        var now = new DateTime(2026, 12, 20, 3, 15, 0, DateTimeKind.Local); // Sunday (0) at 03:15
        var cfg = new Winget.ScheduleConfig(Enabled: true, DayOfWeek: 0, Hour: 3, Allowlist: ["Mozilla.Firefox"]);

        Assert.True(Winget.IsScheduleDue(cfg, now));
        Assert.False(Winget.IsScheduleDue(cfg with { Enabled = false }, now));
        Assert.False(Winget.IsScheduleDue(cfg with { Allowlist = [] }, now));
        Assert.False(Winget.IsScheduleDue(cfg with { DayOfWeek = 1 }, now));
        Assert.False(Winget.IsScheduleDue(cfg with { Hour = 4 }, now));

        var recent = new DateTimeOffset(now.ToUniversalTime().AddDays(-2)).ToUnixTimeMilliseconds();
        Assert.False(Winget.IsScheduleDue(cfg with { LastRunAt = recent }, now));
        var old = new DateTimeOffset(now.ToUniversalTime().AddDays(-7)).ToUnixTimeMilliseconds();
        Assert.True(Winget.IsScheduleDue(cfg with { LastRunAt = old }, now));
    }

    [Fact]
    public void An_error_is_not_everything_up_to_date()
    {
        Assert.Empty(Winget.Listed(unchecked((int)0x8A150014), "No installed package found matching input criteria.").Updates!);
        Assert.NotNull(Winget.Listed(unchecked((int)0x80072EE7), "An unexpected error occurred while executing the command").Error); // no network
    }

    [Fact]
    public void Detects_running_processes_for_allowlisted_packages()
    {
        string[] running = ["firefox", "Code", "explorer", "svchost"];
        Assert.True(Winget.IsPackageRunning("Mozilla.Firefox", running));
        Assert.True(Winget.IsPackageRunning("Microsoft.VisualStudioCode", running));
        Assert.False(Winget.IsPackageRunning("VideoLAN.VLC", running));
        Assert.False(Winget.IsPackageRunning("Git.Git", running));
    }

    [Fact]
    public void Persists_schedule_round_trip_in_sqlite()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-winget-");
        try
        {
            var db = new Db(Path.Combine(dir.FullName, "pcc.db"));
            var initial = Winget.LoadSchedule(db);
            Assert.False(initial.Enabled);
            Assert.Empty(initial.Allowlist!);

            var saved = Winget.SaveSchedule(db, new Winget.ScheduleConfig(true, 3, 4, ["Git.Git", "VideoLAN.VLC"], true));
            var loaded = Winget.LoadSchedule(db);
            Assert.True(loaded.Enabled);
            Assert.Equal(3, loaded.DayOfWeek);
            Assert.Equal(4, loaded.Hour);
            Assert.Equal(saved.Allowlist, loaded.Allowlist);

            // Simulate user disabling schedule and changing allowlist while a job is running;
            // status update must preserve the latest user configuration instead of overwriting it.
            Winget.SaveSchedule(db, loaded with { Enabled = false, Allowlist = ["Mozilla.Firefox"] });
            var updated = Winget.UpdateScheduleStatus(db, 1234567890, "ok (1 updated, 0 skipped)");
            Assert.False(updated.Enabled);
            Assert.Equal(["Mozilla.Firefox"], updated.Allowlist);
            Assert.Equal(1234567890, updated.LastRunAt);
            Assert.Equal("ok (1 updated, 0 skipped)", updated.LastStatus);

            // Settings saved from the interface never erase when the updates last ran
            var kept = Winget.SaveSettings(db, new Winget.ScheduleConfig(true, 1, 5, ["Git.Git"]));
            Assert.Equal(5, kept.Hour);
            Assert.Equal(1234567890, kept.LastRunAt);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { dir.Delete(true); } catch { }
        }
    }
}
