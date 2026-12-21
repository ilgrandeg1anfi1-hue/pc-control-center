using System.Diagnostics;
using Pcc.Auth;
using Pcc.Jobs;

namespace Pcc.Core;

/// Lightweight runtime health & diagnostics snapshot for Settings -> Diagnostics, `pcc ctl doctor`, and MCP `system_diagnostics`.
/// Never exposes secrets, tokens, session hashes, or arbitrary host paths.
public static class Diagnostics
{
    static readonly DateTimeOffset StartedAt = DateTimeOffset.UtcNow;

    public static void Map(WebApplication app)
    {
        var o = app.Services.GetRequiredService<Options>();
        var db = app.Services.GetRequiredService<Db>();
        var hub = app.Services.GetRequiredService<Hub>();
        var mode = app.Services.GetRequiredService<Mode>();
        var runner = app.Services.GetRequiredService<Runner>();
        var monitor = app.Services.GetRequiredService<Monitoring.Monitor>();
        var helpers = app.Services.GetService<Helpers>();

        app.MapGet("/api/diagnostics", () =>
        {
            using var proc = Process.GetCurrentProcess();
            var dbPath = Path.Combine(o.DataDir, "pcc.db");
            var walPath = dbPath + "-wal";
            long FileSize(string p) { try { return File.Exists(p) ? new FileInfo(p).Length : 0; } catch { return 0; } }
            long Count(string table) { try { return Convert.ToInt64(db.Scalar($"select count(*) from {table}") ?? 0); } catch { return 0; } }

            object HelperState(HelperConn? conn) => conn is { Alive: true } c
                ? new { alive = true, pid = (int?)c.Process.Id, session = (uint?)c.Session }
                : new { alive = false, pid = (int?)null, session = (uint?)null };

            var snap = monitor.Last;
            DateTimeOffset startedAt;
            try { startedAt = new DateTimeOffset(proc.StartTime.ToUniversalTime()); }
            catch { startedAt = StartedAt; }
            var uptimeSec = Math.Max(0, (long)(DateTimeOffset.UtcNow - startedAt).TotalSeconds);

            return Results.Ok(new
            {
                version = Updates.Current,
                mode = o.Portable ? "portable" : o.Mode,
                port = o.Port,
                machine = Environment.MachineName,
                uptimeSec,
                systemUptimeSec = Environment.TickCount64 / 1000,
                process = new
                {
                    pid = proc.Id,
                    workingSetBytes = proc.WorkingSet64,
                    privateBytes = proc.PrivateMemorySize64,
                    threads = proc.Threads.Count,
                    handles = proc.HandleCount,
                },
                database = new
                {
                    bytes = FileSize(dbPath),
                    walBytes = FileSize(walPath),
                    sessions = Count("sessions"),
                    routines = Count("routines"),
                    agentTokens = Count("agent_tokens"),
                    events = Count("events"),
                },
                helpers = new
                {
                    serviceMode = o.IsService,
                    user = o.IsService ? HelperState(helpers?.User) : new { alive = true, pid = (int?)proc.Id, session = (uint?)null },
                    desktop = o.IsService ? HelperState(helpers?.Desktop) : new { alive = true, pid = (int?)proc.Id, session = (uint?)null },
                },
                streams = new
                {
                    hubClients = hub.ClientCount,
                    remoteDesktop = HelperProxy.InUse("/ws/d/") || AuthApi.HasOpenStream("/ws/d/"),
                    webcam = HelperProxy.InUse("/ws/u/webcam") || AuthApi.HasOpenStream("/ws/u/webcam"),
                    phone = HelperProxy.InUse("/ws/u/phone") || AuthApi.HasOpenStream("/ws/u/phone"),
                },
                sensors = snap?.Sensors ?? new Monitoring.SensorStatus(monitor.Source, "starting", null),
                pause = new { paused = mode.Paused, until = mode.Until },
                jobsRunning = runner.RunningCount,
                mitigations = ProcessHardening.Status,
            });
        });
    }
}
