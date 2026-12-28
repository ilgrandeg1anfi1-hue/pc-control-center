using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using Pcc.Auth;

namespace Pcc.Core;

/// Several devices on the remote desktop at once. Windows lets a process capture a monitor only once, so each device has a process of its own: the first
/// has the usual one (the desktop helper, or this process with `pcc run`), each of the others one more, which ends a minute after its device has left.
public sealed class Desktops(Func<HelperConn> start, ILogger log, TimeSpan? linger = null)
{
    /// Desktop duplication gives a monitor to four processes at most.
    internal const int Max = 4;

    internal sealed class Seat
    {
        public HelperConn? Extra; // null: the usual process
        public string? Device; // whose it is, or was last
        public int Users, Visits;
        public long Since;
        public readonly long Started = Stopwatch.GetTimestamp();
    }

    readonly Lock _gate = new();
    readonly List<Seat> _seats = [new()];
    long _failed; // when a process was last found dead soon after its start

    public HelperConn[] Extras { get { lock (_gate) return [.. _seats.Select(s => s.Extra).OfType<HelperConn>()]; } }

    /// The place for this device; every call needs its Leave.
    internal Seat Take(string device)
    {
        lock (_gate)
        {
            if (_seats.Exists(s => s.Extra is { Alive: false } && Stopwatch.GetElapsedTime(s.Started) < TimeSpan.FromSeconds(30)))
            {
                _failed = Stopwatch.GetTimestamp();
                log.LogWarning("a desktop process ended as soon as it started");
            }
            End(s => !s.Extra!.Alive);
            // its own one: the PC may not have noticed yet that it had left (the new connection closes the old one), and its second screen may still be there
            var seat = _seats.Find(s => s.Device == device) ?? _seats.Find(s => s.Users == 0) ?? (_seats.Count < Max ? New() : null)
                ?? _seats.MinBy(s => s.Since)!; // full: who has been there longest gives way
            if (seat.Users++ == 0 || seat.Device != device) seat.Since = Stopwatch.GetTimestamp();
            seat.Device = device;
            seat.Visits++;
            return seat;
        }
    }

    internal void Leave(Seat seat)
    {
        lock (_gate)
        {
            if (--seat.Users > 0 || seat.Extra is null) return;
            var visits = seat.Visits;
            _ = Task.Delay(linger ?? TimeSpan.FromMinutes(1)).ContinueWith(_ => { lock (_gate) End(s => s == seat && s.Users == 0 && s.Visits == visits); }, TaskScheduler.Default);
        }
    }

    /// Another user is at the PC now: the processes of the session before see nothing.
    public void Only(uint session) { lock (_gate) End(s => s.Extra!.Session != session); }

    void End(Predicate<Seat> which)
    {
        foreach (var s in _seats.Where(s => s.Extra is not null && which(s)).ToList()) { _seats.Remove(s); s.Extra!.Dispose(); }
    }

    Seat? New()
    {
        if (Stopwatch.GetElapsedTime(_failed) < TimeSpan.FromSeconds(10)) return null; // the page tries again at once: not one process per attempt
        try { var s = new Seat { Extra = start() }; _seats.Add(s); return s; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { log.LogWarning(e, "one more desktop process"); return null; }
    }

    /// Sends each device to its process. Goes after the gate and before the routes, where the usual process answers.
    public static void Use(WebApplication app)
    {
        var o = app.Services.GetRequiredService<Options>();
        var helpers = app.Services.GetService<Helpers>();
        var events = app.Services.GetRequiredService<Events>();
        var desktops = helpers?.Desktops ?? new Desktops(() =>
        {
            var pipe = $"pcc-desktop-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";
            var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["desktop", "--pipe", pipe, "--port", $"{o.Port}", "--service-pid", $"{Environment.ProcessId}", "--data", o.DataDir]) { CreateNoWindow = true })!;
            Job.Add(p);
            return HelperConn.Connect(p, pipe, 0);
        }, app.Logger);
        if (helpers is null) app.Services.GetRequiredService<Hub>().OnKick(by => _ = Helpers.Kick(desktops.Extras.Select(c => ((HelperConn?)c, "/api/d/remote/kick")), by, app.Lifetime.ApplicationStopping));
        app.Use(async (ctx, next) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest || !ctx.Request.Path.Equals("/ws/d/stream", StringComparison.OrdinalIgnoreCase)) { await next(); return; }
            var seat = desktops.Take(ctx.Current()!.Hash);
            try
            {
                if (seat.Extra is not { } extra) { await next(); return; }
                events.Add("info", "remote", $"Remote desktop opened by {AuthApi.ClientIp(ctx)}"); // the usual process says it by itself
                await HelperProxy.ForwardSocket(ctx, extra, "Remote desktop is not ready yet. Try again in a few seconds.", helpers is null ? () => { } : helpers.Wake);
            }
            finally { desktops.Leave(seat); }
        });
    }
}
