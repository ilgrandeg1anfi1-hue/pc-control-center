using System.Diagnostics;
using System.IO.Pipes;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using Pcc.Auth;

namespace Pcc.Core;

/// A running helper process and the HTTP client that reaches its named pipe.
public sealed class HelperConn : IDisposable
{
    public required Process Process;
    public required string Pipe;
    public required uint Session;
    public required HttpClient Invoker;
    volatile bool _disposed;
    public bool Alive
    {
        get
        {
            if (_disposed) return false;
            try { return !Process.HasExited; }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException) { return false; }
        }
    }

    public static HelperConn Connect(Process p, string pipe, uint session)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                var s = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous,
                    System.Security.Principal.TokenImpersonationLevel.Identification); // the user helper may see who calls, never act as SYSTEM
                await s.ConnectAsync(5000, ct);
                // the pipe name is random, but make sure nobody else created it first
                if (Native.PipeServerPid(s) != p.Id) { s.Dispose(); throw new IOException("pipe server is not our helper"); }
                return s;
            },
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(10),
        };
        return new HelperConn { Process = p, Pipe = pipe, Session = session, Invoker = new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan } };
    }

    public void Dispose()
    {
        _disposed = true;
        Invoker.Dispose();
        try { if (!Process.HasExited) Process.Kill(true); } catch { }
        try { Process.Dispose(); } catch { }
    }
}

/// Service side: keeps the desktop helper (SYSTEM) and user helper (logged-on user) alive in the console session,
/// relays their hub messages, and syncs the tray.
public sealed class Helpers(Options o, Hub hub, Events events, Db db, Mode mode, ILogger<Helpers> log) : BackgroundService
{
    public HelperConn? User { get; private set; }
    public HelperConn? Desktop { get; private set; }
    /// The devices after the first on the remote desktop.
    public Desktops Desktops => field ??= new(() => Start("desktop", Native.WTSGetActiveConsoleSessionId()), log);
    readonly Dictionary<string, DateTime> _lastStart = [];
    DateTime _userStartedAt;
    long _desktopUsedTicks;
    int _userSyncFails;
    long? _pause; // the tray's answer about remote access, until it is saved: the tray says it only once
    readonly SemaphoreSlim _wake = new(0, 1);
    readonly Lock _desktopWaitGate = new();
    TaskCompletionSource<HelperConn?>? _desktopWaiter;
    CancellationTokenSource? _modeCts;

