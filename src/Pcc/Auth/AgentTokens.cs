using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Pcc.Core;

namespace Pcc.Auth;

/// Scoped local API tokens for AI agents (MCP server, CLI `pcc ctl`). Loopback-only: never accepted through Tailscale or proxies.
public sealed class AgentTokens(Db db)
{
    public static readonly HashSet<string> ValidScopes = new(StringComparer.OrdinalIgnoreCase) { "read", "control", "danger" };

    public sealed record Info(string Id, string Name, string[] Scopes, long Created, long LastUsed);
    public sealed record CreatedToken(string Id, string Name, string[] Scopes, string Token);
    public sealed record Validated(string Id, string Name, HashSet<string> Scopes)
    {
        public bool Allows(string requiredScope) => requiredScope switch
        {
            "read" => Scopes.Contains("read") || Scopes.Contains("control") || Scopes.Contains("danger"),
            "control" => Scopes.Contains("control") || Scopes.Contains("danger"),
            "danger" => Scopes.Contains("danger"),
            _ => false,
        };
    }

    readonly ConcurrentDictionary<string, long> _touched = new();

    public CreatedToken Create(string name, IEnumerable<string>? scopes)
    {
        var cleanName = (name ?? "").Trim();
        if (cleanName.Length is 0 or > 80) throw new ArgumentException("Token name must be 1–80 characters");
        var normalized = (scopes ?? ["read"])
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => s.Length > 0)
            .Distinct()
            .ToArray();
        if (normalized.Length == 0 || normalized.Any(s => !ValidScopes.Contains(s)))
            throw new ArgumentException("Valid scopes: read, control, danger");

        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        var raw = "pcc_ag_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var hash = Hash(raw);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        db.Exec("insert into agent_tokens(id,name,hash,scopes,created,last_used) values($id,$n,$h,$s,$c,0)",
            ("$id", id), ("$n", cleanName), ("$h", hash), ("$s", string.Join(',', normalized)), ("$c", now));
        return new CreatedToken(id, cleanName, normalized, raw);
    }

    public List<Info> List() => db.Query(
        "select id,name,scopes,created,last_used from agent_tokens order by created desc",
        r => new Info(r.GetString(0), r.GetString(1), r.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries), r.GetInt64(3), r.GetInt64(4)));

    public bool Revoke(string id) => db.Exec("delete from agent_tokens where id=$id", ("$id", id)) > 0;

    public Validated? Validate(string? bearer)
    {
        if (string.IsNullOrWhiteSpace(bearer) || !bearer.StartsWith("pcc_ag_", StringComparison.Ordinal)) return null;
        var hash = Hash(bearer.Trim());
        var row = db.Query(
            "select id,name,scopes from agent_tokens where hash=$h",
            r => (Id: r.GetString(0), Name: r.GetString(1), Scopes: r.GetString(2)),
            ("$h", hash)).FirstOrDefault();
        if (row.Id is null) return null;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!_touched.TryGetValue(row.Id, out var last) || now - last >= 60)
        {
            _touched[row.Id] = now;
            try { db.Exec("update agent_tokens set last_used=$u where id=$id", ("$u", now), ("$id", row.Id)); } catch { }
        }
        var set = new HashSet<string>(row.Scopes.Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        return new Validated(row.Id, row.Name, set);
    }

    /// Maps an API route to the minimum scope required by a local agent token, or null if human-only.
    /// Strict allowlist aligned with MCP/CLI primitives so agent tokens never reach file reads, OTP toasts,
    /// arbitrary keyboard injection (/api/d/keys), auth/settings, or administrative mutations.
    public static string? RequiredScope(string method, PathString path)
    {
        var p = path.Value ?? "";

        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
        {
            if (p.Equals("/api/metrics", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/metrics/history", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/sensors", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/diagnostics", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/processes", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/mode", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/power", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/power/away", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/context", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/context/volume", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/apps/start", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/windows", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/media", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/d/volume", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/d/display", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/d/preview", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/routines", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/jobs", StringComparison.OrdinalIgnoreCase)
                || p.StartsWith("/api/jobs/", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/jobs", StringComparison.OrdinalIgnoreCase)
                || p.StartsWith("/api/u/jobs/", StringComparison.OrdinalIgnoreCase))
                return "read";
            return null;
        }

        if (HttpMethods.IsPost(method))
        {
            // Safe / reversible local control actions (no arbitrary keystrokes, no arbitrary program execution)
            if (p.Equals("/api/mode", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/apps/launch", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/windows/focus", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/windows/show", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/windows/close", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/media", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/lock", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/discord/open", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/context/volume", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/d/volume", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/d/display", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/d/display/confirm", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/d/display/revert", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/tools/defender", StringComparison.OrdinalIgnoreCase)
                || (p.StartsWith("/api/routines/", StringComparison.OrdinalIgnoreCase) && p.EndsWith("/run", StringComparison.OrdinalIgnoreCase))
                || (p.StartsWith("/api/jobs/", StringComparison.OrdinalIgnoreCase) && p.EndsWith("/stop", StringComparison.OrdinalIgnoreCase))
                || (p.StartsWith("/api/u/jobs/", StringComparison.OrdinalIgnoreCase) && p.EndsWith("/stop", StringComparison.OrdinalIgnoreCase)))
                return "control";

            // Explicitly allowed dangerous agent actions (power, away mode, process termination)
            if (p.Equals("/api/power", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/power/away", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/u/away/close-apps", StringComparison.OrdinalIgnoreCase)
                || (p.StartsWith("/api/processes/", StringComparison.OrdinalIgnoreCase) && p.EndsWith("/kill", StringComparison.OrdinalIgnoreCase)))
                return "danger";

            return null;
        }

        if (HttpMethods.IsDelete(method) && p.Equals("/api/power/away", StringComparison.OrdinalIgnoreCase))
            return "danger";

        return null;
    }

    public record CreateReq(string Name, string[]? Scopes);

    public static void Map(WebApplication app)
    {
        var tokens = app.Services.GetRequiredService<AgentTokens>();
        var events = app.Services.GetRequiredService<Events>();

        app.MapGet("/api/agent-tokens", () => tokens.List());
        app.MapPost("/api/agent-tokens", (CreateReq r) =>
        {
            try
            {
                var created = tokens.Create(r.Name, r.Scopes);
                events.Add("info", "security", $"Agent token \"{created.Name}\" created ({string.Join(", ", created.Scopes)})");
                return Results.Ok(created);
            }
            catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
        }).RequireConfirm();
        app.MapDelete("/api/agent-tokens/{id}", (string id) =>
        {
            if (!tokens.Revoke(id)) return Results.NotFound(new { error = "Token not found" });
            events.Add("info", "security", $"Agent token revoked ({id})");
            return Results.Ok();
        }).RequireConfirm();
    }

    static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
}
