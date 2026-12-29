using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Pcc;
using Pcc.Auth;
using Pcc.Core;
using Pcc.Jobs;

[Collection("server")]
public class RoutinesTests
{
    static readonly DateTime Wed = new(2026, 12, 2, 10, 0, 0); // a Wednesday

    static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    [Fact]
    public void Daily_trigger_next_run()
    {
        Assert.Equal(new DateTime(2026, 12, 2, 18, 30, 0), Routines.Next("daily 18:30", Wed));
        Assert.Equal(new DateTime(2026, 12, 3, 7, 0, 0), Routines.Next("daily 07:00", Wed)); // already past today
    }

    [Fact]
    public void Weekly_weekdays_and_weekends_triggers_next_run()
    {
        Assert.Equal(new DateTime(2026, 12, 6, 9, 0, 0), Routines.Next("weekly 0 09:00", Wed)); // Sunday
        Assert.Equal(new DateTime(2026, 12, 9, 9, 0, 0), Routines.Next("weekly 3 09:00", Wed)); // Wednesday, already past
        Assert.Equal(new DateTime(2026, 12, 4, 18, 0, 0), Routines.Next("weekly 1,5 18:00", Wed)); // Friday
        Assert.Equal(new DateTime(2026, 12, 2, 17, 0, 0), Routines.Next("weekdays 17:00", Wed)); // Wednesday
        Assert.Equal(new DateTime(2026, 12, 5, 10, 0, 0), Routines.Next("weekends 10:00", Wed)); // Saturday
    }

    [Fact]
    public void Invalid_or_manual_triggers_have_no_next_run()
    {
        foreach (var t in new[] { "manual", "boot", "app_start:Discord", "app_exit:steam", "daily", "daily 25:00", "weekly 7 09:00", "weekly x 09:00", "hourly 10:00", "" })
            Assert.Null(Routines.Next(t, Wed));
        Assert.True(Routines.ValidTrigger("app_start:Discord"));
        Assert.True(Routines.ValidTrigger("app_exit:steam"));
        Assert.True(Routines.ValidTrigger("weekdays 08:30"));
        Assert.True(Routines.ValidTrigger("weekends 10:00"));
        Assert.False(Routines.ValidTrigger("app_start:"));
        Assert.False(Routines.ValidTrigger("app_start:bad\\path"));
    }

    [Fact]
    public void Due_once_and_skipped_when_missed_by_more_than_five_minutes()
    {
        var at = new DateTime(2026, 12, 2, 18, 30, 0);
        Assert.True(Routines.Due("daily 18:30", null, at.AddSeconds(10)));
        Assert.False(Routines.Due("daily 18:30", at.AddSeconds(10), at.AddSeconds(30)));      // already ran this time
        Assert.False(Routines.Due("daily 18:30", at.AddDays(-1), at.AddMinutes(20)));        // PC was off at 18:30
        Assert.True(Routines.Due("daily 18:30", at.AddDays(-1).AddSeconds(5), at.AddMinutes(2)));
        // a missed run (PC off yesterday) must not stop the ones after it
        Assert.True(Routines.Due("daily 18:30", at.AddDays(-2), at.AddSeconds(10)));
        Assert.True(Routines.Due("weekly 3 18:30", at.AddDays(-21), at.AddSeconds(10)));
        Assert.False(Routines.Due("daily 18:30", at.AddDays(-2), at.AddMinutes(20)));
        Assert.True(Routines.Due("daily 18:30", null, at.AddMinutes(2))); // never run, and PCC was restarting for an update at 18:30
    }

    /// Moving "shut down" to a time just gone, or switching it on again right after its time, must not start it at once.
    [Fact]
    public void A_change_does_not_start_what_was_due_before_it()
    {
        var at = new DateTime(2026, 12, 2, 18, 30, 0);
        long Ms(DateTime local) => new DateTimeOffset(local).ToUnixTimeMilliseconds();
        Assert.False(Routines.Due("daily 18:30", Routines.Later(Ms(at.AddDays(-1)), Ms(at.AddMinutes(2))), at.AddMinutes(3)));
        Assert.True(Routines.Due("daily 18:30", Routines.Later(Ms(at.AddDays(-1)), Ms(at.AddMinutes(-2))), at.AddSeconds(10)));
        Assert.Equal(at, Routines.Later(Ms(at), null));
        Assert.Null(Routines.Later(null, null));
    }

