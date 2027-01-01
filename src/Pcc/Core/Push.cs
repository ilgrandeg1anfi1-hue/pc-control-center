using System.Buffers.Binary;
using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pcc.Auth;

namespace Pcc.Core;

/// Notifications with the app closed, on the devices that turned them on (Web Push: RFC 8030, 8291, 8292). The servers of the device's
/// browser carry them (Apple's, Google's, Mozilla's or Microsoft's) and cannot read them: each one is encrypted for its device.
/// A device gets them as long as its session lasts: the database drops its row together with the session (Db).
public sealed class Push(Db db, Hub hub, Sessions sessions, ILogger<Push> log, HttpMessageHandler? handler = null)
{
    public record Req(string? Endpoint, string? Key, string? Auth, string? Lang);
    sealed record Device(string Session, string Endpoint, string Key, string Auth, string Lang, string Origin, string? Node);

    // The address comes from the page: the service knocks only at the browsers' own servers.
    static readonly string[] Services = ["fcm.googleapis.com", "jmt17.google.com", "updates.push.services.mozilla.com", ".notify.windows.com", ".push.apple.com"];
    internal static bool Known(Uri u) => u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == "" && Services.Any(s => s[0] == '.' ? u.IdnHost.EndsWith(s, StringComparison.Ordinal) : u.IdnHost == s);

