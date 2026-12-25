using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Power;

/// Shutdown, restart, sleep, hibernate (service, SYSTEM). Lock runs in the user helper (it must come from the user's session).
public static class PowerApi
{
    public record ActionReq(string Action, int? Delay);

    public static void MapSystem(WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var events = app.Services.GetRequiredService<Events>();

        app.MapGet("/api/power", () =>
        {
            GetPwrCapabilities(out var caps);
            Scheduled? scheduled = null;
            if (db.Get("power_scheduled") is { } j) try { scheduled = JsonSerializer.Deserialize<Scheduled>(j, Hub.Json); } catch (JsonException) { }
            var bootAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Environment.TickCount64 / 1000;
            if (scheduled is not null && (scheduled.At < DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120 || (scheduled.BootAt > 0 && Math.Abs(scheduled.BootAt - bootAt) > 60)))
            {
                db.Set("power_scheduled", null);
                scheduled = null;
            }
            return new
            {
                sleep = caps.SystemS3 || caps.AoAc,
                modernStandby = caps.AoAc,
                hibernate = caps.SystemS4 && caps.HiberFilePresent,
                scheduled,
            };
        });

        app.MapPost("/api/power", (ActionReq r) =>
        {
            var delay = Math.Clamp(r.Delay ?? 0, 0, 24 * 3600);
            string? error = r.Action switch
            {
                "shutdown" => Shutdown("/s", delay),
                "restart" => Shutdown("/r", delay),
                "sleep" => delay != 0 ? "Sleep can't be scheduled" : !CanSleep() ? "Sleep is not supported on this PC" : Suspend(false, m => events.Add("warn", "power", m)),
                "hibernate" => delay != 0 ? "Hibernate can't be scheduled" : !CanHibernate() ? "Hibernate is not enabled on this PC" : Suspend(true, m => events.Add("warn", "power", m)),
                "cancel" => Shutdown("/a", 0),
                _ => "Invalid action",
            };
            if (r.Action == "cancel") db.Set("power_scheduled", null); // even when Windows has none any more (cancelled on the PC): the page would show it until its time
            if (error is not null) return Results.BadRequest(new { error });
            if (r.Action != "cancel" && delay > 0) db.Set("power_scheduled", JsonSerializer.Serialize(new Scheduled(r.Action, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + delay, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Environment.TickCount64 / 1000), Hub.Json));
            events.Add(r.Action == "cancel" ? "info" : "warn", "power", r.Action switch
            {
                "shutdown" when delay > 0 => (EventText)$"Shutdown scheduled in {Duration(delay)}",
                "restart" when delay > 0 => $"Restart scheduled in {Duration(delay)}",
                "shutdown" => "Shutdown requested", "restart" => "Restart requested", "sleep" => "Sleep requested", "hibernate" => "Hibernate requested",
                _ => "Shutdown cancelled",
            });
            return Results.Ok();
        }).RequireConfirm();

        Wake.Map(app);
        Away.Map(app);
    }

    public record Scheduled(string Action, long At, long BootAt = 0);

    internal static string? Shutdown(string mode, int delay)
    {
        // shutdown.exe: the delay shows Windows' own warning on the PC and can be cancelled with /a
        var args = mode == "/a" ? "/a" : $"{mode} /t {delay} /c \"PC Control Center: requested remotely\"" + (delay == 0 ? " /f" : "");
        using var p = Process.Start(new ProcessStartInfo(Proc.SystemExe("shutdown.exe"), args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true });
        if (!p!.WaitForExit(10000)) { try { p.Kill(); } catch { } return "shutdown.exe did not respond"; } // ExitCode would throw: a 500 with no message
        if (p.ExitCode == 0) return null;
        // 1190: one is already scheduled. The last request wins
        if (p.ExitCode == 1190 && mode != "/a" && Shutdown("/a", 0) is null) return Shutdown(mode, delay);
        return mode == "/a" && p.ExitCode == 1116 ? "No shutdown scheduled" : $"shutdown.exe returned {p.ExitCode}: {p.StandardError.ReadToEnd().Trim()}";
    }

    static int _suspending;

    /// Detached so the HTTP response goes out before the PC sleeps: a failure can only be reported afterwards, through `failed`.
    internal static string? Suspend(bool hibernate, Action<string> failed, int delayMs = 1500)
    {
        // two taps: the second would put the PC back to sleep as soon as it wakes
        if (Interlocked.Exchange(ref _suspending, 1) == 1) return null;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs);
                // LocalSystem holds SeShutdownPrivilege disabled by default: enable it before calling SetSuspendState.
                EnableShutdownPrivilege();
                // returns once the PC is back; false right away when Windows refused
                if (!SetSuspendState(hibernate, false, false))
                    failed($"{(hibernate ? "Hibernate" : "Sleep")} failed (error {Marshal.GetLastWin32Error()})");
            }
            finally { Volatile.Write(ref _suspending, 0); }
        });
        return null;
    }

    static void EnableShutdownPrivilege()
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x0020 /* TOKEN_ADJUST_PRIVILEGES */ | 0x0008 /* TOKEN_QUERY */, out var tok)) return;
        try
        {
            if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out var luid)) return;
            var tp = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = 0x00000002 /* SE_PRIVILEGE_ENABLED */ };
            AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally { CloseHandle(tok); }
    }

    internal static bool CanSleep() { GetPwrCapabilities(out var caps); return caps.SystemS3 || caps.AoAc; }
    internal static bool CanHibernate() { GetPwrCapabilities(out var caps); return caps.SystemS4 && caps.HiberFilePresent; }

    static string Duration(int s) => s >= 3600 ? $"{s / 3600} h{(s % 3600 >= 60 ? $" {s % 3600 / 60} min" : "")}" : s >= 60 ? $"{s / 60} min" : $"{s} s";

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_CAPABILITIES
    {
        [MarshalAs(UnmanagedType.U1)] public bool PowerButtonPresent, SleepButtonPresent, LidPresent, SystemS1, SystemS2, SystemS3, SystemS4, SystemS5, HiberFilePresent, FullWake, VideoDimPresent, ApmPresent, UpsPresent, ThermalControl, ProcessorThrottle;
        public byte ProcessorMinThrottle, ProcessorMaxThrottle;
        [MarshalAs(UnmanagedType.U1)] public bool FastSystemS4;
        [MarshalAs(UnmanagedType.U1)] public bool Hiberboot, WakeAlarmPresent, AoAc, DiskSpinDown;
        public byte HiberFileType;
        [MarshalAs(UnmanagedType.U1)] public bool AoAcConnectivitySupported;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] spare3;
        [MarshalAs(UnmanagedType.U1)] public bool SystemBatteriesPresent, BatteriesAreShortTerm;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)] public byte[] BatteryScale; // 3 x {DWORD granularity, DWORD capacity}
        public int AcOnLineWake, SoftLidWake, RtcWake, MinDeviceWakeState, DefaultLowLatencyWake;
    }

    [StructLayout(LayoutKind.Sequential)] struct LUID { public uint LowPart; public int HighPart; }
    [StructLayout(LayoutKind.Sequential)] struct TOKEN_PRIVILEGES { public uint PrivilegeCount; public LUID Luid; public uint Attributes; }
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string? sys, string name, out LUID luid);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr tok, bool disableAll, ref TOKEN_PRIVILEGES newState, uint len, IntPtr prev, IntPtr retLen);
    [DllImport("powrprof.dll")] static extern bool GetPwrCapabilities(out SYSTEM_POWER_CAPABILITIES caps);
    [DllImport("powrprof.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.U1)] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
}