    internal const int MaxUserSyncFails = 6;
    internal static readonly TimeSpan DesktopIdleTimeout = TimeSpan.FromMinutes(2);
    internal static bool ShouldAlertExit(bool wanted, uint oldSession, uint activeSession, int exitCode) =>
        wanted && oldSession == activeSession && exitCode != unchecked((int)0x40010004) && exitCode != unchecked((int)0xC000013A);
    internal static bool ShouldKeepDesktopAlive(bool hasSession, long lastUsedTicks, DateTime utcNow, bool inUse, TimeSpan idleTimeout)
    {
        if (!hasSession) return false;
        if (inUse) return true;
        if (lastUsedTicks == 0) return false;
        return utcNow - new DateTime(lastUsedTicks, DateTimeKind.Utc) <= idleTimeout;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        mode.Changed += () => _ = ModeChanged(ct);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try { await Tick(ct); }
                catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "helper tick"); }
                // paused: nothing to poll for, whatever changes (mode, tray, a request for the desktop helper) calls Wake; the slow tick is
                // only for a helper that died or another user signing in
                await _wake.WaitAsync(TimeSpan.FromSeconds(mode.Paused ? 30 : 2), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } } // already due

    async Task ModeChanged(CancellationToken stop)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var prev = Interlocked.Exchange(ref _modeCts, cts);
        if (prev is not null) { try { prev.Cancel(); } catch { } prev.Dispose(); }
        var ct = cts.Token;
        try
        {
            if (mode.Paused)
            {
                Interlocked.Exchange(ref _desktopUsedTicks, 0); // the desktop helper goes now, unless somebody opens the remote desktop again
                await Kick(User, "pause", ct); // on the sign-in screen there is no user helper, the remote desktop is open all the same
                await Task.Delay(1500, ct); // the viewers' sockets close
            }
            Wake();
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { log.LogDebug(e, "mode change"); }
        catch (OperationCanceledException) { }
    }

    /// An incoming call: the PC rings and its window opens. from: null = answered or over.
    public async Task Ring(string? from)
    {
        if (User is not { Alive: true } user) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var _ = await user.Invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, "http://helper/api/u/tray/call") { Content = JsonContent.Create(new { from }) }, cts.Token);
        }
        catch (Exception e) when (e is HttpRequestException or ObjectDisposedException or OperationCanceledException) { log.LogDebug(e, "ring"); }
    }

    /// The helpers close their viewer with a "kicked" message, so the phone does not reconnect by itself.
    Task Kick(HelperConn? user, string by, CancellationToken ct) => Kick([(Desktop, "/api/d/remote/kick"), .. Desktops.Extras.Select(c => ((HelperConn?)c, "/api/d/remote/kick")),
        (user, "/api/u/webcam/kick"), (user, "/api/u/phone/kick")], by, ct);

    internal static async Task Kick(IEnumerable<(HelperConn?, string)> to, string by, CancellationToken ct)
    {
        foreach (var (conn, path) in to)
            if (conn is { Alive: true })
                try
                {
                    using var kickCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    kickCts.CancelAfter(TimeSpan.FromSeconds(3));
                    using var k = await conn.Invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"http://helper{path}?by={by}"), kickCts.Token);
                }
                catch (Exception e) when (e is HttpRequestException or ObjectDisposedException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { }
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        Interlocked.Exchange(ref _modeCts, null)?.Dispose();
        User?.Dispose();
        Desktop?.Dispose();
        foreach (var e in Desktops.Extras) e.Dispose();
    }

    async Task Tick(CancellationToken ct)
    {
        var session = Native.WTSGetActiveConsoleSessionId();
        // 100% on-demand: the desktop helper (~150 MB) starts on first /api/d/* or /ws/d/* request and stops after idle timeout.
        var keepDesktop = ShouldKeepDesktopAlive(session != Native.NoSession, Interlocked.Read(ref _desktopUsedTicks), DateTime.UtcNow, HelperProxy.InUse("/ws/d/"), DesktopIdleTimeout);
        lock (_desktopWaitGate)
        {
            if (_desktopWaiter is not null && session != Native.NoSession) keepDesktop = true;
        }
        Desktop = Ensure(Desktop, "desktop", keepDesktop, session, ct);
        Desktops.Only(session);
        if (!keepDesktop && Desktop is null) Interlocked.Exchange(ref _desktopUsedTicks, 0);
        if (Desktop is { Alive: true } aliveDesktop)
        {
            TaskCompletionSource<HelperConn?>? waiter;
            lock (_desktopWaitGate) { waiter = _desktopWaiter; _desktopWaiter = null; }
            waiter?.TrySetResult(aliveDesktop);
        }
        User = Ensure(User, "user", session != Native.NoSession && Native.HasUser(session), session, ct);
        if (User is { Alive: true }) await SyncTray(User, ct);
    }

    /// For /api/d and /ws/d: starts the desktop helper on demand and waits (up to 10 s) for its pipe to come up.
    public async Task<HelperConn?> DesktopOnDemand(CancellationToken ct)
    {
        Interlocked.Exchange(ref _desktopUsedTicks, DateTime.UtcNow.Ticks);
        Task<HelperConn?> waitTask;
        lock (_desktopWaitGate)
        {
            if (Desktop is { Alive: true } already) return already;
            _desktopWaiter ??= new TaskCompletionSource<HelperConn?>(TaskCreationOptions.RunContinuationsAsynchronously);
            waitTask = _desktopWaiter.Task;
        }
        Wake();
        try
        {
            return await waitTask.WaitAsync(TimeSpan.FromSeconds(10), ct);
        }
        catch (TimeoutException) { return Desktop; }
    }

    HelperConn? Ensure(HelperConn? cur, string kind, bool wanted, uint session, CancellationToken ct)
    {
        if (cur is not null && (!wanted || !cur.Alive || cur.Session != session))
        {
            if (!cur.Alive)
            {
                int code = 0;
                try { code = cur.Process.ExitCode; } catch { }
                if (ShouldAlertExit(wanted, cur.Session, session, code))
                {
                    log.LogWarning("{kind} helper exited ({code})", kind, code);
                    events.Add("warn", "system", $"The helper process \"{kind}\" exited and was restarted");
                }
                else log.LogInformation("{kind} helper exited during session change ({code})", kind, code);
            }
            cur.Dispose();
            cur = null;
            if (kind == "user") _userSyncFails = 0;
        }
        if (cur is not null || !wanted) return cur;
        // crash-loop guard
        if (_lastStart.TryGetValue(kind, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(10)) return null;
        _lastStart[kind] = DateTime.UtcNow;

        var conn = Start(kind, session);
        if (kind == "user") { _userStartedAt = DateTime.UtcNow; _userSyncFails = 0; }
        _ = Relay(conn, kind == "user", ct);
        return conn;
    }

    HelperConn Start(string kind, uint session)
    {
        var pipe = $"pcc-{kind}-{session}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";
        var cmd = $"\"{Environment.ProcessPath}\" {kind} --pipe {pipe} --port {o.Port} --service-pid {Environment.ProcessId}";
        var p = kind == "user" ? Native.StartAsUser(session, cmd) : Native.StartAsSystem(session, cmd);
        log.LogInformation("{kind} helper started pid {pid} session {s}", kind, p.Id, session);
        return HelperConn.Connect(p, pipe, session);
    }

    internal const int MaxRelayed = 4 << 20;
    static readonly HashSet<string> AllowedUserRelayTypes = new(StringComparer.Ordinal) { "media", "context", "audio", "job", "agent", "term", "ask-camera" };

    /// Forwards the helper's hub messages; "__event" ones are persisted as notifications.
    async Task Relay(HelperConn conn, bool fromUserHelper, CancellationToken ct)
    {
        for (var attempt = 0; conn.Alive && !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                using var ws = new ClientWebSocket();
                await ws.ConnectAsync(new Uri("ws://helper/ws/hub"), conn.Invoker, ct);
                attempt = 0;
                var buf = new byte[64 * 1024];
                using var ms = new MemoryStream();
                var skip = false; // the rest of an oversized message
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, ct);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    // the user helper runs as the signed-in user, who could make it send without end: SYSTEM's memory is capped
                    if (ms.Length + r.Count > MaxRelayed) { ms.SetLength(0); skip = !r.EndOfMessage; continue; }
                    if (skip) { skip = !r.EndOfMessage; continue; }
                    ms.Write(buf, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    var bytes = ms.ToArray();
                    ms.SetLength(0);
                    using var doc = JsonDocument.Parse(bytes);
                    var type = doc.RootElement.GetProperty("type").GetString();
                    if (type == "__tray") Wake(); // the user chose something in the tray menu
                    else if (type == "__event")
                    {
                        var d = doc.RootElement.GetProperty("data");
                        var level = d.GetProperty("level").GetString() is "warn" ? "warn" : "info";
                        var kind = d.GetProperty("kind").GetString() ?? "system";
                        var message = d.GetProperty("message").GetString() ?? "";
                        var parts = d.GetProperty("parts").Deserialize<string[]>();
                        if (fromUserHelper)
                        {
                            if (kind.Equals("security", StringComparison.OrdinalIgnoreCase)) continue;
                            if (kind.Length > 32) kind = kind[..32];
                            if (message.Length > 512) message = message[..512];
                            if (parts is { Length: 0 or > 10 } || parts?.Any(p => p is not { Length: <= 512 }) == true) parts = null;
                        }
                        events.Add(level, kind, new EventText(message, parts), notify: d.GetProperty("notify").GetBoolean());
                    }
                    else if (!fromUserHelper || (type is not null && AllowedUserRelayTypes.Contains(type)))
                        hub.BroadcastRaw(bytes);
                }
            }
            catch when (!ct.IsCancellationRequested) { }
            await Task.Delay(Math.Min(5000, 200 * (attempt + 1)), ct).ContinueWith(_ => { });
        }
    }

    record TrayMode(string Mode, int? Minutes);
    record TrayReply(long? Pause, bool Disconnect, TrayMode? Mode);

    async Task SyncTray(HelperConn user, CancellationToken stop)
    {
        // the pipe client has no timeout (streams go through it): a hung user helper must not freeze Tick and the helper restarts
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = cts.Token;
        try
        {
            var code = db.Get("password") is null && File.Exists(Path.Combine(o.DataDir, "setup-code.txt")) && Native.SessionIsAdmin(user.Session) ? Codes.Ensure(o.DataDir) : null;
            long.TryParse(db.Get("paused_until"), out var paused);
            using var req = new HttpRequestMessage(HttpMethod.Post, "http://helper/api/u/tray/sync")
            { Content = JsonContent.Create(new { setupCode = code, pausedUntil = paused, port = o.Port, remote = HelperProxy.Viewer("/ws/d/stream"), webcam = HelperProxy.Viewer("/ws/u/webcam"), phone = HelperProxy.Viewer("/ws/u/phone"), mode = mode.Paused ? "paused" : "active", until = mode.Until, viewers = hub.HasClients }) };
            using var res = await user.Invoker.SendAsync(req, ct);
            res.EnsureSuccessStatusCode();
            _userSyncFails = 0;
            var reply = await res.Content.ReadFromJsonAsync<TrayReply>(Hub.Json, ct);
            _pause = reply?.Pause ?? _pause;
            if (reply?.Disconnect == true)
            {
                await Kick(user, "pc", ct);
                events.Add("info", "remote", "Remote session closed by the PC");
            }
            if (reply?.Mode is { } m) { if (m.Mode == "paused") mode.Pause(m.Minutes); else mode.Resume(); }
            if (_pause is { } until)
            {
                AuthApi.SetPaused(db, until);
                _pause = null;
                if (until > DateTimeOffset.UtcNow.ToUnixTimeSeconds()) { hub.CloseWhere(_ => true); AuthApi.CloseWhere(_ => true); events.Add("info", "security", "Remote access blocked by the PC"); }
                else events.Add("info", "security", "Remote access unblocked by the PC");
            }
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            log.LogDebug(e, "tray sync");
            // Recycle a hung user helper after startup grace + consecutive sync timeouts/failures.
            if (DateTime.UtcNow - _userStartedAt > TimeSpan.FromSeconds(15) && ++_userSyncFails >= MaxUserSyncFails && ReferenceEquals(User, user))
            {
                log.LogWarning("user helper unresponsive after {n} sync failures: restarting", _userSyncFails);
                events.Add("warn", "system", "The helper process \"user\" stopped responding and was restarted");
                _userSyncFails = 0;
                User = null;
                user.Dispose();
                Wake();
            }
        }
    }
}

