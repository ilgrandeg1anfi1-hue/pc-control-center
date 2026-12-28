namespace Pcc.Auth;

/// Brute-force guard: per-device exponential lockout plus a global lockout against many devices or addresses at once.
/// Trusted devices (a recent sign-in, AuthApi) neither feed nor obey the global lock: they only have their own.
public sealed class LoginLimiter(Func<DateTime>? clock = null)
{
    public const int FreePerIp = 5, GlobalMax = 20;
    static readonly TimeSpan GlobalWindow = TimeSpan.FromMinutes(10), GlobalLock = TimeSpan.FromMinutes(5), MaxLock = TimeSpan.FromHours(1);

    readonly Func<DateTime> _now = clock ?? (() => DateTime.UnixEpoch.AddMilliseconds(Environment.TickCount64)); // not the time of day: put back, it would lock for hours
    readonly Dictionary<string, (int fails, DateTime until)> _ip = [];
    readonly Queue<DateTime> _global = new();
    DateTime _globalUntil;

    /// Seconds to wait before another attempt is allowed, 0 if allowed now.
    public int RetryAfter(string ip, bool trusted = false)
    {
        lock (_ip)
        {
            var now = _now();
            var wait = trusted ? TimeSpan.Zero : _globalUntil - now;
            if (_ip.TryGetValue(ip, out var s) && s.until - now > wait) wait = s.until - now;
            return wait > TimeSpan.Zero ? (int)Math.Ceiling(wait.TotalSeconds) : 0;
        }
    }

    /// Records a failure; returns true when it triggered a lockout (worth a notification).
    public bool Fail(string ip, bool trusted = false)
    {
        lock (_ip)
        {
            var now = _now();
            // forget addresses idle for a day: the table must not grow for ever
            foreach (var old in _ip.Where(kv => now - kv.Value.until > TimeSpan.FromDays(1)).Select(kv => kv.Key).ToList()) _ip.Remove(old);
            var fails = (_ip.TryGetValue(ip, out var s) ? s.fails : 0) + 1;
            var until = now;
            if (fails > FreePerIp)
            {
                var secs = Math.Min(MaxLock.TotalSeconds, 30 * Math.Pow(2, fails - FreePerIp - 1));
                until = now.AddSeconds(secs);
            }
            _ip[ip] = (fails, until);
            if (trusted) return fails == FreePerIp + 1;

            _global.Enqueue(now);
            while (_global.Count > 0 && now - _global.Peek() > GlobalWindow) _global.Dequeue();
            var globalLocked = _global.Count >= GlobalMax;
            if (globalLocked) { _globalUntil = now + GlobalLock; _global.Clear(); }
            return globalLocked || fails == FreePerIp + 1;
        }
    }

    public void Success(string ip)
    {
        lock (_ip) _ip.Remove(ip);
    }
}
