using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc.Agents;
using Pcc.Auth;
using Pcc.Core;
using Pcc.Monitoring;

/// Notifications with the app closed. No test reaches a real push service: what the PC sends ends in PushServer.
[Collection("server")]
public class PushTests
{
    sealed record Sent(Uri Url, Dictionary<string, string> Headers, byte[] Body);
    sealed class PushServer : HttpMessageHandler
    {
        public readonly ConcurrentQueue<Sent> Got = new();
        public HttpStatusCode Answer = HttpStatusCode.Created;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Got.Enqueue(new(r.RequestUri!, r.Headers.Concat(r.Content!.Headers).ToDictionary(h => h.Key, h => string.Join(",", h.Value)), await r.Content.ReadAsByteArrayAsync(ct)));
            return new(Answer);
        }
        public async Task<Sent> Next()
        {
            for (var i = 0; i < 250; i++, await Task.Delay(20)) if (Got.TryDequeue(out var s)) return s;
            throw new TimeoutException("nothing was sent");
        }
        /// Nothing more on its way.
        public async Task Quiet() { await Task.Delay(300); Assert.Empty(Got); }
    }

    /// A browser: it makes the keys, and reads what is sent to it.
    sealed class Browser(string endpoint)
    {
        readonly ECDiffieHellman _key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        readonly byte[] _auth = RandomNumberGenerator.GetBytes(16);
        static byte[] Raw(ECPoint p) => [4, .. p.X!, .. p.Y!];
        public Push.Req Subscription(string lang = "en") => new(endpoint, Base64Url.EncodeToString(Raw(_key.ExportParameters(false).Q)), Base64Url.EncodeToString(_auth), lang);

        public JsonNode Read(byte[] body)
        {
            var (salt, sender) = (body[..16], body[21..86]);
            using var pc = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = sender[1..33], Y = sender[33..] } });
            byte[] Derive(byte[] from, int length, byte[] with, ReadOnlySpan<byte> info) => HKDF.DeriveKey(HashAlgorithmName.SHA256, from, length, with, info.ToArray());
            var secret = Derive(_key.DeriveRawSecretAgreement(pc.PublicKey), 32, _auth, [.. "WebPush: info\0"u8, .. Raw(_key.ExportParameters(false).Q), .. sender]);
            using var aes = new AesGcm(Derive(secret, 16, salt, "Content-Encoding: aes128gcm\0"u8), 16);
            var text = new byte[body.Length - 86 - 16];
            aes.Decrypt(Derive(secret, 12, salt, "Content-Encoding: nonce\0"u8), body.AsSpan(86, text.Length), body.AsSpan(86 + text.Length), text);
            return JsonNode.Parse(text.AsSpan(..^1))!["notification"]!;
        }
    }

    sealed class Pc : IDisposable
    {
        readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();
        public readonly Db Db;
        public readonly Hub Hub = new();
        public readonly Sessions Sessions;
        public readonly PushServer Server = new();
        public readonly Push Push;
        public readonly Events Events;
        public Pc(int wait = 5)
        {
            Db = new Db(Path.Combine(_dir.FullName, "t.db"), wait);
            Sessions = new Sessions(Db);
            Push = new Push(Db, Hub, Sessions, NullLogger<Push>.Instance, Server);
            Events = new Events(Db, Hub, push: Push);
        }
        /// A device that is signed in and wants them.
        public (Browser Browser, string Hash) Device(string node, string lang = "en")
        {
            var hash = Passwords.Sha256(Sessions.Create("100.64.0.1", node, node, remember: true));
            var b = new Browser("https://web.push.apple.com/" + node);
            Assert.True(Push.Add(b.Subscription(lang), hash, "https://pc.example.ts.net"));
            return (b, hash);
        }
        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { _dir.Delete(true); } catch { }
        }
    }

    static byte[] B(string s) => Base64Url.DecodeFromChars(s);

    /// RFC 8291, section 5.
    [Fact]
    public void The_message_is_encrypted_as_in_the_standards_example()
    {
        var pc = B("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = B("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"), Q = new() { X = pc[1..33], Y = pc[33..] } });
        var body = Push.Encrypt("When I grow up, I want to be a watermelon"u8, B("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"), B("BTBZMqHH6r4Tts7J_aSIgg"), sender, B("DGv6ra1nlYgDCS1FRnbzlw"));
        Assert.Equal("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN", Base64Url.EncodeToString(body));
    }

    [Theory]
    [InlineData("https://web.push.apple.com/QGuW", true)]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/gAAA", true)]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=BQ", true)]
    [InlineData("http://web.push.apple.com/QGuW", false)]
    [InlineData("https://web.push.apple.com:8443/QGuW", false)]
    [InlineData("https://127.0.0.1/", false)]
    [InlineData("https://192.168.1.1/fcm.googleapis.com", false)]
    [InlineData("https://fcm.googleapis.com@example.com/", false)]
    [InlineData("https://fcm.googleapis.com.example.com/", false)]
    [InlineData("https://example.com/#.push.apple.com", false)]
    [InlineData("https://example.com?.push.apple.com", false)]
    [InlineData("https://example.com\\.push.apple.com/", false)]
    [InlineData("https://evilpush.apple.com.example.com/", false)]
    public void The_PC_knocks_only_at_the_browsers_own_servers(string url, bool known) => Assert.Equal(known, Uri.TryCreate(url, UriKind.Absolute, out var u) && Push.Known(u));

    [Fact]
    public async Task An_event_reaches_the_device_in_its_language_and_says_who_sent_it()
    {
        using var pc = new Pc();
        var (phone, _) = pc.Device("phone", "it");
        var (tablet, _) = pc.Device("tablet", "xx"); // a language the PC does not have
        pc.Events.Add("info", "job", $"{"HandBrake {0}"} has closed"); // in the list only
        pc.Events.Add("info", "job", $"{"HandBrake {0}"} has closed", notify: true);

        var got = new[] { await pc.Server.Next(), await pc.Server.Next() }.OrderBy(s => s.Url.AbsolutePath).ToArray(); // /phone, /tablet
        await pc.Server.Quiet();
        var n = phone.Read(got[0].Body);
        Assert.Equal(("PC Control Center", "HandBrake {0} si è chiuso", "https://pc.example.ts.net/notifications"), ((string?)n["title"], (string?)n["body"], (string?)n["navigate"]));
        Assert.Equal("HandBrake {0} has closed", (string?)tablet.Read(got[1].Body)["body"]);
        Assert.ThrowsAny<CryptographicException>(() => tablet.Read(got[0].Body));

        var h = got[0].Headers;
        Assert.Equal(("aes128gcm", "high"), (h["Content-Encoding"], h["Urgency"]));
        Assert.True(int.Parse(h["TTL"]) > 0);
        var auth = System.Text.RegularExpressions.Regex.Match(h["Authorization"], "^vapid t=(([^.]+)\\.([^.]+))\\.([^.]+), k=(.+)$").Groups;
        Assert.Equal(pc.Push.PublicKey, auth[5].Value);
        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new() { X = B(auth[5].Value)[1..33], Y = B(auth[5].Value)[33..] } });
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes(auth[1].Value), B(auth[4].Value), HashAlgorithmName.SHA256));
        var claims = JsonNode.Parse(B(auth[3].Value))!;
        Assert.Equal("https://web.push.apple.com", (string?)claims["aud"]);
        Assert.StartsWith("https://", (string?)claims["sub"]);
        Assert.InRange((long)claims["exp"]!, DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeSeconds());
        Assert.Equal(h["Authorization"], got[1].Headers["Authorization"]); // Apple refuses who makes a new one each time
        // the PC's key outlives a restart: the devices accept no other
        Assert.Equal(pc.Push.PublicKey, new Push(pc.Db, pc.Hub, pc.Sessions, NullLogger<Push>.Instance, pc.Server).PublicKey);
    }

    [Fact]
    public async Task A_device_gets_them_as_long_as_its_session_lasts()
    {
        using var pc = new Pc();
        var (_, phone) = pc.Device("phone");
        var (_, tablet) = pc.Device("tablet");
        async Task<string[]> Ring(string? except = null)
        {
            pc.Events.Add("info", "job", "x", notify: true, except: except);
            var got = new List<string> { (await pc.Server.Next()).Url.AbsolutePath };
            await Task.Delay(300);
            while (pc.Server.Got.TryDequeue(out var s)) got.Add(s.Url.AbsolutePath);
            return [.. got.Order()];
        }
        Assert.Equal(["/phone", "/tablet"], await Ring());
        Assert.Equal(["/tablet"], await Ring(except: "phone")); // it already knows

        AuthApi.SetPaused(pc.Db, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60); // remote access blocked from the PC
        pc.Events.Add("info", "job", "x", notify: true);
        await pc.Server.Quiet();
        AuthApi.SetPaused(pc.Db, 0);

        pc.Sessions.Delete(phone); // signed out, there or from another device
        Assert.Equal(["/tablet"], await Ring());

        pc.Server.Answer = HttpStatusCode.Gone; // turned off on the device itself
        await Ring();
        for (var i = 0; i < 100 && pc.Push.Any; i++) await Task.Delay(20);
        Assert.False(pc.Push.Any);

        pc.Device("tablet");
        pc.Db.Exec("update sessions set last_seen=0"); // nobody opened the app for months
        pc.Events.Add("info", "job", "x", notify: true);
        await pc.Server.Quiet();
        Assert.False(pc.Push.Any);
    }

    /// Whoever changes how one signs in sends the others away: if it was not the owner, the phone is how they find out.
    [Fact]
    public async Task A_device_is_told_why_it_was_signed_out()
    {
        const string password = "a password for this test";
        var server = new PushServer();
        Db db = null!;
        Push push = null!;
        var (app, url, sessions) = await SecurityTests.Start(a =>
        {
            db = a.Services.GetRequiredService<Db>();
            push = a.Services.GetRequiredService<Push>();
            db.Set("password", Passwords.Hash(password));
            AuthApi.Map(a, Directory.CreateTempSubdirectory().FullName);
        }, server);
        await using var _ = app;
        var me = sessions.Create("127.0.0.1", "test", "local");
        sessions.Confirm(Passwords.Sha256(me));
        using var http = new HttpClient { BaseAddress = new Uri(url) };
        http.DefaultRequestHeaders.Add("X-PCC", "1");
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={me}");
        server.Answer = HttpStatusCode.ServiceUnavailable; // the first try of each goes wrong
        async Task<string?> Told(Func<Task<HttpResponseMessage>> change)
        {
            var phone = new Browser("https://web.push.apple.com/phone");
            Assert.True(push.Add(phone.Subscription(), Passwords.Sha256(sessions.Create("100.64.0.1", "phone", "phone", remember: true)), "https://pc.example.ts.net"));
            Assert.Equal(HttpStatusCode.OK, (await change()).StatusCode);
            Assert.False(push.Any); // signed out
            await server.Next();
            for (var i = 0; i < 100 && server.Got.IsEmpty; i++) await Task.Delay(100); // again after 5 s
            return (string?)phone.Read((await server.Next()).Body)["body"];
        }
        Assert.Equal("Password changed; other sessions were signed out", await Told(() => http.PostAsJsonAsync("/api/auth/password", new { current = password, password })));
        var secret = PasskeyTests.FromBase32((string)(await (await http.PostAsync("/api/auth/totp/begin", null)).Content.ReadFromJsonAsync<JsonNode>())!["secret"]!);
        Assert.Equal("Two-step verification enabled; other sessions were signed out",
            await Told(() => http.PostAsJsonAsync("/api/auth/totp/enable", new { code = Totp.Code(secret, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30) })));
    }

    [Fact]
    public async Task A_program_gone_wrong_does_not_ring_all_night()
    {
        using var pc = new Pc();
        pc.Device("phone");
        for (var i = 0; i < 40; i++) pc.Events.Add("info", "job", $"{i}", notify: true);
        for (var i = 0; i < 100 && pc.Server.Got.Count < 20; i++) await Task.Delay(20);
        await Task.Delay(300);
        Assert.Equal(20, pc.Server.Got.Count);
        Assert.Equal(40, pc.Events.List().Count);
        pc.Events.Add("info", "security", "New device", notify: true); // it cannot hide who signs in
        for (var i = 0; i < 100 && pc.Server.Got.Count < 21; i++) await Task.Delay(20);
        Assert.Equal(21, pc.Server.Got.Count);
    }

    /// A page's connection. It answers to what it gets, or it does not: a phone that dropped off the network stays connected for a while.
    sealed class PageSocket(bool answers) : WebSocket
    {
        readonly SemaphoreSlim _got = new(0);
        public override WebSocketState State => WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override void Abort() { }
        public override void Dispose() { }
        public override Task CloseAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus s, string? d, CancellationToken ct) => Task.CompletedTask;
        public override Task SendAsync(ArraySegment<byte> b, WebSocketMessageType t, bool end, CancellationToken ct) { if (answers) _got.Release(); return Task.CompletedTask; }
        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> b, CancellationToken ct)
        {
            await _got.WaitAsync(ct);
            return new(Encoding.UTF8.GetBytes("{}", b), WebSocketMessageType.Text, true);
        }
    }

    [Fact]
    public async Task A_page_in_front_of_somebody_shows_it_instead_unless_it_does_not_answer()
    {
        using var pc = new Pc();
        var (_, phone) = pc.Device("phone");
        async Task With(bool answers, Func<Task> then)
        {
            using var stop = new CancellationTokenSource();
            var run = pc.Hub.Run(new PageSocket(answers), phone, null, stop.Token);
            pc.Events.Add("info", "job", "x", notify: true);
            await then();
            stop.Cancel();
            await run;
        }
        await With(true, async () => { await Task.Delay(1000); await pc.Server.Quiet(); });
        await With(false, async () => { await Task.Delay(1000); await pc.Server.Quiet(); for (var i = 0; i < 100 && pc.Server.Got.IsEmpty; i++) await Task.Delay(100); });
        await pc.Server.Next();
    }

    [Fact]
    public async Task Only_a_remembered_device_can_turn_them_on()
    {
        var (app, url, sessions) = await SecurityTests.Start(Push.Map);
        await using var _ = app;
        HttpClient As(bool remember)
        {
            var http = new HttpClient { BaseAddress = new Uri(url) };
            http.DefaultRequestHeaders.Add("X-PCC", "1");
            http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={sessions.Create("127.0.0.1", "test", "local", remember)}");
            return http;
        }
        var good = new Browser("https://web.push.apple.com/x").Subscription();
        using HttpClient passing = As(false), phone = As(true);
        Assert.Equal(HttpStatusCode.BadRequest, (await passing.PostAsJsonAsync("/api/push", good)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsJsonAsync("/api/push", good)).StatusCode);
        foreach (var bad in new[] { good with { Endpoint = "https://10.0.0.1/" }, good with { Key = good.Key![..^4] }, good with { Key = "B" + new string('A', 86) }, good with { Auth = "AAAA" }, good with { Auth = null }, good with { Key = "è" }, new(null, null, null, null) })
            Assert.True(HttpStatusCode.BadRequest == (await phone.PostAsJsonAsync("/api/push", bad)).StatusCode, bad.ToString());
        Assert.Null((string?)(await phone.GetFromJsonAsync<JsonNode>("/api/push"))!["key"]); // on the PC itself they are not offered
        Assert.Equal(HttpStatusCode.OK, (await phone.PostAsync("/api/push/off", null)).StatusCode);
    }

    [Fact]
    public async Task A_disk_that_stays_full_rings_once_and_heat_every_time()
    {
        using var pc = new Pc();
        var (phone, _) = pc.Device("phone");
        var now = DateTime.UtcNow;
        // `free` percent on C:, for long enough; each time as after a restart
        void Check(double temp, long free, Alerts? alerts = null)
        {
            alerts ??= new Alerts(pc.Events, () => now, pc.Db);
            for (var i = 0; i < 8; i++, now = now.AddSeconds(5))
                alerts.Check(new(0, 0, new CpuInfo("c", 1, 0, temp, null, null), new RamInfo(100, 99), [], [], [new("C", "", 100, free)], [], [], new SensorStatus("x", "ok", null)), new());
        }
        async Task<string> Next() => (string)phone.Read((await pc.Server.Next()).Body)["body"]!;

        var alerts = new Alerts(pc.Events, () => now, pc.Db);
        Check(20, 3, alerts);
        Assert.StartsWith("Disk nearly full on C", await Next());
        Check(20, 3); // the PC started again
        await pc.Server.Quiet(); // memory is full too, all along: in the list only
        Check(20, 50, alerts); // room was made
        Check(20, 3, alerts);
        Assert.StartsWith("Disk nearly full on C", await Next());
        Check(99, 50);
        Check(99, 50);
        Assert.StartsWith("CPU temperature high", await Next());
        Assert.StartsWith("CPU temperature high", await Next());
        now = now.AddDays(8);
        Check(20, 3);
        Assert.StartsWith("Disk nearly full on C", await Next());
        Check(20, 50); // room was made after the PC started again
        Check(20, 3);
        Assert.StartsWith("Disk nearly full on C", await Next());
    }

    /// Nothing can be written for that very reason (here another connection holds the database): it is told all the same.
    [Fact]
    public async Task A_full_disk_does_not_keep_its_own_notices_from_the_phone()
    {
        using var pc = new Pc(wait: 1);
        var (phone, _) = pc.Device("phone");
        _ = pc.Push.PublicKey; // made when the phone asked for them
        async Task<string> Next()
        {
            for (var i = 0; i < 200 && pc.Server.Got.IsEmpty; i++) await Task.Delay(100); // each write waits before it gives up
            return (string)phone.Read((await pc.Server.Next()).Body)["body"]!;
        }
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/k") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        Assert.Null(new Watch(pc.Db, pc.Events).Set(p.Id, true));
        using var full = pc.Db.Open();
        Db.Exec(full, "begin immediate");
        p.StandardInput.Close(); // the export that filled it ends
        Assert.Equal("cmd has closed", await Next());
        var now = DateTime.UtcNow;
        var alerts = new Alerts(pc.Events, () => now, pc.Db);
        for (var i = 0; i < 7; i++, now = now.AddSeconds(5))
            alerts.Check(new(0, 0, new CpuInfo("c", 1, 0, 20, null, null), new RamInfo(100, 10), [], [], [new("C", "", 100, 1)], [], [], new SensorStatus("x", "ok", null)), new());
        Assert.StartsWith("Disk nearly full on C", await Next());
        Db.Exec(full, "rollback");
    }

    /// The event is saved and the list cut after the pages got it: an answer that comes meanwhile is an answer.
    [Fact]
    public async Task A_page_that_answers_at_once_is_not_rung()
    {
        using var pc = new Pc();
        var (_, phone) = pc.Device("phone");
        using var stop = new CancellationTokenSource();
        var run = pc.Hub.Run(new PageSocket(true), phone, null, stop.Token);
        var before = Environment.TickCount64;
        pc.Hub.Broadcast("event", new { });
        await Task.Delay(300); // the disk is slow
        pc.Push.Send("job", ["x"], before);
        await Task.Delay(6000);
        await pc.Server.Quiet();
        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task A_followed_program_says_when_it_closes_also_after_a_restart()
    {
        using Pc pc = new(), before = new();
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/k") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        Assert.Null(new Watch(pc.Db, before.Events).Set(p.Id, true)); // the service that is about to stop
        var watch = new Watch(pc.Db, pc.Events);
        await watch.StartAsync(default);
        Assert.Equal([p.Id], watch.Pids);
        await Task.Delay(200);
        Assert.Empty(pc.Events.List());
        p.StandardInput.Close(); // it ends by itself
        for (var i = 0; i < 250 && pc.Events.List().Count == 0; i++) await Task.Delay(20);
        Assert.Equal(["{0} has closed", "cmd"], pc.Events.List().Single().Parts!);
        Assert.Empty(watch.Pids);

        // closed while the service was not running; its number may be another program's by now
        pc.Db.Set("watch", $$"""[{"Pid":{{Environment.ProcessId}},"Start":"2020-01-01T00:00:00Z","Name":"render"}]""");
        await new Watch(pc.Db, pc.Events).StartAsync(default);
        for (var i = 0; i < 250 && pc.Events.List().Count == 1; i++) await Task.Delay(20);
        Assert.Equal("render has closed", pc.Events.List()[0].Message);

        Assert.NotNull(watch.Set(p.Id, true)); // no longer running
        Assert.Null(watch.Set(Environment.ProcessId, true));
        Assert.Null(watch.Set(Environment.ProcessId, false));
        Assert.Empty(watch.Pids);
    }

    [Fact]
    public async Task Claude_rings_when_it_finishes_or_asks_not_when_it_was_stopped()
    {
        using var pc = new Pc();
        var (phone, _) = pc.Device("phone");
        using var claude = new Claude(pc.Db, pc.Hub, pc.Events, NullLogger<Claude>.Instance);
        var s = new Claude.Session { Id = "a", Cwd = @"C:\work\site", Profile = "ask", Title = "fix the menu" };
        async Task<(string, string)> Next() { var n = phone.Read((await pc.Server.Next()).Body); return ((string)n["body"]!, new Uri((string)n["navigate"]!).AbsolutePath); }
        JsonObject Result(bool error = false) => new() { ["type"] = "result", ["is_error"] = error };

        claude.Handle(s, new() { ["type"] = "control_request", ["request_id"] = "1", ["request"] = new JsonObject { ["subtype"] = "can_use_tool", ["tool_name"] = "Bash" } });
        Assert.Equal(("Claude asks permission for Bash (site)", "/ai"), await Next());
        claude.Handle(s, Result());
        Assert.Equal(("Claude has finished: fix the menu", "/ai"), await Next());
        claude.Handle(s, Result(error: true));
        Assert.Equal(("Claude stopped with an error: fix the menu", "/ai"), await Next());
        claude.Stop(s);
        claude.Handle(s, Result(error: true));
        await pc.Server.Quiet();
        Assert.Equal(3, pc.Events.List().Count);
    }
}
