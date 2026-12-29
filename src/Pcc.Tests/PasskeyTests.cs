using System.Buffers.Binary;
using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Pcc.Auth;
using Pcc.Core;

/// Remembered devices, and Face ID or a fingerprint in place of the password.
[Collection("server")] // the integration tests replace Nodes.Whois and TailscaleProxy.Check, which are static
public class PasskeyTests
{
    const string Host = "pc.tail1.ts.net", Origin = "https://" + Host, Phone = "100.99.0.1", Tablet = "100.99.0.2";

    /// A phone: one key, whose answers can be wrong on purpose.
    sealed class Device : IDisposable
    {
        readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        readonly byte[] _id = RandomNumberGenerator.GetBytes(20);
        public uint Uses;
        public string Id => Base64Url.EncodeToString(_id);
        public byte[] Key => _key.ExportSubjectPublicKeyInfo();

        static byte[] Client(string type, string challenge, string origin, string extra) =>
            Encoding.UTF8.GetBytes($$"""{"type":"{{type}}","challenge":"{{challenge}}","origin":"{{origin}}"{{extra}}}""");
        static byte[] Auth(string rp, byte flags, uint count, byte[] rest)
        {
            var n = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(n, count);
            return [.. SHA256.HashData(Encoding.UTF8.GetBytes(rp)), flags, .. n, .. rest];
        }

        public Passkeys.Reply New(string challenge, string rp = Host, string origin = Origin, string type = "webauthn.create", byte flags = 0x45, int alg = -7, byte[]? key = null) =>
            new(Id, Base64Url.EncodeToString(Client(type, challenge, origin, ",\"crossOrigin\":false")),
                Base64Url.EncodeToString(Auth(rp, flags, Uses, [.. new byte[16], 0, (byte)_id.Length, .. _id, 0xa5])), null, Base64Url.EncodeToString(key ?? Key), alg);

        public Passkeys.Reply Sign(string challenge, string rp = Host, string origin = Origin, string type = "webauthn.get", byte flags = 0x05, string extra = "", uint? count = null)
        {
            var client = Client(type, challenge, origin, extra);
            var auth = Auth(rp, flags, count ?? Uses, []);
            var signature = _key.SignData([.. auth, .. SHA256.HashData(client)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            return new(Id, Base64Url.EncodeToString(client), Base64Url.EncodeToString(auth), Base64Url.EncodeToString(signature));
        }
        public void Dispose() => _key.Dispose();
    }

    static Db Temp() => new(Path.Combine(Directory.CreateTempSubdirectory("pcc-test").FullName, "pcc.db"));

    /// The official test vectors (W3C WebAuthn Level 3, 16.7): a signature made by somebody else's code.
    [Fact]
    public void The_official_vector_is_accepted()
    {
        const string challenge = "sRBvpGpXvvF4FRHAVX3ImKA0E9Xw8X0kRjDBlMfhrbU";
        var auth = Convert.FromHexString("bfabc37432958b063360d3ad6461c9c4735ae7f8edd46592a5e0f01452b2e4b50d00000000");
        var client = Convert.FromHexString("7b2274797065223a22776562617574686e2e676574222c226368616c6c656e6765223a2273524276704770587676463446524841565833496d4b4130453958773858306b526a44426c4d6668726255222c226f726967696e223a2268747470733a2f2f6578616d706c652e6f7267222c2263726f73734f726967696e223a66616c73652c22657874726144617461223a22636c69656e74446174614a534f4e206d617920626520657874656e6465642077697468206164646974696f6e616c206669656c647320696e20746865206675747572652c207375636820617320746869733a20415a4d77794d78496244382d756775464e7036723851227d");
        var signature = Convert.FromHexString("30450220694969d3ee928de6f02ef23a9c644d7d779916451734a94b432542f498a1ebe90221008b0819c824218a97152cd099c55bfb1477b29d900a49a64018314f9bfccda163");
        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint {
            X = Convert.FromHexString("1cf27f25da591208a4239c2e324f104f585525479a29edeedd830f48e77aeae5"), Y = Convert.FromHexString("59e4b7da6c0106e206ce390c93ab98a15a5ec3887e57f0cc2bece803b920c423") } });
        var spki = key.ExportSubjectPublicKeyInfo();

