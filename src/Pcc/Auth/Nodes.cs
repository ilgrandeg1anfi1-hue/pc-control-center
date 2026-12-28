using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;

namespace Pcc.Auth;

/// Binds a session to the Tailscale device that signed in: its cookie replayed from another tailnet node is refused.
public static class Nodes
{
    /// Address → node StableID, null when Tailscale cannot tell. Replaced in tests.
    public static Func<string, string?> Whois = Core.RemoteAccess.Whois;

    static readonly ConcurrentDictionary<string, (string? Node, DateTime Until)> Cache = new();

    static bool IsLoopback(string ip) => IPAddress.TryParse(ip, out var a) && IPAddress.IsLoopback(a);

    /// This PC itself: loopback, or its own Tailscale address (its page opened by name from the PC).
    public static bool IsThisPc(string ip) => IsLoopback(ip) || IPAddress.TryParse(ip, out var a) &&
        NetworkInterface.GetAllNetworkInterfaces().Any(n => n.GetIPProperties().UnicastAddresses.Any(u => u.Address.Equals(a)));

    /// StableID of the device at this address (both its 100.x and fd7a: addresses give the same one); null for loopback
    /// or when whois fails, retried after 30 s.
    public static string? Of(string ip)
    {
        if (IsLoopback(ip)) return null;
        var now = DateTime.UtcNow;
        if (Cache.TryGetValue(ip, out var c) && c.Until > now) return c.Node;
        lock (Cache) // a page load sends many requests at once: one lookup (a process) for all of them
        {
            if (Cache.TryGetValue(ip, out c) && c.Until > now) return c.Node;
            var node = Whois(ip);
            Cache[ip] = (node, DateTime.UtcNow + (node is null ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(10)));
            if (Cache.Count > 256)
                foreach (var (k, v) in Cache)
                    if (v.Until <= now) Cache.TryRemove(k, out _);
            return node;
        }
    }

    /// Sentinel stored for sessions signed in from loopback so a remote peer cannot replay and hijack them.
    public const string Local = "local";

    /// Node binding recorded at sign-in: "local" for loopback, Tailscale StableID for tailnet peers, null if whois failed.
    public static string? ForSignIn(string ip) => IsLoopback(ip) ? Local : Of(ip);

    /// false when the session is bound to a node and the address belongs to another one, or to this PC itself (a bound session
    /// came through `tailscale serve`, so its cookie used straight on 127.0.0.1 was copied); null when Tailscale cannot tell
    /// (allowed: a whois hiccup must never sign the user out). Unbound sessions are not checked.
    public static bool? Matches(string? sessionNode, string ip) =>
        sessionNode is null ? true
        : sessionNode == Local ? IsLoopback(ip)
        : IsLoopback(ip) ? false
        : Of(ip) is { } node ? node == sessionNode : null;
}
