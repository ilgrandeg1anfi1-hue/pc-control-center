using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Pcc;

/// Feature routes, split by where they must run:
///  system  → the service (SYSTEM): monitoring, power, system-wide tools
///  user    → the logged-on user's helper: apps, files, media, AI agents (their ACLs, environment and credentials)
///  desktop → the SYSTEM helper in the console session: remote desktop (follows lock screen / UAC)
/// In dev mode (`pcc run`) all three are mapped in one process; in service mode /api/u and /api/d are proxied.
public static class Modules
{
    public static void Register(IServiceCollection s)
    {
        s.AddSingleton<Monitoring.Monitor>();
        s.AddHostedService(sp => sp.GetRequiredService<Monitoring.Monitor>());
        s.TryAddSingleton<Jobs.Runner>();
        s.AddSingleton<Devices.Calls>();
        s.AddSingleton<Core.Updates>();
        s.AddHostedService(sp => sp.GetRequiredService<Core.Updates>());
        s.AddSingleton<Core.Push>();
        s.AddSingleton<Monitoring.Watch>();
        s.AddHostedService(sp => sp.GetRequiredService<Monitoring.Watch>());
    }

    /// Services of the user helper (and of `pcc run`).
    public static void RegisterUser(IServiceCollection s)
    {
        s.AddSingleton<Apps.Media>();
        s.AddHostedService(sp => sp.GetRequiredService<Apps.Media>());
        s.AddSingleton<Apps.Context>();
        s.AddHostedService(sp => sp.GetRequiredService<Apps.Context>());
        s.TryAddSingleton<Jobs.Runner>();
        s.AddHostedService<Apps.WingetScheduler>();
        s.AddSingleton<Devices.VirtualCamera>();
        s.AddHostedService(sp => sp.GetRequiredService<Devices.VirtualCamera>());
        s.AddSingleton<Agents.Claude>();
        s.AddSingleton<Agents.Terminals>();
    }

    public static void MapSystem(WebApplication app)
    {
        Monitoring.MonitorApi.Map(app);
        Power.PowerApi.MapSystem(app);
        Jobs.ToolsApi.MapSystem(app);
        Jobs.Routines.Map(app);
        Remote.RemoteApi.MapSystem(app);
        Core.RemoteAccess.Map(app);
        Core.Updates.Map(app);
        Core.Push.Map(app);
        Devices.Calls.Map(app);
        Core.Diagnostics.Map(app);
    }

    public static void MapUser(WebApplication app)
    {
        app.MapGet("/api/u/whoami", () => new { user = System.Security.Principal.WindowsIdentity.GetCurrent().Name, session = Core.Native.SessionOf(Environment.ProcessId) });
        Apps.AppsApi.MapUser(app);
        Files.FilesApi.MapUser(app);
        Remote.ClipboardSync.Map(app);
        Jobs.ToolsApi.MapUser(app);
        Agents.AgentsApi.MapUser(app);
        Apps.Webcam.Map(app);
        Apps.Context.Map(app);
        Devices.AudioDevices.Map(app);
        Devices.Phone.Map(app);
    }

    public static void MapDesktop(WebApplication app)
    {
        app.MapGet("/api/d/whoami", () => new { user = System.Security.Principal.WindowsIdentity.GetCurrent().Name, session = Core.Native.SessionOf(Environment.ProcessId) });
        Remote.RemoteApi.MapDesktop(app);
    }
}
