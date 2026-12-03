using Pcc.Auth;
using Pcc.Core;

namespace Pcc;

/// Options shared by all modes. Service = running as the Windows service (helpers split out); otherwise dev, all in-process.
public sealed record Options(string Mode, string DataDir, int Port, string WebRoot, string? Pipe = null)
{
    public bool IsService => Mode == "service";
    public bool IsHelper => Mode is "user" or "desktop";

    public static string ServiceDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCControlCenter");

    public static Options Parse(string[] args)
    {
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var mode = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "run";
        var data = Arg("--data") ?? mode switch
        {
            "run" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter-dev"),
            "user" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter"),
            _ => ServiceDataDir,
        };
        var port = int.TryParse(Arg("--port"), out var p) ? p : 47100;
        var web = Arg("--web") ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
        return new Options(mode, data, port, Path.GetFullPath(web), Arg("--pipe"));
    }
}

public static class Server
{
    public static WebApplication Build(Options o)
    {
        Directory.CreateDirectory(o.DataDir);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Directory.Exists(o.WebRoot) ? o.WebRoot : null,
        });
        if (o.IsService) builder.Host.UseWindowsService(s => s.ServiceName = "PCControlCenter");
        // Loopback only: remote access goes through `tailscale serve`, never an open port.
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(System.Net.IPAddress.Loopback, o.Port);
            k.Limits.MaxRequestBodySize = null; // uploads are streamed and limited per endpoint
        });
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        var db = new Db(Path.Combine(o.DataDir, "pcc.db"));
        builder.Services.AddSingleton(o);
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton<Hub>();
        builder.Services.AddSingleton<Events>();
        builder.Services.AddSingleton(new Sessions(db));
        builder.Services.AddSingleton(new Totp(db));
        builder.Services.AddSingleton(new LoginLimiter());
        builder.Services.AddHostedService<Housekeeping>();
        Modules.Register(builder.Services);
        if (!o.IsService) Modules.RegisterUser(builder.Services);
        if (o.IsService) { builder.Services.AddSingleton<Helpers>(); builder.Services.AddHostedService(sp => sp.GetRequiredService<Helpers>()); }
        builder.Services.ConfigureHttpJsonOptions(j => j.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

        var app = builder.Build();
        if (db.Get("password") is null) Codes.Ensure(o.DataDir);

        app.UseSecurityHeaders();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.UseGate();

        AuthApi.Map(app, o.DataDir);
        var hub = app.Services.GetRequiredService<Hub>();
        var events = app.Services.GetRequiredService<Events>();
        app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await hub.Run(ws, ctx.Current()!.Hash, null, ctx.RequestAborted);
        });
        app.MapGet("/api/events", () => events.List());
        app.MapPost("/api/events/read", () => { events.MarkAllRead(); return Results.Ok(); });
        app.MapPost("/api/events/clear", () => { events.Clear(); return Results.Ok(); });
        app.MapGet("/api/settings", () => new { idleMinutes = (int)app.Services.GetRequiredService<Sessions>().Idle.TotalMinutes });
        app.MapPost("/api/settings", (SettingsReq r) =>
        {
            if (r.IdleMinutes is { } m) { if (m is < 5 or > 720) return Results.BadRequest(new { error = "Valore fuori intervallo (5–720)" }); db.Set("idle_minutes", m.ToString()); }
            return Results.Ok();
        }).RequireConfirm();

        Modules.MapSystem(app);
        if (o.IsService) HelperProxy.Map(app);
        else { Modules.MapUser(app); Modules.MapDesktop(app); }

        app.UseStaticFiles();
        app.MapFallback(async ctx =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 404; return; }
            var index = Path.Combine(app.Environment.WebRootPath ?? "", "index.html");
            if (!File.Exists(index)) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsync("web UI not built"); return; }
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            await ctx.Response.SendFileAsync(index);
        });
        return app;
    }

    public record SettingsReq(int? IdleMinutes);

    static void UseSecurityHeaders(this WebApplication app) => app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
            "media-src 'self' blob:; connect-src 'self'; worker-src 'self' blob:; frame-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'self'";
        h.XContentTypeOptions = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h.XFrameOptions = "SAMEORIGIN";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        await next();
    });
}

/// Periodic cleanup: expired sessions and their sockets.
sealed class Housekeeping(Sessions sessions, Hub hub, Db db) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var t = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await t.WaitForNextTickAsync(ct))
        {
            sessions.Purge();
            var paused = AuthApi.IsPaused(db);
            var alive = db.Query("select hash from sessions", r => r.GetString(0)).ToHashSet();
            hub.CloseWhere(h => paused || !alive.Contains(h));
            HelperProxy.CloseWhere(h => paused || !alive.Contains(h));
        }
    }
}
