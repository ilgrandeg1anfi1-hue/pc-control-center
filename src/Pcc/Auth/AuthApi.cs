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
                    if (refused.TryAdd(s.Hash + ip, 0)) events.Add("warn", "security", $"Sessione usata da un altro dispositivo: accesso negato ({ip})");
                    ctx.Response.StatusCode = 401; return;
                case null when Interlocked.Exchange(ref whoisWarned, 1) == 0:
                    events.Add("warn", "security", "Tailscale non ha identificato un dispositivo collegato: sessione accettata senza il controllo del dispositivo");
                    break;
            }
            ctx.Items["session"] = s;
            if (!ctx.WebSockets.IsWebSocketRequest || !(path.StartsWithSegments("/ws/d/stream") || path.StartsWithSegments("/ws/u/webcam") || path.StartsWithSegments("/ws/u/phone"))) { await next(); return; }
            Streams[ctx] = s.Hash; // a socket's request lasts as long as the socket
            try { await next(); } finally { Streams.TryRemove(ctx, out _); }
        });
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<HttpContext, string> Streams = new();
    /// Sessions with the remote desktop, the webcam or the phone's devices open now: in use, though they send no HTTP request (Housekeeping keeps them).
    public static IEnumerable<string> OpenStreams => Streams.Values.Distinct().ToList();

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
            if (db.Get("password") is not null) return Results.Conflict(new { error = "Configurazione già completata" });
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Codes.Check(dataDir, req.Code))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Troppi codici di setup errati da {ip}");
                return Results.Json(new { error = "Codice non valido" }, statusCode: 401);
            }
            if (Passwords.Problem(req.Password) is { } p) return Results.BadRequest(new { error = p });
            db.Set("password", Passwords.Hash(req.Password!));
            Codes.Clear(dataDir);
            limiter.Success(ip);
            events.Add("info", "security", "Configurazione iniziale completata");
            return SignIn(ctx, ip);
          }
        });

        app.MapPost("/api/auth/login", (LoginReq req, HttpContext ctx) =>
        {
            lock (gate) return Login(req, ctx);
        });
        IResult Login(LoginReq req, HttpContext ctx)
        {
            if (IsPaused(db)) return Results.Json(new { error = "Accesso remoto bloccato dal PC" }, statusCode: 503);
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Passwords.Verify(req.Password ?? "", db.Get("password")))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Accesso bloccato temporaneamente: troppi tentativi da {ip}");
                return Results.Json(new { error = "Password errata" }, statusCode: 401);
            }
            if (totp.Enabled)
            {
                // the password is right: the second step asks for the code (wrong codes count as failed attempts)
                if (string.IsNullOrWhiteSpace(req.Code)) return Results.Json(new { error = "Inserisci il codice di verifica", totp = true }, statusCode: 401);
                if (!totp.Verify(req.Code, out var recovery))
                {
                    if (limiter.Fail(ip)) events.Add("warn", "security", $"Accesso bloccato temporaneamente: troppi codici errati da {ip}");
                    return Results.Json(new { error = "Codice di verifica non valido", totp = true }, statusCode: 401);
                }
                if (recovery) events.Add("warn", "security", $"Accesso con un codice di recupero da {ip}: ne restano {totp.RecoveryLeft}");
            }
            limiter.Success(ip);
            events.Add("info", "security", $"Accesso da {ip}");
            return SignIn(ctx, ip);
        }

        app.MapPost("/api/auth/logout", (HttpContext ctx) =>
        {
            if (ctx.Current() is { } s) { sessions.Delete(s.Hash); hub.CloseWhere(h => h == s.Hash); HelperProxy.CloseWhere(h => h == s.Hash); }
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
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Troppe conferme errate da {ip}");
                return Results.Json(new { error = "Password errata" }, statusCode: 401);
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
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Troppe password errate da {ip}");
                return Results.Json(new { error = "Password attuale errata" }, statusCode: 401);
            }
            limiter.Success(ip);
            if (Passwords.Problem(req.Password) is { } p) return Results.BadRequest(new { error = p });
            db.Set("password", Passwords.Hash(req.Password!));
            var me = ctx.Current()!.Hash;
            sessions.DeleteAllExcept(me);
            hub.CloseWhere(h => h != me);
            HelperProxy.CloseWhere(h => h != me);
            events.Add("info", "security", "Password cambiata; le altre sessioni sono state chiuse");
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
            if (gone.Count == 0) return req.All ? Results.Ok(new { revoked = 0 }) : Results.NotFound(new { error = "Sessione non trovata (forse è già scaduta)" });
            var hashes = gone.Select(s => s.Hash).ToHashSet();
            foreach (var h in hashes) sessions.Delete(h);
            hub.CloseWhere(hashes.Contains);
            HelperProxy.CloseWhere(hashes.Contains);
            events.Add("warn", "security", req.All ? $"Chiuse tutte le altre sessioni ({gone.Count}) da {ClientIp(ctx)}"
                : $"Sessione {Sessions.Device(gone[0].Ua) ?? "sconosciuta"} ({gone[0].Ip}) chiusa da {ClientIp(ctx)}");
            return Results.Ok(new { revoked = gone.Count });
        }).RequireConfirm();

        app.MapGet("/api/auth/totp", () => new { enabled = totp.Enabled, recoveryLeft = totp.Enabled ? totp.RecoveryLeft : 0 });
        app.MapPost("/api/auth/totp/begin", (HttpContext ctx) =>
        {
            if (totp.Enabled) return Results.Conflict(new { error = "La verifica in due passaggi è già attiva" });
            var secret = Totp.NewSecret();
            pending[ctx.Current()!.Hash] = secret;
            return Results.Ok(new { secret = Totp.Base32(secret), uri = Totp.Uri(secret, Environment.MachineName) });
        }).RequireConfirm();
        app.MapPost("/api/auth/totp/enable", (LoginReq req, HttpContext ctx) =>
        {
            if (!pending.TryGetValue(ctx.Current()!.Hash, out var secret)) return Results.BadRequest(new { error = "Ricomincia la configurazione" });
            if (Totp.Match(secret, req.Code, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) is null) return Results.BadRequest(new { error = "Codice non valido: controlla l'ora del telefono e riprova" });
            pending.TryRemove(ctx.Current()!.Hash, out _);
            var codes = totp.Enable(secret);
            events.Add("info", "security", "Verifica in due passaggi attivata");
            return Results.Ok(new { recovery = codes });
        }).RequireConfirm();
        // the code too, not only the password: whoever has the password alone must not be able to drop the second factor
        app.MapPost("/api/auth/totp/disable", (LoginReq req, HttpContext ctx) =>
        {
          lock (gate)
          {
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!totp.Enabled) return Results.Conflict(new { error = "La verifica in due passaggi non è attiva" });
            if (string.IsNullOrWhiteSpace(req.Code)) return Results.BadRequest(new { error = "Inserisci il codice di verifica o un codice di recupero" });
            if (!totp.Verify(req.Code, out _))
            {
                if (limiter.Fail(ip)) events.Add("warn", "security", $"Troppi codici errati da {ip}");
                return Results.Json(new { error = "Codice di verifica non valido" }, statusCode: 401);
            }
            limiter.Success(ip);
            totp.Disable();
            events.Add("warn", "security", "Verifica in due passaggi disattivata");
            return Results.Ok();
          }
        }).RequireConfirm();

        IResult? Locked(string ip) => limiter.RetryAfter(ip) is > 0 and var secs
            ? Results.Json(new { error = $"Troppi tentativi: riprova tra {secs} s", retryAfter = secs }, statusCode: 429)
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
