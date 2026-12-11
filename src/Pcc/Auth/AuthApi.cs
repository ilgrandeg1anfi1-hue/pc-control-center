using System.Net;
using Pcc.Core;

namespace Pcc.Auth;

public static class AuthApi
{
    public const string Cookie = "pcc_session";
    static readonly string[] PublicPaths = ["/api/auth/state", "/api/auth/setup", "/api/auth/login"];

    public record SetupReq(string? Code, string? Password);
    public record LoginReq(string? Password, string? Code = null);
    public record ChangeReq(string? Current, string? Password);
    public record RevokeReq(string? Id, bool All = false);

    public static Session? Current(this HttpContext ctx) => ctx.Items["session"] as Session;

    /// Requests the service makes to itself (routines). The key lives only in this process's memory; accepted only from loopback
    /// without a proxy header, so it cannot come through `tailscale serve`.
    public static readonly string InternalKey = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    static readonly Session Internal = new("internal", 0, 0, long.MaxValue / 2); // always "confirmed"

    static bool IsInternal(HttpContext ctx) =>
        ctx.Request.Headers["X-PCC-Internal"].ToString() is { Length: > 0 } k
        && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(k), System.Text.Encoding.ASCII.GetBytes(InternalKey))
        && ctx.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip) && ctx.Request.Headers["X-Forwarded-For"].Count == 0;

    /// Behind `tailscale serve` every request comes from loopback; the proxy puts the real client in X-Forwarded-For.
    public static string ClientIp(HttpContext ctx)
    {
        var remote = ctx.Connection.RemoteIpAddress ?? IPAddress.Loopback;
        if (IPAddress.IsLoopback(remote) && ctx.Request.Headers["X-Forwarded-For"].ToString() is { Length: > 0 } xff)
            return xff.Split(',')[^1].Trim();
        return remote.ToString();
    }

    public static bool IsPaused(Db db) =>
        long.TryParse(db.Get("paused_until"), out var u) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() < u;

    /// Session gate + CSRF/Origin checks for /api and /ws.
    public static void UseGate(this WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var sessions = app.Services.GetRequiredService<Sessions>();
        var events = app.Services.GetRequiredService<Events>();
        var refused = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(); // one event per session and address, not one per request
        var whoisWarned = 0;
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path;
            if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/ws")) { await next(); return; }
            ctx.Response.Headers.CacheControl = "no-store";

            var origin = ctx.Request.Headers.Origin.ToString();
            if (origin.Length > 0 && (!Uri.TryCreate(origin, UriKind.Absolute, out var o) || !string.Equals(o.Authority, ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
            { ctx.Response.StatusCode = 403; return; }
            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && ctx.Request.Headers["X-PCC"] != "1")
            { ctx.Response.StatusCode = 403; return; }

            if (PublicPaths.Contains(path.Value, StringComparer.OrdinalIgnoreCase)) { await next(); return; }
            if (IsInternal(ctx)) { ctx.Items["session"] = Internal; await next(); return; } // routines also run while remote access is paused
            if (IsPaused(db)) { ctx.Response.StatusCode = 503; return; }
            var s = sessions.Validate(ctx.Request.Cookies[Cookie]);
            if (s is null) { ctx.Response.StatusCode = 401; return; }
            var ip = ClientIp(ctx);
            // Tailscale could not tell at sign-in (or the session is older than this check): bound to the first device that uses it
            if (s.Node is null && Nodes.Of(ip) is { } node) sessions.Bind(s.Hash, node);
            switch (Nodes.Matches(s.Node, ip))
            {
                case false:
                    if (refused.TryAdd(s.Hash + ip, 0)) events.Add("warn", "security", $"Session used from another device: access denied ({ip})");
                    ctx.Response.StatusCode = 401; return;
                case null when Interlocked.Exchange(ref whoisWarned, 1) == 0:
                    events.Add("warn", "security", "Tailscale did not identify a connected device: session accepted without the device check");
                    break;
            }
            ctx.Items["session"] = s;
            if (!ctx.WebSockets.IsWebSocketRequest) { await next(); return; }
            // a socket's request lasts as long as the socket; whoever handles it stops on RequestAborted, which CloseWhere sets off
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            ctx.RequestAborted = cts.Token;
            Sockets[cts] = (s.Hash, path.Value!);
            try { await next(); } finally { Sockets.TryRemove(cts, out _); }
        });
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<CancellationTokenSource, (string Hash, PathString Path)> Sockets = new();

    /// Sessions with the remote desktop, the webcam or the phone's devices open now: in use, though they send no HTTP request (Housekeeping keeps them).
    public static IEnumerable<string> OpenStreams => Sockets.Values
        .Where(s => s.Path.StartsWithSegments("/ws/d/stream") || s.Path.StartsWithSegments("/ws/u/webcam") || s.Path.StartsWithSegments("/ws/u/phone")).Select(s => s.Hash).Distinct().ToList();

    /// Logout, expiry, pause, revocation: ends the remote desktop, terminals and every other socket of those sessions, in the service as in the
    /// portable version. /ws is left to Hub.CloseWhere, which tells the page why.
    public static void CloseWhere(Func<string, bool> sessionHash)
    {
        foreach (var (cts, s) in Sockets)
            if (s.Path != "/ws" && sessionHash(s.Hash)) try { cts.Cancel(); } catch (ObjectDisposedException) { } // it ended meanwhile
    }

    /// Endpoint filter for sensitive actions: the password must have been re-entered in the last 5 minutes.
    public static TBuilder RequireConfirm<TBuilder>(this TBuilder b) where TBuilder : IEndpointConventionBuilder =>
        b.AddEndpointFilter(async (ic, next) =>
        {
            // in a helper the service already checked the session and tells us via a header (pipe reachable only by SYSTEM)
            if (ic.HttpContext.RequestServices.GetRequiredService<Options>().IsHelper)
                return ic.HttpContext.Request.Headers["X-PCC-Confirmed"] == "1" ? await next(ic) : Results.Json(new { error = "confirm" }, statusCode: 403);
            var s = ic.HttpContext.Current();
            var sessions = ic.HttpContext.RequestServices.GetRequiredService<Sessions>();
            return s is not null && sessions.IsConfirmed(s) ? await next(ic) : Results.Json(new { error = "confirm" }, statusCode: 403);
        });

    public static void Map(WebApplication app, string dataDir)
    {
        var db = app.Services.GetRequiredService<Db>();
        var sessions = app.Services.GetRequiredService<Sessions>();
        var limiter = app.Services.GetRequiredService<LoginLimiter>();
        var events = app.Services.GetRequiredService<Events>();
        var hub = app.Services.GetRequiredService<Hub>();
        var totp = app.Services.GetRequiredService<Totp>();
        var mode = app.Services.GetRequiredService<Mode>();
        var pending = new System.Collections.Concurrent.ConcurrentDictionary<string, byte[]>(); // 2FA being set up, per session

        app.MapGet("/api/auth/state", (HttpContext ctx) => new
        {
            setup = db.Get("password") is null,
            authenticated = sessions.Validate(ctx.Request.Cookies[Cookie]) is { } s && Nodes.Matches(s.Node, ClientIp(ctx)) != false,
            paused = IsPaused(db),
            mode = mode.Paused ? "paused" : "active",
            machine = Environment.MachineName,
        });

        // one password/code check at a time: parallel guesses would all pass the limiter before the first failure is counted
        var gate = new object();
        app.MapPost("/api/auth/setup", (SetupReq req, HttpContext ctx) =>
        {
          lock (gate) // also makes the single-use code single-use under concurrent requests
          {
            if (db.Get("password") is not null) return Results.Conflict(new { error = "Setup is already complete" });
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Codes.Check(dataDir, req.Code))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Too many wrong setup codes from {ip}");
                return Results.Json(new { error = "Invalid code" }, statusCode: 401);
            }
            if (Passwords.Problem(req.Password) is { } p) return Results.BadRequest(new { error = p });
            db.Set("password", Passwords.Hash(req.Password!));
            Codes.Clear(dataDir);
            limiter.Success(ip);
            events.Add("info", "security", "Initial setup completed");
            return SignIn(ctx, ip);
          }
        });

        app.MapPost("/api/auth/login", (LoginReq req, HttpContext ctx) =>
        {
            lock (gate) return Login(req, ctx);
        });
        IResult Login(LoginReq req, HttpContext ctx)
        {
            if (IsPaused(db)) return Results.Json(new { error = "Remote access blocked by the PC" }, statusCode: 503);
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Passwords.Verify(req.Password ?? "", db.Get("password")))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Sign-in temporarily blocked: too many attempts from {ip}");
                return Results.Json(new { error = "Wrong password" }, statusCode: 401);
            }
            if (totp.Enabled)
            {
                // the password is right: the second step asks for the code (wrong codes count as failed attempts)
                if (string.IsNullOrWhiteSpace(req.Code)) return Results.Json(new { error = "Enter the verification code", totp = true }, statusCode: 401);
                if (!totp.Verify(req.Code, out var recovery))
                {
                    if (limiter.Fail(ip)) events.Add("warn", "security", $"Sign-in temporarily blocked: too many wrong codes from {ip}");
                    return Results.Json(new { error = "Invalid verification code", totp = true }, statusCode: 401);
                }
                if (recovery) events.Add("warn", "security", $"Signed in with a recovery code from {ip}: {totp.RecoveryLeft} left");
            }
            limiter.Success(ip);
            events.Add("info", "security", $"Sign-in from {ip}");
            return SignIn(ctx, ip);
        }

        app.MapPost("/api/auth/logout", (HttpContext ctx) =>
        {
            if (ctx.Current() is { } s) { sessions.Delete(s.Hash); hub.CloseWhere(h => h == s.Hash); CloseWhere(h => h == s.Hash); }
            ctx.Response.Cookies.Delete(Cookie);
            return Results.Ok();
        });

        app.MapPost("/api/auth/confirm", (LoginReq req, HttpContext ctx) =>
        {
          lock (gate)
          {
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Passwords.Verify(req.Password ?? "", db.Get("password")))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Too many wrong confirmations from {ip}");
                return Results.Json(new { error = "Wrong password" }, statusCode: 401);
            }
            limiter.Success(ip);
            sessions.Confirm(ctx.Current()!.Hash);
            return Results.Ok();
          }
        });

        app.MapPost("/api/auth/password", (ChangeReq req, HttpContext ctx) =>
        {
          lock (gate) // a stolen session must not be able to guess the current password at full speed
          {
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Passwords.Verify(req.Current ?? "", db.Get("password")))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Too many wrong passwords from {ip}");
                return Results.Json(new { error = "Current password is wrong" }, statusCode: 401);
            }
            limiter.Success(ip);
            if (Passwords.Problem(req.Password) is { } p) return Results.BadRequest(new { error = p });
            db.Set("password", Passwords.Hash(req.Password!));
            var me = ctx.Current()!.Hash;
            sessions.DeleteAllExcept(me);
            hub.CloseWhere(h => h != me);
            CloseWhere(h => h != me);
            events.Add("info", "security", "Password changed; other sessions were signed out");
            return Results.Ok();
          }
        });

        app.MapGet("/api/auth/sessions", (HttpContext ctx) => sessions.List().Select(s => new
        {
            id = s.Id,
            current = s.Hash == ctx.Current()!.Hash,
            device = Sessions.Device(s.Ua),
            ip = s.Ip,
            created = s.Created * 1000,
            lastSeen = s.LastSeen * 1000,
            remote = HelperProxy.Streaming(s.Hash), // remote desktop or webcam open from that device
        }));
        app.MapPost("/api/auth/sessions/revoke", (RevokeReq req, HttpContext ctx) =>
        {
            var me = ctx.Current()!.Hash;
            var gone = sessions.List().Where(s => req.All ? s.Hash != me : s.Id == req.Id?.ToLowerInvariant()).ToList();
            if (gone.Count == 0) return req.All ? Results.Ok(new { revoked = 0 }) : Results.NotFound(new { error = "Session not found (it may have already expired)" });
            var hashes = gone.Select(s => s.Hash).ToHashSet();
            foreach (var h in hashes) sessions.Delete(h);
            hub.CloseWhere(hashes.Contains);
            CloseWhere(hashes.Contains);
            events.Add("warn", "security", req.All ? $"Signed out all other sessions ({gone.Count}) from {ClientIp(ctx)}"
                : $"Session {Sessions.Device(gone[0].Ua) ?? "unknown"} ({gone[0].Ip}) signed out from {ClientIp(ctx)}");
            return Results.Ok(new { revoked = gone.Count });
        }).RequireConfirm();

        app.MapGet("/api/auth/totp", () => new { enabled = totp.Enabled, recoveryLeft = totp.Enabled ? totp.RecoveryLeft : 0 });
        app.MapPost("/api/auth/totp/begin", (HttpContext ctx) =>
        {
            if (totp.Enabled) return Results.Conflict(new { error = "Two-step verification is already enabled" });
            var secret = Totp.NewSecret();
            pending[ctx.Current()!.Hash] = secret;
            return Results.Ok(new { secret = Totp.Base32(secret), uri = Totp.Uri(secret, Environment.MachineName) });
        }).RequireConfirm();
        app.MapPost("/api/auth/totp/enable", (LoginReq req, HttpContext ctx) =>
        {
            if (!pending.TryGetValue(ctx.Current()!.Hash, out var secret)) return Results.BadRequest(new { error = "Start the setup again" });
            if (Totp.Match(secret, req.Code, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) is null) return Results.BadRequest(new { error = "Invalid code: check the time on your phone and try again" });
            pending.TryRemove(ctx.Current()!.Hash, out _);
            var codes = totp.Enable(secret);
            events.Add("info", "security", "Two-step verification enabled");
            return Results.Ok(new { recovery = codes });
        }).RequireConfirm();
        // the code too, not only the password: whoever has the password alone must not be able to drop the second factor
        app.MapPost("/api/auth/totp/disable", (LoginReq req, HttpContext ctx) =>
        {
          lock (gate)
          {
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!totp.Enabled) return Results.Conflict(new { error = "Two-step verification is not enabled" });
            if (string.IsNullOrWhiteSpace(req.Code)) return Results.BadRequest(new { error = "Enter the verification code or a recovery code" });
            if (!totp.Verify(req.Code, out _))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Too many wrong codes from {ip}");
                return Results.Json(new { error = "Invalid verification code" }, statusCode: 401);
            }
            limiter.Success(ip);
            totp.Disable();
            events.Add("warn", "security", "Two-step verification disabled");
            return Results.Ok();
          }
        }).RequireConfirm();

        IResult? Locked(string ip) => limiter.RetryAfter(ip) is > 0 and var secs
            ? Results.Json(new { error = $"Too many attempts: try again in {secs} s", retryAfter = secs }, statusCode: 429)
            : null;

        IResult SignIn(HttpContext ctx, string ip)
        {
            // bound to the Tailscale device: a copied cookie does not work from another one (null from loopback or if whois fails)
            var token = sessions.Create(ip, ctx.Request.Headers.UserAgent, Nodes.Of(ip));
            // No Expires: a session cookie, gone when the browser closes. Secure works on http://127.0.0.1 too.
            ctx.Response.Cookies.Append(Cookie, token, new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/" });
            return Results.Ok();
        }
    }
}

/// One-time setup code shown on the PC, kept in the data dir (SYSTEM/Admins only in service mode).
public static class Codes
{
    static string PathOf(string dir) => System.IO.Path.Combine(dir, "setup-code.txt");

    public static string Ensure(string dir)
    {
        var p = PathOf(dir);
        if (File.Exists(p)) return File.ReadAllText(p).Trim();
        var code = Passwords.NewCode();
        File.WriteAllText(p, code);
        return code;
    }

    public static bool Check(string dir, string? code)
    {
        var p = PathOf(dir);
        if (code is null || !File.Exists(p)) return false;
        var expected = System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(p).Trim());
        var actual = System.Text.Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant().Replace("-", "").Replace(" ", ""));
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    public static void Clear(string dir) => File.Delete(PathOf(dir));
}