/// Reverse proxy from the authenticated front (service) to a helper's pipe. Only in service mode.
public static class HelperProxy
{
    // Strict allowlist of response headers forwarded from helpers so a compromised Medium-integrity user helper
    // cannot inject Set-Cookie or overwrite the service's security headers (CSP, X-Content-Type-Options, X-Frame-Options).
    static readonly HashSet<string> CopyResponse = new(StringComparer.OrdinalIgnoreCase)
        { "Content-Type", "Content-Length", "Content-Disposition", "Content-Range", "Accept-Ranges", "ETag", "Last-Modified", "Cache-Control" };
    static readonly string[] CopyRequest = ["Range", "If-None-Match", "If-Modified-Since", "Accept", "Content-Type", "Content-Length", "Content-Disposition"];

    public static void Map(WebApplication app)
    {
        var helpers = app.Services.GetRequiredService<Helpers>();
        var sessions = app.Services.GetRequiredService<Sessions>();
        foreach (var (prefix, pick, missing) in new (string, Func<CancellationToken, Task<HelperConn?>>, string)[]
        {
            ("u", _ => Task.FromResult(helpers.User), "No user is signed in to the PC: sign in to Windows (also through remote desktop) to use this feature."),
            ("d", helpers.DesktopOnDemand, "Remote desktop is not ready yet. Try again in a few seconds."),
        })
        {
            app.Map($"/api/{prefix}/{{**rest}}", async ctx => await Forward(ctx, await pick(ctx.RequestAborted), missing, sessions));
            app.Map($"/ws/{prefix}/{{**rest}}", async ctx => await ForwardSocket(ctx, await pick(ctx.RequestAborted), missing, helpers.Wake));
        }
        // Internal service↔helper endpoints only: never reachable through the public proxy
        app.Map("/api/u/tray/{**rest}", () => Results.NotFound());
        app.Map("/api/d/remote/kick", () => Results.NotFound());
        app.Map("/api/u/webcam/kick", () => Results.NotFound());
        app.Map("/api/u/phone/kick", () => Results.NotFound());
        // a signed-out session's terminals close in the user helper, where they run
        AuthApi.SessionsEnded += ids => _ = Task.Run(async () =>
        {
            if (helpers.User is not { Alive: true } user) return;
            foreach (var id in ids)
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, "http://helper/api/u/term/ended");
                    req.Headers.Add("X-PCC-Session", id);
                    using var _ = await user.Invoker.SendAsync(req);
                }
                catch (Exception e) when (e is HttpRequestException or ObjectDisposedException or OperationCanceledException) { }
        });
    }

    /// The helper's address for a path, exactly as the service read it. A segment sent as %252e%252e arrives here as the text "%2e%2e": copied
    /// into a Uri it would become "..", and the request would reach a route that the checks on this side (scopes, internal routes) never saw.
    internal static Uri Target(string scheme, PathString path, QueryString query) =>
        new($"{scheme}://helper{string.Join('/', (path.Value ?? "").Split('/').Select(Uri.EscapeDataString))}{query}");

    static async Task Forward(HttpContext ctx, HelperConn? conn, string missing, Sessions sessions)
    {
        if (conn is not { Alive: true }) { await Results.Json(new { error = missing }, statusCode: 503).ExecuteAsync(ctx); return; }
        using var req = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), Target("http", ctx.Request.Path, ctx.Request.QueryString));
        if (ctx.Request.ContentLength > 0 || ctx.Request.Headers.TransferEncoding.Count > 0
            || HttpMethods.IsPost(ctx.Request.Method) || HttpMethods.IsPut(ctx.Request.Method) || HttpMethods.IsPatch(ctx.Request.Method))
            req.Content = new StreamContent(ctx.Request.Body);
        foreach (var h in CopyRequest)
            if (ctx.Request.Headers.TryGetValue(h, out var v) && !req.Headers.TryAddWithoutValidation(h, (IEnumerable<string>)v!))
                req.Content?.Headers.TryAddWithoutValidation(h, (IEnumerable<string>)v!);
        var s = ctx.Current();
        req.Headers.Add("X-PCC-Confirmed", s is not null && sessions.IsConfirmed(s) ? "1" : "0");
        req.Headers.Add("X-PCC-Client", AuthApi.ClientIp(ctx));
        req.Headers.Add("X-PCC-Control", AuthApi.MayControl(ctx) ? "1" : "0");
        if (s is not null) req.Headers.Add("X-PCC-Session", AuthApi.Owner(s.Hash));
        try
        {
            using var res = await conn.Invoker.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
            ctx.Response.StatusCode = (int)res.StatusCode;
            foreach (var h in res.Headers.Concat(res.Content.Headers))
                if (CopyResponse.Contains(h.Key)) ctx.Response.Headers[h.Key] = h.Value.ToArray();
            // PDF is exempt as in FilesApi: the browser's viewer does not open in a sandbox
            if (ctx.Request.Path.StartsWithSegments("/api/u/files/raw", StringComparison.OrdinalIgnoreCase) && ctx.Response.ContentType != "application/pdf")
                ctx.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'; img-src 'self' data:; media-src 'self'; style-src 'unsafe-inline'";
            await res.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        }
        // ObjectDisposedException: the idle desktop helper was stopped by Tick while this request held its connection
        catch (Exception e) when (e is HttpRequestException or ObjectDisposedException && !ctx.Response.HasStarted)
        {
            await Results.Json(new { error = missing }, statusCode: 503).ExecuteAsync(ctx);
        }
        catch (OperationCanceledException) { }
    }

    // who is using what, for the tray and the list of sessions
    static readonly System.Collections.Concurrent.ConcurrentDictionary<CancellationTokenSource, (string Hash, string Path, string Client)> Sockets = new();


    /// Addresses of the devices using this socket path now (remote desktop, webcam), or null. Shown by the tray on the PC.
    public static string? Viewer(string path) => string.Join(", ", Sockets.Values.Where(s => s.Path.TrimEnd('/').Equals(path, StringComparison.OrdinalIgnoreCase)).Select(s => s.Client).Distinct().Order()) is { Length: > 0 } all ? all : null;

    public static bool InUse(string pathPrefix) => Sockets.Values.Any(s => s.Path.StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase));
    /// The session has the remote desktop, the webcam or the phone's devices open right now.
    public static bool Streaming(string sessionHash) => Sockets.Values.Any(s => s.Hash == sessionHash &&
        (s.Path.StartsWith("/ws/d/", StringComparison.OrdinalIgnoreCase) || s.Path.StartsWith("/ws/u/webcam", StringComparison.OrdinalIgnoreCase) || s.Path.StartsWith("/ws/u/phone", StringComparison.OrdinalIgnoreCase)));


    /// wake: an early helper tick, so the tray tells at once who is watching, also while paused.
    internal static async Task ForwardSocket(HttpContext ctx, HelperConn? conn, string missing, Action wake)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        if (conn is not { Alive: true }) { await Results.Json(new { error = missing }, statusCode: 503).ExecuteAsync(ctx); return; }
        using var upstream = new ClientWebSocket();
        upstream.Options.SetRequestHeader("X-PCC-Client", AuthApi.ClientIp(ctx));
        // who is attaching (a terminal answers only the session that owns it)
        if (ctx.Current() is { } s) upstream.Options.SetRequestHeader("X-PCC-Session", AuthApi.Owner(s.Hash));
        upstream.Options.CollectHttpResponseDetails = true; // a refusal by the helper (a terminal of another session: 403) is passed on, not turned into 502
        try { await upstream.ConnectAsync(Target("ws", ctx.Request.Path, ctx.Request.QueryString), conn.Invoker, ctx.RequestAborted); }
        catch { ctx.Response.StatusCode = upstream.HttpStatusCode is var c && (int)c is >= 400 and < 500 ? (int)c : 502; return; }
        using var client = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        Sockets[cts] = (ctx.Current()?.Hash ?? "", ctx.Request.Path.Value ?? "", AuthApi.ClientIp(ctx));
        wake();
        try
        {
            var a = Pump(client, upstream, cts.Token);
            var b = Pump(upstream, client, cts.Token);
            await Task.WhenAny(a, b);
            // the helper closed: wait for the page's close reply. Cancelling its receive resets the connection, and the last message ("kicked") is lost
            if (client.State == WebSocketState.CloseSent) await Task.WhenAny(a, Task.Delay(1000, cts.Token));
            cts.Cancel();
            await Task.WhenAny(Task.WhenAll(a, b), Task.Delay(1000)); // let the peer pump unwind before disposing sockets/cts
        }
        finally { Sockets.TryRemove(cts, out _); wake(); }
    }

    public static async Task Pump(WebSocket from, WebSocket to, CancellationToken ct)
    {
        var buf = new byte[256 * 1024];
        try
        {
            while (from.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                var r = await from.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) { await to.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct); break; }
                if (to.State == WebSocketState.Open) await to.SendAsync(buf.AsMemory(0, r.Count), r.MessageType, r.EndOfMessage, ct); // otherwise only read on, up to the close reply
            }
        }
        catch { }
    }
}
