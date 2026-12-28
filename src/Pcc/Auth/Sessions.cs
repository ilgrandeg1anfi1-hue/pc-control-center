using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Pcc.Core;

namespace Pcc.Auth;

/// Node: StableID of the Tailscale device that signed in ("local" from loopback, null when Tailscale could not tell). Remember: signed in until it is disconnected.
public sealed record Session(string Hash, long Created, long LastSeen, long ConfirmedAt, string? Node = null, bool Remember = false);
public sealed record SessionInfo(string Hash, long Created, long LastSeen, string? Ip, string? Ua, string? Node = null, bool Remember = false)
{
    /// Public id: a prefix of the hash (the hash itself never leaves the PC).
    public string Id => Hash[..12].ToLowerInvariant();
}

/// Server-side sessions: the browser holds a random 256-bit token, the DB only its SHA-256.
public sealed class Sessions(Db db, Func<DateTime>? clock = null)
{
    public static readonly TimeSpan Absolute = TimeSpan.FromHours(12), ConfirmWindow = TimeSpan.FromMinutes(5);
    /// A remembered device is forgotten only after 90 days without use.
    public static readonly TimeSpan RememberedIdle = TimeSpan.FromDays(90);
    readonly Func<DateTime> _now = clock ?? (() => DateTime.UtcNow);

    long Now => new DateTimeOffset(_now()).ToUnixTimeSeconds();

    public TimeSpan Idle => TimeSpan.FromMinutes(int.TryParse(db.Get("idle_minutes"), out var m) && m is >= 5 and <= 720 ? m : 30);

    public string Create(string ip, string? ua, string? node = null, bool remember = false)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        ua = ua?[..Math.Min(ua.Length, 200)];
        // the same browser signing in again had lost its cookie (a private tab, data cleared): the session left behind would stay in the list for months
        if (remember) db.Exec("delete from sessions where remember=1 and node=$node and ua is $ua and $n-last_seen>86400", ("$node", node), ("$ua", ua), ("$n", Now));
        db.Exec("insert into sessions(hash,created,last_seen,ip,ua,node,remember) values($h,$n,$n,$ip,$ua,$node,$r)",
            ("$h", Passwords.Sha256(token)), ("$n", Now), ("$ip", ip), ("$ua", ua), ("$node", node), ("$r", remember ? 1 : 0));
        return token;
    }

    public void Bind(string hash, string node) =>
        db.Exec("update sessions set node=$node where hash=$h and node is null", ("$node", node), ("$h", hash));

    public Session? Validate(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = Passwords.Sha256(token);
        var s = db.Query("select hash,created,last_seen,confirmed_at,node,remember from sessions where hash=$h",
            r => new Session(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5) != 0), ("$h", hash)).FirstOrDefault();
        if (s is null) return null;
        var now = Now;
        if (now - s.LastSeen > (s.Remember ? RememberedIdle : Idle).TotalSeconds || !s.Remember && now - s.Created > Absolute.TotalSeconds)
        {
            Delete(hash);
            return null;
        }
        if (Math.Abs(now - s.LastSeen) >= 30)
            try { db.Exec("update sessions set last_seen=$n where hash=$h", ("$n", now), ("$h", hash)); }
            catch (SqliteException) { } // disk full or locked: written at the next request, this one does not fail for it
        return s with { LastSeen = now, ConfirmedAt = s.ConfirmedAt > now ? 0 : s.ConfirmedAt }; // confirmed while the clock was ahead: it would count until then
    }

    public bool IsConfirmed(Session s) => Now - s.ConfirmedAt <= ConfirmWindow.TotalSeconds;

    public void Confirm(string hash) => db.Exec("update sessions set confirmed_at=$n where hash=$h", ("$n", Now), ("$h", hash));

    public void Delete(string hash) => db.Exec("delete from sessions where hash=$h", ("$h", hash));

    public void DeleteAllExcept(string? keepHash) => db.Exec("delete from sessions where hash<>$h", ("$h", keepHash ?? ""));

    /// Live sessions, most recent first (expired ones are purged first).
    public List<SessionInfo> List(IEnumerable<string>? streaming = null)
    {
        Purge(streaming);
        return db.Query("select hash,created,last_seen,ip,ua,node,remember from sessions order by last_seen desc",
            r => new SessionInfo(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.GetInt64(6) != 0));
    }

    /// "iPhone · Safari", "Windows · Edge", … from a User-Agent; null when unknown.
    public static string? Device(string? ua)
    {
        if (string.IsNullOrEmpty(ua)) return null;
        string? os = ua.Contains("iPhone") ? "iPhone" : ua.Contains("iPad") ? "iPad" : ua.Contains("Android") ? "Android"
            : ua.Contains("Windows") ? "Windows" : ua.Contains("Mac OS X") || ua.Contains("Macintosh") ? "Mac" : ua.Contains("Linux") ? "Linux" : null;
        // order matters: Edge and Chrome UAs also say Safari, Edge's also says Chrome
        string? browser = ua.Contains("Edg/") || ua.Contains("EdgiOS") || ua.Contains("EdgA/") ? "Edge" : ua.Contains("Firefox") || ua.Contains("FxiOS") ? "Firefox"
            : ua.Contains("Chrome") || ua.Contains("CriOS") ? "Chrome" : ua.Contains("Safari") ? "Safari" : null;
        return os is null && browser is null ? null : string.Join(" · ", new[] { os, browser }.Where(x => x is not null));
    }

    /// Deletes expired sessions. `streaming`: sessions with the remote desktop or webcam open, active even though they send
    /// no HTTP request (an open stream was closed, and the user signed out, 30 min into its use). The absolute limit still applies.
    public void Purge(IEnumerable<string>? streaming = null)
    {
        foreach (var h in streaming ?? [])
            db.Exec("update sessions set last_seen=$n where hash=$h and (remember=1 or $n-last_seen<=$i)", ("$n", Now), ("$h", h), ("$i", (long)Idle.TotalSeconds));
        db.Exec("delete from sessions where $n-last_seen>iif(remember,$r,$i) or (remember=0 and $n-created>$a)",
            ("$n", Now), ("$i", (long)Idle.TotalSeconds), ("$r", (long)RememberedIdle.TotalSeconds), ("$a", (long)Absolute.TotalSeconds));
    }
}
