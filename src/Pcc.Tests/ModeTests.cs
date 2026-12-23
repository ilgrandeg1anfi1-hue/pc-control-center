using Pcc.Auth;
using Pcc.Core;

public class ModeTests
{
    [Fact]
    public void Pause_with_minutes_auto_resumes_and_fires_once()
    {
        var now = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        var m = new Mode(() => now);
        var fired = 0;
        m.Changed += () => fired++;

        m.Pause(15);
        Assert.True(m.Paused);
        Assert.Equal(now.AddMinutes(15).ToUnixTimeMilliseconds(), m.Until);
        Assert.Equal(1, fired);

        now = now.AddMinutes(14);
        Assert.True(m.Paused);
        now = now.AddMinutes(1);
        Assert.False(m.Paused);     // expired: auto-resume
        Assert.Null(m.Until);
        Assert.Equal(2, fired);
        Assert.False(m.Paused);
        Assert.Equal(2, fired);     // only once
    }

    [Fact]
    public async Task WaitActive_sleeps_until_the_resume_the_mirror_or_the_expiry()
    {
        var m = new Mode();
        Assert.False(await m.WaitActive(default)); // active: no wait

        m.Pause(null);
        var wait = m.WaitActive(default);
        m.Pause(60); // a longer pause does not end the wait
        await Task.Delay(50);
        Assert.False(wait.IsCompleted);
        m.Resume();
        Assert.True(await wait.WaitAsync(TimeSpan.FromSeconds(5)));

        m.Mirror(true, null);
        wait = m.WaitActive(default);
        m.Mirror(false, null);
        Assert.True(await wait.WaitAsync(TimeSpan.FromSeconds(5)));

        var offset = TimeSpan.Zero;
        m = new Mode(() => DateTimeOffset.UtcNow + offset);
        m.Pause(1);
        offset = TimeSpan.FromMinutes(1) - TimeSpan.FromMilliseconds(200); // 200 ms left
        Assert.True(await m.WaitActive(default).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(m.Paused);

        // the clock jumps past the end (sleep): whoever notices first wakes the loops too
        m.Pause(60);
        wait = m.WaitActive(default);
        offset += TimeSpan.FromHours(2);
        Assert.False(m.Paused);
        Assert.True(await wait.WaitAsync(TimeSpan.FromSeconds(5)));

        using var stop = new CancellationTokenSource(50);
        m.Pause(null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => m.WaitActive(stop.Token));
    }

    [Fact]
    public void Minutes_are_clamped_and_null_means_until_resumed()
    {
        var now = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        var m = new Mode(() => now);
        m.Pause(0);
        Assert.Equal(now.AddMinutes(1).ToUnixTimeMilliseconds(), m.Until);
        m.Pause(99999);
        Assert.Equal(now.AddMinutes(1440).ToUnixTimeMilliseconds(), m.Until);
        m.Pause(null);
        Assert.Null(m.Until);
        now = now.AddDays(30);
        Assert.True(m.Paused);
    }

    [Fact]
    public void Resume_fires_only_when_paused_and_mirror_is_silent()
    {
        var m = new Mode();
        var fired = 0;
        m.Changed += () => fired++;
        m.Resume();
        Assert.Equal(0, fired);
        m.Mirror(true, null);
        Assert.True(m.Paused);
        Assert.Equal(0, fired);
        m.Resume();
        Assert.False(m.Paused);
        Assert.Equal(1, fired);
    }

    [Fact]
    public void Persisted_pause_survives_same_boot_and_clears_after_reboot()
    {
        var dir = Directory.CreateTempSubdirectory();
        var db = new Db(Path.Combine(dir.FullName, "mode.db"));
        var now = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
        long boot1 = 1_700_000_000_000L;

        var m1 = new Mode(() => now, db, () => boot1);
        m1.Pause(null); // indefinite pause
        Assert.True(m1.Paused);

        // Same boot restart (within 2 min clock slack): stays paused
        var mSameBoot = new Mode(() => now.AddMinutes(5), db, () => boot1 + 30_000);
        Assert.True(mSameBoot.Paused);

        // After PC reboot: clears pause automatically
        var mAfterReboot = new Mode(() => now.AddMinutes(10), db, () => boot1 + 600_000);
        Assert.False(mAfterReboot.Paused);
        Assert.Null(db.Get("mode_paused"));
        Assert.Null(db.Get("mode_boot"));
    }

    [Fact]
    public void Remote_access_pause_survives_same_boot_and_clears_after_reboot()
    {
        var dir = Directory.CreateTempSubdirectory();
        var db = new Db(Path.Combine(dir.FullName, "auth.db"));
        long boot1 = 1_700_000_000_000L;

        AuthApi.SetPaused(db, long.MaxValue / 2, boot1);
        Assert.True(AuthApi.IsPaused(db));

        // Same boot restart: stays blocked
        Assert.False(AuthApi.ClearPausedAfterReboot(db, boot1 + 30_000));
        Assert.True(AuthApi.IsPaused(db));

        // After PC reboot: clears remote-access pause automatically
        Assert.True(AuthApi.ClearPausedAfterReboot(db, boot1 + 600_000));
        Assert.False(AuthApi.IsPaused(db));
        Assert.Null(db.Get("paused_until"));
        Assert.Null(db.Get("paused_boot"));
    }
}
