using System.Text.Json;
using System.Text.RegularExpressions;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Power;

/// "Fuori casa" (service, SYSTEM): the PC stays on and reachable while spending as little as possible, for this boot only.
/// It switches to a power scheme of its own (a copy of Power saver, so the user's schemes are never edited) and pauses PCC's polling.
/// It never sleeps and leaves Tailscale and the network adapters alone: without Wake-on-LAN a sleeping PC is lost until someone is home.
public static class Away
{
    const string Key = "away";
    const string Scheme = "5c0ffee0-a7a1-4e5d-9c3b-7a2f1d0e8b61"; // fixed: duplicated once, then reused
    const string PowerSaver = "a1841308-3541-4fab-bc81-f71556f20b4a", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    public record State(string Previous, long Boot, long Since);

    // alias or GUID pairs, set for AC and DC; the sleep ones are required, the others best effort (some are hidden on some PCs)
    static readonly (string Sub, string Setting, int Value, bool Required)[] Settings =
    [
        ("SUB_SLEEP", "STANDBYIDLE", 0, true),        // never sleep
        ("SUB_SLEEP", "HIBERNATEIDLE", 0, true),      // never hibernate
        ("SUB_SLEEP", "UNATTENDSLEEP", 0, false),
        ("SUB_VIDEO", "VIDEOIDLE", 60, false),        // screen off after 1 min
        ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 30, false),
        ("SUB_PROCESSOR", "PERFBOOSTMODE", 0, false), // no turbo boost
        ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, false), // Wi-Fi at maximum performance: power saving there can drop Tailscale
    ];

    /// The moment Windows started, in unix ms: it changes only with a reboot.
    internal static long BootTime(long nowMs, long tickMs) => nowMs - tickMs;

    /// Saved at a different boot (2 min of slack for clock adjustments): the PC restarted, so the mode is over.
    internal static bool Rebooted(long savedBoot, long currentBoot) => Math.Abs(currentBoot - savedBoot) > 120_000;

    static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    static long Boot() => BootTime(Now(), Environment.TickCount64);
    static (int Code, string Output) Powercfg(params string[] args) => Proc.Run("powercfg.exe", args, 20_000, "powercfg did not respond");

    internal static string? Guid(string output) => Regex.Match(output, @"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}") is { Success: true } m ? m.Value.ToLowerInvariant() : null;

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
        var gate = new Lock();

        // at start: after a reboot the original scheme comes back; a restart of the service alone keeps the mode
        if (Load(db) is not null)
            _ = Task.Run(() => { lock (gate) RecoverAtStart(db, mode, events, Boot(), Restore); });

        app.MapGet("/api/power/away", () => Load(db) is { } s ? new { active = true, since = (long?)s.Since } : new { active = false, since = (long?)null });

        app.MapPost("/api/power/away", () =>
        {
            lock (gate)
            {
                if (Load(db) is not null) return Results.Ok();
                if (Guid(Powercfg("/getactivescheme").Output) is not { } active) return Results.BadRequest(new { error = "Current power plan could not be read" });
                var previous = active == Scheme ? Balanced : active; // ours still active (state lost): go back to Balanced
                db.Set(Key, JsonSerializer.Serialize(new State(previous, Boot(), Now()), Hub.Json)); // saved first: a crash midway is still undone at the next boot
                if (Apply() is { } error)
                {
                    Restore(previous);
                    db.Set(Key, null);
                    return Results.BadRequest(new { error });
                }
                mode.Pause(null);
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
    static string? Apply()
    {
        // Power saver is missing on many Modern Standby PCs: Balanced plus the settings below does the job
        if (Powercfg("/query", Scheme).Code != 0 && Powercfg("/duplicatescheme", PowerSaver, Scheme).Code != 0 && Powercfg("/duplicatescheme", Balanced, Scheme).Code != 0)
            return "Could not create the Away power plan";
        Powercfg("/changename", Scheme, "PC Control Center - Away", "Minimum power use, the PC stays on and reachable");
        foreach (var (sub, setting, value, required) in Settings)
            foreach (var verb in new[] { "/setacvalueindex", "/setdcvalueindex" })
                if (Powercfg(verb, Scheme, sub, setting, value.ToString()).Code != 0 && required)
                    return "Could not turn off sleep: mode not active";
        return Powercfg("/setactive", Scheme) is (0, _) ? null : "Could not activate the Away power plan";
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