        Assert.True(Passkeys.Genuine(client, auth, "webauthn.get", challenge, "https://example.org", "example.org"));
        Assert.True(Passkeys.Signed(-7, spki, auth, client, signature));
        client[^2] ^= 1;
        Assert.False(Passkeys.Signed(-7, spki, auth, client, signature));
        Assert.False(Passkeys.Signed(-257, spki, auth, client, signature)); // the key of another algorithm
    }

    [Fact]
    public void Windows_hello_can_sign_with_rsa()
    {
        using var rsa = RSA.Create(2048);
        byte[] auth = [1, 2, 3], client = [4, 5];
        var signature = rsa.SignData([.. auth, .. SHA256.HashData(client)], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        Assert.True(Passkeys.Signed(-257, rsa.ExportSubjectPublicKeyInfo(), auth, client, signature));
        Assert.False(Passkeys.Signed(-257, rsa.ExportSubjectPublicKeyInfo(), auth, [4, 6], signature));
        using var weak = RSA.Create(1024);
        Assert.False(Passkeys.Signed(-257, weak.ExportSubjectPublicKeyInfo(), auth, client, weak.SignData([.. auth, .. SHA256.HashData(client)], HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)));
    }

    [Fact]
    public void A_key_works_only_from_its_device_and_only_when_the_owner_is_recognized()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var keys = new Passkeys(Temp(), () => now);
        using var phone = new Device();
        Assert.False(keys.Add(phone.New("never asked"), "s", "phone", Origin, Host, null));
        foreach (var wrong in new Func<string, Passkeys.Reply>[]
        {
            c => phone.New(c, type: "webauthn.get"), c => phone.New(c, origin: "https://evil.ts.net"), c => phone.New(c, rp: "other.ts.net"),
            c => phone.New(c, flags: 0x41) /* tapped, not recognized */, c => phone.New(c, flags: 0x05) /* no key in it */, c => phone.New(c, alg: -8), c => phone.New(c, key: [1, 2, 3]), c => phone.New(c, key: [.. phone.Key[..^64], .. new byte[64]]) /* not on the curve */,
            c => phone.New(c) with { Id = Base64Url.EncodeToString(new byte[20]) }, c => phone.New(c) with { Key = null }, c => phone.New(c) with { AuthData = "" }, c => phone.New(c) with { ClientData = "!" },
        })
            Assert.False(keys.Add(wrong(keys.Ask("s")), "s", "phone", Origin, Host, null));
        Assert.False(keys.Any(Host));
        Assert.True(keys.Add(phone.New(keys.Ask("s")), "s", "phone", Origin, Host, "iPhone · Safari"));
        Assert.False(keys.Add(phone.New(keys.Ask("s")), "s", "tablet", Origin, Host, null)); // the same key does not change owner
        Assert.Equal([phone.Id], keys.For("phone", Host));
        Assert.Empty(keys.For("tablet", Host));
        Assert.Empty(keys.For("phone", "pc2.tail1.ts.net"));
        Assert.Empty(keys.For(null, Host));

        Assert.True(keys.Check(phone.Sign(keys.Ask("phone")), "phone", Origin, Host));
        foreach (var wrong in new Func<string, Passkeys.Reply>[]
        {
            c => phone.Sign(c, type: "webauthn.create"), c => phone.Sign(c, origin: "https://evil.ts.net"), c => phone.Sign(c, rp: "other.ts.net"),
            c => phone.Sign(c, flags: 0x01) /* tapped, not recognized */, c => phone.Sign(c, flags: 0x04), c => phone.Sign(c, flags: 0x15) /* backed up but it cannot be */,
            c => phone.Sign(c, extra: ",\"crossOrigin\":true"), c => phone.Sign("another question"), c => phone.Sign(c) with { Signature = Base64Url.EncodeToString(new byte[70]) }, c => phone.Sign(c) with { Signature = null },
            c => phone.Sign(c) with { ClientData = Base64Url.EncodeToString("[]"u8) }, c => phone.Sign(c) with { Id = "AAAA" },
        })
            Assert.False(keys.Check(wrong(keys.Ask("phone")), "phone", Origin, Host));

        var answer = phone.Sign(keys.Ask("phone"));
        Assert.False(keys.Check(answer, "tablet", Origin, Host)); // copied to another device
        Assert.True(keys.Check(answer, "phone", Origin, Host));
        Assert.False(keys.Check(answer, "phone", Origin, Host)); // replayed
        answer = phone.Sign(keys.Ask("phone"));
        now = now.AddMinutes(6);
        Assert.False(keys.Check(answer, "phone", Origin, Host)); // too late
        var first = keys.Ask("phone");
        keys.Ask("phone");
        Assert.False(keys.Check(phone.Sign(first), "phone", Origin, Host)); // a newer question took its place

        phone.Uses = 5; // a key that counts its uses, and a copy of it left behind
        Assert.True(keys.Check(phone.Sign(keys.Ask("phone")), "phone", Origin, Host));
        Assert.False(keys.Check(phone.Sign(keys.Ask("phone"), count: 5), "phone", Origin, Host));
        Assert.False(keys.Check(phone.Sign(keys.Ask("phone"), count: 0), "phone", Origin, Host));
        Assert.True(keys.Check(phone.Sign(keys.Ask("phone"), count: 6), "phone", Origin, Host));

        Assert.Equal(1, keys.Drop(n => n == "phone"));
        Assert.False(keys.Check(phone.Sign(keys.Ask("phone"), count: 7), "phone", Origin, Host));
    }

