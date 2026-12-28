using Pcc.Auth;
using Pcc.Core;

namespace Pcc;

/// Options shared by all modes. Service = running as the Windows service (helpers split out); otherwise dev, all in-process.
/// Portable: `pcc.exe` started with no arguments next to a `pcc.portable` file keeps its data in `data\` beside it and picks a free port.
public sealed record Options(string Mode, string DataDir, int Port, string WebRoot, string? Pipe = null, bool Portable = false)
{
    public bool IsService => Mode == "service";
    public bool IsHelper => Mode is "user" or "desktop";

    public static string ServiceDataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCControlCenter");

    public static Options Parse(string[] args)
    {
        string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var mode = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "run";
        var portable = args.Length == 0 && File.Exists(Path.Combine(AppContext.BaseDirectory, "pcc.portable"));
        var data = Arg("--data") ?? (portable ? Path.Combine(AppContext.BaseDirectory, "data") : null) ?? mode switch
        {
            "run" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter-dev"),
            "user" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter"),
            _ => ServiceDataDir,
        };
        // portable: 47100 is usually the installed service's; the first free port up to 47120 (0 = none, Kestrel then reports the error)
        var port = int.TryParse(Arg("--port"), out var p) ? p : portable ? Enumerable.Range(47100, 21).FirstOrDefault(PortFree) : 47100;
        var web = Arg("--web") ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
        return new Options(mode, data, port is 0 ? 47100 : port, Path.GetFullPath(web), Arg("--pipe"), portable);
    }