    [Fact]
    public void Time_asleep_or_in_use_from_outside_is_not_idle_time()
    {
        const long now = 100_000_000;
        Assert.Equal(1800, Routines.IdleSince(1800, now, 0));
        Assert.Equal(5, Routines.IdleSince(8 * 3600, now, now - 5_000)); // just woken up from the phone after a night asleep
        Assert.Equal(10, Routines.IdleSince(10, now, now - 60_000));     // somebody moved the mouse since
        Assert.Equal(0, Routines.IdleSince(3600, now, now + 5_000));     // the clock was moved back
        Assert.Null(Routines.IdleSince(null, now, now));                 // nobody signed in
    }

    [Fact]
    public void Cleanup_step_id_is_a_plain_name()
    {
        foreach (var ok in new[] { "temp", "recycle", "wintemp", "a_b-1" }) Assert.True(Routines.CleanupId(ok), ok);
        foreach (var bad in new[] { "", "../../events/clear", "temp/x", "temp?x=1", "a b", "%2e%2e" }) Assert.False(Routines.CleanupId(bad), bad);
    }

    [Fact]
    public void A_kind_of_step_nobody_thought_about_needs_the_danger_scope()
    {
        bool Danger(string step) => Routines.RequiresDangerScope(JsonNode.Parse($"[{step}]")!.AsArray());
        Assert.True(Danger("""{"kind":"added_later"}"""));
        foreach (var kind in new[] { "launch", "open_url", "volume", "media", "mode", "wait", "defender" }) Assert.False(Danger($$"""{"kind":"{{kind}}"}"""), kind);
        Assert.False(Danger("""{"kind":"power","action":"lock"}"""));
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
        Assert.True(Routines.NeedsUser(Steps("""[{"kind":"volume","level":50}]""")));
        Assert.True(Routines.NeedsUser(Steps("""[{"kind":"open_url","url":"https://example.com"}]""")));
        Assert.True(Routines.NeedsUser(Steps("""[{"kind":"close_app","name":"Discord"}]""")));
    }

    [Fact]
    public void Step_validation_rejects_unsafe_or_malformed_inputs()
    {
        JsonNode S(string json) => JsonNode.Parse(json)!;
        Assert.Null(Routines.StepError(S("""{"kind":"open_url","url":"https://example.com"}""")));
        Assert.NotNull(Routines.StepError(S("""{"kind":"open_url","url":"javascript:alert(1)"}""")));
        Assert.NotNull(Routines.StepError(S("""{"kind":"open_url","url":"file:///C:/Windows/win.ini"}""")));
        Assert.Null(Routines.StepError(S("""{"kind":"close_app","name":"Discord"}""")));
        Assert.NotNull(Routines.StepError(S("""{"kind":"close_app","name":"lsass"}""")));
        Assert.Null(Routines.StepError(S("""{"kind":"volume","level":70,"muted":false}""")));
        Assert.NotNull(Routines.StepError(S("""{"kind":"volume","level":150}""")));
        Assert.Null(Routines.StepError(S("""{"kind":"media","action":"pause"}""")));
        Assert.NotNull(Routines.StepError(S("""{"kind":"media","action":"destroy"}""")));
        Assert.Null(Routines.StepError(S("""{"kind":"power","action":"hibernate"}""")));
        Assert.NotNull(Routines.StepError(S("""{"kind":"action","id":"not-a-number"}""")));
    }

