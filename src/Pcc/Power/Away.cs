using System.Text.Json;
using System.Text.RegularExpressions;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Power;

/// "Fuori casa" (service, SYSTEM): the PC stays on and reachable while spending as little as possible, for this boot only.
/// It switches to a power scheme of its own (a copy of Power saver, so the user's schemes are never edited) and pauses PCC's polling.
/// While somebody uses the app from another device the CPU limit goes up by half and the polling runs; it goes back down after LingerMs.
/// It never sleeps and leaves Tailscale and the network adapters alone: without Wake-on-LAN a sleeping PC is lost until someone is home.
public static class Away
{
    const string Key = "away";
    const string Scheme = "5c0ffee0-a7a1-4e5d-9c3b-7a2f1d0e8b61"; // fixed: duplicated once, then reused
    const string PowerSaver = "a1841308-3541-4fab-bc81-f71556f20b4a", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    public record State(string Previous, long Boot, long Since);

    // alias or GUID pairs, set for AC and DC; the sleep ones are required, the others best effort (some are hidden on some PCs)
    // The CPU limit is not here: it follows the use of the app (CpuCap)
    static readonly (string Sub, string Setting, int Value, bool Required)[] Settings =
    [
        ("SUB_SLEEP", "STANDBYIDLE", 0, true),        // never sleep
        ("SUB_SLEEP", "HIBERNATEIDLE", 0, true),      // never hibernate
        ("SUB_SLEEP", "UNATTENDSLEEP", 0, false),
        ("SUB_VIDEO", "VIDEOIDLE", 60, false),        // screen off after 1 min
        ("SUB_PROCESSOR", "PROCTHROTTLEMIN", 0, false),
        ("SUB_PROCESSOR", "PERFBOOSTMODE", 0, false), // no turbo boost
        ("SUB_PROCESSOR", "PERFEPP", 100, false),     // the CPU itself prefers saving to speed
        ("SUB_PROCESSOR", "PERFEPP1", 100, false),    // the same for the fast cores of hybrid CPUs
        ("SUB_PROCESSOR", "CPMINCORES", 0, false),    // every core not needed can be parked
        ("SUB_PCIEXPRESS", "ASPM", 2, false),         // PCIe links: maximum saving
        ("2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 1, false), // USB selective suspend
        ("SUB_DISK", "DISKIDLE", 300, false),         // hard disks stop after 5 min
        ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, false), // Wi-Fi at maximum performance: power saving there can drop Tailscale
    ];

    internal const long LingerMs = 120_000;

    /// Highest CPU speed, in percent: 30 plugged in and 20 on battery, half as much again while the app is in use.
    internal static int CpuCap(bool pluggedIn, bool inUse) => (pluggedIn ? 30 : 20) * (inUse ? 3 : 2) / 2;

    /// Up at once, down only after nobody has used the app for LingerMs.
    internal static bool StaysUp(bool inUse, long nowMs, long lastUseMs) => inUse || nowMs - lastUseMs < LingerMs;

    /// The moment Windows started, in unix ms: it changes only with a reboot.
    internal static long BootTime(long nowMs, long tickMs) => nowMs - tickMs;

    /// Saved at a different boot (2 min of slack for clock adjustments): the PC restarted, so the mode is over.
    internal static bool Rebooted(long savedBoot, long currentBoot) => Math.Abs(currentBoot - savedBoot) > 120_000;

    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static (int Code, string Output) Powercfg(params string[] args) => Proc.Run("powercfg.exe", args, 20_000, "powercfg did not respond");

    internal static string? Guid(string output) => Regex.Match(output, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}") is { Success: true } m ? m.Value.ToLowerInvariant() : null;

    public static bool Active(Db db) => Load(db) is not null;

    /// See Boot.Adopt.
    internal static void Adopt(Db db, long full, long at)
    {
        if (Load(db) is { } s && !Rebooted(s.Boot, full)) db.Set(Key, JsonSerializer.Serialize(s with { Boot = at }, Hub.Json));
    }

    static State? Load(Db db)
    {
        if (db.Get(Key) is not { } j) return null;
        try { return JsonSerializer.Deserialize<State>(j, Hub.Json); }
        catch (JsonException) { return null; }
    }

