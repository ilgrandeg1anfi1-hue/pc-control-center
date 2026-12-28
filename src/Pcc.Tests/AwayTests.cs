using System.Text.Json;
using Pcc.Agents;
using Pcc.Apps;
using Pcc.Core;
using Pcc.Power;

public class AwayTests
{
    [Fact]
    public void Same_boot_keeps_the_mode_a_reboot_ends_it()
    {
        var boot = Away.BootTime(1_000_000_000, 400_000);
        Assert.False(Away.Rebooted(boot, Away.BootTime(1_000_090_000, 490_000))); // service restarted 90 s later, same boot
        Assert.False(Away.Rebooted(boot, boot + 60_000));                       // clock adjusted by a minute
        Assert.True(Away.Rebooted(boot, Away.BootTime(1_000_600_000, 30_000))); // PC restarted
    }

    /// The log is what tells a Fast Startup; a full start must be the one the tick count tells too.
    [Fact]
    public void The_last_start_in_the_log_matches_the_tick_count()
    {
        if (Boot.LastStart() is not (0, var at)) return; // a machine without that log, or shut down with Fast Startup
        var tick = Away.BootTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Environment.TickCount64);
        Assert.InRange(at, tick - 120_000, tick + 120_000);
        Assert.Equal(0, Boot.Fast);
        Assert.InRange(Boot.At(), tick - 1000, tick + 1000);
    }

    [System.Runtime.InteropServices.DllImport("powrprof.dll")]
    static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out uint output, int outputSize);

    [Fact]
    public void Windows_does_not_fall_asleep_during_a_task()
    {
        using (new KeepAwake("test"))
        {
            Assert.Equal(0, CallNtPowerInformation(16 /* SystemExecutionState */, 0, 0, out var state, 4));
            Assert.Equal(1u, state & 1 /* ES_SYSTEM_REQUIRED */);
        }
    }

    [Fact]
    public void Cpu_limit_follows_the_use_of_the_app()
    {
        Assert.Equal((30, 45), (Away.CpuCap(true, false), Away.CpuCap(true, true)));
        Assert.Equal((20, 30), (Away.CpuCap(false, false), Away.CpuCap(false, true)));
        Assert.True(Away.StaysUp(true, 1_000_000, 0));
        Assert.True(Away.StaysUp(false, 1_000_000 + Away.LingerMs - 1, 1_000_000)); // a glance at another app on the phone
        Assert.False(Away.StaysUp(false, 1_000_000 + Away.LingerMs, 1_000_000));
    }

    [Fact]
    public void Reads_the_scheme_guid_in_any_language()
    {
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", Away.Guid("GUID combinazione per il risparmio di energia: 381B4222-F694-41F0-9685-FF5BB260DF2E  (Bilanciato)"));
        Assert.Null(Away.Guid("Errore"));
    }

    [Theory]
    [InlineData("chrome", null, true)]
    [InlineData("Steam", null, true)]
    [InlineData("eldenring", @"D:\SteamLibrary\steamapps\common\ELDEN RING\Game\eldenring.exe", true)]
    [InlineData("Fortnite", @"C:\Program Files\Epic Games\Fortnite\FortniteClient.exe", true)]
    [InlineData("notepad", @"C:\Windows\notepad.exe", false)]
    [InlineData("pcc", @"C:\steamapps\common\pcc.exe", false)]
    [InlineData("tailscaled", null, false)]
    [InlineData("tailscale-ipn", null, false)]
    public void Closes_browsers_games_and_launchers_only(string name, string? path, bool close) =>
        Assert.Equal(close, HeavyApps.ShouldClose(name, path));

    [Fact]
    public void Npm_cli_scripts_run_through_cmd()
    {
        var s = Terminals.Launch("codex", "Codex", @"C:\Users\u\AppData\Roaming\npm\codex.cmd");
        Assert.Equal(Pcc.Core.Proc.SystemExe("cmd.exe"), s.File);
        Assert.Equal(@"/c ""C:\Users\u\AppData\Roaming\npm\codex.cmd""", s.Args);
        Assert.True(s.Agent);
        Assert.Equal(@"C:\bin\aider.exe", Terminals.Launch("aider", "Aider", @"C:\bin\aider.exe").File);
    }

    [Fact]
    public void Custom_agents_appear_as_agent_shells()
    {
        var s = Terminals.Shells([new("ab12", "Llama", "ollama run llama3")]).Single(x => x.Id == "custom-ab12");
        Assert.Equal((Pcc.Core.Proc.SystemExe("cmd.exe"), "/c ollama run llama3", true), (s.File, s.Args, s.Agent));
    }

    [Theory]
    [InlineData("Llama", "ollama run llama3", true)]
    [InlineData("", "ollama", false)]
    [InlineData("Llama", " ", false)]
    [InlineData("Llama", "a\r\nb", false)]
    public void Custom_agent_validation(string name, string command, bool ok) =>
        Assert.Equal(ok, Terminals.CustomError(name, command) is null);

    /// 1.6.0 saved the full start of Windows; after a Fast Startup this version counts from there. Its first start must not look like a restart of the PC.
    [Fact]
    public void Updating_after_a_fast_startup_is_not_a_restart()
    {
        const long full = 1_800_000_000_000, fast = full + 50_000_000; // ms
        var db = new Db(Path.Combine(Directory.CreateTempSubdirectory().FullName, "away.db"));
        void Save(long boot)
        {
            foreach (var key in new[] { "paused_boot", "mode_boot" }) db.Set(key, boot.ToString());
            db.Set("routines_last_boot", (boot / 1000).ToString());
            db.Set("away", JsonSerializer.Serialize(new Away.State("prev-guid", boot, fast + 5000), Hub.Json));
        }
        long[] Saved() => [long.Parse(db.Get("paused_boot")!), long.Parse(db.Get("mode_boot")!), long.Parse(db.Get("routines_last_boot")!) * 1000, JsonSerializer.Deserialize<Away.State>(db.Get("away")!, Hub.Json)!.Boot];

        Save(full + 3000);
        Boot.Adopt(db, full, fast);
        Assert.All(Saved(), b => Assert.False(Away.Rebooted(b, fast)));
        Save(full); // from now on this is an earlier start, and the PC was turned on again since
        Boot.Adopt(db, full, fast);
        Assert.All(Saved(), b => Assert.True(Away.Rebooted(b, fast)));

        db.Set("boot_form", null);
        Save(full - 90_000_000); // the PC did restart during the update
        Boot.Adopt(db, full, fast);
        Assert.All(Saved(), b => Assert.True(Away.Rebooted(b, fast)));
    }

    [Fact]
    public void Reboot_recovery_clears_persisted_mode_pause()
    {
        var dir = Directory.CreateTempSubdirectory();
        var db = new Db(Path.Combine(dir.FullName, "away.db"));
        var events = new Events(db, new Hub());
        var boot1 = Away.BootTime(1_000_000_000, 400_000);

        // Simulate Away mode enabled before reboot (persists mode_paused=1 in SQLite)
        var modeBefore = new Mode(db: db);
        db.Set("away", JsonSerializer.Serialize(new Away.State("prev-guid", boot1, 1_000_000_000), Hub.Json));
        modeBefore.Pause(null);
        Assert.True(modeBefore.Paused);

        // Same boot restart: stays paused and does not restore power plan
        var modeSameBoot = new Mode(db: db);
        string? restored = null;
        Away.RecoverAtStart(db, modeSameBoot, events, boot1 + 30_000, g => restored = g);
        Assert.Null(restored);
        Assert.True(modeSameBoot.Paused);

        // After OS reboot: restores power plan, deletes away key, AND clears persisted Mode pause
        var modeAfterReboot = new Mode(db: db);
        Assert.True(modeAfterReboot.Paused);
        Away.RecoverAtStart(db, modeAfterReboot, events, boot1 + 600_000, g => restored = g);
        Assert.Equal("prev-guid", restored);
        Assert.Null(db.Get("away"));
        Assert.False(modeAfterReboot.Paused);
        Assert.Null(db.Get("mode_paused"));
    }
}
