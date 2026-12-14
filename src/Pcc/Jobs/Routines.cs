using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Jobs;

/// Routines: a list of steps run as one job, by a tap or on a schedule (daily, weekly, at start-up).
/// Each step calls an endpoint that already exists, through the service's own loopback with the internal key,
/// so a routine does exactly what the same button in the app does (and /api/u steps reach the user helper as usual).
public static class Routines
{
    public sealed record Routine(long Id, string Name, string Trigger, JsonArray Steps, long? LastRun);
    public record SaveReq(string Name, string? Trigger, JsonArray? Steps);

    public static void Map(WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var runner = app.Services.GetRequiredService<Runner>();
        var o = app.Services.GetRequiredService<Options>();
        var events = app.Services.GetRequiredService<Events>();

        app.MapGet("/api/routines", () => List(db).Select(r => new { r.Id, r.Name, trigger = r.Trigger, steps = r.Steps, r.LastRun, next = Next(r.Trigger, DateTime.Now)?.ToString("o") }));
        app.MapPost("/api/routines", (SaveReq r) => Save(db, null, r)).RequireConfirm();
        app.MapPut("/api/routines/{id:long}", (long id, SaveReq r) => Save(db, id, r)).RequireConfirm();
        app.MapDelete("/api/routines/{id:long}", (long id) => { db.Exec("delete from routines where id=$id", ("$id", id)); return Results.Ok(); }).RequireConfirm();
        app.MapPost("/api/routines/{id:long}/run", (long id) =>
            List(db).FirstOrDefault(r => r.Id == id) is { } r ? Results.Ok(new { id = Run(db, runner, o, r).Id }) : Results.NotFound(new { error = "Routine not found" }))
            .RequireConfirm(); // steps may run programs or power off the PC

        _ = Schedule(db, runner, o, events, app.Services.GetService<Helpers>(), app.Lifetime.ApplicationStopping);
    }

