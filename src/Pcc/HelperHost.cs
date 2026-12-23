using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Pcc.Core;

namespace Pcc;

/// `pcc user` / `pcc desktop`: serves its routes on a named pipe that only SYSTEM (the service) can open.
public static class HelperHost
{
    public static async Task<int> Run(Options o)
    {
        if (o.Pipe is null) { Console.Error.WriteLine("--pipe required"); return 2; }
        Directory.CreateDirectory(o.DataDir);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseNamedPipes(p =>
        {
            p.CurrentUserOnly = false;
            var sec = new PipeSecurity();
            // Explicitly deny remote network clients (SMB/remote named pipe access) as defense-in-depth alongside PID checks.
            sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
            // Kestrel keeps several pipe instances; creating more needs read/write + create-instance for the owner.
            // For the user helper that means same-user processes can connect too: requests are then refused below, by client PID.
            sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
            p.PipeSecurity = sec;
        });
        builder.WebHost.ConfigureKestrel(k => { k.ListenNamedPipe(o.Pipe); k.Limits.MaxRequestBodySize = null; });
        builder.Logging.ClearProviders();

        var db = new Db(Path.Combine(o.DataDir, $"{o.Mode}.db"));
        var hub = new Hub();
        builder.Services.AddSingleton(o);
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton(hub);
        builder.Services.AddSingleton(new Mode()); // mirrors the service's, via the tray sync
        builder.Services.AddSingleton(new Events(db, hub, relay: true));
        if (o.Mode == "user") Modules.RegisterUser(builder.Services);
        builder.Services.ConfigureHttpJsonOptions(j => j.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

        var app = builder.Build();
        // only the service may call (another process of the user could otherwise send X-PCC-Confirmed and skip the password check)
        var args = Environment.GetCommandLineArgs();
        var at = Array.IndexOf(args, "--service-pid");
        var servicePid = at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], out var sp) ? sp : -2;
        app.Use((ctx, next) =>
        {
            if (ctx.Features.Get<Microsoft.AspNetCore.Connections.Features.IConnectionNamedPipeFeature>()?.NamedPipe is { } np && Native.PipeClientPid(np) == servicePid) return next(ctx);
            ctx.Response.StatusCode = 403;
            return Task.CompletedTask;
        });
        app.UseWebSockets();
        app.Map("/ws/hub", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await hub.Run(ws, "service", null, ctx.RequestAborted);
        });
        if (o.Mode == "user") { Tray.MapSync(app); Tray.MapCall(app); Modules.MapUser(app); }
        else Modules.MapDesktop(app);

        // No parent watch needed: the service puts helpers in a kill-on-close job (and a user process cannot wait on SYSTEM's handle).
        if (o.Mode == "user") Tray.Start(o, app.Lifetime);
        await app.RunAsync();
        return 0;
    }
}