    // a redirect could lead anywhere
    readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(20) };
    readonly Lock _gate = new();
    readonly Queue<DateTime> _sent = new(), _sentSecurity = new();
    readonly Dictionary<string, (string Token, DateTime Until)> _tokens = [];
    ECDsa? _key;

    /// The PC's own key, made at the first use: the push services accept messages for a device only from who it subscribed to.
    ECDsa Key
    {
        get
        {
            lock (_gate)
            {
                if (_key is not null) return _key;
                var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                if (db.Get("push_key") is { } saved) key.ImportPkcs8PrivateKey(Convert.FromBase64String(saved), out _);
                else db.Set("push_key", Convert.ToBase64String(key.ExportPkcs8PrivateKey()));
                return _key = key;
            }
        }
    }

    static string Text(ReadOnlySpan<byte> b) => Base64Url.EncodeToString(b);
    static byte[] Raw(ECPoint p) => [4, .. p.X!, .. p.Y!];
    public string PublicKey => Text(Raw(Key.ExportParameters(false).Q));

    /// Some device wants them: the sensors stay on with no page open.
    public bool Any => db.Scalar("select 1 from push limit 1") is not null;

    public bool Add(Req r, string session, string origin)
    {
        try
        {
            if (r.Endpoint is not { Length: <= 2000 } || !Uri.TryCreate(r.Endpoint, UriKind.Absolute, out var u) || !Known(u)) return false;
            Encrypt([], Base64Url.DecodeFromChars(r.Key), Base64Url.DecodeFromChars(r.Auth)); // throws on keys that are not valid
            var lang = r.Lang is { Length: 2 } l && typeof(Push).Assembly.GetManifestResourceInfo($"locale.{l}.json") is not null ? l : "en";
            return db.Exec("insert or replace into push(session,endpoint,key,auth,lang,origin) select hash,$e,$k,$a,$l,$o from sessions where hash=$s", // nothing if it was signed out meanwhile
                ("$s", session), ("$e", u.AbsoluteUri), ("$k", r.Key), ("$a", r.Auth), ("$l", lang), ("$o", origin)) == 1;
        }
        catch (Exception e) when (e is CryptographicException or NotSupportedException or FormatException or ArgumentException) { return false; } // NotSupported: how Windows refuses a point that is not on the curve
    }

    public void Remove(string session) => db.Exec("delete from push where session=$s", ("$s", session));

    static readonly Dictionary<string, string> Titles = new() { ["agent"] = "AI agents", ["monitor"] = "Monitoring", ["routine"] = "Routines", ["security"] = "Security" };

    /// `parts`: the sentence and its values (EventText). `since`: when the pages got it (TickCount64). `except`: the Tailscale node that already knows.
    /// Who gets it is read before returning: the devices about to be signed out are still told why.
    public void Send(string kind, string[] parts, long since, string? except = null)
    {
        try
        {
            if (AuthApi.IsPaused(db)) return; // remote access blocked from the PC: nothing goes out either
            try { sessions.Purge(AuthApi.InUse); } catch (Microsoft.Data.Sqlite.SqliteException) { } // a full disk is worth telling, and cannot be written
            var devices = db.Query("select p.session,p.endpoint,p.key,p.auth,p.lang,p.origin,s.node from push p join sessions s on s.hash=p.session",
                    r => new Device(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6)))
                .Where(d => except is null || d.Node != except).ToList();
            if (devices.Count > 0) _ = Task.Run(() => Send(devices, kind, parts, since));
        }
        catch (Exception e) { log.LogWarning(e, "push"); }
    }

    async Task Send(List<Device> devices, string kind, string[] parts, long since)
    {
        try
        {
            var allowed = new Lazy<bool>(() => Allowed(kind)); // counted once for all the devices, and only if one has to ring
            await Task.WhenAll(devices.Select(async d =>
            {
                if (!await hub.Answered(d.Session, since) && allowed.Value) await Deliver(d, Message(d.Lang, d.Origin, kind, parts), kind == "security"); // whoever has the page open sees it there
            }));
        }
        catch (Exception e) { log.LogWarning(e, "push"); }
    }

    /// A program gone wrong must not make the phone ring all night: the list in the page has them all. Security has its own share, which nothing else can use up.
    bool Allowed(string kind)
    {
        var sent = kind == "security" ? _sentSecurity : _sent;
        lock (_gate)
        {
            while (sent.TryPeek(out var t) && t < DateTime.UtcNow.AddMinutes(-10)) sent.Dequeue();
            if (sent.Count >= 20) return false;
            sent.Enqueue(DateTime.UtcNow);
            return true;
        }
    }

    /// The standard form for a notification that the browser shows by itself (Declarative Web Push, Safari 18.4); public/sw.js shows the same one elsewhere.
    internal static byte[] Message(string lang, string origin, string kind, string[] parts)
    {
        using var json = typeof(Push).Assembly.GetManifestResourceStream($"locale.{lang}.json"); // none for English
        var dict = json is null ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(json)!;
        string T(string s) => dict.GetValueOrDefault(s, s);
        var body = parts.Length == 1 ? T(parts[0]) : Regex.Replace(T(parts[0]), @"\{(\d{1,2})\}", m => parts.ElementAtOrDefault(int.Parse(m.Groups[1].ValueSpan) + 1) ?? m.Value);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            web_push = 8030,
            notification = new { title = T(Titles.GetValueOrDefault(kind, "PC Control Center")), body = body.Length > 300 ? body[..300] + "…" : body, lang, navigate = origin + (kind == "agent" ? "/ai" : "/notifications") },
        });
    }

    /// `always`: also to a device signed out meanwhile, which may be just what it has to know.
    async Task Deliver(Device d, byte[] message, bool always)
    {
        var to = new Uri(d.Endpoint);
        try
        {
            foreach (var wait in (int[])[0, 5, 60, 600]) // seconds: the network may be down, or their server busy
            {
                await Task.Delay(TimeSpan.FromSeconds(wait));
                if (wait > 0 && !always && db.Scalar("select 1 from push where endpoint=$e", ("$e", d.Endpoint)) is null) return; // signed out, or turned off, meanwhile
                using var req = new HttpRequestMessage(HttpMethod.Post, to) { Content = new ByteArrayContent(Encrypt(message, Base64Url.DecodeFromChars(d.Key), Base64Url.DecodeFromChars(d.Auth))) };
                req.Content.Headers.Add("Content-Type", "application/octet-stream");
                req.Content.Headers.Add("Content-Encoding", "aes128gcm");
                req.Headers.Add("TTL", "43200"); // seconds: a phone off for longer than 12 hours finds it in the page
                req.Headers.Add("Urgency", "high");
                req.Headers.TryAddWithoutValidation("Authorization", $"vapid t={Token(to.GetLeftPart(UriPartial.Authority))}, k={PublicKey}");
                try
                {
                    using var res = await _http.SendAsync(req);
                    if (res.IsSuccessStatusCode) return;
                    if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) { db.Exec("delete from push where endpoint=$e", ("$e", d.Endpoint)); return; } // turned off on the device
                    log.LogWarning("push: {Host} answered {Status}", to.Host, (int)res.StatusCode);
                    if ((int)res.StatusCode is < 500 and not 429) return;
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { log.LogDebug(e, "push"); }
            }
        }
        catch (Exception e) { log.LogWarning(e, "push"); }
    }

    /// Says to a push service who is sending (RFC 8292). Kept for hours: Apple refuses senders that make a new one too often.
    string Token(string service)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            if (_tokens.TryGetValue(service, out var t) && t.Until > now) return t.Token;
            var claims = JsonSerializer.SerializeToUtf8Bytes(new { aud = service, exp = new DateTimeOffset(now.AddHours(12)).ToUnixTimeSeconds(), sub = $"https://github.com/{Updates.Repo}" });
            var signed = Text("""{"typ":"JWT","alg":"ES256"}"""u8) + "." + Text(claims);
            var token = signed + "." + Text(Key.SignData(Encoding.ASCII.GetBytes(signed), HashAlgorithmName.SHA256));
            _tokens[service] = (token, now.AddHours(11));
            return token;
        }
    }

    /// RFC 8291: only the browser that made `device` and `auth` can read the message.
    internal static byte[] Encrypt(ReadOnlySpan<byte> message, byte[] device, byte[] auth, ECDiffieHellman? sender = null, byte[]? salt = null)
    {
        if (device is not [4, ..] || device.Length != 65 || auth.Length != 16) throw new CryptographicException("not a P-256 key and a 16-byte secret");
        using var own = sender ?? ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = device[1..33], Y = device[33..] } });
        var ownKey = Raw(own.ExportParameters(false).Q);
        salt ??= RandomNumberGenerator.GetBytes(16);
        var secret = HKDF.DeriveKey(HashAlgorithmName.SHA256, own.DeriveRawSecretAgreement(other.PublicKey), 32, auth, [.. "WebPush: info\0"u8, .. device, .. ownKey]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());
        // RFC 8188, a single record: salt, record size, sender's key, then the text with its end mark
        byte[] head = [.. salt, 0, 0, 16, 0, 65, .. ownKey], text = [.. message, 2];
        var body = new byte[head.Length + text.Length + 16];
        head.CopyTo(body, 0);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, text, body.AsSpan(head.Length, text.Length), body.AsSpan(head.Length + text.Length));
        return body;
    }

    public static void Map(WebApplication app)
    {
        var push = app.Services.GetRequiredService<Push>();
        // no key on the PC itself, which has nobody to tell from afar. `remembered`: they last as long as the session, and one that ends by itself in half an hour is no use
        app.MapGet("/api/push", (HttpContext ctx) => new { key = Nodes.IsThisPc(AuthApi.ClientIp(ctx)) ? null : push.PublicKey, remembered = ctx.Current()!.Remember });
        app.MapPost("/api/push", (HttpContext ctx, Req r) =>
            !ctx.Current()!.Remember ? Results.BadRequest(new { error = "Notifications need a remembered device: sign in again with “Remember this device” on" })
            : push.Add(r, ctx.Current()!.Hash, ctx.Request.Headers.Origin.ToString()) ? Results.Ok() : Results.BadRequest(new { error = "This browser's notifications are not supported" }));
        app.MapPost("/api/push/off", (HttpContext ctx) => { push.Remove(ctx.Current()!.Hash); return Results.Ok(); });
    }
}