    [Fact]
    public void A_remembered_device_stays_signed_in_until_it_is_not_used_for_90_days()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var s = new Sessions(Temp(), () => now);
        var phone = s.Create(Phone, null, "phone", remember: true);
        var other = s.Create(Tablet, null, "tablet");
        now = now.AddMinutes(31);
        s.Purge();
        Assert.Null(s.Validate(other));
        Assert.True(s.Validate(phone)!.Remember);
        for (var i = 0; i < 9; i++) { now = now.AddDays(89); s.Purge(); Assert.NotNull(s.Validate(phone)); } // over two years
        Assert.False(s.IsConfirmed(s.Validate(phone)!)); // signed in, but the password is still asked
        now = now.AddDays(91);
        Assert.Null(s.Validate(phone));
        phone = s.Create(Phone, null, "phone", remember: true);
        now = now.AddDays(91);
        Assert.Empty(s.List());

        // a browser that lost its cookie signs in again: its old session does not stay in the list, the others do
        s.Create(Phone, "Safari", "phone", remember: true);
        s.Create(Phone, "Chrome", "phone", remember: true);
        s.Create(Tablet, "Safari", "tablet", remember: true);
        s.Create(Phone, "Safari", "phone", remember: true); // the same day: perhaps a second window
        Assert.Equal(4, s.List().Count);
        now = now.AddDays(2);
        s.Create(Phone, "Safari", "phone", remember: true);
        Assert.Equal(3, s.List().Count);
    }

    /// A body that keeps its end for later: the PC has already let the request in.
    sealed class Held : HttpContent
    {
        readonly byte[] _json;
        public readonly TaskCompletionSource End = new();
        public Held(object body) { _json = JsonSerializer.SerializeToUtf8Bytes(body, JsonSerializerOptions.Web); Headers.ContentType = new("application/json"); }
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(_json.AsMemory(..^1));
            await stream.FlushAsync();
            await End.Task;
            await stream.WriteAsync(_json.AsMemory(^1..));
        }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    internal static byte[] FromBase32(string s)
    {
        var bits = string.Concat(s.Select(c => Convert.ToString("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c), 2).PadLeft(5, '0')));
        return [.. Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2))];
    }

    /// The app as the phone and the tablet see it, through `tailscale serve`.
    sealed class Remote(string url, string ip) : IDisposable
    {
        readonly HttpClient _http = new(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(url) };
        public string? Session, SetCookie;
        public async Task<(HttpStatusCode Status, JsonElement Body)> Send(string method, string path, object? body = null, string? origin = Origin)
        {
            using var m = new HttpRequestMessage(new HttpMethod(method), path) { Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body)) };
            m.Headers.Host = Host;
            m.Headers.Add("X-PCC", "1");
            m.Headers.Add("X-Forwarded-For", ip);
            m.Headers.Add("User-Agent", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) Version/18.0 Safari/604.1");
            if (origin is not null) m.Headers.Add("Origin", origin);
            if (Session is not null) m.Headers.Add("Cookie", $"{AuthApi.Cookie}={Session}");
            using var r = await _http.SendAsync(m);
            SetCookie = r.Headers.TryGetValues("Set-Cookie", out var c) ? c.Single() : null;
            if (SetCookie is not null) Session = SetCookie.Split(';')[0].Split('=', 2)[1];
            var text = await r.Content.ReadAsStringAsync();
            return (r.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
        }
        public async Task<HttpStatusCode> Post(string path, object? body = null, string? origin = Origin) => (await Send("POST", path, body ?? new { }, origin)).Status;
        public async Task<JsonElement> Get(string path) => (await Send("GET", path)).Body;
        public async Task<string> Ask(string path, object? body = null) => (await Send("POST", path, body ?? new { })).Body.GetProperty("challenge").GetString()!;
        public void Dispose() => _http.Dispose();
    }

    [Fact]
    public async Task Face_id_in_place_of_the_password_until_the_device_is_disconnected()
    {
        const string password = "a password for this test";
        var (whois, check) = (Nodes.Whois, TailscaleProxy.Check);
        Nodes.Whois = ip => ip switch { Phone => "phone", Tablet => "tablet", _ => null };
        TailscaleProxy.Check = _ => true;
        try
        {
            Db? db = null;
            var dir = Directory.CreateTempSubdirectory().FullName;
            var (app, url, _) = await SecurityTests.Start(a =>
            {
                db = (Db)a.Services.GetService(typeof(Db))!;
                db.Set("password", Passwords.Hash(password));
                AuthApi.Map(a, dir);
            });
            await using var _app = app;
            using var phone = new Remote(url, Phone);
            using var tablet = new Remote(url, Tablet);
            using var face = new Device();
            using var other = new Device();

            // signing in: a session cookie as before, or one that stays
            Assert.True((await phone.Get("/api/auth/state")).GetProperty("remember").GetBoolean());
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/login", new { password }));
            Assert.DoesNotContain("max-age", phone.SetCookie);
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/logout"));
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/login", new { password, remember = true }));
            Assert.Contains("max-age=34560000", phone.SetCookie);
            Assert.True((await phone.Get("/api/auth/state")).GetProperty("authenticated").GetBoolean());
            Assert.Contains("max-age=34560000", phone.SetCookie); // renewed at each visit
            Assert.Equal(HttpStatusCode.OK, await tablet.Post("/api/auth/login", new { password, remember = true }));

            // adding a key takes the password; nothing else opens before
            Assert.Equal(HttpStatusCode.Unauthorized, await phone.Post("/api/auth/passkey/ask"));
            Assert.Equal(HttpStatusCode.Forbidden, await phone.Post("/api/auth/passkey/new"));
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/confirm", new { password }));
            Assert.False((await phone.Get("/api/auth/state")).GetProperty("passkey").GetBoolean());
            var asked = await phone.Ask("/api/auth/passkey/new");
            Assert.Equal(HttpStatusCode.BadRequest, await tablet.Post("/api/auth/passkey/add", face.New(asked))); // another session's question
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/passkey/add", face.New(asked)));
            Assert.Equal(HttpStatusCode.BadRequest, await phone.Post("/api/auth/passkey/add", other.New(asked))); // one question, one key
            Assert.True((await phone.Get("/api/auth/state")).GetProperty("passkey").GetBoolean());
            Assert.False((await tablet.Get("/api/auth/state")).GetProperty("passkey").GetBoolean());

            // confirming with it
            db!.Exec("update sessions set confirmed_at=0");
            Assert.Equal(HttpStatusCode.Forbidden, await phone.Post("/api/auth/passkey/new"));
            Assert.Equal(HttpStatusCode.Unauthorized, await phone.Post("/api/auth/passkey/confirm", face.Sign(await phone.Ask("/api/auth/passkey/ask")), origin: null));
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/passkey/confirm", face.Sign(await phone.Ask("/api/auth/passkey/ask"))));
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/passkey/new"));

            // signed out, it comes back with the face alone; the tablet with the same answer does not
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/logout"));
            phone.Session = null;
            Assert.Equal(HttpStatusCode.Unauthorized, await phone.Post("/api/auth/passkey/confirm", face.Sign(await phone.Ask("/api/auth/passkey/ask"))));
            var answer = face.Sign(await phone.Ask("/api/auth/passkey/ask")) with { Remember = true };
            Assert.Equal(HttpStatusCode.Unauthorized, await tablet.Post("/api/auth/passkey/login", answer));
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/passkey/login", answer));
            Assert.Contains("max-age", phone.SetCookie);
            Assert.True((await phone.Get("/api/auth/state")).GetProperty("authenticated").GetBoolean());

            // blocked from the PC: not even with the face
            AuthApi.SetPaused(db, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await phone.Post("/api/auth/passkey/login", face.Sign(await phone.Ask("/api/auth/passkey/ask"))));
            AuthApi.SetPaused(db, 0);

            // signed out it is still in the list, because it could come back; disconnected from the tablet it cannot
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/logout"));
            phone.Session = null;
            var listed = (await tablet.Get("/api/auth/sessions")).EnumerateArray().Single(s => s.GetProperty("signedOut").GetBoolean());
            Assert.Equal("iPhone · Safari", listed.GetProperty("device").GetString());
            Assert.StartsWith("key:", listed.GetProperty("id").GetString()); // chosen by the device: never the same as a session's
            Assert.Equal(HttpStatusCode.Forbidden, await tablet.Post("/api/auth/sessions/revoke", new { id = listed.GetProperty("id").GetString() }));
            Assert.Equal(HttpStatusCode.OK, await tablet.Post("/api/auth/confirm", new { password }));
            Assert.Equal(HttpStatusCode.OK, await tablet.Post("/api/auth/sessions/revoke", new { id = listed.GetProperty("id").GetString() }));
            Assert.Equal(HttpStatusCode.Unauthorized, await phone.Post("/api/auth/passkey/ask"));
            Assert.Single((await tablet.Get("/api/auth/sessions")).EnumerateArray());

            // disconnected while signed in (also when it has another session), by a new password and by the second step: the key goes too
            using var again = new Remote(url, Phone);
            Assert.Equal(HttpStatusCode.OK, await again.Post("/api/auth/login", new { password }));
            string[] recovery = [];
            foreach (var end in new Func<Task<HttpStatusCode>>[]
            {
                () => tablet.Post("/api/auth/sessions/revoke", new { id = AuthApi.Owner(Passwords.Sha256(phone.Session!)) }),
                () => tablet.Post("/api/auth/sessions/revoke", new { all = true }),
                () => tablet.Post("/api/auth/password", new { current = password, password }),
                async () =>
                {
                    var secret = FromBase32((await tablet.Send("POST", "/api/auth/totp/begin", new { })).Body.GetProperty("secret").GetString()!);
                    var (status, body) = await tablet.Send("POST", "/api/auth/totp/enable", new { code = Totp.Code(secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) });
                    recovery = body.GetProperty("recovery").Deserialize<string[]>()!;
                    return status;
                },
            })
            {
                Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/login", new { password, remember = true }));
                Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/confirm", new { password }));
                Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/passkey/add", face.New(await phone.Ask("/api/auth/passkey/new"))));
                var late = new Held(other.New(await phone.Ask("/api/auth/passkey/new"))); // one more key, on its way while the device is being disconnected
                var adding = phone.Post("/api/auth/passkey/add", late);
                await Task.Delay(200);
                Assert.Equal(HttpStatusCode.OK, await end());
                late.End.SetResult();
                Assert.Equal(HttpStatusCode.Unauthorized, await adding);
                Assert.False((await phone.Get("/api/auth/state")).GetProperty("authenticated").GetBoolean());
                Assert.Equal(HttpStatusCode.Unauthorized, await phone.Post("/api/auth/passkey/ask"));
            }

            // with the second step on, the password alone cannot add a key
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/login", new { password, code = recovery[1] }));
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/confirm", new { password }));
            var refused = await phone.Send("POST", "/api/auth/passkey/new", new { });
            Assert.True(refused.Status == HttpStatusCode.Unauthorized && refused.Body.GetProperty("totp").GetBoolean());
            Assert.Equal(HttpStatusCode.Unauthorized, await phone.Post("/api/auth/passkey/new", new { code = "000000" }));
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/passkey/add", face.New(await phone.Ask("/api/auth/passkey/new", new { code = recovery[0] }))));

            // the others are told of a new device, and of one that comes back after being disconnected on purpose: tablet once, phone once and after each of three times
            Assert.Equal(5L, db.Scalar("select count(*) from events where message like 'New device signed in%'"));

            // turned off by its owner
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/passkey/off"));
            Assert.False((await phone.Get("/api/auth/state")).GetProperty("passkey").GetBoolean());

            // the password was reset on the PC, but a sign-in that was under way left the tablet inside: it ends with the new password, like its key
            Assert.Equal(HttpStatusCode.OK, await tablet.Post("/api/auth/passkey/add", other.New(await tablet.Ask("/api/auth/passkey/new", new { code = recovery[2] }))));
            db.Set("password", null);
            Assert.Equal(HttpStatusCode.OK, await phone.Post("/api/auth/setup", new { code = Codes.Ensure(dir), password }));
            Assert.True((await phone.Get("/api/auth/state")).GetProperty("authenticated").GetBoolean());
            Assert.False((await tablet.Get("/api/auth/state")).GetProperty("authenticated").GetBoolean());
            Assert.Equal(0L, db.Scalar("select count(*) from passkeys"));
        }
        finally { Nodes.Whois = whois; TailscaleProxy.Check = check; }
    }

    /// A cookie kept on the PC's own disk would let any program of its user drive the PC, and so would a key: there neither exists.
    [Fact]
    public async Task The_pc_itself_and_an_unknown_device_are_never_remembered_and_have_no_key()
    {
        const string password = "a password for this test";
        var (whois, check) = (Nodes.Whois, TailscaleProxy.Check);
        Nodes.Whois = _ => null;
        TailscaleProxy.Check = _ => true;
        try
        {
            var (app, url, _) = await SecurityTests.Start(a =>
            {
                ((Db)a.Services.GetService(typeof(Db))!).Set("password", Passwords.Hash(password));
                AuthApi.Map(a, Path.GetTempPath());
            });
            await using var _app = app;
            foreach (var ip in new[] { "127.0.0.1", "100.99.0.9" })
            {
                using var here = new Remote(url, ip);
                Assert.Equal(ip != "127.0.0.1", (await here.Get("/api/auth/state")).GetProperty("remember").GetBoolean());
                Assert.Equal(HttpStatusCode.OK, await here.Post("/api/auth/login", new { password, remember = true }));
                Assert.DoesNotContain("max-age", here.SetCookie);
                Assert.Equal(HttpStatusCode.OK, await here.Post("/api/auth/confirm", new { password }));
                Assert.Equal(HttpStatusCode.ServiceUnavailable, await here.Post("/api/auth/passkey/new"));
                Assert.Equal(HttpStatusCode.ServiceUnavailable, await here.Post("/api/auth/passkey/off"));
            }
        }
        finally { Nodes.Whois = whois; TailscaleProxy.Check = check; }
    }
}
