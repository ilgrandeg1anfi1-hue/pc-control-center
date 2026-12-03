using System.Security.Cryptography;
using Pcc.Core;

namespace Pcc.Auth;

public sealed record Session(string Hash, long Created, long LastSeen, long ConfirmedAt);

/// Server-side sessions: the browser holds a random 256-bit token, the DB only its SHA-256.
public sealed class Sessions(Db db, Func<DateTime>? clock = null)
{
    public static readonly TimeSpan Absolute = TimeSpan.FromHours(12), ConfirmWindow = TimeSpan.FromMinutes(5);
    readonly Func<DateTime> _now = clock ?? (() => DateTime.UtcNow);

    long Now => new DateTimeOffset(_now()).ToUnixTimeSeconds();

    public TimeSpan Idle => TimeSpan.FromMinutes(int.TryParse(db.Get("idle_minutes"), out var m) && m is >= 5 and <= 720 ? m : 30);

    public string Create(string ip, string? ua)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        db.Exec("insert into sessions(hash,created,last_seen,ip,ua) values($h,$n,$n,$ip,$ua)",
            ("$h", Passwords.Sha256(token)), ("$n", Now), ("$ip", ip), ("$ua", ua?[..Math.Min(ua.Length, 200)]));
        return token;
    }

    public Session? Validate(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var hash = Passwords.Sha256(token);
        var s = db.Query("select hash,created,last_seen,confirmed_at from sessions where hash=$h",
            r => new Session(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)), ("$h", hash)).FirstOrDefault();
        if (s is null) return null;
        var now = Now;
        if (now - s.LastSeen > Idle.TotalSeconds || now - s.Created > Absolute.TotalSeconds)
        {
            Delete(hash);
            return null;
        }
        if (now - s.LastSeen >= 30) db.Exec("update sessions set last_seen=$n where hash=$h", ("$n", now), ("$h", hash));
        return s with { LastSeen = now };
    }

    public bool IsConfirmed(Session s) => Now - s.ConfirmedAt <= ConfirmWindow.TotalSeconds;

    public void Confirm(string hash) => db.Exec("update sessions set confirmed_at=$n where hash=$h", ("$n", Now), ("$h", hash));

    public void Delete(string hash) => db.Exec("delete from sessions where hash=$h", ("$h", hash));

    public void DeleteAllExcept(string? keepHash) => db.Exec("delete from sessions where hash<>$h", ("$h", keepHash ?? ""));

    public void Purge() => db.Exec("delete from sessions where $n-last_seen>$i or $n-created>$a",
        ("$n", Now), ("$i", (long)Idle.TotalSeconds), ("$a", (long)Absolute.TotalSeconds));
}
