using System.Diagnostics;
using System.Text.Json;
using Pcc.Auth;

namespace Pcc.Core;

/// Tailscale status for the setup wizard and Settings: HTTPS address, whether `tailscale serve` points here,
/// and whether the phone in use reaches the PC directly or through a DERP relay.
public static class RemoteAccess
{
    static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");

    static (int code, string output) Run(params string[] args)
    {
        var psi = new ProcessStartInfo(Exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(20_000)) { try { p.Kill(true); } catch { } return (-1, "Tailscale non ha risposto"); }
        return (p.ExitCode, stdout.Result + stderr.Result);
    }

    public static void Map(WebApplication app)
    {
        var port = app.Services.GetRequiredService<Options>().Port;
        var events = app.Services.GetRequiredService<Events>();

        app.MapGet("/api/remote-access", (HttpContext ctx) =>
        {
            if (!File.Exists(Exe)) return Results.Ok(new { installed = false });
            var (code, json) = Run("status", "--json");
            if (code != 0) return Results.Ok(new { installed = true, running = false });
            using var doc = JsonDocument.Parse(json);
            var d = doc.RootElement;
            var running = d.GetProperty("BackendState").GetString() == "Running";
            var host = d.GetProperty("Self").GetProperty("DNSName").GetString()?.TrimEnd('.');
            var certs = d.TryGetProperty("CertDomains", out var cd) && cd.ValueKind == JsonValueKind.Array && cd.GetArrayLength() > 0;
            var (_, serveJson) = Run("serve", "status", "--json");
            var serving = serveJson.Contains($"127.0.0.1:{port}") || serveJson.Contains($"localhost:{port}");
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
            return Results.Ok(new { installed = true, running, url = host is { Length: > 0 } ? $"https://{host}" : null, certs, serving, client });
        });

        // explicit user action from Settings: publishes this PC's web page on the tailnet only (never Funnel / Internet)
        app.MapPost("/api/remote-access/serve", () =>
        {
            if (!File.Exists(Exe)) return Results.BadRequest(new { error = "Tailscale non è installato" });
            var (code, output) = Run("serve", "--bg", port.ToString());
            if (code != 0) return Results.BadRequest(new { error = output.Trim().Length > 0 ? output.Trim() : "Tailscale serve non riuscito" });
            events.Add("info", "security", "Pagina pubblicata sulla rete Tailscale (tailscale serve)");
            return Results.Ok();
        }).RequireConfirm();
    }
}
