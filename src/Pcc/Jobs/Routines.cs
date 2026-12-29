using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Jobs;

/// Routines: a sequence of steps run as one job, by a tap, on a schedule (daily, weekdays, weekends, weekly, at start-up),
/// or when an app starts/exits. Each step calls an existing endpoint through the service's own loopback with the internal key.
public static class Routines
{
    public sealed record Routine(
        long Id, string Name, string Trigger, JsonArray Steps, long? LastRun,
        bool Enabled = true, string Icon = "play", string Description = "", string? LastStatus = null, string? LastError = null, long? Changed = null); // Changed: its last save or switch-on, what came before does not start it

    public record SaveReq(string Name, string? Trigger, JsonArray? Steps, bool? Enabled = null, string? Icon = null, string? Description = null);
    public record ToggleReq(bool Enabled);

    sealed record StepProgress(int Index, string Kind, string Label, string Status, string? Error = null);

    public sealed record TempTrigger(string Sensor, string Op, double Threshold, int DurationSeconds, int CooldownSeconds);
    public sealed record IdleTrigger(int DurationSeconds, int CooldownSeconds);

    sealed class TempTracker
    {
        public long? BreachStartMs;
        public long LastFireMs;
    }

    sealed class IdleTracker
    {
        public bool FiredWhileIdle;
        public long LastFireMs;
    }

    static readonly ConcurrentDictionary<long, long> ActiveRuns = new(); // routineId -> jobId (prevents duplicate concurrent runs)
    static readonly ConcurrentDictionary<long, long> AppTriggerCooldown = new(); // routineId -> unix ms
    static readonly ConcurrentDictionary<long, TempTracker> TempStates = new();
    static readonly ConcurrentDictionary<long, IdleTracker> IdleStates = new();
    static long _catalogVersion;
    static void TouchCatalog() => Interlocked.Increment(ref _catalogVersion);

    public static void Map(WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var runner = app.Services.GetRequiredService<Runner>();
        var o = app.Services.GetRequiredService<Options>();
        var events = app.Services.GetRequiredService<Events>();
        var hub = app.Services.GetRequiredService<Hub>();

        app.MapGet("/api/routines", () => List(db).Select(r => new
        {
            r.Id,
            r.Name,
            trigger = r.Trigger,
            steps = r.Steps,
            r.LastRun,
            next = r.Enabled ? Next(r.Trigger, DateTime.Now)?.ToString("o") : null,
            enabled = r.Enabled,
            icon = r.Icon,
            description = r.Description,
            lastStatus = r.LastStatus,
            lastError = r.LastError,
            runningJobId = ActiveRuns.TryGetValue(r.Id, out var jid) ? jid : (long?)null,
            hasDanger = HasDangerSteps(r.Steps),
        }));
        app.MapPost("/api/routines", (SaveReq r) => Save(db, null, r)).RequireConfirm();
        app.MapPut("/api/routines/{id:long}", (long id, SaveReq r) => Save(db, id, r)).RequireConfirm();
        app.MapPost("/api/routines/{id:long}/toggle", (long id, ToggleReq req) =>
        {
            if (db.Exec("update routines set enabled=$e where id=$id", ("$e", req.Enabled ? 1 : 0), ("$id", id)) == 0)
                return Results.NotFound(new { error = "Routine not found" });
            Arm(db, id);
            TouchCatalog();
            return Results.Ok(new { id, enabled = req.Enabled });
        }).RequireConfirm(); // re-enabling a scheduled/boot/app-trigger routine can run power or program steps
        app.MapDelete("/api/routines/{id:long}", (long id) =>
        {
            db.Exec("delete from routines where id=$id", ("$id", id));
            Arm(db, id);
            TouchCatalog();
            return Results.Ok();
        }).RequireConfirm();
        app.MapPost("/api/routines/{id:long}/run", (long id, HttpContext ctx) =>
        {
            var r = List(db).FirstOrDefault(x => x.Id == id);
            if (r is null) return Results.NotFound(new { error = "Routine not found" });
            // Prevent agent tokens with only "control" scope from executing routines containing dangerous/SYSTEM steps.
            if (ctx.Items.TryGetValue("agent_token", out var tokObj) && tokObj is AgentTokens.Validated agent
                && RequiresDangerScope(r.Steps) && !agent.Allows("danger"))
                return Results.Json(new { error = "scope_denied", required = "danger" }, statusCode: 403);
            if (ActiveRuns.TryGetValue(r.Id, out var runningJob))
                return Results.Conflict(new { error = "This routine is already running", id = runningJob });
            var job = Run(db, runner, hub, o, events, r);
            if (job is null) return Results.Conflict(new { error = "This routine is already running" });
            return Results.Ok(new { id = job.Id });
        }).RequireConfirm(); // steps may run programs or power off the PC

        _ = Schedule(db, runner, hub, o, events, app.Services.GetService<Helpers>(), app.Services.GetService<Monitoring.Monitor>(), app.Services.GetService<Mode>(), app.Services.GetService<Devices.Calls>(), app.Services.GetService<Push>(), app.Lifetime.ApplicationStopping);
    }

