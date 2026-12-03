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
    public bool Alive => !Process.HasExited;

    public static HelperConn Connect(Process p, string pipe, uint session)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                var s = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
                await s.ConnectAsync(5000, ct);
                // the pipe name is random, but make sure nobody else created it first
                if (Native.PipeServerPid(s) != p.Id) { s.Dispose(); throw new IOException("pipe server is not our helper"); }
                return s;
            },
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        };
        return new HelperConn { Process = p, Pipe = pipe, Session = session, Invoker = new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan } };
    }

    public void Dispose()
    {
        Invoker.Dispose();
        try { if (!Process.HasExited) Process.Kill(true); } catch { }
    }
}

/// Service side: keeps the desktop helper (SYSTEM) and user helper (logged-on user) alive in the console session,
/// relays their hub messages, and syncs the tray.
public sealed class Helpers(Options o, Hub hub, Events events, Db db, ILogger<Helpers> log) : BackgroundService
{
    public HelperConn? User { get; private set; }
    public HelperConn? Desktop { get; private set; }
    readonly Dictionary<string, DateTime> _lastStart = [];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var t = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            try { await Tick(ct); }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "helper tick"); }
        } while (await t.WaitForNextTickAsync(ct));
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        User?.Dispose();
        Desktop?.Dispose();
    }

    async Task Tick(CancellationToken ct)
    {
        var session = Native.WTSGetActiveConsoleSessionId();
        Desktop = Ensure(Desktop, "desktop", session != Native.NoSession, session, ct);
        User = Ensure(User, "user", session != Native.NoSession && Native.HasUser(session), session, ct);
        if (User is { Alive: true }) await SyncTray(User, ct);
    }

    HelperConn? Ensure(HelperConn? cur, string kind, bool wanted, uint session, CancellationToken ct)
    {
        if (cur is not null && (!wanted || !cur.Alive || cur.Session != session))
        {
            if (!cur.Alive) { log.LogWarning("{kind} helper exited ({code})", kind, cur.Process.ExitCode); events.Add("warn", "system", $"Il processo di supporto \"{kind}\" si è chiuso ed è stato riavviato"); }
            cur.Dispose();
            cur = null;
        }
        if (cur is not null || !wanted) return cur;
        // crash-loop guard
        if (_lastStart.TryGetValue(kind, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(10)) return null;
        _lastStart[kind] = DateTime.UtcNow;

        var pipe = $"pcc-{kind}-{session}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";
        var cmd = $"\"{Environment.ProcessPath}\" {kind} --pipe {pipe} --port {o.Port}";
        var p = kind == "user" ? Native.StartAsUser(session, cmd) : Native.StartAsSystem(session, cmd);
        log.LogInformation("{kind} helper started pid {pid} session {s}", kind, p.Id, session);
        var conn = HelperConn.Connect(p, pipe, session);
        _ = Relay(conn, ct);
        return conn;
    }

    /// Forwards the helper's hub messages; "__event" ones are persisted as notifications.
    async Task Relay(HelperConn conn, CancellationToken ct)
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
                while (ws.State == WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, ct);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    ms.Write(buf, 0, r.Count);
                    if (!r.EndOfMessage) continue;
                    var bytes = ms.ToArray();
                    ms.SetLength(0);
                    using var doc = JsonDocument.Parse(bytes);
                    if (doc.RootElement.GetProperty("type").GetString() == "__event")
                    {
                        var d = doc.RootElement.GetProperty("data");
                        events.Add(d.GetProperty("level").GetString()!, d.GetProperty("kind").GetString()!, d.GetProperty("message").GetString()!);
                    }
                    else hub.BroadcastRaw(bytes);
                }
            }
            catch when (!ct.IsCancellationRequested) { }
            await Task.Delay(Math.Min(5000, 200 * (attempt + 1)), ct).ContinueWith(_ => { });
        }
    }

    record TrayReply(long? Pause, bool Disconnect);

    async Task SyncTray(HelperConn user, CancellationToken ct)
    {
        try
        {
            var code = db.Get("password") is null && File.Exists(Path.Combine(o.DataDir, "setup-code.txt")) ? Codes.Ensure(o.DataDir) : null;
            long.TryParse(db.Get("paused_until"), out var paused);
            using var req = new HttpRequestMessage(HttpMethod.Post, "http://helper/api/u/tray/sync")
            { Content = JsonContent.Create(new { setupCode = code, pausedUntil = paused, port = o.Port, remote = HelperProxy.Viewer("/ws/d/stream"), webcam = HelperProxy.Viewer("/ws/u/webcam") }) };
            using var res = await user.Invoker.SendAsync(req, ct);
            var reply = await res.Content.ReadFromJsonAsync<TrayReply>(Hub.Json, ct);
            if (reply?.Disconnect == true)
            {
                // the helpers close their viewer with a "kicked" message, so the phone does not reconnect by itself
                foreach (var (conn, path) in new[] { (Desktop, "/api/d/remote/kick"), (user, "/api/u/webcam/kick") })
                    if (conn is { Alive: true }) try { using var k = await conn.Invoker.SendAsync(new HttpRequestMessage(HttpMethod.Post, "http://helper" + path), ct); } catch (HttpRequestException) { }
                events.Add("info", "remote", "Sessione remota chiusa dal PC");
            }
            if (reply?.Pause is { } until)
            {
                db.Set("paused_until", until.ToString());
                if (until > DateTimeOffset.UtcNow.ToUnixTimeSeconds()) { hub.CloseWhere(_ => true); HelperProxy.CloseWhere(_ => true); events.Add("info", "security", "Accesso remoto messo in pausa dal PC"); }
                else events.Add("info", "security", "Accesso remoto riattivato dal PC");
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { log.LogDebug(e, "tray sync"); }
    }
}

/// Reverse proxy from the authenticated front (service) to a helper's pipe. Only in service mode.
public static class HelperProxy
{
    static readonly string[] SkipResponse = ["Transfer-Encoding", "Connection", "Keep-Alive"];
    static readonly string[] CopyRequest = ["Range", "If-None-Match", "If-Modified-Since", "Accept", "Content-Type", "Content-Length", "Content-Disposition"];

    public static void Map(WebApplication app)
    {
        var helpers = app.Services.GetRequiredService<Helpers>();
        var sessions = app.Services.GetRequiredService<Sessions>();
        foreach (var (prefix, pick, missing) in new (string, Func<HelperConn?>, string)[]
        {
            ("u", () => helpers.User, "Nessun utente connesso al PC: accedi a Windows (anche dal desktop remoto) per usare questa funzione."),
            ("d", () => helpers.Desktop, "Il desktop remoto non è ancora pronto. Riprova tra qualche secondo."),
        })
        {
            app.Map($"/api/{prefix}/{{**rest}}", ctx => Forward(ctx, pick(), missing, sessions));
            app.Map($"/ws/{prefix}/{{**rest}}", ctx => ForwardSocket(ctx, pick(), missing));
        }
    }

    static async Task Forward(HttpContext ctx, HelperConn? conn, string missing, Sessions sessions)
    {
        if (conn is not { Alive: true }) { await Results.Json(new { error = missing }, statusCode: 503).ExecuteAsync(ctx); return; }
        var req = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), "http://helper" + ctx.Request.Path + ctx.Request.QueryString);
        if (ctx.Request.ContentLength > 0 || ctx.Request.Headers.TransferEncoding.Count > 0) req.Content = new StreamContent(ctx.Request.Body);
        foreach (var h in CopyRequest)
            if (ctx.Request.Headers.TryGetValue(h, out var v) && !req.Headers.TryAddWithoutValidation(h, (IEnumerable<string>)v!))
                req.Content?.Headers.TryAddWithoutValidation(h, (IEnumerable<string>)v!);
        var s = ctx.Current();
        req.Headers.Add("X-PCC-Confirmed", s is not null && sessions.IsConfirmed(s) ? "1" : "0");
        req.Headers.Add("X-PCC-Client", AuthApi.ClientIp(ctx));
        try
        {
            using var res = await conn.Invoker.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
            ctx.Response.StatusCode = (int)res.StatusCode;
            foreach (var h in res.Headers.Concat(res.Content.Headers))
                if (!SkipResponse.Contains(h.Key, StringComparer.OrdinalIgnoreCase)) ctx.Response.Headers[h.Key] = h.Value.ToArray();
            await res.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        }
        catch (HttpRequestException) when (!ctx.Response.HasStarted)
        {
            await Results.Json(new { error = missing }, statusCode: 503).ExecuteAsync(ctx);
        }
        catch (OperationCanceledException) { }
    }

    // proxied sockets by session hash, so logout/expiry/pause also ends remote desktop streams
    static readonly System.Collections.Concurrent.ConcurrentDictionary<CancellationTokenSource, (string Hash, string Path, string Client)> Sockets = new();

    public static void CloseWhere(Func<string, bool> sessionHash)
    {
        foreach (var (cts, s) in Sockets) if (sessionHash(s.Hash)) cts.Cancel();
    }

    /// Address of a device currently using this socket path (remote desktop, webcam), or null. Shown by the tray on the PC.
    public static string? Viewer(string path) => Sockets.Values.Where(s => s.Path == path).Select(s => s.Client).FirstOrDefault();


    static async Task ForwardSocket(HttpContext ctx, HelperConn? conn, string missing)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        if (conn is not { Alive: true }) { await Results.Json(new { error = missing }, statusCode: 503).ExecuteAsync(ctx); return; }
        using var upstream = new ClientWebSocket();
        upstream.Options.SetRequestHeader("X-PCC-Client", AuthApi.ClientIp(ctx));
        try { await upstream.ConnectAsync(new Uri("ws://helper" + ctx.Request.Path + ctx.Request.QueryString), conn.Invoker, ctx.RequestAborted); }
        catch { ctx.Response.StatusCode = 502; return; }
        using var client = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        Sockets[cts] = (ctx.Current()?.Hash ?? "", ctx.Request.Path.Value ?? "", AuthApi.ClientIp(ctx));
        try
        {
            var a = Pump(client, upstream, cts.Token);
            var b = Pump(upstream, client, cts.Token);
            await Task.WhenAny(a, b);
            cts.Cancel();
        }
        finally { Sockets.TryRemove(cts, out _); }
    }

    public static async Task Pump(WebSocket from, WebSocket to, CancellationToken ct)
    {
        var buf = new byte[256 * 1024];
        try
        {
            while (from.State == WebSocketState.Open && to.State == WebSocketState.Open)
            {
                var r = await from.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) { await to.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct); break; }
                await to.SendAsync(buf.AsMemory(0, r.Count), r.MessageType, r.EndOfMessage, ct);
            }
        }
        catch { }
    }
}
