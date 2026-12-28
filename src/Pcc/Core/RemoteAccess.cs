using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pcc.Auth;

namespace Pcc.Core;

/// `tailscale netcheck` summary. Regions: DERP code → readable name ("fra" → "Frankfurt").
public sealed record Netcheck(bool Udp, bool Ipv4, bool Ipv6, bool NatEasy, string[] PortMapping, string? NearestDerp, double? NearestMs, Dictionary<string, string> Regions);

/// Tailscale status for the setup wizard and Settings: HTTPS address, whether `tailscale serve` points here,
/// and how the device in use reaches the PC (direct, DERP relay, peer relay), with a netcheck of this PC's network.
public static class RemoteAccess
{
    static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");

    static (int code, string output) Run(params string[] args) => Proc.Run(Exe, args, 20_000, "Tailscale did not respond");

    // `tailscale netcheck` takes ~0.5 s and probes the router: refreshed in the background every 5 min, a request never waits for it
    static Netcheck? netcheck;
    static DateTime netcheckAt = DateTime.MinValue;
    static int checking;

    static void RefreshNetcheck()
    {
        if (DateTime.UtcNow - netcheckAt < TimeSpan.FromMinutes(5) || Interlocked.Exchange(ref checking, 1) == 1) return;
        Task.Run(() =>
        {
            try { var (code, output) = Run("netcheck"); netcheck = code == 0 ? ParseNetcheck(output) : null; netcheckAt = DateTime.UtcNow; }
            finally { checking = 0; }
        });
    }

