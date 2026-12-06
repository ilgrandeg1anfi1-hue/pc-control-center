using System.Text.Json;
using Pcc.Auth;

namespace Pcc.Core;

/// Tailscale status for the setup wizard and Settings: HTTPS address, whether `tailscale serve` points here,
/// and whether the phone in use reaches the PC directly or through a DERP relay.
public static class RemoteAccess
{
    static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");

    static (int code, string output) Run(params string[] args) => Proc.Run(Exe, args, 20_000, "Tailscale non ha risposto");

    public static void Map(WebApplication app)
    {
        var port = app.Services.GetRequiredService<Options>().Port;
        var events = app.Services.GetRequiredService<Events>();

        // two tailscale.exe runs per call (~100 ms each): reused for 10 s, Settings and the desktop poll it
        (DateTime at, int code, string json, string serve) cache = (DateTime.MinValue, 0, "", "");
        object gate = new();
        app.MapGet("/api/remote-access", (HttpContext ctx) =>
        {
            if (!File.Exists(Exe)) return Results.Ok(new { installed = false });
            int code; string json, serveJson;
            lock (gate)
            {
                if (DateTime.UtcNow - cache.at > TimeSpan.FromSeconds(10))
                {
                    var status = Run("status", "--json");
                    cache = (DateTime.UtcNow, status.code, status.output, status.code == 0 ? Run("serve", "status", "--json").output : "");
                }
                (_, code, json, serveJson) = cache;
            }
            if (code != 0) return Results.Ok(new { installed = true, running = false });
            try { return Status(ctx, json, serveJson); }
            // a Tailscale version with a different status format: "not running" with the reason, not a 500 on every poll
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            { return Results.Ok(new { installed = true, running = false, error = "Stato di Tailscale non leggibile: " + e.Message }); }
        });

        IResult Status(HttpContext ctx, string json, string serveJson)
        {
            using var doc = JsonDocument.Parse(json);
            var d = doc.RootElement;
            var running = d.GetProperty("BackendState").GetString() == "Running";
            var host = d.GetProperty("Self").GetProperty("DNSName").GetString()?.TrimEnd('.');
            var certs = d.TryGetProperty("CertDomains", out var cd) && cd.ValueKind == JsonValueKind.Array && cd.GetArrayLength() > 0;
            var serving = serveJson.Contains($"127.0.0.1:{port}") || serveJson.Contains($"localhost:{port}");
            // Funnel would put the page on the public Internet: never set by us, reported if someone turned it on
            var funnel = serveJson.Contains("\"AllowFunnel\"");
            // the client's tailnet address arrives in X-Forwarded-For through `tailscale serve`
            var ip = AuthApi.ClientIp(ctx);
            object? client = null;
            if (d.TryGetProperty("Peer", out var peers))
                foreach (var p in peers.EnumerateObject())
                    if (p.Value.GetProperty("TailscaleIPs").EnumerateArray().Any(x => x.GetString() == ip))
                    {
                        var cur = p.Value.TryGetProperty("CurAddr", out var ca) ? ca.GetString() : "";
                        client = new { name = p.Value.GetProperty("HostName").GetString(), direct = !string.IsNullOrEmpty(cur), relay = p.Value.TryGetProperty("Relay", out var r) ? r.GetString() : null };
                    }
            return Results.Ok(new { installed = true, running, url = host is { Length: > 0 } ? $"https://{host}" : null, certs, serving, funnel, client });
        }

        // explicit user action from Settings: publishes this PC's web page on the tailnet only (never Funnel / Internet)
        app.MapPost("/api/remote-access/serve", () =>
        {
            if (!File.Exists(Exe)) return Results.BadRequest(new { error = "Tailscale non è installato" });
            var (code, output) = Run("serve", "--bg", port.ToString());
            if (code != 0) return Results.BadRequest(new { error = output.Trim().Length > 0 ? output.Trim() : "Tailscale serve non riuscito" });
            lock (gate) cache.at = DateTime.MinValue; // show the new state at once
            events.Add("info", "security", "Pagina pubblicata sulla rete Tailscale (tailscale serve)");
            return Results.Ok();
        }).RequireConfirm();
    }
}
