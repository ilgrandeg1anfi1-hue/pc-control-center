using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Monitoring;

public static class MonitorApi
{
    public record SettingsReq(string? Source, Thresholds? Thresholds);

    public static void Map(WebApplication app)
    {
        var mon = app.Services.GetRequiredService<Monitor>();
        var db = app.Services.GetRequiredService<Db>();
        var events = app.Services.GetRequiredService<Events>();

        app.MapGet("/api/metrics", () => mon.Last is { } s ? Results.Ok(s) : Results.NoContent());
        app.MapGet("/api/metrics/history", (string key, string? range) => mon.History.Query(key, range ?? "1h"));
        app.MapGet("/api/sensors", () => new
        {
            status = mon.Last?.Sensors,
            groups = mon.Readings.GroupBy(r => r.ShownGroup ?? r.Group).Select(g => new // by the name shown: HWiNFO lets one give two the same, and the page wants it once
            {
                name = g.Key,
                readings = g.Select(r => new { label = r.ShownLabel ?? r.Label, r.Type, r.Value, r.Unit }),
            }),
        });
        app.MapGet("/api/monitor/settings", () => new { source = mon.Source, thresholds = mon.Limits });
        app.MapPost("/api/monitor/settings", (SettingsReq r) =>
        {
            if (r.Source is { } s)
            {
                if (s is not ("auto" or "hwinfo" or "lhm" or "basic")) return Results.BadRequest(new { error = "Invalid source" });
                db.Set("sensor_source", s);
            }
            if (r.Thresholds is { } t)
            {
                if (t.CpuTemp is < 40 or > 110 || t.GpuTemp is < 40 or > 110 || t.Ram is < 50 or > 100 || t.DiskFree is < 1 or > 50)
                    return Results.BadRequest(new { error = "Thresholds out of range" });
                db.Set("thresholds", JsonSerializer.Serialize(t, Hub.Json));
            }
            mon.InvalidateSettings();
            return Results.Ok();
        });

        var procs = new Processes();
        app.MapGet("/api/processes", () => procs.List());
        app.MapPost("/api/processes/{pid:int}/kill", (int pid) =>
        {
            var (ok, error, name) = procs.Kill(pid);
            if (ok) events.Add("info", "system", $"Process ended: {name} ({pid})");
            return ok ? Results.Ok() : Results.BadRequest(new { error });
        }).RequireConfirm();
        var watch = app.Services.GetRequiredService<Watch>();
        app.MapGet("/api/processes/watched", () => watch.Pids);
        app.MapPost("/api/processes/{pid:int}/watch", (int pid, Watch.Req r) => watch.Set(pid, r.On) is { } error ? Results.BadRequest(new { error }) : Results.Ok());
    }
}

/// Process list with CPU % computed between calls (the client polls while the page is open).
public sealed class Processes
{
    readonly Lock _lock = new();
    Dictionary<(int Pid, long Start), (TimeSpan Cpu, long T)> _prev = [];
    static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
        { "System", "Idle", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "svchost", "Registry", "MemCompression", "fontdrvhost", "dwm", "pcc",
          "tailscale", "tailscaled", "tailscale-ipn" }; // without them nobody reaches the PC from outside

    public record Proc(int Pid, string Name, double Cpu, long Memory, int Session, bool Critical);

    public List<Proc> List()
    {
        lock (_lock)
        {
            var now = Stopwatch.GetTimestamp();
            var next = new Dictionary<(int, long), (TimeSpan, long)>();
            var list = new List<Proc>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    double cpu = 0;
                    try
                    {
                        var start = p.StartTime.Ticks;
                        var t = p.TotalProcessorTime;
                        var key = (p.Id, start);
                        next[key] = (t, now);
                        if (_prev.TryGetValue(key, out var prev))
                        {
                            var secs = (now - prev.T) / (double)Stopwatch.Frequency;
                            if (secs > 0) cpu = Math.Clamp((t - prev.Cpu).TotalSeconds / secs / Environment.ProcessorCount * 100, 0, 100);
                        }
                    }
                    catch { } // protected processes
                    if (p.Id == 0) continue;
                    try { list.Add(new Proc(p.Id, p.ProcessName, Math.Round(cpu, 1), p.WorkingSet64, p.SessionId, IsCritical(p))); }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } // exited mid-enumeration
                }
            }
            _prev = next;
            return list.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.Memory).ToList();
        }
    }

    public (bool Ok, string? Error, string Name) Kill(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (IsCritical(p)) return (false, "System process: ending it would block Windows or cut remote access.", p.ProcessName);
            p.Kill(entireProcessTree: !p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)); // every program opened from the Start menu is a child of Explorer
            return (true, null, p.ProcessName);
        }
        catch (ArgumentException) { return (false, "The process is no longer running.", ""); }
        catch (Exception e) { return (false, "Could not end the process: " + e.Message, ""); }
    }

    public static bool IsCriticalName(string name) => Critical.Contains(name);

    static bool IsCritical(Process p)
    {
        if (Critical.Contains(p.ProcessName) || p.Id <= 4) return true;
        var h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)p.Id);
        if (h == IntPtr.Zero) return false;
        try { return IsProcessCritical(h, out var c) && c; }
        catch { return false; }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll")] static extern bool IsProcessCritical(IntPtr h, out bool critical);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