    static void Arm(Db db, long id)
    {
        TempStates.TryRemove(id, out _);
        IdleStates.TryRemove(id, out _);
        db.Exec("update routines set changed=$t where id=$id", ("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("$id", id));
    }

    static IResult Save(Db db, long? id, SaveReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Results.BadRequest(new { error = "Give the routine a name" });
        var trig = string.IsNullOrWhiteSpace(r.Trigger) ? "manual" : r.Trigger.Trim();
        if (!ValidTrigger(trig)) return Results.BadRequest(new { error = "Invalid trigger or time" });
        var steps = r.Steps ?? [];
        if (steps.Count is 0 or > 30) return Results.BadRequest(new { error = "A routine has 1 to 30 steps" });
        foreach (var s in steps)
            if (StepError(s) is { } e) return Results.BadRequest(new { error = e });
        var icon = !string.IsNullOrWhiteSpace(r.Icon) && r.Icon.Trim().Length <= 32 ? r.Icon.Trim() : "play";
        var desc = (r.Description ?? "").Trim();
        if (desc.Length > 240) desc = desc[..240];
        var json = steps.ToJsonString();
        if (id is { } i)
        {
            if (r.Enabled is { } en)
            {
                if (db.Exec("update routines set name=$n, trig=$t, steps=$s, enabled=$e, icon=$i, description=$d where id=$id",
                    ("$n", r.Name.Trim()), ("$t", trig), ("$s", json), ("$e", en ? 1 : 0), ("$i", icon), ("$d", desc), ("$id", i)) == 0)
                    return Results.NotFound(new { error = "Routine not found" });
            }
            else
            {
                if (db.Exec("update routines set name=$n, trig=$t, steps=$s, icon=$i, description=$d where id=$id",
                    ("$n", r.Name.Trim()), ("$t", trig), ("$s", json), ("$i", icon), ("$d", desc), ("$id", i)) == 0)
                    return Results.NotFound(new { error = "Routine not found" });
            }
        }
        else
        {
            var en = r.Enabled ?? true;
            id = (long)db.Scalar("insert into routines(name,trig,steps,enabled,icon,description) values($n,$t,$s,$e,$i,$d) returning id",
                ("$n", r.Name.Trim()), ("$t", trig), ("$s", json), ("$e", en ? 1 : 0), ("$i", icon), ("$d", desc))!;
        }
        Arm(db, id.Value);
        TouchCatalog();
        return Results.Ok(new { id });
    }

    internal static List<Routine> List(Db db) => db.Query(
        "select id,name,trig,steps,last_run,enabled,icon,description,last_status,last_error,changed from routines order by name",
        r => new Routine(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            Steps(r.GetString(3)),
            r.IsDBNull(4) ? null : r.GetInt64(4),
            r.IsDBNull(5) || r.GetInt64(5) != 0,
            r.IsDBNull(6) ? "play" : r.GetString(6),
            r.IsDBNull(7) ? "" : r.GetString(7),
            r.IsDBNull(8) ? null : r.GetString(8),
            r.IsDBNull(9) ? null : r.GetString(9),
            r.IsDBNull(10) || r.GetInt64(10) > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ? null : r.GetInt64(10))); // saved while the clock was ahead

    // a damaged row must not take the list and the scheduler down with it
    static JsonArray Steps(string json)
    {
        try { return JsonNode.Parse(json) as JsonArray ?? []; }
        catch (JsonException) { return []; }
    }

    // ---- triggers & schedule ----

    internal static bool TryParseDurationSeconds(string raw, out int seconds)
    {
        seconds = 0;
        raw = raw.Trim().ToLowerInvariant();
        if (raw.Length < 2) return false;
        var unit = raw[^1];
        var mult = unit switch { 's' => 1, 'm' => 60, 'h' => 3600, _ => 0 };
        if (mult == 0) return false;
        if (!int.TryParse(raw[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var val) || val <= 0) return false;
        long total = (long)val * mult;
        if (total > int.MaxValue) return false;
        seconds = (int)total;
        return true;
    }

    /// Parses "temp:gpu>=85:60s" or "temp:cpu>=90:30s:10m".
    public static bool TryParseTempTrigger(string trig, out TempTrigger? parsed)
    {
        parsed = null;
        if (!trig.StartsWith("temp:", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = trig[5..].Split(':');
        if (parts.Length is < 2 or > 3) return false;
        var expr = parts[0].Trim().ToLowerInvariant();
        string op;
        int opIdx;
        if ((opIdx = expr.IndexOf(">=", StringComparison.Ordinal)) > 0) op = ">=";
        else if ((opIdx = expr.IndexOf("<=", StringComparison.Ordinal)) > 0) op = "<=";
        else return false;
        var sensor = expr[..opIdx].Trim();
        if (sensor is not ("cpu" or "gpu")) return false;
        if (!double.TryParse(expr[(opIdx + 2)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold)
            || threshold is < 20 or > 120) return false;
        if (!TryParseDurationSeconds(parts[1], out var durSec) || durSec is < 10 or > 3600) return false;
        var cooldownSec = 300;
        if (parts.Length == 3 && (!TryParseDurationSeconds(parts[2], out cooldownSec) || cooldownSec is < 60 or > 86400))
            return false;
        parsed = new TempTrigger(sensor, op, threshold, durSec, cooldownSec);
        return true;
    }

    /// Parses "idle:30m" or "idle:15m:60m".
    public static bool TryParseIdleTrigger(string trig, out IdleTrigger? parsed)
    {
        parsed = null;
        if (!trig.StartsWith("idle:", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = trig[5..].Split(':');
        if (parts.Length is < 1 or > 2) return false;
        if (!TryParseDurationSeconds(parts[0], out var durSec) || durSec is < 60 or > 86400) return false;
        var cooldownSec = durSec;
        if (parts.Length == 2 && (!TryParseDurationSeconds(parts[1], out cooldownSec) || cooldownSec is < 60 or > 86400))
            return false;
        parsed = new IdleTrigger(durSec, cooldownSec);
        return true;
    }

    /// Pure sustained-window evaluator for thermal triggers (returns true when threshold has been held for DurationSeconds and cooldown elapsed).
    internal static bool EvaluateTempBreach(TempTrigger cfg, double? value, long nowMs, ref long? breachStartMs, ref long lastFireMs)
    {
        if (value is not { } v || double.IsNaN(v)) { breachStartMs = null; return false; }
        var breached = cfg.Op == ">=" ? v >= cfg.Threshold : v <= cfg.Threshold;
        if (!breached) { breachStartMs = null; return false; }
        breachStartMs ??= nowMs;
        var heldMs = nowMs - breachStartMs.Value;
        var sinceFireMs = nowMs - lastFireMs;
        if (heldMs >= cfg.DurationSeconds * 1000L && (lastFireMs == 0 || sinceFireMs >= cfg.CooldownSeconds * 1000L))
        {
            lastFireMs = nowMs;
            breachStartMs = nowMs;
            return true;
        }
        return false;
    }

    /// Pure edge-triggered evaluator for idle triggers (fires once per idle period, re-arms once user is active again).
    internal static bool EvaluateIdleThreshold(IdleTrigger cfg, int? idleSeconds, long nowMs, ref bool firedWhileIdle, ref long lastFireMs)
    {
        if (idleSeconds is not { } idle) return false;
        if (idle < cfg.DurationSeconds)
        {
            firedWhileIdle = false;
            return false;
        }
        if (firedWhileIdle) return false;
        if (lastFireMs > 0 && nowMs - lastFireMs < cfg.CooldownSeconds * 1000L) return false;
        firedWhileIdle = true;
        lastFireMs = nowMs;
        return true;
    }

    internal static bool ValidTrigger(string trig)
    {
        if (trig is "manual" or "boot") return true;
        if (trig.StartsWith("app_start:", StringComparison.Ordinal) || trig.StartsWith("app_exit:", StringComparison.Ordinal))
        {
            var proc = trig[(trig.IndexOf(':') + 1)..].Trim();
            return proc.Length is >= 1 and <= 80 && proc.IndexOfAny(['\r', '\n', '\0', '/', '\\']) < 0;
        }
        if (TryParseTempTrigger(trig, out _)) return true;
        if (TryParseIdleTrigger(trig, out _)) return true;
        return Next(trig, DateTime.Now) is not null;
    }

    /// Next time a "daily HH:MM", "weekdays HH:MM", "weekends HH:MM", or "weekly D[,D...] HH:MM" (D: 0 = Sunday … 6)
    /// trigger fires strictly after `after`; null for manual/boot/app triggers or invalid text.
    public static DateTime? Next(string trigger, DateTime after)
    {
        var p = trigger.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0) return null;
        HashSet<int>? days = null;
        string time;
        switch (p[0])
        {
            case "daily" when p.Length == 2:
                time = p[1];
                break;
            case "weekdays" when p.Length == 2:
                days = [1, 2, 3, 4, 5];
                time = p[1];
                break;
            case "weekends" when p.Length == 2:
                days = [0, 6];
                time = p[1];
                break;
            case "weekly" when p.Length == 3:
                days = [];
                foreach (var part in p[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!int.TryParse(part, out var d) || d is < 0 or > 6) return null;
                    days.Add(d);
                }
                if (days.Count == 0) return null;
                time = p[2];
                break;
            default:
                return null;
        }
        if (!TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
        var c = after.Date + t.ToTimeSpan();
        // a time skipped by the switch to summer time never comes: without the check the routine would wait for it forever
        var guard = 0;
        while ((c <= after || TimeZoneInfo.Local.IsInvalidTime(c) || (days is not null && !days.Contains((int)c.DayOfWeek))) && guard++ < 400)
            c = c.AddDays(1);
        return guard < 400 ? c : null;
    }

    /// True when a scheduled run is due now; `since`: its last run or its last change, whichever came later. A run missed by more than 5 minutes
    /// (PC off or asleep) is skipped.
    public static bool Due(string trigger, DateTime? since, DateTime now)
    {
        var from = since is { } s && s > now.AddMinutes(-5) ? s : now.AddMinutes(-5); // searching from an old last run finds the missed time forever, never today's
        return Next(trigger, from) is { } n && n <= now;
    }

    /// The later of two moments in unix ms, as local time; null when there is neither. One still to come was written while the clock was ahead, and would
    /// stop the routine until then (5 minutes of slack: the clock is always being put right a little).
    internal static DateTime? Later(long? a, long? b)
    {
        var limit = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds();
        return Math.Max(a <= limit ? a.Value : 0, b <= limit ? b.Value : 0) is > 0 and var ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null;
    }

    /// Windows counts the time asleep as time without mouse and keyboard: a PC woken from the phone would be put back to sleep at once.
    /// `activeAt`: when it last woke up or was in use from another device, or the routine was changed.
    internal static int? IdleSince(int? idleSeconds, long nowMs, long activeAt) =>
        idleSeconds is { } idle ? (int)Math.Min(idle, Math.Max(0, nowMs - activeAt) / 1000) : null;

    /// True when any step calls a user-helper endpoint (/api/u/*) and therefore needs a signed-in user session.
    internal static bool NeedsUser(JsonArray steps) => steps.Any(s => s is not null && S(s, "kind") switch
    {
        "action" or "launch" or "close_app" or "open_url" or "volume" or "media" or "close_heavy" or "winget_updates" => true,
        "away" => B(s, "active") != false && B(s, "closeApps") == true,
        "cleanup" => S(s, "scope") == "user",
        "power" => S(s, "action") == "lock",
        _ => false,
    });

    /// True when a routine contains power-off/restart/sleep/hibernate or destructive actions requiring user confirmation.
    internal static bool HasDangerSteps(JsonArray steps) => steps.Any(s => s is not null && S(s, "kind") switch
    {
        "power" => S(s, "action") is "shutdown" or "restart" or "sleep" or "hibernate",
        "close_heavy" or "close_app" or "components" => true,
        "cleanup" => S(s, "id") == "recycle",
        _ => false,
    });

    /// True when executing this routine via an agent token requires the "danger" scope. A kind not named here requires it.
    internal static bool RequiresDangerScope(JsonArray steps) => steps.Any(s => s is not null && S(s, "kind") switch
    {
        "power" => S(s, "action") != "lock",
        "launch" or "open_url" or "volume" or "media" or "mode" or "wait" or "defender" => false,
        _ => true,
    });

    /// Starts a routine by its trigger; says so only when it did start (it may still be running from before).
    static void Fire(Db db, Runner runner, Hub hub, Options o, Events events, Routine r, EventText text, string level = "info")
    {
        if (Run(db, runner, hub, o, events, r) is not null) events.Add(level, "routine", text);
    }

    static void RunBoot(Db db, Runner runner, Hub hub, Options o, Events events, Helpers? helpers, CancellationToken ct)
    {
        db.Set("routines_last_boot", (Boot.At() / 1000).ToString());
        var wait = false;
        foreach (var r in List(db).Where(r => r.Enabled && r.Trigger == "boot"))
        {
            if (helpers is not null && NeedsUser(r.Steps)) wait |= UserBoot.TryAdd(r.Id, 0);
            else Run(db, runner, hub, o, events, r);
        }
        if (wait && Interlocked.Exchange(ref _userBootWaits, 1) == 0) _ = RunUserBoot(db, runner, hub, o, events, helpers!, ct);
    }

    static readonly ConcurrentDictionary<long, byte> UserBoot = new(); // started with the PC, waiting for somebody to sign in
    static int _userBootWaits; // one waits for all: the PC can start twice before anybody signs in

    static async Task Schedule(Db db, Runner runner, Hub hub, Options o, Events events, Helpers? helpers, Monitoring.Monitor? monitor, Mode? mode, Devices.Calls? calls, Push? push, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct); // brief stabilization after Kestrel starts
            try
            {
                // Run boot routines only once per real Windows boot, not on service restarts after crashes or updates.
                var prevBoot = long.TryParse(db.Get("routines_last_boot"), out var pb) ? pb : 0L;
                if (Math.Abs(Boot.At() / 1000 - prevBoot) > 120) RunBoot(db, runner, hub, o, events, helpers, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException) { events.Add("warn", "routine", $"Routine error at startup: {e.Message}"); }

            HashSet<string>? prevProcs = null;
            List<Routine> cachedAll = [];
            long cachedVersion = -1;
            var tickCount = 0;
            long lastTick = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), activeAt = lastTick, offSince = 0, wokeAt = 0;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            while (await timer.WaitForNextTickAsync(ct))
                try
                {
                    var ver = Volatile.Read(ref _catalogVersion);
                    if (ver != cachedVersion)
                    {
                        cachedAll = List(db);
                        cachedVersion = ver;
                    }
                    var all = cachedAll;
                    var nowTickMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var gap = nowTickMs - lastTick;
                    if (gap > 15_000) (offSince, wokeAt) = (lastTick, nowTickMs); // nothing ran in between: the PC may have been asleep or off, and it is back from off in well under a minute
                    if (gap < 0) // the clock was put back: what was written before is still to come, and would hold everything until then
                    {
                        (activeAt, wokeAt, cachedVersion) = (Math.Min(activeAt, nowTickMs), Math.Min(wokeAt, nowTickMs), -1);
                        TempStates.Clear();
                        AppTriggerCooldown.Clear();
                        foreach (var st in IdleStates.Values) st.LastFireMs = 0;
                    }
                    lastTick = nowTickMs;
                    if (gap > 60_000 || AuthApi.InUse.Any() || calls?.Active == true) activeAt = nowTickMs;
                    if (offSince > 0)
                    {
                        // the log can be written a little after the service is back
                        Boot.Refresh();
                        if (Boot.Fast > offSince)
                        {
                            offSince = 0;
                            // what lasts until the next start ends here too (Away looks by itself)
                            mode?.Resume();
                            if (AuthApi.ClearPausedAfterReboot(db)) events.Add("info", "security", "Remote access restored after PC restart");
                            RunBoot(db, runner, hub, o, events, helpers, ct);
                        }
                        else if (nowTickMs - wokeAt > 60_000) offSince = 0;
                    }
                    // Check app_start / app_exit triggers every 5 s ONLY when at least one enabled app-trigger routine exists.
                    var appTriggers = all.Where(r => r.Enabled && (r.Trigger.StartsWith("app_start:", StringComparison.Ordinal) || r.Trigger.StartsWith("app_exit:", StringComparison.Ordinal))).ToList();
                    if (appTriggers.Count > 0)
                    {
                        var curProcs = RunningProcessNames();
                        if (prevProcs is not null)
                        {
                            foreach (var r in appTriggers)
                            {
                                var isStart = r.Trigger.StartsWith("app_start:", StringComparison.Ordinal);
                                var proc = r.Trigger[(r.Trigger.IndexOf(':') + 1)..].Trim();
                                if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) proc = proc[..^4];
                                var wasRunning = prevProcs.Contains(proc);
                                var isRunning = curProcs.Contains(proc);
                                var matched = isStart ? (!wasRunning && isRunning) : (wasRunning && !isRunning);
                                if (!matched) continue;
                                if (AppTriggerCooldown.TryGetValue(r.Id, out var lastFire) && nowTickMs - lastFire < 60_000) continue;
                                AppTriggerCooldown[r.Id] = nowTickMs;
                                Fire(db, runner, hub, o, events, r, isStart ? (EventText)$"Routine started because an app opened: {r.Name}" : $"Routine started because an app closed: {r.Name}");
                            }
                        }
                        prevProcs = curProcs;
                    }
                    else prevProcs = null;

                    // Thermal triggers: a reading older than 15 s (paused, just woken up) is no reading, and the time above the threshold starts over.
                    var thermal = all.Where(r => r.Enabled && r.Trigger.StartsWith("temp:", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (monitor is not null) monitor.SensorsWanted = thermal.Count > 0 || push?.Any == true;
                    var snap = mode?.Paused != true && monitor?.Last is { } last5 && nowTickMs - last5.Ts <= 15_000 ? last5 : null;
                    foreach (var r in thermal)
                    {
                        if (!TryParseTempTrigger(r.Trigger, out var tCfg) || tCfg is null) continue;
                        double? reading = tCfg.Sensor == "cpu"
                            ? snap?.Cpu.Temp
                            : snap?.Gpus.Select(g => g.Temp).Where(t => t is not null).DefaultIfEmpty(null).Max();
                        var st = TempStates.GetOrAdd(r.Id, _ => new TempTracker());
                        if (EvaluateTempBreach(tCfg, reading, nowTickMs, ref st.BreachStartMs, ref st.LastFireMs))
                            Fire(db, runner, hub, o, events, r, $"Routine started because of the temperature ({tCfg.Sensor.ToUpperInvariant()} {reading:F0} °C): {r.Name}", "warn");
                    }

                    // Check idle triggers only when at least one enabled idle: routine exists.
                    var idleRoutines = all.Where(r => r.Enabled && TryParseIdleTrigger(r.Trigger, out _)).ToList();
                    if (idleRoutines.Count > 0)
                    {
                        var idleSec = await QueryIdleSecondsAsync(o.Port, ct);
                        foreach (var r in idleRoutines)
                        {
                            if (!TryParseIdleTrigger(r.Trigger, out var iCfg) || iCfg is null) continue;
                            var st = IdleStates.GetOrAdd(r.Id, _ => new IdleTracker());
                            var idle = IdleSince(idleSec, nowTickMs, Math.Max(activeAt, r.Changed ?? 0));
                            if (EvaluateIdleThreshold(iCfg, idle, nowTickMs, ref st.FiredWhileIdle, ref st.LastFireMs))
                                Fire(db, runner, hub, o, events, r, $"Routine started after {iCfg.DurationSeconds / 60} minutes without anyone at the PC: {r.Name}");
                        }
                    }

                    // Check time-based schedules every 20 s (every 4th 5-second tick).
                    if (++tickCount % 4 != 0) continue;
                    foreach (var r in all)
                    {
                        if (!r.Enabled) continue;
                        if (r.Trigger is "manual" or "boot"
                            || r.Trigger.StartsWith("app_", StringComparison.Ordinal)
                            || r.Trigger.StartsWith("temp:", StringComparison.OrdinalIgnoreCase)
                            || r.Trigger.StartsWith("idle:", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!Due(r.Trigger, Later(r.LastRun, r.Changed), DateTime.Now)) continue;
                        Fire(db, runner, hub, o, events, r, $"Scheduled routine started: {r.Name}");
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { events.Add("warn", "routine", $"Error checking scheduled routines: {e.Message}"); }
        }
        catch (OperationCanceledException) { }
    }

    static async Task<int?> QueryIdleSecondsAsync(int port, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var res = await LoopbackHttp.GetAsync($"http://127.0.0.1:{port}/api/u/context/idle", cts.Token);
            if (!res.IsSuccessStatusCode) return null;
            var json = await res.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: cts.Token);
            return json?["idleSeconds"]?.GetValue<int?>();
        }
        catch { return null; }
    }

    static HashSet<string> RunningProcessNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
                try { set.Add(p.ProcessName); } catch { }
        return set;
    }

    static async Task RunUserBoot(Db db, Runner runner, Hub hub, Options o, Events events, Helpers helpers, CancellationToken ct)
    {
        try
        {
            using var t = new PeriodicTimer(TimeSpan.FromSeconds(2));
            while (helpers.User is not { Alive: true })
                if (!await t.WaitForNextTickAsync(ct)) return;
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
            // as they are now: hours may have passed, and one may have been switched off or deleted
            foreach (var r in List(db).Where(r => r.Enabled && r.Trigger == "boot" && UserBoot.ContainsKey(r.Id))) Run(db, runner, hub, o, events, r);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { events.Add("warn", "routine", $"Routine error at startup: {e.Message}"); }
        finally { UserBoot.Clear(); Volatile.Write(ref _userBootWaits, 0); }
    }

    // ---- run ----

    static readonly HttpClient LoopbackHttp = MakeClient();
    static HttpClient MakeClient()
    {
        var h = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromMinutes(2) };
        h.DefaultRequestHeaders.Add("X-PCC", "1");
        h.DefaultRequestHeaders.Add("X-PCC-Internal", AuthApi.InternalKey);
        return h;
    }

    static Runner.Job? Run(Db db, Runner runner, Hub hub, Options o, Events events, Routine r)
    {
        if (!ActiveRuns.TryAdd(r.Id, -1)) return null; // already running
        try { return StartRun(db, runner, hub, o, events, r); }
        catch { ActiveRuns.TryRemove(r.Id, out _); throw; } // not started: it must not count as running until the next restart
    }

    static Runner.Job StartRun(Db db, Runner runner, Hub hub, Options o, Events events, Routine r)
    {
        var failedBefore = db.Scalar("select last_status from routines where id=$id", ("$id", r.Id)) is "failed";
        db.Exec("update routines set last_run=$t, last_status='running', last_error=null where id=$id",
            ("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("$id", r.Id));
        TouchCatalog();
        var baseUrl = $"http://127.0.0.1:{o.Port}";
        Runner.Job? createdJob = null;
        var stepsState = r.Steps.Select((st, idx) => new StepProgress(idx, st is not null ? S(st, "kind") : "", st is not null ? Describe(st) : "", "pending")).ToArray();

        void PushProgress(long jid, string status, int currentStep) =>
            hub.Broadcast("routine_progress", new { routineId = r.Id, jobId = jid, name = r.Name, status, currentStep, steps = stepsState });

        createdJob = runner.Start("routine", "Routine: " + r.Name, async (job, ct) =>
        {
            ActiveRuns.TryUpdate(r.Id, job.Id, -1);
            PushProgress(job.Id, "running", 0);
            var failed = 0;
            string? firstError = null;
            var cancelled = false;
            try
            {
                for (var i = 0; i < r.Steps.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var step = r.Steps[i]!;
                    // Do not power off or restart a remote PC if an earlier step failed.
                    if (failed > 0 && S(step, "kind") == "power" && S(step, "action") is "shutdown" or "restart")
                    {
                        stepsState[i] = stepsState[i] with { Status = "skipped", Error = "Skipped because an earlier step failed" };
                        job.Line($"{i + 1}. {Describe(step)} — skipped because an earlier step failed");
                        PushProgress(job.Id, "running", i);
                        break;
                    }
                    stepsState[i] = stepsState[i] with { Status = "running" };
                    PushProgress(job.Id, "running", i);
                    job.Line($"{i + 1}. {Describe(step)}");
                    string? err = null;
                    try { err = await RunStep(LoopbackHttp, baseUrl, step, job, ct); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        stepsState[i] = stepsState[i] with { Status = "skipped", Error = "Stopped" };
                        cancelled = true;
                        throw;
                    }
                    catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                    {
                        err = e.Message;
                    }
                    if (err is not null)
                    {
                        failed++;
                        firstError ??= err;
                        stepsState[i] = stepsState[i] with { Status = "failed", Error = err };
                        job.Line("   ✗ " + err);
                        PushProgress(job.Id, "running", i);
                        if (step["stopOnError"] is JsonValue v && v.TryGetValue<bool>(out var stop) && stop)
                        {
                            for (var k = i + 1; k < stepsState.Length; k++)
                                stepsState[k] = stepsState[k] with { Status = "skipped" };
                            job.Line("Routine stopped on error.");
                            break;
                        }
                    }
                    else
                    {
                        stepsState[i] = stepsState[i] with { Status = "done" };
                        PushProgress(job.Id, "running", i);
                    }
                }
                job.Line(failed == 0 ? "Routine completed." : $"Routine completed with {failed} failed steps.");
                return failed == 0 ? 0 : 1;
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                throw;
            }
            catch (Exception e) { failed++; firstError ??= e.Message; throw; } // or it would be saved as "done"
            finally
            {
                ActiveRuns.TryRemove(r.Id, out _);
                var finalStatus = cancelled ? "stopped" : failed == 0 ? "done" : "failed";
                var errSummary = cancelled ? "Stopped" : firstError;
                try
                {
                    db.Exec("update routines set last_status=$st, last_error=$er where id=$id",
                        ("$st", finalStatus), ("$er", errSummary), ("$id", r.Id));
                }
                catch { }
                PushProgress(job.Id, finalStatus, stepsState.Length);
                if (finalStatus == "failed") events.Add("warn", "routine", $"Routine failed: {r.Name}", notify: !failedBefore); // one that fails every hour rings once
            }
        });
        // Only replace sentinel (-1): a fast-finishing routine may have already removed itself in finally.
        ActiveRuns.TryUpdate(r.Id, createdJob.Id, -1);
        return createdJob;
    }

    // step fields come from the client: read numbers and strings alike, never throw on the wrong JSON kind
    static string S(JsonNode s, string k) => s[k] is JsonValue v ? v.ToString() : "";
    static long L(JsonNode s, string k) => long.TryParse(S(s, k), out var n) ? n : 0;
    static bool? B(JsonNode s, string k) => s[k] is JsonValue v && bool.TryParse(v.ToString(), out var b) ? b : null;

    internal static string? StepError(JsonNode? s) => s is null ? "Empty step" : S(s, "kind") switch
    {
        "action" when L(s, "id") <= 0 => "Choose the custom action for this step",
        "launch" when S(s, "id") == "" => "Choose the app for this step",
        "close_app" when S(s, "name").Trim() == "" || Monitoring.Processes.IsCriticalName(S(s, "name").Trim()) => "Choose a valid app to close",
        "open_url" when !Uri.TryCreate(S(s, "url").Trim(), UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) => "Enter a valid web address (http:// or https://)",
        "volume" when (s["level"] is null && s["muted"] is null) || (s["level"] is not null && L(s, "level") is < 0 or > 100) => "Choose a volume level (0–100) or mute",
        "media" when S(s, "action") is not ("play" or "pause" or "toggle" or "next" or "prev") => "Invalid media action",
        "mode" when S(s, "mode") is not ("paused" or "active") => "Invalid mode",
        "away" when B(s, "active") is null => "Choose whether to turn Away mode on or off",
        // the id becomes part of a URL called with the internal key: only a plain name, never "../" towards another endpoint
        "cleanup" when !CleanupId(S(s, "id")) || S(s, "scope") is not ("system" or "user") => "Choose what to clean",
        "power" when S(s, "action") is not ("shutdown" or "restart" or "sleep" or "hibernate" or "lock") => "Invalid power action",
        "wait" when L(s, "seconds") is < 1 or > 3600 => "The pause must be from 1 second to 1 hour",
        "action" or "launch" or "close_app" or "open_url" or "volume" or "media" or "mode" or "away" or "close_heavy"
            or "cleanup" or "power" or "wait" or "updates" or "winget_updates" or "components" or "defender" => null,
        _ => "Unknown step type",
    };

    internal static bool CleanupId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_-]{1,64}$");

    static string Describe(JsonNode s) => S(s, "kind") switch
    {
        "action" => "Action: " + S(s, "label"),
        "launch" => "Open " + S(s, "label"),
        "close_app" => "Close " + (S(s, "label") is { Length: > 0 } l ? l : S(s, "name")),
        "open_url" => "Open website: " + (S(s, "label") is { Length: > 0 } l ? l : S(s, "url")),
        "volume" => B(s, "muted") == true ? "Mute audio" : s["level"] is not null ? $"Set volume to {L(s, "level")}%" : "Unmute audio",
        "media" => S(s, "action") switch { "play" => "Play media", "pause" => "Pause media", "next" => "Next track", "prev" => "Previous track", _ => "Play / Pause media" },
        "mode" => S(s, "mode") == "paused" ? "Pause monitoring" : "Resume monitoring",
        "away" => B(s, "active") == true ? "Turn on Away mode" : "Turn off Away mode",
        "close_heavy" => "Close heavy apps",
        "cleanup" => "Cleanup: " + S(s, "label"),
        "power" => S(s, "action") switch { "shutdown" => "Shut down the PC", "restart" => "Restart the PC", "sleep" => "Sleep the PC", "hibernate" => "Hibernate the PC", _ => "Lock the PC" },
        "wait" => $"Wait {L(s, "seconds")} s",
        "updates" => "Install Windows updates",
        "winget_updates" => "Run allowlisted Winget updates",
        "components" => "Clean up Windows components",
        "defender" => "Quick Microsoft Defender scan",
        _ => S(s, "kind"),
    };

    /// Runs one step; jobs it starts are followed to the end so the next step waits. Returns an error message or null.
    static async Task<string?> RunStep(HttpClient http, string baseUrl, JsonNode s, Runner.Job job, CancellationToken ct)
    {
        var kind = S(s, "kind");
        if (kind == "wait")
        {
            using var awake = new KeepAwake("Routine"); // asleep, the pause would go on once somebody wakes the PC, and with it a shutdown that comes after
            await Task.Delay(TimeSpan.FromSeconds(L(s, "seconds")), ct);
            return null;
        }
        if (StepError(s) is { } invalid) return invalid; // rows saved before a validation rule existed

        if (kind == "away")
        {
            if (B(s, "active") == false)
            {
                using var delRes = await http.DeleteAsync(baseUrl + "/api/power/away", ct);
                if (!delRes.IsSuccessStatusCode)
                    return TryGet(await delRes.Content.ReadAsStringAsync(ct), "error") ?? $"error {(int)delRes.StatusCode}";
                return null;
            }
            using var awayRes = await http.PostAsJsonAsync(baseUrl + "/api/power/away", new { }, ct);
            if (!awayRes.IsSuccessStatusCode)
                return TryGet(await awayRes.Content.ReadAsStringAsync(ct), "error") ?? $"error {(int)awayRes.StatusCode}";
            if (B(s, "closeApps") == true)
            {
                using var closeRes = await http.PostAsJsonAsync(baseUrl + "/api/u/away/close-apps", new { }, ct);
                if (!closeRes.IsSuccessStatusCode)
                    return TryGet(await closeRes.Content.ReadAsStringAsync(ct), "error") ?? $"error {(int)closeRes.StatusCode}";
            }
            return null;
        }

        (string Url, object? Body, string? JobBase) call = kind switch
        {
            "action" => ($"/api/u/actions/{L(s, "id")}/run", new { }, "/api/u/jobs"),
            "launch" => ("/api/u/apps/launch", new { id = S(s, "id") }, null),
            "close_app" => ("/api/u/apps/close", new { name = S(s, "name") }, null),
            "open_url" => ("/api/u/apps/open-url", new { url = S(s, "url") }, null),
            "volume" => ("/api/u/context/volume", new { level = s["level"] is not null ? (int?)L(s, "level") : null, muted = B(s, "muted") }, null),
            "media" => ("/api/u/media", new { id = "", action = S(s, "action") }, null),
            "mode" => ("/api/mode", new { mode = S(s, "mode"), minutes = s["minutes"] is not null && L(s, "minutes") > 0 ? (int?)L(s, "minutes") : null }, null),
            "close_heavy" => ("/api/u/away/close-apps", new { }, null),
            "cleanup" => (S(s, "scope") == "system" ? $"/api/tools/cleanup/{S(s, "id")}" : $"/api/u/tools/cleanup/{S(s, "id")}", null, S(s, "scope") == "system" ? "/api/jobs" : "/api/u/jobs"),
            "power" when S(s, "action") == "lock" => ("/api/u/lock", null, null),
            "power" => ("/api/power", new { action = S(s, "action") }, null),
            "updates" => ("/api/tools/updates/install", null, "/api/jobs"),
            "winget_updates" => ("/api/u/apps/updates/run-scheduled", null, "/api/u/jobs"),
            "components" => ("/api/tools/components", null, "/api/jobs"),
            "defender" => ("/api/tools/defender", new { type = "quick" }, "/api/jobs"),
            _ => throw new InvalidOperationException("Unknown step type"),
        };

        using var res = await http.PostAsJsonAsync(baseUrl + call.Url, call.Body ?? new { }, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            return TryGet(body, "error") ?? $"error {(int)res.StatusCode}";
        if (call.JobBase is null || TryGet(body, "id") is not { } jobId) return null;

        // follow the job it started until it ends; if the routine is cancelled, stop the child job too so nothing leaks
        var transientErrors = 0;
        try
        {
            while (true)
            {
                await Task.Delay(1500, ct);
                using var j = await http.GetAsync($"{baseUrl}{call.JobBase}/{jobId}", ct);
                if (!j.IsSuccessStatusCode)
                {
                    if ((int)j.StatusCode is 503 or 502 && ++transientErrors <= 3) continue;
                    return $"Lost track of step task (HTTP {(int)j.StatusCode})";
                }
                transientErrors = 0;
                var status = TryGet(await j.Content.ReadAsStringAsync(ct), "status");
                if (status == "running") continue;
                return status == "done" ? null : $"ended with status \"{status}\"";
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try
            {
                using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await http.PostAsync($"{baseUrl}{call.JobBase}/{jobId}/stop", null, stopCts.Token);
            }
            catch { }
            throw;
        }
    }

    static string? TryGet(string json, string key)
    {
        try { using var doc = JsonDocument.Parse(json); return doc.RootElement.TryGetProperty(key, out var v) ? v.ToString() : null; }
        catch (JsonException) { return null; }
    }
}