    public static bool PortFree(int port)
    {
        try { var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port); l.Start(); l.Stop(); return true; }
        catch (System.Net.Sockets.SocketException) { return false; }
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
        if (o.IsService)
        {
            builder.Host.UseWindowsService(s => s.ServiceName = "PCControlCenter");
            // Windows WaitToKillServiceTimeout defaults to 5 s: keep host shutdown inside it so OS shutdown completes cleanly.
            builder.Services.Configure<HostOptions>(h => h.ShutdownTimeout = TimeSpan.FromSeconds(4));
            // Replace the default EventLogLoggerProvider (which can throw if EventLog stops during OS shutdown) with safe EventLog + rotating file log.
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(new ServiceLogProvider(o.DataDir));
            builder.Logging.AddProvider(new SafeEventLogProvider());
        }
        // Loopback only: remote access goes through `tailscale serve`, never an open port.
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(System.Net.IPAddress.Loopback, o.Port);
            // every request body is capped (a huge JSON would be buffered in memory); file uploads lift it below
            k.Limits.MaxRequestBodySize = 8 * 1024 * 1024;
            // Stay safely above tailscale serve / Go http.DefaultTransport's 90 s idle keep-alive timeout so the proxy
            // closes idle loopback connections first instead of racing a half-closed socket (502 / Safari "Load failed").
            k.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(130);
            k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(30);
        });
        // the installed service's port is reserved in Windows: nobody else can listen on it while the service is stopped (PortGuard)
        if (o.IsService) builder.WebHost.UseSockets(s => s.CreateBoundListenSocket = PortGuard.Bind);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        var db = new Db(Path.Combine(o.DataDir, "pcc.db"));
        Boot.Adopt(db); // before anything compares them
        builder.Services.AddSingleton(o);
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton<Hub>();
        builder.Services.AddSingleton<Events>();
        builder.Services.AddSingleton(new Sessions(db));
        builder.Services.AddSingleton(new AgentTokens(db));
        builder.Services.AddSingleton(new Totp(db));
        builder.Services.AddSingleton(new Passkeys(db));
        builder.Services.AddSingleton(new ShareKeys(db));
        builder.Services.AddSingleton(new LoginLimiter());
        builder.Services.AddSingleton(new Mode(db: db));
        builder.Services.AddHostedService<Housekeeping>();
        Modules.Register(builder.Services);
        if (!o.IsService) Modules.RegisterUser(builder.Services);
        if (o.IsService) { builder.Services.AddSingleton<Helpers>(); builder.Services.AddHostedService(sp => sp.GetRequiredService<Helpers>()); }
        // tailscale serve forwards bytes as they are: without this the UI (~440 KB JS+CSS) and the polled JSON cross the tailnet uncompressed.
        // No BREACH exposure: the session cookie is SameSite=Strict, so a cross-site page cannot get authenticated responses to measure.
        builder.Services.AddResponseCompression();
        builder.Services.ConfigureHttpJsonOptions(j => j.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

        var app = builder.Build();
        // Avoid ServiceBase.DeferredShutdown -> EventLog.WriteEntry crash (dotnet/runtime#89515) when EventLog stops during OS shutdown.
        if (o.IsService && app.Services.GetService<IHostLifetime>() is System.ServiceProcess.ServiceBase sb) sb.AutoLog = false;
        if (db.Get("password") is null) Codes.Ensure(o.DataDir);

        // an open page or download would hold the shutdown until ShutdownTimeout, and then the Windows service ends with an unhandled exception
        var closing = new CancellationTokenSource();
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            closing.CancelAfter(2000);
            app.Services.GetRequiredService<Hub>().CloseWhere(_ => true);
            AuthApi.CloseWhere(_ => true);
        });
        app.Use(async (ctx, next) =>
        {
            using var _ = closing.Token.Register(ctx.Abort);
            await next();
        });
        app.UseSecurityHeaders();
        app.UseResponseCompression();
        // uploads are streamed to disk and capped by their own setting (Impostazioni, File)
        app.Use((ctx, next) =>
        {
            if ((ctx.Request.Path == "/api/u/files/upload" || ctx.Request.Path == ShareKeys.Route) && ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f)
                f.MaxRequestBodySize = null;
            return next();
        });
        // behind tailscale serve a vanished phone never closes the loopback connection: an unanswered ping is the only sign
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15), KeepAliveTimeout = TimeSpan.FromSeconds(15) });
        app.UseGate();

        AuthApi.Map(app, o.DataDir);
        AgentTokens.Map(app);
        var hub = app.Services.GetRequiredService<Hub>();
        var events = app.Services.GetRequiredService<Events>();
        if (AuthApi.ClearPausedAfterReboot(db))
            events.Add("info", "security", "Remote access restored after PC restart");
        app.Map("/ws", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            // idle=1: a page open while paused. Nothing is sent until the mode changes; pinging every 15 s would also keep Tailscale's own
            // heartbeats going (they stop by themselves after about a minute of silence)
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync(ctx.Request.Query["idle"] == "1" ? new WebSocketAcceptContext { KeepAliveInterval = TimeSpan.FromMinutes(5) } : new WebSocketAcceptContext());
            await hub.Run(ws, ctx.Current()!.Hash, null, ctx.RequestAborted, remote: !(System.Net.IPAddress.TryParse(AuthApi.ClientIp(ctx), out var ip) && System.Net.IPAddress.IsLoopback(ip)));
        });
        var mode = app.Services.GetRequiredService<Mode>();
        // runs inside any reader of mode.Paused (an expired pause ends there): it must not throw into the monitor loop or a request
        mode.Changed += () =>
        {
            try
            {
                hub.Broadcast("mode", mode.State());
                if (!o.IsService && mode.Paused) hub.KickStreams("pause"); // in the service the helpers do it (Helpers)
                // Away pauses and resumes at every visit: not worth a line in the log each time
                if (!Power.Away.Active(db)) events.Add("info", "system", mode.Until is { } u ? (EventText)$"PC Control Center paused until {DateTimeOffset.FromUnixTimeMilliseconds(u).LocalDateTime:HH:mm}: monitoring and updates suspended"
                    : mode.Paused ? "PC Control Center paused until resumed: monitoring and updates suspended" : "PC Control Center is active again");
            }
            catch (Exception e) { app.Logger.LogWarning(e, "mode changed"); }
        };
        var runner = app.Services.GetRequiredService<Jobs.Runner>();
        // shortcut: jobs counts the service's jobs only (not the user helper's), enough to warn before pausing during updates/scans
        app.MapGet("/api/mode", () => new { mode = mode.Paused ? "paused" : "active", until = mode.Until, remote = HelperProxy.InUse("/ws/d/") || HelperProxy.InUse("/ws/u/webcam") || HelperProxy.InUse("/ws/u/phone") || AuthApi.OpenStreams.Any(), jobs = runner.RunningCount, version = Updates.Current });
        app.MapPost("/api/mode", (ModeReq r) =>
        {
            if (r.Mode == "paused") mode.Pause(r.Minutes);
            else if (r.Mode == "active") mode.Resume();
            else return Results.BadRequest(new { error = "mode: active or paused" });
            return Results.Ok(mode.State());
        });
        app.MapGet("/api/events", () => events.List());
        app.MapPost("/api/events/read", () => { events.MarkAllRead(); return Results.Ok(); });
        app.MapPost("/api/events/clear", () => { events.Clear(); return Results.Ok(); }).RequireConfirm(); // the log also holds the security events
        app.MapGet("/api/settings", () => new { idleMinutes = (int)app.Services.GetRequiredService<Sessions>().Idle.TotalMinutes, autostart = Setup.AutoStart });
        app.MapPost("/api/settings", (SettingsReq r) =>
        {
            if (r.IdleMinutes is { } m) { if (m is < 5 or > 720) return Results.BadRequest(new { error = "Value out of range (5–720)" }); db.Set("idle_minutes", m.ToString()); }
            if (r.Autostart is { } a)
            {
                if (Setup.AutoStart is null) return Results.BadRequest(new { error = "The service is not installed" });
                try { Setup.AutoStart = a; }
                catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
                { return Results.Json(new { error = "Administrator permission is required to change service startup" }, statusCode: 403); }
                app.Services.GetRequiredService<Events>().Add("info", "system", a ? "Start with Windows enabled" : "Start with Windows disabled");
            }
            return Results.Ok();
        }).RequireConfirm();

        Modules.MapSystem(app);
        Desktops.Use(app);
        if (o.IsService) HelperProxy.Map(app);
        else { Modules.MapUser(app); Modules.MapDesktop(app); }

        // Vite puts a content hash in every /assets/ name: cache them for good, revalidate the rest (index.html, sw.js, icons)
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = c =>
            {
                var p = c.Context.Request.Path;
                c.Context.Response.Headers.CacheControl =
                    p.StartsWithSegments("/assets") || p.StartsWithSegments("/fonts") ? "public, max-age=31536000, immutable"
                    : p.Equals("/sw.js", StringComparison.OrdinalIgnoreCase) ? "no-cache, no-store, must-revalidate"
                    : "no-cache";
            },
        });
        app.MapFallback(async ctx =>
        {
            var p = ctx.Request.Path;
            // Never return index.html (200 text/html) for missing API, WebSocket, Service Worker, or hashed static assets:
            // Safari rejects HTML served for a missing JS/CSS chunk instead of letting the client recover cleanly.
            if (p.StartsWithSegments("/api") || p.StartsWithSegments("/ws") || p.StartsWithSegments("/assets")
                || p.StartsWithSegments("/fonts") || p.Equals("/sw.js", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = 404;
                return;
            }
            var index = Path.Combine(app.Environment.WebRootPath ?? "", "index.html");
            if (!File.Exists(index)) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsync("web UI not built"); return; }
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            await ctx.Response.SendFileAsync(index);
        });
        return app;
    }

    public record SettingsReq(int? IdleMinutes, bool? Autostart);
    public record ModeReq(string? Mode, int? Minutes);

    static void UseSecurityHeaders(this WebApplication app) => app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
            "media-src 'self' blob:; connect-src 'self'; worker-src 'self' blob:; frame-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'self'";
        h.XContentTypeOptions = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h.XFrameOptions = "SAMEORIGIN";
        h["Permissions-Policy"] = "camera=(self), microphone=(self), geolocation=()";
        await next();
    });
}

/// Periodic cleanup: expired sessions and their sockets.
sealed class Housekeeping(Sessions sessions, ShareKeys shareKeys, Hub hub, Db db, ILogger<Housekeeping> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var t = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await t.WaitForNextTickAsync(ct))
            {
                try
                {
                    sessions.Purge(AuthApi.InUse);
                    var paused = AuthApi.IsPaused(db);
                    var alive = db.Query("select hash from sessions", r => r.GetString(0)).ToHashSet();
                    alive.UnionWith(shareKeys.List().Select(k => ShareKeys.Owner(k.Node)));
                    hub.CloseWhere(h => paused || !alive.Contains(h));
                    AuthApi.CloseWhere(h => paused || !alive.Contains(h));
                    AuthApi.PurgeCaches(alive);
                }
                catch (Exception e) { log.LogWarning(e, "housekeeping"); } // an exception escaping a BackgroundService stops the whole host
            }
        }
        catch (OperationCanceledException) { }
    }
}