    public static void Map(WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var mode = app.Services.GetRequiredService<Mode>();
        var events = app.Services.GetRequiredService<Events>();
        var hub = app.Services.GetRequiredService<Hub>();
        var gate = new Lock();
        bool? up = null; // the CPU limit now in the scheme (under gate); null: unknown, a restart can find either
        var wake = new SemaphoreSlim(0, 1);
        void Wake() { try { wake.Release(); } catch (SemaphoreFullException) { } } // already due
        var calls = app.Services.GetRequiredService<Devices.Calls>();
        bool InUse() => hub.HasRemoteClients || AuthApi.OpenStreams.Any() || calls.Active;
        void Level(bool inUse)
        {
            Cap(inUse);
            Powercfg("/setactive", Scheme); // the new values count only from here
            up = inUse;
            if (inUse) mode.Resume(); else mode.Pause(null);
        }
        async Task Follow(CancellationToken ct)
        {
            var started = false;
            hub.ClientConnected += Wake;
            var lastUse = Environment.TickCount64 - LingerMs;
            while (true)
            {
                var on = true; // until known: an error is tried again
                try
                {
                    lock (gate)
                    {
                        // at start: after a reboot the original scheme comes back, a restart of the service alone keeps the mode. Later: the PC was shut down and turned on again
                        if (Load(db) is { } s && (!started || Boot.Fast > s.Since)) RecoverAtStart(db, mode, events, Boot.At(), Restore);
                        started = true;
                        if (on = Load(db) is not null)
                        {
                            var used = InUse();
                            if (used) lastUse = Environment.TickCount64;
                            if (StaysUp(used, Environment.TickCount64, lastUse) is var want && want != up) Level(want);
                        }
                    }
                }
                catch (Exception e) { app.Logger.LogWarning(e, "away mode"); }
                // at rest a page that opens wakes this; the slow tick is only a safety net
                await wake.WaitAsync(on ? TimeSpan.FromSeconds(up == true ? 15 : 60) : Timeout.InfiniteTimeSpan, ct);
            }
        }
        var stopping = app.Lifetime.ApplicationStopping;
        _ = Task.Run(async () =>
        {
            try { await Follow(stopping); }
            catch (OperationCanceledException) { }
        });

        app.MapGet("/api/power/away", () => Load(db) is { } s ? new { active = true, since = (long?)s.Since } : new { active = false, since = (long?)null });

        app.MapPost("/api/power/away", () =>
        {
            lock (gate)
            {
                if (Load(db) is not null) return Results.Ok();
                if (Guid(Powercfg("/getactivescheme").Output) is not { } active) return Results.BadRequest(new { error = "Current power plan could not be read" });
                var previous = active == Scheme ? Balanced : active; // ours still active (state lost): go back to Balanced
                db.Set(Key, JsonSerializer.Serialize(new State(previous, Boot.At(), Now()), Hub.Json)); // saved first: a crash midway is still undone at the next boot
                var inUse = InUse();
                if (Apply(inUse) is { } error)
                {
                    Restore(previous);
                    db.Set(Key, null);
                    return Results.BadRequest(new { error });
                }
                up = inUse;
                if (!inUse) mode.Pause(null); // in use now: Follow pauses later, a pause here would close the open streams
                Wake();
                events.Add("warn", "power", "Away mode on: minimum power use until the restart or “Back to normal”");
                return Results.Ok();
            }
        }).RequireConfirm();

        app.MapDelete("/api/power/away", () =>
        {
            lock (gate)
            {
                if (Load(db) is not { } s) return Results.Ok();
                Restore(s.Previous);
                db.Set(Key, null);
                mode.Resume();
                events.Add("info", "power", "Away mode ended: power plan restored");
                return Results.Ok();
            }
        });
    }

    /// Creates or refreshes the scheme, then makes it active. Null when it worked.
    static string? Apply(bool inUse)
    {
        // Power saver is missing on many Modern Standby PCs: Balanced plus the settings below does the job
        if (Powercfg("/query", Scheme).Code != 0 && Powercfg("/duplicatescheme", PowerSaver, Scheme).Code != 0 && Powercfg("/duplicatescheme", Balanced, Scheme).Code != 0)
            return "Could not create the Away power plan";
        Powercfg("/changename", Scheme, "PC Control Center - Away", "Minimum power use, the PC stays on and reachable");
        foreach (var (sub, setting, value, required) in Settings)
            foreach (var verb in new[] { "/setacvalueindex", "/setdcvalueindex" })
                if (Powercfg(verb, Scheme, sub, setting, value.ToString()).Code != 0 && required)
                    return "Could not turn off sleep: mode not active";
        Cap(inUse);
        return Powercfg("/setactive", Scheme) is (0, _) ? null : "Could not activate the Away power plan";
    }

    static void Cap(bool inUse)
    {
        foreach (var setting in new[] { "PROCTHROTTLEMAX", "PROCTHROTTLEMAX1" }) // 1: the fast cores of hybrid CPUs
        {
            Powercfg("/setacvalueindex", Scheme, "SUB_PROCESSOR", setting, CpuCap(true, inUse).ToString());
            Powercfg("/setdcvalueindex", Scheme, "SUB_PROCESSOR", setting, CpuCap(false, inUse).ToString());
        }
    }

    static void Restore(string previous)
    {
        if (Powercfg("/setactive", previous).Code != 0) Powercfg("/setactive", Balanced); // the old scheme was deleted meanwhile
    }

    internal static void RecoverAtStart(Db db, Mode mode, Events events, long currentBoot, Action<string> restore)
    {
        if (Load(db) is not { } saved) return; // user exited Away before this startup task ran
        if (!Rebooted(saved.Boot, currentBoot)) { mode.Pause(null); return; }
        restore(saved.Previous);
        db.Set(Key, null);
        // Mode persists "mode_paused" in SQLite: clear the Away-induced pause after reboot so monitoring/helpers resume automatically.
        mode.Resume();
        events.Add("info", "power", "Away mode ended with the restart: power plan restored");
    }
}