    [Fact]
    public async Task Routines_and_actions_api_end_to_end_with_scope_and_duplicate_run_guards()
    {
        var dir = Directory.CreateTempSubdirectory();
        var port = FreePort();
        var opts = new Options("run", dir.FullName, port, dir.FullName);
        var app = Server.Build(opts);
        await app.StartAsync();
        try
        {
            var baseUri = new Uri($"http://127.0.0.1:{port}");
            var tokens = app.Services.GetRequiredService<AgentTokens>();
            var ctrlTok = tokens.Create("ctrl-agent", ["read", "control"]);
            var dangerTok = tokens.Create("danger-agent", ["read", "control", "danger"]);

            using var internalHttp = new HttpClient { BaseAddress = baseUri };
            internalHttp.DefaultRequestHeaders.Add("X-PCC", "1");
            internalHttp.DefaultRequestHeaders.Add("X-PCC-Internal", AuthApi.InternalKey);

            // 1. Create a safe routine (wait 1s) and a dangerous routine (shutdown)
            var safeCreate = await internalHttp.PostAsJsonAsync("/api/routines", new
            {
                name = "Safe Wait",
                trigger = "weekdays 08:30",
                icon = "game",
                enabled = true,
                steps = new object[] { new { kind = "wait", seconds = 2 } },
            });
            Assert.Equal(HttpStatusCode.OK, safeCreate.StatusCode);
            var safeId = (await safeCreate.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<long>();

            var dangerCreate = await internalHttp.PostAsJsonAsync("/api/routines", new
            {
                name = "System Cleanup Danger",
                trigger = "manual",
                icon = "tools",
                steps = new object[] { new { kind = "components" } },
            });
            Assert.Equal(HttpStatusCode.OK, dangerCreate.StatusCode);
            var dangerId = (await dangerCreate.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<long>();

            // 2. Toggle routine enabled -> false clears `next`, then re-enable restores `next`
            var toggleOff = await internalHttp.PostAsJsonAsync($"/api/routines/{safeId}/toggle", new { enabled = false });
            Assert.Equal(HttpStatusCode.OK, toggleOff.StatusCode);
            var listAfterOff = await internalHttp.GetFromJsonAsync<JsonArray>("/api/routines");
            var safeRowOff = listAfterOff!.First(x => x!["id"]!.GetValue<long>() == safeId)!;
            Assert.False(safeRowOff["enabled"]!.GetValue<bool>());
            Assert.Null(safeRowOff["next"]);

            await internalHttp.PostAsJsonAsync($"/api/routines/{safeId}/toggle", new { enabled = true });

            // 3. Agent with only "control" scope is blocked from running a routine containing dangerous/SYSTEM steps (403 scope_denied)
            using var agentHttp = new HttpClient { BaseAddress = baseUri };
            using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/routines/{dangerId}/run") { Content = new StringContent("{}", Encoding.UTF8, "application/json") })
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctrlTok.Token);
                using var res = await agentHttp.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
                Assert.Contains("scope_denied", await res.Content.ReadAsStringAsync());
            }

            // 4. Control agent CAN run the safe wait routine, and a second concurrent run returns 409 Conflict
            using var run1Req = new HttpRequestMessage(HttpMethod.Post, $"/api/routines/{safeId}/run") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            run1Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctrlTok.Token);
            using var run1 = await agentHttp.SendAsync(run1Req);
            Assert.Equal(HttpStatusCode.OK, run1.StatusCode);
            var jobId = (await run1.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<long>();

            using var run2Req = new HttpRequestMessage(HttpMethod.Post, $"/api/routines/{safeId}/run") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            run2Req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", dangerTok.Token);
            using var run2 = await agentHttp.SendAsync(run2Req);
            Assert.Equal(HttpStatusCode.Conflict, run2.StatusCode);

            // Stop the wait job cleanly
            await internalHttp.PostAsync($"/api/jobs/{jobId}/stop", null);

            // 5. Custom Actions CRUD (create friendly open_url, edit with PUT, list, delete)
            var actCreate = await internalHttp.PostAsJsonAsync("/api/u/actions", new
            {
                name = "Docs",
                kind = "open_url",
                icon = "globe",
                category = "web",
                config = new { url = "https://example.com" },
            });
            Assert.Equal(HttpStatusCode.OK, actCreate.StatusCode);
            var actId = (await actCreate.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<long>();

            var actEdit = await internalHttp.PutAsJsonAsync($"/api/u/actions/{actId}", new
            {
                name = "Docs Updated",
                kind = "open_url",
                icon = "book",
                category = "work",
                config = new { url = "https://example.org" },
            });
            Assert.Equal(HttpStatusCode.OK, actEdit.StatusCode);
            var acts = await internalHttp.GetFromJsonAsync<JsonArray>("/api/u/actions");
            var edited = acts!.First(x => x!["id"]!.GetValue<long>() == actId)!;
            Assert.Equal("Docs Updated", edited["name"]!.ToString());
            Assert.Equal("work", edited["category"]!.ToString());
            Assert.Equal("open_url", edited["kind"]!.ToString());

            // Reject unsafe javascript: URL in custom action
            var badAct = await internalHttp.PostAsJsonAsync("/api/u/actions", new
            {
                name = "Bad",
                kind = "open_url",
                config = new { url = "javascript:alert(1)" },
            });
            Assert.Equal(HttpStatusCode.BadRequest, badAct.StatusCode);

            var actDel = await internalHttp.DeleteAsync($"/api/u/actions/{actId}");
            Assert.Equal(HttpStatusCode.OK, actDel.StatusCode);

            // 6. Security audit checks: UNC/device paths rejected in open-folder & open_folder action
            foreach (var badPath in new[] { @"\\attacker\share", "//attacker/share", @"\\.\C:\Windows", @"\\?\C:\Windows", "relative/path" })
            {
                Assert.False(Pcc.Apps.AppsApi.IsSafeLocalFolderPath(badPath), badPath);
                var badFolderRes = await internalHttp.PostAsJsonAsync("/api/u/apps/open-folder", new { path = badPath });
                Assert.Equal(HttpStatusCode.BadRequest, badFolderRes.StatusCode);
                var badFolderAct = await internalHttp.PostAsJsonAsync("/api/u/actions", new { name = "BadFolder", kind = "open_folder", config = new { path = badPath } });
                Assert.Equal(HttpStatusCode.BadRequest, badFolderAct.StatusCode);
            }
            Assert.True(Pcc.Apps.AppsApi.IsSafeLocalFolderPath(@"C:\Windows"));

            // 7. Security audit checks: close_app requires danger scope in routines & unconfirmed sessions get 403 confirm
            var closeRoutineRes = await internalHttp.PostAsJsonAsync("/api/routines", new
            {
                name = "Close App Routine",
                trigger = "manual",
                steps = new object[] { new { kind = "close_app", name = "notepad" } },
            });
            Assert.Equal(HttpStatusCode.OK, closeRoutineRes.StatusCode);
            var closeRoutineId = (await closeRoutineRes.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<long>();

            using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/routines/{closeRoutineId}/run") { Content = new StringContent("{}", Encoding.UTF8, "application/json") })
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctrlTok.Token);
                using var res = await agentHttp.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
                Assert.Contains("scope_denied", await res.Content.ReadAsStringAsync());
            }

            // Unconfirmed human session must receive 403 {"error":"confirm"} on sensitive mutations
            var sessions = app.Services.GetRequiredService<Sessions>();
            var rawCookie = sessions.Create("127.0.0.1", "xUnit", "local");
            using var unconfirmed = new HttpClient { BaseAddress = baseUri };
            unconfirmed.DefaultRequestHeaders.Add("X-PCC", "1");
            unconfirmed.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={rawCookie}");

            foreach (var (method, url, body) in new (HttpMethod, string, object?)[]
            {
                (HttpMethod.Post, "/api/u/apps/close", new { name = "notepad" }),
                (HttpMethod.Post, $"/api/routines/{safeId}/toggle", new { enabled = false }),
                (HttpMethod.Delete, "/api/u/agents/projects/999", null),
                (HttpMethod.Delete, "/api/u/agents/custom/nonexistent", null),
            })
            {
                using var req = new HttpRequestMessage(method, url);
                if (body is not null) req.Content = JsonContent.Create(body);
                using var res = await unconfirmed.SendAsync(req);
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
                Assert.Contains("confirm", await res.Content.ReadAsStringAsync());
            }

            // One that fails says so in the event log, which rings the devices that asked for it
            var broken = await internalHttp.PostAsJsonAsync("/api/routines", new { name = "Broken", trigger = "manual", steps = new object[] { new { kind = "action", id = 999, label = "Gone" } } });
            Assert.Equal(HttpStatusCode.OK, broken.StatusCode);
            var brokenId = (await broken.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<long>();
            Assert.Equal(HttpStatusCode.OK, (await internalHttp.PostAsync($"/api/routines/{brokenId}/run", null)).StatusCode);
            var log = app.Services.GetRequiredService<Events>();
            for (var i = 0; i < 50 && !log.List().Any(e => e.Kind == "routine" && e.Parts is ["Routine failed: {0}", "Broken"]); i++) await Task.Delay(100);
            Assert.Contains(log.List(), e => e.Kind == "routine" && e.Parts is ["Routine failed: {0}", "Broken"]);

            // When it was changed is still known after a restart: a time already gone by must not start it
            var saved = Routines.List(app.Services.GetRequiredService<Db>()).Single(r => r.Id == brokenId).Changed;
            Assert.InRange(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - saved ?? long.MaxValue, 0, 60_000);

            // saved with the clock ahead, then set right: it must not wait for that day
            app.Services.GetRequiredService<Db>().Exec("update routines set changed=$t where id=$id", ("$t", DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeMilliseconds()), ("$id", brokenId));
            Assert.Null(Routines.List(app.Services.GetRequiredService<Db>()).Single(r => r.Id == brokenId).Changed);

            // 8. Away step with closeApps=true needs user helper; without it stays system-only
            Assert.False(Routines.NeedsUser(JsonNode.Parse("""[{"kind":"away","active":true,"closeApps":false}]""")!.AsArray()));
            Assert.True(Routines.NeedsUser(JsonNode.Parse("""[{"kind":"away","active":true,"closeApps":true}]""")!.AsArray()));
            Assert.True(Routines.HasDangerSteps(JsonNode.Parse("""[{"kind":"close_app","name":"Discord"}]""")!.AsArray()));
            Assert.True(Routines.RequiresDangerScope(JsonNode.Parse("""[{"kind":"close_app","name":"Discord"}]""")!.AsArray()));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { dir.Delete(true); } catch { }
        }
    }

    [Fact]
    public void Thermal_and_idle_triggers_validate_and_respect_window_and_cooldown()
    {
        Assert.True(Routines.ValidTrigger("temp:gpu>=85:60s"));
        Assert.True(Routines.ValidTrigger("temp:cpu>=90:2m:10m"));
        Assert.True(Routines.ValidTrigger("temp:gpu<=70:120s"));
        Assert.False(Routines.ValidTrigger("temp:gpu>=150:60s"));
        Assert.False(Routines.ValidTrigger("temp:ram>=85:60s"));
        Assert.False(Routines.ValidTrigger("temp:gpu>=85:2s"));

        Assert.True(Routines.ValidTrigger("idle:30m"));
        Assert.True(Routines.ValidTrigger("idle:1h:2h"));
        Assert.False(Routines.ValidTrigger("idle:10s"));

        Assert.True(Routines.TryParseTempTrigger("temp:gpu>=85:60s:5m", out var tCfg));
        long? breachStart = null;
        long lastFire = 0;
        long t0 = 1_000_000;
        Assert.False(Routines.EvaluateTempBreach(tCfg!, 86, t0, ref breachStart, ref lastFire));
        Assert.False(Routines.EvaluateTempBreach(tCfg!, 86, t0 + 30_000, ref breachStart, ref lastFire));
        // Transient drop resets sustained window
        Assert.False(Routines.EvaluateTempBreach(tCfg!, 80, t0 + 40_000, ref breachStart, ref lastFire));
        Assert.Null(breachStart);
        // Sustained 60s fires once
        Assert.False(Routines.EvaluateTempBreach(tCfg!, 88, t0 + 50_000, ref breachStart, ref lastFire));
        Assert.True(Routines.EvaluateTempBreach(tCfg!, 88, t0 + 110_000, ref breachStart, ref lastFire));
        // Cooldown prevents immediate re-fire
        Assert.False(Routines.EvaluateTempBreach(tCfg!, 90, t0 + 180_000, ref breachStart, ref lastFire));
        // Fires again after cooldown + sustained window
        Assert.True(Routines.EvaluateTempBreach(tCfg!, 90, t0 + 420_000, ref breachStart, ref lastFire));

        Assert.True(Routines.TryParseIdleTrigger("idle:30m:60m", out var iCfg));
        bool firedWhileIdle = false;
        long idleLast = 0;
        Assert.False(Routines.EvaluateIdleThreshold(iCfg!, 1799, t0, ref firedWhileIdle, ref idleLast));
        Assert.True(Routines.EvaluateIdleThreshold(iCfg!, 1800, t0, ref firedWhileIdle, ref idleLast));
        // Stays silent while still idle
        Assert.False(Routines.EvaluateIdleThreshold(iCfg!, 5000, t0 + 4_000_000, ref firedWhileIdle, ref idleLast));
        // User becomes active -> re-arms, but respects cooldown
        Assert.False(Routines.EvaluateIdleThreshold(iCfg!, 10, t0 + 4_005_000, ref firedWhileIdle, ref idleLast));
        Assert.False(firedWhileIdle);
        Assert.True(Routines.EvaluateIdleThreshold(iCfg!, 1800, t0 + 4_006_000, ref firedWhileIdle, ref idleLast));

        // winget_updates step classification
        var wuSteps = JsonNode.Parse("""[{"kind":"winget_updates"}]""")!.AsArray();
        Assert.Null(Routines.StepError(wuSteps[0]));
        Assert.True(Routines.NeedsUser(wuSteps));
        Assert.True(Routines.RequiresDangerScope(wuSteps));
        Assert.True(Routines.RequiresDangerScope(JsonNode.Parse("""[{"kind":"cleanup","scope":"user","id":"temp"}]""")!.AsArray())); // deletes files
    }
}