    static IResult Save(Db db, long? id, SaveReq r)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Results.BadRequest(new { error = "Give the routine a name" });
        var trig = string.IsNullOrWhiteSpace(r.Trigger) ? "manual" : r.Trigger.Trim();
        if (trig != "manual" && trig != "boot" && Next(trig, DateTime.Now) is null) return Results.BadRequest(new { error = "Invalid time" });
        var steps = r.Steps ?? [];
        if (steps.Count is 0 or > 30) return Results.BadRequest(new { error = "A routine has 1 to 30 steps" });
        foreach (var s in steps)
            if (StepError(s) is { } e) return Results.BadRequest(new { error = e });
        var json = steps.ToJsonString();
        if (id is { } i)
        {
            if (db.Exec("update routines set name=$n, trig=$t, steps=$s where id=$id", ("$n", r.Name.Trim()), ("$t", trig), ("$s", json), ("$id", i)) == 0)
                return Results.NotFound(new { error = "Routine not found" });
        }
        else id = (long)db.Scalar("insert into routines(name,trig,steps) values($n,$t,$s) returning id", ("$n", r.Name.Trim()), ("$t", trig), ("$s", json))!;
        return Results.Ok(new { id });
    }

    static List<Routine> List(Db db) => db.Query("select id,name,trig,steps,last_run from routines order by name", r =>
        new Routine(r.GetInt64(0), r.GetString(1), r.GetString(2), Steps(r.GetString(3)), r.IsDBNull(4) ? null : r.GetInt64(4)));

    // a damaged row must not take the list and the scheduler down with it
    static JsonArray Steps(string json)
    {
        try { return JsonNode.Parse(json) as JsonArray ?? []; }
        catch (JsonException) { return []; }
    }

    // ---- schedule ----

    /// Next time a "daily HH:MM" or "weekly D HH:MM" (D: 0 = Sunday … 6) trigger fires strictly after `after`; null for manual/boot or invalid text.
    public static DateTime? Next(string trigger, DateTime after)
    {
        var p = trigger.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0) return null;
        var (day, time) = p[0] switch
        {
            "daily" when p.Length == 2 => (-1, p[1]),
            "weekly" when p.Length == 3 && int.TryParse(p[1], out var d) && d is >= 0 and <= 6 => (d, p[2]),
            _ => (-2, ""),
        };
        if (day == -2 || !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
        var c = after.Date + t.ToTimeSpan();
        // a time skipped by the switch to summer time never comes: without the check the routine would wait for it forever
        while (c <= after || TimeZoneInfo.Local.IsInvalidTime(c) || (day >= 0 && (int)c.DayOfWeek != day)) c = c.AddDays(1);
        return c;
    }

    /// True when a scheduled run is due now. A run missed by more than 5 minutes (PC off or asleep) is skipped.
    public static bool Due(string trigger, DateTime? lastRun, DateTime now) =>
        Next(trigger, lastRun ?? now.AddMinutes(-1)) is { } n && n <= now && now - n < TimeSpan.FromMinutes(5);

    /// True when any step calls a user-helper endpoint (/api/u/*) and therefore needs a signed-in user session.
    internal static bool NeedsUser(JsonArray steps) => steps.Any(s => s is not null && S(s, "kind") switch
    {
        "action" or "launch" => true,
        "cleanup" => S(s, "scope") == "user",
        "power" => S(s, "action") == "lock",
        _ => false,
    });

    static async Task Schedule(Db db, Runner runner, Options o, Events events, Helpers? helpers, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct); // brief stabilization after Kestrel starts
            try
            {
                var boot = List(db).Where(r => r.Trigger == "boot").ToList();
                var userBoot = new List<Routine>();
                foreach (var r in boot)
                {
                    if (helpers is not null && NeedsUser(r.Steps)) userBoot.Add(r);
                    else Run(db, runner, o, r);
                }
                if (userBoot.Count > 0)
                    _ = RunUserBoot(db, runner, o, events, helpers!, userBoot, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException) { events.Add("warn", "routine", $"Routine error at startup: {e.Message}"); }
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
            while (await timer.WaitForNextTickAsync(ct))
                try
                {
                    foreach (var r in List(db))
                    {
                        var last = r.LastRun is { } l ? DateTimeOffset.FromUnixTimeMilliseconds(l).LocalDateTime : (DateTime?)null;
                        if (r.Trigger is "manual" or "boot" || !Due(r.Trigger, last, DateTime.Now)) continue;
                        events.Add("info", "routine", $"Scheduled routine started: {r.Name}");
                        Run(db, runner, o, r);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { events.Add("warn", "routine", $"Error checking scheduled routines: {e.Message}"); } // one failure must not stop the scheduler for good
        }
        catch (OperationCanceledException) { }
    }

    static async Task RunUserBoot(Db db, Runner runner, Options o, Events events, Helpers helpers, List<Routine> routines, CancellationToken ct)
    {
        try
        {
            // Wait until a user signs in and the user helper is up (e.g. Wake-on-LAN at lock screen) rather than failing after a fixed delay.
            using var t = new PeriodicTimer(TimeSpan.FromSeconds(2));
            while (helpers.User is not { Alive: true })
                if (!await t.WaitForNextTickAsync(ct)) return;
            await Task.Delay(TimeSpan.FromSeconds(3), ct); // let the helper's named-pipe server finish binding
            foreach (var r in routines) Run(db, runner, o, r);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { events.Add("warn", "routine", $"Routine error at startup: {e.Message}"); }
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

    static Runner.Job Run(Db db, Runner runner, Options o, Routine r)
    {
        db.Exec("update routines set last_run=$t where id=$id", ("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ("$id", r.Id));
        var baseUrl = $"http://127.0.0.1:{o.Port}";
        return runner.Start("routine", "Routine: " + r.Name, async (job, ct) =>
        {
            var failed = 0;
            for (var i = 0; i < r.Steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var step = r.Steps[i]!;
                // Do not power off or restart a remote PC if an earlier step failed.
                if (failed > 0 && S(step, "kind") == "power" && S(step, "action") is "shutdown" or "restart")
                {
                    job.Line($"{i + 1}. {Describe(step)} — skipped because an earlier step failed");
                    break;
                }
                job.Line($"{i + 1}. {Describe(step)}");
                string? err = null;
                try { err = await RunStep(LoopbackHttp, baseUrl, step, job, ct); }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { err = e.Message; }
                if (err is not null)
                {
                    failed++;
                    job.Line("   ✗ " + err);
                    if (step["stopOnError"] is JsonValue v && v.TryGetValue<bool>(out var stop) && stop)
                    {
                        job.Line("Routine stopped on error.");
                        break;
                    }
                }
            }
            job.Line(failed == 0 ? "Routine completed." : $"Routine completed with {failed} failed steps.");
            return failed == 0 ? 0 : 1;
        });
    }

    // step fields come from the client: read numbers and strings alike, never throw on the wrong JSON kind
    static string S(JsonNode s, string k) => s[k] is JsonValue v ? v.ToString() : "";
    static long L(JsonNode s, string k) => long.TryParse(S(s, k), out var n) ? n : 0;

    static string? StepError(JsonNode? s) => s is null ? "Empty step" : S(s, "kind") switch
    {
        "action" or "launch" when L(s, "id") == 0 && S(s, "id") == "" => "Choose the item for this step",
        // the id becomes part of a URL called with the internal key: only a plain name, never "../" towards another endpoint
        "cleanup" when !CleanupId(S(s, "id")) || S(s, "scope") is not ("system" or "user") => "Choose what to clean",
        "power" when S(s, "action") is not ("shutdown" or "restart" or "sleep" or "lock") => "Invalid power action",
        "wait" when L(s, "seconds") is < 1 or > 3600 => "The pause must be from 1 second to 1 hour",
        "action" or "launch" or "cleanup" or "power" or "wait" or "updates" or "components" or "defender" => null,
        _ => "Unknown step type",
    };

    internal static bool CleanupId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_-]{1,64}$");

    static string Describe(JsonNode s) => S(s, "kind") switch
    {
        "action" => "Action: " + S(s, "label"),
        "launch" => "Open " + S(s, "label"),
        "cleanup" => "Cleanup: " + S(s, "label"),
        "power" => S(s, "action") switch { "shutdown" => "Shut down the PC", "restart" => "Restart the PC", "sleep" => "Sleep the PC", _ => "Lock the PC" },
        "wait" => $"Wait {L(s, "seconds")} s",
        "updates" => "Install Windows updates",
        "components" => "Clean up Windows components",
        "defender" => "Quick Microsoft Defender scan",
        _ => S(s, "kind"),
    };

    /// Runs one step; jobs it starts are followed to the end so the next step waits. Returns an error message or null.
    static async Task<string?> RunStep(HttpClient http, string baseUrl, JsonNode s, Runner.Job job, CancellationToken ct)
    {
        (string Url, object? Body, string? JobBase) call = S(s, "kind") switch
        {
            "action" => ($"/api/u/actions/{L(s, "id")}/run", new { }, "/api/u/jobs"),
            "launch" => ("/api/u/apps/launch", new { id = S(s, "id") }, null),
            "cleanup" => (S(s, "scope") == "system" ? $"/api/tools/cleanup/{S(s, "id")}" : $"/api/u/tools/cleanup/{S(s, "id")}", null, S(s, "scope") == "system" ? "/api/jobs" : "/api/u/jobs"),
            "power" when S(s, "action") == "lock" => ("/api/u/lock", null, null),
            "power" => ("/api/power", new { action = S(s, "action") }, null),
            "updates" => ("/api/tools/updates/install", null, "/api/jobs"),
            "components" => ("/api/tools/components", null, "/api/jobs"),
            "defender" => ("/api/tools/defender", new { type = "quick" }, "/api/jobs"),
            "wait" => ("", null, null),
            _ => throw new InvalidOperationException("Unknown step type"),
        };
        if (call.Url == "") { await Task.Delay(TimeSpan.FromSeconds(L(s, "seconds")), ct); return null; }
        if (StepError(s) is { } invalid) return invalid; // rows saved before a validation rule existed

        using var res = await http.PostAsJsonAsync(baseUrl + call.Url, call.Body ?? new { }, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            return TryGet(body, "error") ?? $"error {(int)res.StatusCode}";
        if (call.JobBase is null || TryGet(body, "id") is not { } jobId) return null;

        // follow the job it started until it ends (cleanups take seconds, updates can take an hour)
        while (true)
        {
            await Task.Delay(2000, ct);
            using var j = await http.GetAsync($"{baseUrl}{call.JobBase}/{jobId}", ct);
            if (!j.IsSuccessStatusCode) return null;
            var status = TryGet(await j.Content.ReadAsStringAsync(ct), "status");
            if (status == "running") continue;
            return status == "done" ? null : $"ended with status \"{status}\"";
        }
    }

    static string? TryGet(string json, string key)
    {
        try { using var doc = JsonDocument.Parse(json); return doc.RootElement.TryGetProperty(key, out var v) ? v.ToString() : null; }
        catch (JsonException) { return null; }
    }
}
