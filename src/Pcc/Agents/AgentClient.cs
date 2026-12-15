using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pcc.Agents;

/// Loopback client used by `pcc ctl` and `pcc mcp` to call the running PC Control Center service/dev server.
public sealed class AgentClient : IDisposable
{
    static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = false };
    readonly HttpClient _http;
    readonly bool _ownsHttp;

    public AgentClient(Uri baseAddress, string? token, HttpClient? http = null)
    {
        _ownsHttp = http is null;
        _http = http ?? new HttpClient { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(15) };
        if (_http.BaseAddress is null) _http.BaseAddress = baseAddress;
        if (!string.IsNullOrWhiteSpace(token))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        _http.DefaultRequestHeaders.TryAddWithoutValidation("X-PCC", "1");
    }

    public void Dispose() { if (_ownsHttp) _http.Dispose(); }

    public static string? ResolveToken(string? explicitToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitToken)) return explicitToken.Trim();
        if (Environment.GetEnvironmentVariable("PCC_TOKEN") is { Length: > 0 } env) return env.Trim();
        foreach (var path in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter", "agent-token.txt"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter-dev", "agent-token.txt"),
            Path.Combine(Options.ServiceDataDir, "agent-token.txt"),
        })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var raw = File.ReadAllText(path).Trim();
                if (raw.Length == 0) continue;
                if (raw.StartsWith("dpapi:", StringComparison.Ordinal))
                {
                    var dec = System.Security.Cryptography.ProtectedData.Unprotect(
                        Convert.FromBase64String(raw["dpapi:".Length..]), null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                    var t = Encoding.UTF8.GetString(dec).Trim();
                    if (t.Length > 0) return t;
                }
                else return raw;
            }
            catch { }
        }
        return null;
    }

    public async Task<(int Status, JsonNode? Body, string? Error)> SendJsonAsync(HttpMethod method, string path, object? payload = null, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(method, path);
        if (payload is not null)
            req.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json");
        try
        {
            using var res = await _http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonNode? body = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { body = JsonNode.Parse(text); } catch { body = JsonValue.Create(text); }
            }
            if ((int)res.StatusCode == 204) return (204, null, null);
            if (!res.IsSuccessStatusCode)
            {
                var err = body?["error"]?.ToString() ?? $"HTTP {(int)res.StatusCode} {res.ReasonPhrase}";
                return ((int)res.StatusCode, body, err);
            }
            return ((int)res.StatusCode, body, null);
        }
        catch (HttpRequestException e) { return (0, null, "PC Control Center is not reachable on loopback: " + e.Message); }
        catch (TaskCanceledException) { return (0, null, "Request timed out"); }
    }

    public async Task<(byte[]? Bytes, string? Error)> GetBytesAsync(string path, CancellationToken ct = default)
    {
        try
        {
            using var res = await _http.GetAsync(path, ct);
            if (res.StatusCode == HttpStatusCode.NoContent) return (null, "No preview available (screen locked or desktop helper inactive)");
            if (!res.IsSuccessStatusCode) return (null, $"HTTP {(int)res.StatusCode}");
            return (await res.Content.ReadAsByteArrayAsync(ct), null);
        }
        catch (Exception e) { return (null, e.Message); }
    }

    /// Unified status snapshot combining metrics, mode, power capabilities, and active foreground app.
    public async Task<JsonObject> StatusAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var metricsTask = SendJsonAsync(HttpMethod.Get, "/api/metrics", null, ct);
        var modeTask = SendJsonAsync(HttpMethod.Get, "/api/mode", null, ct);
        var powerTask = SendJsonAsync(HttpMethod.Get, "/api/power", null, ct);
        var contextTask = SendJsonAsync(HttpMethod.Get, "/api/u/context", null, ct);
        await Task.WhenAll(metricsTask, modeTask, powerTask, contextTask);

        var (ms, mBody, mErr) = metricsTask.Result;
        var (mos, moBody, moErr) = modeTask.Result;
        if (mos is 401 or 403 or 0) return Fail("pc_status", moErr ?? "Unauthorized", sw, mos, moBody);

        var obs = new JsonObject
        {
            ["machine"] = Environment.MachineName,
            ["mode"] = moBody?.DeepClone(),
            ["metrics"] = mErr is null ? mBody?.DeepClone() : null,
            ["power"] = powerTask.Result.Error is null ? powerTask.Result.Body?.DeepClone() : null,
            ["foreground"] = contextTask.Result.Error is null ? contextTask.Result.Body?.DeepClone() : null,
        };
        return Ok("pc_status", true, obs, sw);
    }

    public async Task<JsonObject> AppsListAsync(string? query = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/u/apps/start", null, ct);
        if (err is not null) return Fail("apps_list", err, sw, st, body);
        var arr = body as JsonArray ?? [];
        if (!string.IsNullOrWhiteSpace(query))
        {
            var filtered = new JsonArray();
            foreach (var item in arr)
            {
                var name = item?["name"]?.ToString() ?? "";
                var id = item?["id"]?.ToString() ?? "";
                if (name.Contains(query, StringComparison.OrdinalIgnoreCase) || id.Contains(query, StringComparison.OrdinalIgnoreCase))
                    filtered.Add(item!.DeepClone());
            }
            arr = filtered;
        }
        return Ok("apps_list", true, new JsonObject { ["count"] = arr.Count, ["apps"] = arr.DeepClone() }, sw);
    }

    public async Task<JsonObject> AppsLaunchAsync(string idOrName, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(idOrName)) return Fail("apps_launch", "Provide app id or name", sw);
        var (lst, lbody, lerr) = await SendJsonAsync(HttpMethod.Get, "/api/u/apps/start", null, ct);
        if (lerr is not null) return Fail("apps_launch", lerr, sw, lst, lbody);

        string? resolvedId = null, resolvedName = null;
        if (lbody is JsonArray arr)
        {
            var exact = arr.FirstOrDefault(a => string.Equals(a?["id"]?.ToString(), idOrName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(a?["name"]?.ToString(), idOrName, StringComparison.OrdinalIgnoreCase));
            var fuzzy = exact ?? arr.FirstOrDefault(a => (a?["name"]?.ToString() ?? "").Contains(idOrName, StringComparison.OrdinalIgnoreCase));
            resolvedId = fuzzy?["id"]?.ToString();
            resolvedName = fuzzy?["name"]?.ToString();
        }
        if (resolvedId is null) return Fail("apps_launch", $"App not found in Start menu: {idOrName}", sw, 404);

        var (st, body, err) = await SendJsonAsync(HttpMethod.Post, "/api/u/apps/launch", new { id = resolvedId }, ct);
        if (err is not null) return Fail("apps_launch", err, sw, st, body);

        // Brief post-action verification: check open windows for a match.
        await Task.Delay(350, ct);
        var (_, wBody, _) = await SendJsonAsync(HttpMethod.Get, "/api/u/windows", null, ct);
        var matched = (wBody as JsonArray)?.FirstOrDefault(w =>
            (w?["title"]?.ToString() ?? "").Contains(resolvedName ?? idOrName, StringComparison.OrdinalIgnoreCase)
            || (w?["process"]?.ToString() ?? "").Contains(resolvedName ?? idOrName, StringComparison.OrdinalIgnoreCase));
        return Ok("apps_launch", matched is not null, new JsonObject
        {
            ["id"] = resolvedId,
            ["name"] = resolvedName,
            ["window"] = matched?.DeepClone(),
        }, sw);
    }

    public async Task<JsonObject> WindowsListAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/u/windows", null, ct);
        if (err is not null) return Fail("windows_list", err, sw, st, body);
        var arr = body as JsonArray ?? [];
        return Ok("windows_list", true, new JsonObject { ["count"] = arr.Count, ["windows"] = arr.DeepClone() }, sw);
    }

    public async Task<JsonObject> WindowsFocusAsync(long? handle, string? titleQuery, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        long target = handle ?? 0;
        string? title = null;
        if (target == 0)
        {
            if (string.IsNullOrWhiteSpace(titleQuery)) return Fail("windows_focus", "Provide handle or title", sw);
            var (lst, lbody, lerr) = await SendJsonAsync(HttpMethod.Get, "/api/u/windows", null, ct);
            if (lerr is not null) return Fail("windows_focus", lerr, sw, lst, lbody);
            var hit = (lbody as JsonArray)?.FirstOrDefault(w =>
                (w?["title"]?.ToString() ?? "").Contains(titleQuery, StringComparison.OrdinalIgnoreCase)
                || (w?["process"]?.ToString() ?? "").Contains(titleQuery, StringComparison.OrdinalIgnoreCase));
            if (hit is null) return Fail("windows_focus", $"No open window matching \"{titleQuery}\"", sw, 404);
            target = hit["handle"]?.GetValue<long>() ?? 0;
            title = hit["title"]?.ToString();
        }
        var (st, body, err) = await SendJsonAsync(HttpMethod.Post, "/api/u/windows/focus", new { handle = target }, ct);
        if (err is not null) return Fail("windows_focus", err, sw, st, body);
        return Ok("windows_focus", true, new JsonObject { ["handle"] = target, ["title"] = title }, sw);
    }

    public async Task<JsonObject> WindowsCloseAsync(long? handle, string? titleQuery, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        long target = handle ?? 0;
        string? title = null;
        if (target == 0)
        {
            if (string.IsNullOrWhiteSpace(titleQuery)) return Fail("windows_close", "Provide handle or title", sw);
            var (lst, lbody, lerr) = await SendJsonAsync(HttpMethod.Get, "/api/u/windows", null, ct);
            if (lerr is not null) return Fail("windows_close", lerr, sw, lst, lbody);
            var hit = (lbody as JsonArray)?.FirstOrDefault(w =>
                (w?["title"]?.ToString() ?? "").Contains(titleQuery, StringComparison.OrdinalIgnoreCase)
                || (w?["process"]?.ToString() ?? "").Contains(titleQuery, StringComparison.OrdinalIgnoreCase));
            if (hit is null) return Fail("windows_close", $"No open window matching \"{titleQuery}\"", sw, 404);
            target = hit["handle"]?.GetValue<long>() ?? 0;
            title = hit["title"]?.ToString();
        }
        var (st, body, err) = await SendJsonAsync(HttpMethod.Post, "/api/u/windows/close", new { handle = target }, ct);
        if (err is not null) return Fail("windows_close", err, sw, st, body);
        await Task.Delay(200, ct);
        var (_, wBody, _) = await SendJsonAsync(HttpMethod.Get, "/api/u/windows", null, ct);
        var stillOpen = (wBody as JsonArray)?.Any(w => w?["handle"]?.GetValue<long>() == target) ?? false;
        return Ok("windows_close", !stillOpen, new JsonObject { ["handle"] = target, ["title"] = title, ["stillOpen"] = stillOpen }, sw);
    }

    public async Task<JsonObject> ProcessesListAsync(string? query = null, int? limit = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/processes", null, ct);
        if (err is not null) return Fail("processes_list", err, sw, st, body);
        var all = body as JsonArray ?? [];
        var max = Math.Clamp(limit ?? 20, 1, 100);
        var filtered = new JsonArray();
        var matchedTotal = 0;
        foreach (var item in all)
        {
            var name = item?["name"]?.ToString() ?? "";
            if (!string.IsNullOrWhiteSpace(query) && !name.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            matchedTotal++;
            if (filtered.Count < max) filtered.Add(item!.DeepClone());
        }
        return Ok("processes_list", true, new JsonObject
        {
            ["total"] = all.Count,
            ["matched"] = matchedTotal,
            ["count"] = filtered.Count,
            ["processes"] = filtered,
        }, sw);
    }

    public async Task<JsonObject> DiagnosticsAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/diagnostics", null, ct);
        if (err is not null) return Fail("system_diagnostics", err, sw, st, body);
        return Ok("system_diagnostics", true, body?.DeepClone() ?? new JsonObject(), sw);
    }

    public async Task<JsonObject> MediaControlAsync(string action, string? id = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (string.Equals(action, "status", StringComparison.OrdinalIgnoreCase))
        {
            var (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/u/media", null, ct);
            return err is not null ? Fail("media_control", err, sw, st, body) : Ok("media_control", true, body?.DeepClone() ?? new JsonObject(), sw);
        }
        var (st2, body2, err2) = await SendJsonAsync(HttpMethod.Post, "/api/u/media", new { id = id ?? "", action }, ct);
        if (err2 is not null) return Fail("media_control", err2, sw, st2, body2);
        var (_, state, _) = await SendJsonAsync(HttpMethod.Get, "/api/u/media", null, ct);
        return Ok("media_control", true, new JsonObject { ["action"] = action, ["state"] = state?.DeepClone() }, sw);
    }

    public async Task<JsonObject> VolumeControlAsync(int? level, bool? muted, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        if (level is null && muted is null)
        {
            var (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/u/context/volume", null, ct);
            if (err is not null && st is 404 or 503) (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/d/volume", null, ct);
            return err is not null ? Fail("volume_control", err, sw, st, body) : Ok("volume_control", true, body?.DeepClone() ?? new JsonObject(), sw);
        }
        var (st2, body2, err2) = await SendJsonAsync(HttpMethod.Post, "/api/u/context/volume", new { level, muted }, ct);
        if (err2 is not null && st2 is 404 or 503) (st2, body2, err2) = await SendJsonAsync(HttpMethod.Post, "/api/d/volume", new { level, muted }, ct);
        return err2 is not null ? Fail("volume_control", err2, sw, st2, body2) : Ok("volume_control", true, body2?.DeepClone() ?? new JsonObject(), sw);
    }

    public async Task<JsonObject> RoutinesListAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (st, body, err) = await SendJsonAsync(HttpMethod.Get, "/api/routines", null, ct);
        if (err is not null) return Fail("routines_list", err, sw, st, body);
        var arr = body as JsonArray ?? [];
        return Ok("routines_list", true, new JsonObject { ["count"] = arr.Count, ["routines"] = arr.DeepClone() }, sw);
    }

    public async Task<JsonObject> RoutinesRunAsync(string idOrName, bool wait = false, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        long routineId = 0;
        if (!long.TryParse(idOrName, out routineId))
        {
            var (lst, lbody, lerr) = await SendJsonAsync(HttpMethod.Get, "/api/routines", null, ct);
            if (lerr is not null) return Fail("routines_run", lerr, sw, lst, lbody);
            var hit = (lbody as JsonArray)?.FirstOrDefault(r => string.Equals(r?["name"]?.ToString(), idOrName, StringComparison.OrdinalIgnoreCase))
                ?? (lbody as JsonArray)?.FirstOrDefault(r => (r?["name"]?.ToString() ?? "").Contains(idOrName, StringComparison.OrdinalIgnoreCase));
            if (hit is null) return Fail("routines_run", $"Routine not found: {idOrName}", sw, 404);
            routineId = hit["id"]!.GetValue<long>();
        }
        var (st, body, err) = await SendJsonAsync(HttpMethod.Post, $"/api/routines/{routineId}/run", new { }, ct);
        if (err is not null) return Fail("routines_run", err, sw, st, body);
        var jobId = body?["id"]?.GetValue<long>() ?? 0;
        if (!wait || jobId == 0)
            return Ok("routines_run", false, new JsonObject { ["routineId"] = routineId, ["jobId"] = jobId, ["status"] = "running" }, sw);

        JsonNode? lastJob = null;
        for (var i = 0; i < 60 && !ct.IsCancellationRequested; i++)
        {
            await Task.Delay(500, ct);
            var (_, jBody, jErr) = await SendJsonAsync(HttpMethod.Get, $"/api/jobs/{jobId}", null, ct);
            if (jErr is not null) break;
            lastJob = jBody;
            var status = jBody?["status"]?.ToString();
            if (status is "done" or "failed" or "stopped")
                return Ok("routines_run", status == "done", new JsonObject { ["routineId"] = routineId, ["jobId"] = jobId, ["job"] = lastJob?.DeepClone() }, sw);
        }
        return Ok("routines_run", false, new JsonObject { ["routineId"] = routineId, ["jobId"] = jobId, ["job"] = lastJob?.DeepClone(), ["note"] = "Still running" }, sw);
    }

    public async Task<JsonObject> PowerActionAsync(string action, int? delay = null, bool dryRun = false, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var act = (action ?? "").Trim().ToLowerInvariant();
        if (act is not ("lock" or "sleep" or "hibernate" or "restart" or "shutdown" or "cancel"))
            return Fail("power_action", "Valid actions: lock, sleep, hibernate, restart, shutdown, cancel", sw, 400);
        if (dryRun)
        {
            var (_, caps, _) = await SendJsonAsync(HttpMethod.Get, "/api/power", null, ct);
            return Ok("power_action", true, new JsonObject
            {
                ["dryRun"] = true,
                ["action"] = act,
                ["delay"] = delay ?? 0,
                ["capabilities"] = caps?.DeepClone(),
                ["message"] = "Dry run succeeded. Pass dryRun=false to execute.",
            }, sw);
        }
        if (act == "lock")
        {
            var (st, body, err) = await SendJsonAsync(HttpMethod.Post, "/api/u/lock", new { }, ct);
            return err is not null ? Fail("power_action", err, sw, st, body) : Ok("power_action", true, new JsonObject { ["action"] = "lock" }, sw);
        }
        var (st2, body2, err2) = await SendJsonAsync(HttpMethod.Post, "/api/power", new { action = act, delay }, ct);
        return err2 is not null ? Fail("power_action", err2, sw, st2, body2) : Ok("power_action", true, new JsonObject { ["action"] = act, ["delay"] = delay ?? 0 }, sw);
    }

    public async Task<JsonObject> ModeSetAsync(string mode, int? minutes = null, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var (st, body, err) = await SendJsonAsync(HttpMethod.Post, "/api/mode", new { mode, minutes }, ct);
        return err is not null ? Fail("mode_set", err, sw, st, body) : Ok("mode_set", true, body?.DeepClone() ?? new JsonObject(), sw);
    }

    static JsonObject Ok(string action, bool verified, JsonNode observation, Stopwatch sw) => new()
    {
        ["ok"] = true,
        ["action"] = action,
        ["verified"] = verified,
        ["observation"] = observation,
        ["elapsedMs"] = sw.ElapsedMilliseconds,
    };

    static JsonObject Fail(string action, string error, Stopwatch sw, int status = 0, JsonNode? details = null)
    {
        var o = new JsonObject
        {
            ["ok"] = false,
            ["action"] = action,
            ["verified"] = false,
            ["error"] = error,
            ["elapsedMs"] = sw.ElapsedMilliseconds,
        };
        if (status != 0) o["status"] = status;
        if (details is not null) o["details"] = details.DeepClone();
        return o;
    }
}
