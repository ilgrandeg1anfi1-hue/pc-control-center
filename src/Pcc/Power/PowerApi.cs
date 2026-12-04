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
            var scheduled = db.Get("power_scheduled") is { } j ? JsonSerializer.Deserialize<Scheduled>(j, Hub.Json) : null;
            if (scheduled is not null && scheduled.At < DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 120) { db.Set("power_scheduled", null); scheduled = null; }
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
                "sleep" => delay == 0 ? Suspend(false) : "La sospensione non può essere programmata",
                "hibernate" => delay == 0 ? Suspend(true) : "L'ibernazione non può essere programmata",
                "cancel" => Shutdown("/a", 0),
                _ => "Azione non valida",
            };
            if (error is not null) return Results.BadRequest(new { error });
            var label = r.Action switch { "shutdown" => "Spegnimento", "restart" => "Riavvio", "sleep" => "Sospensione", "hibernate" => "Ibernazione", _ => "Spegnimento annullato" };
            if (r.Action == "cancel") db.Set("power_scheduled", null);
            else if (delay > 0) db.Set("power_scheduled", JsonSerializer.Serialize(new Scheduled(r.Action, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + delay), Hub.Json));
            events.Add(r.Action == "cancel" ? "info" : "warn", "power", delay > 0 ? $"{label} programmato tra {Duration(delay)}" : label + (r.Action == "cancel" ? "" : " richiesto"));
            return Results.Ok();
        }).RequireConfirm();

        app.MapGet("/api/power/wake", WakeInfo);
    }

    public record Scheduled(string Action, long At);

    static string? Shutdown(string mode, int delay)
    {
        // shutdown.exe: the delay shows Windows' own warning on the PC and can be cancelled with /a
        var args = mode == "/a" ? "/a" : $"{mode} /t {delay} /c \"PC Control Center: richiesto da remoto\"" + (delay == 0 ? " /f" : "");
        using var p = Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true });
        p!.WaitForExit(10000);
        if (p.ExitCode == 0) return null;
        return mode == "/a" && p.ExitCode == 1116 ? "Nessuno spegnimento programmato" : $"shutdown.exe ha restituito {p.ExitCode}: {p.StandardError.ReadToEnd().Trim()}";
    }

    static string? Suspend(bool hibernate)
    {
        // detached so the HTTP response goes out before the PC sleeps
        _ = Task.Run(async () => { await Task.Delay(1500); SetSuspendState(hibernate, false, false); });
        return null;
    }

    static string Duration(int s) => s >= 3600 ? $"{s / 3600} h{(s % 3600 >= 60 ? $" {s % 3600 / 60} min" : "")}" : s >= 60 ? $"{s / 60} min" : $"{s} s";

    /// Wake-on-LAN readiness: the PC cannot wake itself, the router sends the magic packet. This reports what the router needs and what blocks it.
    static object WakeInfo()
    {
        var nics = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                && n.OperationalStatus == OperationalStatus.Up && !n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                && n.GetIPProperties().UnicastAddresses.Count > 0 && !n.Description.Contains("Filter-", StringComparison.OrdinalIgnoreCase))
            .Select(n => new
            {
                n.Name,
                n.Description,
                mac = string.Join(":", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
                ip = n.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString(),
            }).ToList();
        var fastStartup = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0) is 1;
        // Get-NetAdapterPowerManagement fails on some drivers (I225-V: "device not functioning"): read the driver's own keywords instead
        var wake = PowerShellJson(@"Get-NetAdapter -Physical | Get-NetAdapterAdvancedProperty -ErrorAction SilentlyContinue | Where-Object RegistryKeyword -match 'Wake|WOL|GreenEthernet|PowerSaving|^\*?EEE' | Select-Object @{n='adapter';e={$_.Name}},@{n='name';e={$_.DisplayName}},@{n='value';e={$_.DisplayValue}},@{n='keyword';e={$_.RegistryKeyword}} | ConvertTo-Json -Compress");
        var armed = Run("powercfg.exe", "/devicequery wake_armed");
        return new { nics, fastStartup, adapters = wake, wakeArmed = armed?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) };
    }

    static JsonElement? PowerShellJson(string command)
    {
        var o = Run("powershell.exe", $"-NoProfile -NonInteractive -Command \"{command}\"");
        if (string.IsNullOrWhiteSpace(o)) return null;
        try { var e = JsonDocument.Parse(o).RootElement; return e.ValueKind == JsonValueKind.Array ? e : JsonDocument.Parse($"[{o}]").RootElement; }
        catch { return null; }
    }

    static string? Run(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            var o = p.StandardOutput.ReadToEndAsync(); // read while waiting, so the 15 s limit applies to a hung tool too
            if (!p.WaitForExit(15000)) { try { p.Kill(true); } catch { } return null; }
            return o.Result;
        }
        catch { return null; }
    }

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

    [DllImport("powrprof.dll")] static extern bool GetPwrCapabilities(out SYSTEM_POWER_CAPABILITIES caps);
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
}
