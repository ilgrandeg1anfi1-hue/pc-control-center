using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using Pcc.Core;

namespace Pcc.Auth;

public static class AuthApi
{
    public const string Cookie = "pcc_session";
    static readonly string[] PublicPaths = ["/api/auth/state", "/api/auth/setup", "/api/auth/login", "/api/auth/passkey/ask", "/api/auth/passkey/login"];

    public record SetupReq(string? Code, string? Password, bool Remember = false);
    public record LoginReq(string? Password, string? Code = null, bool Remember = false);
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

    static bool HasBearer(HttpContext ctx) =>
        ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    static bool TryBearerAgent(HttpContext ctx, AgentTokens? tokens, Events events, out int statusCode, out object? error)
    {
        statusCode = 0; error = null;
        var authHeader = ctx.Request.Headers.Authorization.ToString();
        if (!authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;

        // Strict loopback-only boundary: agent tokens are never accepted over Tailscale or any proxy.
        if (ctx.Connection.RemoteIpAddress is not { } ip || !IPAddress.IsLoopback(ip) || ctx.Request.Headers["X-Forwarded-For"].Count > 0 || ctx.WebSockets.IsWebSocketRequest)
        {
            statusCode = 403; error = new { error = "Agent tokens are accepted on loopback HTTP only" };
            return true;
        }
        var validated = tokens?.Validate(authHeader["Bearer ".Length..]);
        if (validated is null)
        {
            statusCode = 401; error = new { error = "Invalid or revoked agent token" };
            return true;
        }
        var required = AgentTokens.RequiredScope(ctx.Request.Method, ctx.Request.Path);
        if (required is null || !validated.Allows(required))
        {
            statusCode = 403; error = new { error = "scope_denied", required = required ?? "human_only" };
            return true;
        }
        // Grant confirmed session context only for endpoints already authorized by this token's scope.
        ctx.Items["session"] = new Session("agent:" + validated.Id, 0, 0, required is "control" or "danger" ? long.MaxValue / 2 : 0);
        ctx.Items["agent_token"] = validated;
        if (required == "danger")
            events.Add("info", "agent", $"Agent \"{validated.Name}\" called {ctx.Request.Method} {ctx.Request.Path}");
        return true;
    }

    /// Behind `tailscale serve` every request comes from loopback; the proxy puts the real client in X-Forwarded-For.
    public static string ClientIp(HttpContext ctx)
    {
        var remote = ctx.Connection.RemoteIpAddress ?? IPAddress.Loopback;
        if (IPAddress.IsLoopback(remote) && ctx.Request.Headers["X-Forwarded-For"].ToString() is { Length: > 0 } xff)
            return xff.Split(',')[^1].Trim();
        return remote.ToString();
    }

    /// The client's address for the event log. A helper gets it from the service (X-PCC-Client); anywhere else that header is the client's own claim.
    public static string ClientFor(HttpContext ctx) =>
        ctx.RequestServices.GetRequiredService<Options>().IsHelper ? ctx.Request.Headers["X-PCC-Client"].FirstOrDefault() ?? "?" : ClientIp(ctx);

    static readonly System.Net.IPNetwork[] Tailnet = [System.Net.IPNetwork.Parse("100.64.0.0/10"), System.Net.IPNetwork.Parse("fd7a:115c:a1e0::/48")];

    /// The names this PC answers to: loopback and its Tailscale name or address. Anything else is a DNS rebinding page
    /// (evil.example resolved to 127.0.0.1 passes the Origin check, since its Origin and Host agree).
    internal static bool AllowedHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase)) return true;
        return IPAddress.TryParse(host.Trim('[', ']'), out var ip) && (IPAddress.IsLoopback(ip) || Tailnet.Any(n => n.Contains(ip)));
    }

    /// Clients are on loopback or the tailnet. A public address means Tailscale Funnel put the page on the Internet: refused.
    internal static bool FromTailnet(string ip) =>
        IPAddress.TryParse(ip, out var a) && (IPAddress.IsLoopback(a) || Tailnet.Any(n => n.Contains(a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a)));

    const long TrustFor = 30 * 24 * 3600;

    public static bool IsPaused(Db db) =>
        long.TryParse(db.Get("paused_until"), out var u) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() < u;

    public static void SetPaused(Db db, long until, long? bootMs = null)
    {
        if (until > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            var boot = bootMs ?? Boot.At();
            db.Set("paused_until", until.ToString());
            db.Set("paused_boot", boot.ToString());
        }
        else
        {
            db.Set("paused_until", null);
            db.Set("paused_boot", null);
        }
    }

    /// Clears a remote-access pause persisted before a PC reboot; keeps it across a same-boot service restart.
    public static bool ClearPausedAfterReboot(Db db, long? currentBootMs = null)
    {
        if (!IsPaused(db)) return false;
        var currentBoot = currentBootMs ?? Boot.At();
        long? savedBoot = long.TryParse(db.Get("paused_boot"), out var b) ? b : null;
        if (savedBoot is { } sb && !Pcc.Power.Away.Rebooted(sb, currentBoot)) return false;
        db.Set("paused_until", null);
        db.Set("paused_boot", null);
        return true;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Refused = new(); // one event per session and address, not one per request

    /// Session gate + CSRF/Origin checks for /api and /ws.
    public static void UseGate(this WebApplication app)
    {
        var db = app.Services.GetRequiredService<Db>();
        var sessions = app.Services.GetRequiredService<Sessions>();
        var agentTokens = app.Services.GetService<AgentTokens>();
        var shareKeys = app.Services.GetRequiredService<ShareKeys>();
        var events = app.Services.GetRequiredService<Events>();
        var whoisWarned = 0;
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path;
            if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/ws")) { await next(); return; }
            ctx.Response.Headers.CacheControl = "no-store";

            // who the client is comes from X-Forwarded-For, believed only from tailscaled: a local process cannot pose as a tailnet device
            if (ctx.Request.Headers.ContainsKey("X-Forwarded-For") && !TailscaleProxy.Is(ctx)) { ctx.Response.StatusCode = 403; return; }
            if (!AllowedHost(ctx.Request.Host.Host) || !FromTailnet(ClientIp(ctx))) { ctx.Response.StatusCode = 403; return; }
            var origin = ctx.Request.Headers.Origin.ToString();
            if (origin.Length > 0 && (!Uri.TryCreate(origin, UriKind.Absolute, out var o) || !string.Equals(o.Authority, ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
            { ctx.Response.StatusCode = 403; return; }
            var shareKey = ShareKeys.From(ctx.Request);
            if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && ctx.Request.Headers["X-PCC"] != "1" && !HasBearer(ctx) && shareKey is null)
            { ctx.Response.StatusCode = 403; return; }

            if (PublicPaths.Contains(path.Value, StringComparer.OrdinalIgnoreCase)) { await next(); return; }
            if (IsInternal(ctx)) { ctx.Items["session"] = Internal; await next(); return; } // routines also run while remote access is paused
            if (shareKey is null && TryBearerAgent(ctx, agentTokens, events, out var agentStatus, out var agentError))
            {
                if (agentStatus != 0)
                {
                    await Results.Json(agentError, statusCode: agentStatus).ExecuteAsync(ctx);
                    return;
                }
                await next();
                return;
            }
            if (IsPaused(db)) { await Results.Json(new { error = "Remote access is paused", code = "paused" }, statusCode: 503).ExecuteAsync(ctx); return; }
            var ip = ClientIp(ctx);
            Session? s;
            if (shareKey is not null)
            {
                if (!HttpMethods.IsPost(ctx.Request.Method) || path != ShareKeys.Route) { await Results.Json(new { error = "This key can only send files and text" }, statusCode: 403).ExecuteAsync(ctx); return; }
                if (Nodes.IsThisPc(ip) || Nodes.Of(ip) is not { } from) { await Results.Json(new { error = "Tailscale did not recognize this device: try again in a minute" }, statusCode: 503).ExecuteAsync(ctx); return; }
                if (!shareKeys.Check(shareKey, from)) { await Results.Json(new { error = "This key is no longer valid: make a new one" }, statusCode: 401).ExecuteAsync(ctx); return; }
                s = new Session(ShareKeys.Owner(from), 0, 0, long.MaxValue / 2, from); // the password was asked when the key was made
            }
            else s = sessions.Validate(ctx.Request.Cookies[Cookie]);
            if (s is null) { ctx.Response.StatusCode = 401; return; }
            // Tailscale could not tell at sign-in (or the session is older than this check): bound to the first device that uses it
            if (s.Node is null && Nodes.Of(ip) is { } node) sessions.Bind(s.Hash, node);
            switch (Nodes.Matches(s.Node, ip))
            {
                case false:
                    if (Refused.TryAdd(s.Hash + ip, 0)) events.Add("warn", "security", $"Session used from another device: access denied ({ip})", notify: true);
                    ctx.Response.StatusCode = 401; return;
                case null when Interlocked.Exchange(ref whoisWarned, 1) == 0:
                    events.Add("warn", "security", "Tailscale did not identify a connected device: session accepted without the device check");
                    break;
            }
            // a body can come hours after its headers: whoever answers (a helper too) must see the session, the password and the block as they are once it is
            // all here. Not the two routes of files: they have no limit, and CloseWhere cuts them off
            if (path != "/api/u/files/upload" && path != ShareKeys.Route && (ctx.Request.ContentLength > 0 || ctx.Request.Headers.TransferEncoding.Count > 0))
            {
                ctx.Request.EnableBuffering(8 << 20); // in memory: beyond it is over the limit of Server.Build
                try { await ctx.Request.Body.DrainAsync(ctx.RequestAborted); }
                catch (BadHttpRequestException e) when (e.StatusCode == 413) { await Results.Json(new { error = "This is too large to send at once" }, statusCode: 413).ExecuteAsync(ctx); return; }
                ctx.Request.Body.Position = 0;
                if (IsPaused(db)) { await Results.Json(new { error = "Remote access is paused", code = "paused" }, statusCode: 503).ExecuteAsync(ctx); return; }
                if (sessions.Validate(ctx.Request.Cookies[Cookie]) is not { } still) { ctx.Response.StatusCode = 401; return; }
                s = still;
            }
            ctx.Items["session"] = s;
            var file = !ctx.WebSockets.IsWebSocketRequest && path.StartsWithSegments("/api/u/files");
            if (!ctx.WebSockets.IsWebSocketRequest && !file) { await next(); return; }
            // a socket's request lasts as long as the socket, a file's as long as the file; whoever handles it stops on RequestAborted, which CloseWhere sets off
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            ctx.RequestAborted = cts.Token;
            Sockets[cts] = (s.Hash, path.Value!);
            using var awake = InUsePaths.Any(p => path.StartsWithSegments(p)) ? new KeepAwake("in use from another device") : null;
            var writes = file && path.StartsWithSegments("/api/u/files/upload") && MayControl(ctx);
            try { await next(); }
            catch (OperationCanceledException) when (file && cts.IsCancellationRequested) { }
            finally { Sockets.TryRemove(cts, out _); }
            if (file && cts.IsCancellationRequested) ctx.Abort(); // cut off: a proper end would make half a file look whole
            else if (writes) GrantControl(s.Hash); // from its end: one file can take longer than the grace
        });
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<CancellationTokenSource, (string Hash, PathString Path)> Sockets = new();

    /// Sessions with the remote desktop, the webcam or the phone's devices open now.
    public static IEnumerable<string> OpenStreams => With("/ws/d/stream", "/ws/u/webcam", "/ws/u/phone");
    /// Sessions in use though they send no new HTTP request: those above, and a file on its way (Housekeeping keeps them).
    public static IEnumerable<string> InUse => With(InUsePaths);
    static readonly string[] InUsePaths = ["/ws/d/stream", "/ws/u/webcam", "/ws/u/phone", "/api/u/files"];
    static List<string> With(params string[] paths) => Sockets.Values.Where(s => paths.Any(p => s.Path.StartsWithSegments(p))).Select(s => s.Hash).Distinct().ToList();

    /// True when any authenticated WebSocket, or file request, is currently open under `pathPrefix`.
    public static bool HasOpenStream(string pathPrefix) =>
        Sockets.Values.Any(s => (s.Path.Value ?? "").StartsWith(pathPrefix, StringComparison.OrdinalIgnoreCase));

    /// Logout, expiry, pause, revocation: ends the remote desktop, terminals, files on their way and every other socket of those sessions, in the
    /// service as in the portable version. /ws is left to Hub.CloseWhere.
    public static void CloseWhere(Func<string, bool> sessionHash)
    {
        foreach (var (cts, s) in Sockets)
            if (s.Path != "/ws" && sessionHash(s.Hash)) try { cts.Cancel(); } catch (ObjectDisposedException) { } // it ended meanwhile
    }

    /// Public id of a session (a prefix of its hash): the owner of what it opened, such as terminals.
    public static string Owner(string hash) => (hash.Length > 12 ? hash[..12] : hash).ToLowerInvariant();

    /// Who is calling, for what a session owns: its id and whether the password was re-entered in the last 5 minutes.
    /// In a helper the service tells through headers it sets itself (the helper's pipe answers only the service).
    public static (string? Session, bool Confirmed) Caller(HttpContext ctx)
    {
        if (ctx.RequestServices.GetRequiredService<Options>().IsHelper)
            return (ctx.Request.Headers["X-PCC-Session"].ToString() is { Length: > 0 } id ? id : null, ctx.Request.Headers["X-PCC-Confirmed"] == "1");
        var s = ctx.Current();
        return (s is null ? null : Owner(s.Hash), s is not null && ctx.RequestServices.GetRequiredService<Sessions>().IsConfirmed(s));
    }

    /// Sessions ended on purpose (sign-out, revocation, password change; not expiry): what they owned goes with them (terminals).
    public static event Action<IReadOnlyCollection<string>>? SessionsEnded;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> PendingTotp = new(); // 2FA being set up, per session
    static void Ended(IEnumerable<string> hashes)
    {
        var list = hashes.ToList();
        foreach (var h in list) { ControlUntil.TryRemove(h, out _); PendingTotp.TryRemove(h, out _); }
        try { SessionsEnded?.Invoke(list.Select(Owner).ToList()); } catch (Exception) { } // best effort: sign-out must succeed
    }

    // writing files stays allowed for a while after the password: a long queue of uploads does not ask halfway
    static readonly TimeSpan ControlGrace = TimeSpan.FromMinutes(10);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> ControlUntil = new(); // TickCount64: the clock can be put back
    internal static void GrantControl(string hash, TimeSpan? grace = null) => ControlUntil[hash] = Environment.TickCount64 + (long)(grace ?? ControlGrace).TotalMilliseconds;

    /// Evicts expired control graces, orphaned TOTP setups, and bounds the refused-session dedup set (called by Housekeeping).
    public static void PurgeCaches(IReadOnlySet<string>? aliveSessions = null)
    {
        var now = Environment.TickCount64;
        foreach (var (k, until) in ControlUntil)
            if (until <= now) ControlUntil.TryRemove(k, out _);
        if (aliveSessions is not null)
            foreach (var k in PendingTotp.Keys)
                if (!aliveSessions.Contains(k)) PendingTotp.TryRemove(k, out _);
        if (Refused.Count > 1000) Refused.Clear();
    }

    /// Writing files runs code later (Startup folder, PowerShell profile, a program in AppData): it needs the password re-entered in the
    /// last 5 minutes, or in the last 10 through /api/auth/control.
    /// The remote desktop, keys and Ctrl+Alt+Del need only the signed-in session (owner's decision of 2026-12-23, SECURITY.md).
    /// In a helper the service tells through a header it sets itself.
    public static bool MayControl(HttpContext ctx)
    {
        if (ctx.RequestServices.GetRequiredService<Options>().IsHelper) return ctx.Request.Headers["X-PCC-Control"] == "1";
        if (ctx.Current() is not { } s) return false;
        return ctx.RequestServices.GetRequiredService<Sessions>().IsConfirmed(s) || ControlUntil.TryGetValue(s.Hash, out var until) && until > Environment.TickCount64;
    }

    public static TBuilder RequireControl<TBuilder>(this TBuilder b) where TBuilder : IEndpointConventionBuilder =>
        b.AddEndpointFilter(async (ic, next) => MayControl(ic.HttpContext) ? await next(ic) : Results.Json(new { error = "confirm" }, statusCode: 403));

    /// Endpoint filter for sensitive actions: the password must have been re-entered in the last 5 minutes.
    public static TBuilder RequireConfirm<TBuilder>(this TBuilder b) where TBuilder : IEndpointConventionBuilder =>
        b.AddEndpointFilter(async (ic, next) =>
        {
            // in a helper the service already checked the session and tells us via a header (pipe reachable only by SYSTEM)
            if (ic.HttpContext.RequestServices.GetRequiredService<Options>().IsHelper)
                return ic.HttpContext.Request.Headers["X-PCC-Confirmed"] == "1" ? await next(ic) : Results.Json(new { error = "confirm" }, statusCode: 403);
            var s = ic.HttpContext.Current();
            return s is not null && ic.HttpContext.RequestServices.GetRequiredService<Sessions>().IsConfirmed(s) ? await next(ic) : Results.Json(new { error = "confirm" }, statusCode: 403);
        });

    public static void Map(WebApplication app, string dataDir)
    {
        var db = app.Services.GetRequiredService<Db>();
        var sessions = app.Services.GetRequiredService<Sessions>();
        var limiter = app.Services.GetRequiredService<LoginLimiter>();
        var events = app.Services.GetRequiredService<Events>();
        var hub = app.Services.GetRequiredService<Hub>();
        var totp = app.Services.GetRequiredService<Totp>();
        var passkeys = app.Services.GetRequiredService<Passkeys>();
        var shareKeys = app.Services.GetRequiredService<ShareKeys>();
        var mode = app.Services.GetRequiredService<Mode>();
        PendingTotp.Clear();

        app.MapGet("/api/auth/state", (HttpContext ctx) =>
        {
            var ip = ClientIp(ctx);
            var token = ctx.Request.Cookies[Cookie];
            var s = sessions.Validate(token);
            var authenticated = s is not null && Nodes.Matches(s.Node, ip) != false;
            if (authenticated && s!.Remember) SetCookie(ctx, token!, true); // browsers keep a cookie for 400 days at most: at each visit they start again
            return new
            {
                setup = db.Get("password") is null,
                authenticated,
                paused = IsPaused(db),
                mode = mode.Paused ? "paused" : "active",
                machine = Environment.MachineName,
                passkey = passkeys.Any(Rp(ctx)) && passkeys.For(KeyNode(ip), Rp(ctx)).Count > 0, // this device can use its own in place of the password
                remember = !Nodes.IsThisPc(ip), // it can be remembered, and have a key of its own
            };
        });

        // one password/code check at a time: parallel guesses would all pass the limiter before the first failure is counted
        var gate = new object();
        app.MapPost("/api/auth/setup", (SetupReq req, HttpContext ctx) =>
        {
          lock (gate) // also makes the single-use code single-use under concurrent requests
          {
            if (IsPaused(db)) return Results.Json(new { error = "Remote access blocked by the PC" }, statusCode: 503);
            if (db.Get("password") is not null) return Results.Conflict(new { error = "Setup is already complete" });
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Codes.Check(dataDir, req.Code))
            {
                if (Fail(ip)) events.Add("warn", "security", $"Too many wrong setup codes from {ip}");
                return Results.Json(new { error = "Invalid code" }, statusCode: 401);
            }
            if (Passwords.Problem(req.Password) is { } p) return Results.BadRequest(new { error = p });
            SignOutOthers(ctx); // after a reset on the PC nothing from before stays, not even a sign-in that was under way during it
            db.Set("password", Passwords.Hash(req.Password!));
            Codes.Clear(dataDir);
            Succeeded(ip, trust: true);
            events.Add("info", "security", "Initial setup completed");
            return SignIn(ctx, ip, req.Remember);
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
                if (Fail(ip)) events.Add("warn", "security", $"Sign-in temporarily blocked: too many attempts from {ip}", notify: true);
                return Results.Json(new { error = "Wrong password" }, statusCode: 401);
            }
            if (SecondStep(req.Code, ip) is { } refused) return refused; // the password is right: now the code
            Succeeded(ip, trust: true);
            var node = Nodes.ForSignIn(ip);
            var known = db.Get("known_devices")?.Split(',') ?? [];
            if (Nodes.IsThisPc(ip) || known.Contains(node)) events.Add("info", "security", $"Sign-in from {ip}");
            else
            {
                if (node is not null) db.Set("known_devices", string.Join(',', [.. known, node]));
                events.Add("info", "security", $"New device signed in: {Sessions.Device(ctx.Request.Headers.UserAgent) ?? "?"} ({ip})", notify: true, except: node);
            }
            return SignIn(ctx, ip, req.Remember);
        }
        // null when the second step is off, or its code is right (wrong codes count as failed attempts)
        IResult? SecondStep(string? code, string ip)
        {
            if (!totp.Enabled) return null;
            if (string.IsNullOrWhiteSpace(code)) return Results.Json(new { error = "Enter the verification code", totp = true }, statusCode: 401);
            if (!totp.Verify(code, out var recovery))
            {
                if (Fail(ip)) events.Add("warn", "security", $"Sign-in temporarily blocked: too many wrong codes from {ip}", notify: true);
                return Results.Json(new { error = "Invalid verification code", totp = true }, statusCode: 401);
            }
            if (recovery) events.Add("warn", "security", $"Recovery code used from {ip}: {totp.RecoveryLeft} left", notify: true, except: Nodes.ForSignIn(ip));
            return null;
        }

        // ---- Face ID, fingerprint, Windows Hello (Passkeys). No limiter: there is nothing to guess, and it stays a way in while somebody else's wrong passwords lock the sign-in
        // Never on the PC itself: here all its users and programs are one device, and a key added by any of them would outlive a new password
        static string? KeyNode(string ip) => Nodes.IsThisPc(ip) ? null : Nodes.Of(ip);
        static string Rp(HttpContext ctx) => ctx.Request.Host.Host.ToLowerInvariant();
        // Origin: the gate has already compared it with the address the page asked for
        bool Recognized(Passkeys.Reply r, HttpContext ctx) => KeyNode(ClientIp(ctx)) is { } node && ctx.Request.Headers.Origin.ToString() is { Length: > 0 } origin
            && passkeys.Check(r, node, origin, Rp(ctx));
        IResult NotRecognized() => Results.Json(new { error = "Not recognized: use the password" }, statusCode: 401);
        IResult NoDevice() => Results.Json(new { error = "Tailscale did not recognize this device: try again in a minute" }, statusCode: 503);

        app.MapPost("/api/auth/passkey/ask", (HttpContext ctx) =>
        {
            var node = KeyNode(ClientIp(ctx));
            var ids = passkeys.For(node, Rp(ctx));
            return ids.Count == 0 ? NotRecognized() : Results.Ok(new { challenge = passkeys.Ask(node!), rp = Rp(ctx), ids });
        });
        app.MapPost("/api/auth/passkey/login", (Passkeys.Reply req, HttpContext ctx) =>
        {
          lock (gate) // the device could be disconnected between its key and its session
          {
            if (IsPaused(db)) return Results.Json(new { error = "Remote access blocked by the PC" }, statusCode: 503);
            if (!Recognized(req, ctx)) return NotRecognized();
            var ip = ClientIp(ctx);
            Succeeded(ip, trust: true);
            events.Add("info", "security", $"Sign-in from {ip} with a passkey");
            return SignIn(ctx, ip, req.Remember);
          }
        });
        app.MapPost("/api/auth/passkey/confirm", (Passkeys.Reply req, HttpContext ctx) =>
        {
            if (!Recognized(req, ctx)) return NotRecognized();
            Succeeded(ClientIp(ctx), trust: true);
            sessions.Confirm(ctx.Current()!.Hash);
            return Results.Ok();
        });
        app.MapPost("/api/auth/passkey/new", (LoginReq req, HttpContext ctx) =>
        {
          lock (gate)
          {
            var ip = ClientIp(ctx);
            if (KeyNode(ip) is not { } node) return NoDevice();
            if (Locked(ip) is { } locked) return locked;
            // as for turning the second step off: whoever has the password alone must not get a way in that never asks for the code
            if (SecondStep(req.Code, ip) is { } refused) return refused;
            Succeeded(ip);
            // `user`: the same at each attempt from this device, so that a new key takes the place of its old one, and different from the owner's other devices, which would lose theirs
            return Results.Ok(new { challenge = passkeys.Ask("new " + ctx.Current()!.Hash), rp = Rp(ctx), user = System.Buffers.Text.Base64Url.EncodeToString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(node))), name = Environment.MachineName });
          }
        }).RequireConfirm();
        app.MapPost("/api/auth/passkey/add", (Passkeys.Reply req, HttpContext ctx) =>
        {
          lock (gate)
          {
            // again: the session was checked before the whole answer had arrived, and a device disconnected meanwhile would leave its key behind
            if (sessions.Validate(ctx.Request.Cookies[Cookie]) is null) return Results.Unauthorized();
            var ip = ClientIp(ctx);
            var ua = ctx.Request.Headers.UserAgent.ToString();
            if (KeyNode(ip) is not { } node || !passkeys.Add(req, "new " + ctx.Current()!.Hash, node, ctx.Request.Headers.Origin.ToString(), Rp(ctx), Sessions.Device(ua)))
                return Results.BadRequest(new { error = "The device did not confirm: try again" });
            events.Add("info", "security", $"Passkey added on {Sessions.Device(ua) ?? "a device"} ({ip})", notify: true, except: node);
            return Results.Ok();
          }
        });
        app.MapPost("/api/auth/passkey/off", (HttpContext ctx) =>
        {
            if (KeyNode(ClientIp(ctx)) is not { } node) return NoDevice();
            if (passkeys.Drop(n => n == node) > 0) events.Add("info", "security", $"Passkey removed from {ClientIp(ctx)}");
            return Results.Ok();
        }).RequireConfirm();

        // ---- the key for sharing from an iPhone (ShareKeys): made on the device that will use it
        app.MapGet("/api/auth/share", (HttpContext ctx) =>
        {
            var node = KeyNode(ClientIp(ctx));
            var key = shareKeys.List().Find(k => k.Node == node);
            return new { can = node is not null, on = key is not null, used = key?.LastUsed > key?.Created ? key?.LastUsed * 1000 : null }; // used: a shortcut did reach the PC with it
        });
        app.MapPost("/api/auth/share/new", (HttpContext ctx) =>
        {
          lock (gate)
          {
            if (sessions.Validate(ctx.Request.Cookies[Cookie]) is null) return Results.Unauthorized(); // disconnected while it waited: its key would stay
            var ip = ClientIp(ctx);
            if (KeyNode(ip) is not { } node) return NoDevice();
            var device = Sessions.Device(ctx.Request.Headers.UserAgent.ToString());
            var key = shareKeys.Create(node, device);
            events.Add("info", "security", $"Key for sharing to the PC made on {device ?? "a device"} ({ip})", notify: true, except: node);
            return Results.Ok(new { key });
          }
        }).RequireConfirm();
        app.MapPost("/api/auth/share/off", (HttpContext ctx) =>
        {
            if (KeyNode(ClientIp(ctx)) is not { } node) return NoDevice();
            if (DropShares(n => n == node) > 0) events.Add("info", "security", $"Key for sharing to the PC removed from {ClientIp(ctx)}");
            return Results.Ok();
        });
        int DropShares(Func<string, bool> node)
        {
            var gone = shareKeys.Drop(node).Select(ShareKeys.Owner).ToHashSet();
            CloseWhere(gone.Contains); // with what they were sending
            return gone.Count;
        }

        app.MapPost("/api/auth/logout", (HttpContext ctx) =>
        {
            if (ctx.Current() is { } s) { sessions.Delete(s.Hash); hub.CloseWhere(h => h == s.Hash); CloseWhere(h => h == s.Hash); Ended([s.Hash]); }
            ctx.Response.Cookies.Delete(Cookie);
            return Results.Ok();
        });

        // the page asks before uploading: an upload refused with 403 cannot ask for the password
        app.MapPost("/api/auth/control", (HttpContext ctx) => { GrantControl(ctx.Current()!.Hash); return Results.Ok(); }).RequireControl();

        app.MapPost("/api/auth/confirm", (LoginReq req, HttpContext ctx) =>
        {
          lock (gate)
          {
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Passwords.Verify(req.Password ?? "", db.Get("password")))
            {
                if (Fail(ip)) events.Add("warn", "security", $"Too many wrong confirmations from {ip}", notify: true);
                return Results.Json(new { error = "Wrong password" }, statusCode: 401);
            }
            Succeeded(ip, trust: true); // a remembered device signs in once: this is what keeps it out of the lock set off by others
            sessions.Confirm(ctx.Current()!.Hash);
            return Results.Ok();
          }
        });

        // what the others signed in with is no longer enough (the old password, or the password without the code): neither is the key they may have added with it
        void SignOutOthers(HttpContext ctx)
        {
            var me = ctx.Current()?.Hash; // none at the first setup: everybody goes
            var others = sessions.List(InUse).Select(x => x.Hash).Where(h => h != me).ToList();
            sessions.DeleteAllExcept(me);
            var node = me is null ? null : KeyNode(ClientIp(ctx));
            passkeys.Drop(n => n != node);
            DropShares(n => n != node);
            Ended(others);
            hub.CloseWhere(h => h != me);
            CloseWhere(h => h != me);
        }

        app.MapPost("/api/auth/password", (ChangeReq req, HttpContext ctx) =>
        {
          lock (gate) // a stolen session must not be able to guess the current password at full speed
          {
            var ip = ClientIp(ctx);
            if (Locked(ip) is { } locked) return locked;
            if (!Passwords.Verify(req.Current ?? "", db.Get("password")))
            {
                if (Fail(ip)) events.Add("warn", "security", $"Too many wrong passwords from {ip}", notify: true);
                return Results.Json(new { error = "Current password is wrong" }, statusCode: 401);
            }
            Succeeded(ip);
            if (Passwords.Problem(req.Password) is { } p) return Results.BadRequest(new { error = p });
            db.Set("password", Passwords.Hash(req.Password!));
            events.Add("info", "security", "Password changed; other sessions were signed out", notify: true, except: ctx.Current()!.Node); // before they are: their phones are told too
            SignOutOthers(ctx);
            return Results.Ok();
          }
        });

        app.MapGet("/api/auth/sessions", (HttpContext ctx) =>
        {
            var live = sessions.List(InUse);
            var keys = passkeys.List().Select(k => (Id: "key:" + k.Id, k.Node, k.Name, k.Created, k.LastUsed)) // a device chooses the id of its passkey: it must not pass for a session's
                .Concat(shareKeys.List().Select(k => (Id: "share:" + k.Id, k.Node, k.Name, k.Created, k.LastUsed)));
            return live.Select(s => new
            {
                id = s.Id,
                current = s.Hash == ctx.Current()!.Hash,
                device = Sessions.Device(s.Ua),
                ip = s.Ip,
                created = s.Created * 1000,
                lastSeen = s.LastSeen * 1000,
                remote = HelperProxy.Streaming(s.Hash) || OpenStreams.Contains(s.Hash), // remote desktop, webcam or phone open from that device (service or portable)
                remembered = s.Remember,
                signedOut = false,
            }).Concat(keys.DistinctBy(k => k.Node).Where(k => live.All(s => s.Node != k.Node)).Select(k => new // signed out, but it can come back without the password, or still send files
            {
                id = k.Id,
                current = false,
                device = k.Name,
                ip = (string?)null,
                created = k.Created * 1000,
                lastSeen = k.LastUsed * 1000,
                remote = false,
                remembered = false,
                signedOut = true,
            }));
        });
        app.MapPost("/api/auth/sessions/revoke", (RevokeReq req, HttpContext ctx) =>
        {
          lock (gate)
          {
            var me = ctx.Current()!;
            var gone = sessions.List(InUse).Where(s => req.All ? s.Hash != me.Hash : s.Id == req.Id?.ToLowerInvariant()).ToList();
            var hashes = gone.Select(s => s.Hash).ToHashSet();
            foreach (var h in hashes) sessions.Delete(h);
            // a device disconnected here must not come back with its owner's face: its key goes too, unless it is this same device
            var nodes = gone.Select(s => s.Node).Concat(passkeys.List().Where(k => req.All || "key:" + k.Id == req.Id).Select(k => k.Node))
                .Concat(shareKeys.List().Where(k => req.All || "share:" + k.Id == req.Id).Select(k => k.Node)).Except([me.Node]).ToHashSet();
            var forgotten = passkeys.Drop(nodes.Contains) + DropShares(nodes.Contains);
            // and if it comes back with the password, the others are told as for a new one
            if (db.Get("known_devices") is { } known) db.Set("known_devices", string.Join(',', known.Split(',').Where(n => n == me.Node || !req.All && !nodes.Contains(n))));
            if (gone.Count == 0)
            {
                if (forgotten > 0) events.Add("warn", "security", $"Keys of a disconnected device removed from {ClientIp(ctx)}");
                return req.All || forgotten > 0 ? Results.Ok(new { revoked = 0 }) : Results.NotFound(new { error = "Session not found (it may have already expired)" });
            }
            Ended(hashes);
            hub.CloseWhere(hashes.Contains);
            CloseWhere(hashes.Contains);
            events.Add("warn", "security", req.All ? (EventText)$"Signed out all other sessions ({gone.Count}) from {ClientIp(ctx)}"
                : $"Session {Sessions.Device(gone[0].Ua) ?? "unknown"} ({gone[0].Ip}) signed out from {ClientIp(ctx)}");
            return Results.Ok(new { revoked = gone.Count });
          }
        }).RequireConfirm();

        app.MapGet("/api/auth/totp", () => new { enabled = totp.Enabled, recoveryLeft = totp.Enabled ? totp.RecoveryLeft : 0 });
        app.MapPost("/api/auth/totp/begin", (HttpContext ctx) =>
        {
            if (totp.Enabled) return Results.Conflict(new { error = "Two-step verification is already enabled" });
            var secret = Totp.NewSecret();
            PendingTotp[ctx.Current()!.Hash] = secret;
            return Results.Ok(new { secret = Totp.Base32(secret), uri = Totp.Uri(secret, Environment.MachineName) });
        }).RequireConfirm();
        app.MapPost("/api/auth/totp/enable", (LoginReq req, HttpContext ctx) =>
        {
            lock (gate)
            {
                if (totp.Enabled) return Results.Conflict(new { error = "Two-step verification is already enabled" });
                if (!PendingTotp.TryGetValue(ctx.Current()!.Hash, out var secret)) return Results.BadRequest(new { error = "Start the setup again" });
                if (Totp.Match(secret, req.Code, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) is not { } step)
                    return Results.BadRequest(new { error = "Invalid code: check the time on your phone and try again" });
                PendingTotp.Clear();
                var codes = totp.Enable(secret, step);
                events.Add("info", "security", "Two-step verification enabled; other sessions were signed out", notify: true, except: ctx.Current()!.Node);
                SignOutOthers(ctx);
                return Results.Ok(new { recovery = codes });
            }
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
                if (Fail(ip)) events.Add("warn", "security", $"Too many wrong codes from {ip}", notify: true);
                return Results.Json(new { error = "Invalid verification code" }, statusCode: 401);
            }
            Succeeded(ip);
            totp.Disable();
            events.Add("warn", "security", "Two-step verification disabled", notify: true, except: ctx.Current()!.Node);
            return Results.Ok();
          }
        }).RequireConfirm();

        // Sign-in limits count per device: its Tailscale node (both its addresses), else its address. A device that signed in during the
        // last 30 days is exempt from the global lock, so another tailnet device (or a local user) failing on purpose cannot lock the owner
        // out; that device still has its own exponential lock. Loopback is never exempt: every local user shares it.
        // Loopback is one device whatever the address (127.0.0.0/8, ::1).
        string Who(string ip) => Nodes.ForSignIn(ip) ?? ip;
        bool Trusted(string who)
        {
            if (who == Nodes.Local) return false;
            return TrustedDevices().TryGetValue(who, out var at) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - at < TrustFor;
        }
        Dictionary<string, long> TrustedDevices()
        {
            try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, long>>(db.Get("trusted_devices") ?? "{}") ?? []; }
            catch (System.Text.Json.JsonException) { return []; }
        }
        bool Fail(string ip) { var w = Who(ip); return limiter.Fail(w, Trusted(w)); }
        void Succeeded(string ip, bool trust = false)
        {
            var w = Who(ip);
            limiter.Success(w);
            if (!trust || w == Nodes.Local) return;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var d = TrustedDevices().Where(kv => now - kv.Value < TrustFor).ToDictionary();
            d[w] = now;
            db.Set("trusted_devices", System.Text.Json.JsonSerializer.Serialize(d));
        }

        IResult? Locked(string ip) => limiter.RetryAfter(Who(ip), Trusted(Who(ip))) is > 0 and var secs
            ? Results.Json(new { error = $"Too many attempts: try again in {secs} s", retryAfter = secs }, statusCode: 429)
            : null;

        IResult SignIn(HttpContext ctx, string ip, bool remember)
        {
            if (db.Get("password") is null) return Results.Unauthorized(); // reset on the PC (another process) while this one was being checked
            var node = Nodes.ForSignIn(ip);
            // never the PC itself: any program of its user could read a cookie kept on disk, and with it drive the PC as an administrator. Nor a device
            // Tailscale could not name: the cookie would not be tied to it
            var stay = remember && node is not null && !Nodes.IsThisPc(ip);
            // bound to the Tailscale device (or "local" on loopback): a copied cookie cannot be replayed from another device
            var token = sessions.Create(ip, ctx.Request.Headers.UserAgent, node, stay);
            SetCookie(ctx, token, stay);
            return Results.Ok();
        }
        // without MaxAge a session cookie, gone when the browser closes. Secure works on http://127.0.0.1 too.
        static void SetCookie(HttpContext ctx, string token, bool stay) => ctx.Response.Cookies.Append(Cookie, token,
            new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = stay ? TimeSpan.FromDays(400) : null });
    }
}

/// One-time setup code shown on the PC, kept in the data dir (SYSTEM/Admins only in service mode).
public static class Codes
{
    static string PathOf(string dir) => System.IO.Path.Combine(dir, "setup-code.txt");

    public static string Ensure(string dir)
    {
        var p = PathOf(dir);
        if (File.Exists(p) && File.ReadAllText(p).Trim() is { Length: > 0 } saved) return saved; // empty: the PC lost power while it was written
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
        return expected.Length > 0 && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(expected, actual); // two empty codes are equal
    }

    public static void Clear(string dir) => File.Delete(PathOf(dir));
}