    /// StableID of the tailnet node at this address (`tailscale whois`); null when unknown or Tailscale did not answer within 2 s.
    public static string? Whois(string ip)
    {
        if (!File.Exists(Exe)) return null;
        var (code, output) = Proc.Run(Exe, ["whois", "--json", ip], 2_000);
        if (code != 0) return null; // "peer not found", or the timeout
        try { using var doc = JsonDocument.Parse(output); return doc.RootElement.GetProperty("Node").GetProperty("StableID").GetString(); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    public static void Map(WebApplication app)
    {
        var port = app.Services.GetRequiredService<Options>().Port;
        var events = app.Services.GetRequiredService<Events>();

        // two tailscale.exe runs per call (~100 ms each): reused for 10 s, Settings and the desktop poll it
        (DateTime at, int code, string json, string serve) cache = (DateTime.MinValue, 0, "", "");
        object gate = new();
        var refreshGate = new SemaphoreSlim(1, 1);
        var paths = new Dictionary<string, string>(); // last path seen per peer, to log only the changes
        app.MapGet("/api/remote-access", async (HttpContext ctx) =>
        {
            if (!File.Exists(Exe)) return Results.Ok(new { installed = false });
            int code; string json, serveJson;
            bool stale;
            lock (gate)
            {
                stale = DateTime.UtcNow - cache.at > TimeSpan.FromSeconds(10);
                (_, code, json, serveJson) = cache;
            }
            if (stale)
            {
                await refreshGate.WaitAsync(ctx.RequestAborted);
                try
                {
                    lock (gate)
                    {
                        stale = DateTime.UtcNow - cache.at > TimeSpan.FromSeconds(10);
                        (_, code, json, serveJson) = cache;
                    }
                    if (stale)
                    {
                        var fresh = await Task.Run(() =>
                        {
                            var status = Run("status", "--json");
                            return (DateTime.UtcNow, status.code, status.output, status.code == 0 ? Run("serve", "status", "--json").output : "");
                        }, ctx.RequestAborted);
                        lock (gate) { cache = fresh; (_, code, json, serveJson) = cache; }
                    }
                }
                finally { refreshGate.Release(); }
            }
            if (code != 0) return Results.Ok(new { installed = true, running = false });
            RefreshNetcheck();
            try { return Status(ctx, json, serveJson); }
            // a Tailscale version with a different status format: "not running" with the reason, not a 500 on every poll
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            { return Results.Ok(new { installed = true, running = false, error = "Tailscale status could not be read: " + e.Message }); }
        });

        IResult Status(HttpContext ctx, string json, string serveJson)
        {
            using var doc = JsonDocument.Parse(json);
            var d = doc.RootElement;
            var running = d.GetProperty("BackendState").GetString() == "Running";
            var host = d.GetProperty("Self").GetProperty("DNSName").GetString()?.TrimEnd('.');
            var certs = d.TryGetProperty("CertDomains", out var cd) && cd.ValueKind == JsonValueKind.Array && cd.GetArrayLength() > 0;
            var (serving, funnel) = ParseServe(serveJson, port);
            var nc = netcheck;
            // the client's tailnet address arrives in X-Forwarded-For through `tailscale serve`
            var ip = AuthApi.ClientIp(ctx);
            object? client = null;
            string? path = null, region = null;
            if (d.TryGetProperty("Peer", out var peers) && peers.ValueKind == JsonValueKind.Object)
                foreach (var p in peers.EnumerateObject())
                {
                    var v = p.Value;
                    if (!v.TryGetProperty("TailscaleIPs", out var ips) || ips.ValueKind != JsonValueKind.Array || !ips.EnumerateArray().Any(x => x.GetString() == ip)) continue;
                    var cur = Str(v, "CurAddr");
                    var relay = Str(v, "Relay");
                    path = cur.Length > 0 ? "direct" : Str(v, "PeerRelay").Length > 0 ? "peer-relay" : "derp";
                    region = relay.Length == 0 ? null : nc?.Regions.GetValueOrDefault(relay) ?? relay;
                    var addr = IPEndPoint.TryParse(cur, out var ep) ? ep.Address : null;
                    // HostName is "localhost" on iOS: the MagicDNS name is the one shown in the admin console
                    var name = Str(v, "DNSName").Split('.')[0] is { Length: > 0 } dn ? dn : Str(v, "HostName");
                    DateTimeOffset? handshake = v.TryGetProperty("LastHandshake", out var hs) && hs.TryGetDateTimeOffset(out var t) && t.Year > 1 ? t : null;
                    client = new
                    {
                        name, direct = path == "direct", relay = relay.Length > 0 ? relay : null, path, region,
                        endpoint = addr is null ? null : Scope(addr), address = addr?.ToString(), lastHandshake = handshake,
                    };
                    lock (gate)
                    {
                        if (paths.TryGetValue(p.Name, out var was) && was != path)
                            events.Add("info", "remote", path == "direct" ? (EventText)$"{name}: now connected directly to the PC"
                                : path == "peer-relay" ? $"{name}: now going through a peer relay" : $"{name}: now going through DERP relay {region}");
                        paths[p.Name] = path;
                    }
                }

            var hints = new List<string>();
            if (nc is { Udp: false }) hints.Add("UDP is blocked: Tailscale will use relays only.");
            else if (nc is { PortMapping.Length: 0 })
            {
                hints.Add("Enable automatic port sharing (UPnP) for this PC on the router: connections from outside home can then be direct.");
                // with a port mapping the NAT type no longer matters
                if (!nc.NatEasy) hints.Add("The router uses a different port for each destination (“hard” NAT): without UPnP, direct connections often fail. Alternatively, use a Tailscale peer relay on another device at home.");
            }
            if (path == "derp")
                hints.Add($"This device goes through a relay ({region ?? "DERP"}): higher latency."
                    + (nc is { PortMapping.Length: > 0 } ? " The PC's router is fine: the block is usually on the device's network (public or work Wi-Fi, mobile network)." : ""));

            return Results.Ok(new
            {
                installed = true, running, url = host is { Length: > 0 } ? $"https://{host}" : null, certs, serving, funnel, client,
                netcheck = nc is null ? null : new
                {
                    udp = nc.Udp, ipv4 = nc.Ipv4, ipv6 = nc.Ipv6, natEasy = nc.NatEasy, portMapping = nc.PortMapping,
                    nearestDerp = nc.NearestDerp is null ? null : new { name = nc.NearestDerp, latencyMs = nc.NearestMs },
                },
                hints,
            });
        }

        // explicit user action from Settings: publishes this PC's web page on the tailnet only (never Funnel / Internet)
        app.MapPost("/api/remote-access/serve", () =>
        {
            if (!File.Exists(Exe)) return Results.BadRequest(new { error = "Tailscale is not installed" });
            var (code, output) = Run("serve", "--bg", port.ToString());
            if (code != 0) return Results.BadRequest(new { error = output.Trim().Length > 0 ? output.Trim() : "Tailscale serve failed" });
            lock (gate) cache.at = DateTime.MinValue; // show the new state at once
            events.Add("info", "security", "Page published on the Tailscale network (tailscale serve)");
            return Results.Ok();
        }).RequireConfirm();
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// Parses `tailscale serve status --json` to detect exact port proxy target and whether any AllowFunnel flag is true.
    internal static (bool Serving, bool Funnel) ParseServe(string serveJson, int port)
    {
        if (string.IsNullOrWhiteSpace(serveJson)) return (false, false);
        try
        {
            using var doc = JsonDocument.Parse(serveJson);
            var root = doc.RootElement;
            var funnel = root.TryGetProperty("AllowFunnel", out var af) && af.ValueKind == JsonValueKind.Object
                && af.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.True);
            var serving = false;
            if (root.TryGetProperty("Web", out var web) && web.ValueKind == JsonValueKind.Object)
                foreach (var host in web.EnumerateObject())
                    if (host.Value.TryGetProperty("Handlers", out var handlers) && handlers.ValueKind == JsonValueKind.Object)
                        foreach (var h in handlers.EnumerateObject())
                            if (h.Value.TryGetProperty("Proxy", out var proxy) && proxy.ValueKind == JsonValueKind.String
                                && Uri.TryCreate(proxy.GetString(), UriKind.Absolute, out var u)
                                && (u.Host is "127.0.0.1" or "localhost") && u.Port == port)
                                serving = true;
            return (serving, funnel);
        }
        catch (JsonException) { return (false, false); }
    }

    /// "lan" for private, link-local and carrier-grade NAT addresses (a CurAddr is never a tailnet address), else "internet".
    public static string Scope(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (a.AddressFamily == AddressFamily.InterNetworkV6) return a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal ? "lan" : "internet";
        var b = a.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and < 32 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254
            || b[0] == 100 && b[1] is >= 64 and < 128 ? "lan" : "internet";
    }

    /// The text report of `tailscale netcheck`: unlike --format=json it has the DERP region codes and names (the JSON has numeric ids only).
    /// Null when the format is not recognised.
    public static Netcheck? ParseNetcheck(string text)
    {
        var f = new Dictionary<string, string>();
        var regions = new Dictionary<string, string>();
        var ms = new Dictionary<string, double>();
        foreach (var raw in text.Split('\n'))
        {
            var l = raw.Trim();
            if (l.StartsWith("* ") && l.IndexOf(':') is > 2 and var i) f[l[2..i]] = l[(i + 1)..].Trim();
            else if (Regex.Match(l, @"^- ([\w-]+):\s*(?:([\d.]+)(ms|s)\s*)?\((.+)\)$") is { Success: true } m)
            {
                regions[m.Groups[1].Value] = m.Groups[4].Value;
                if (m.Groups[2].Success && double.TryParse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture, out var n))
                    ms[m.Groups[4].Value] = m.Groups[3].Value == "s" ? n * 1000 : n;
            }
        }
        if (!f.TryGetValue("UDP", out var udp)) return null;
        // "UPnP, NAT-PMP, PCP", or empty
        var mapping = f.GetValueOrDefault("PortMapping", "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(x => x is "UPnP" or "NAT-PMP" or "PCP").ToArray();
        var nearest = f.GetValueOrDefault("Nearest DERP");
        if (nearest is not null && !regions.ContainsValue(nearest)) nearest = null; // "unknown (no response to latency probes)"
        return new Netcheck(udp == "true", f.GetValueOrDefault("IPv4", "").StartsWith("yes"), f.GetValueOrDefault("IPv6", "").StartsWith("yes"),
            f.GetValueOrDefault("MappingVariesByDestIP") != "true", mapping, nearest, ms.TryGetValue(nearest ?? "", out var near) ? near : null, regions);
    }
}
