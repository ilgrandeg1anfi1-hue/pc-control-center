using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Pcc;
using Pcc.Power;
using Pcc.Remote;

// one whole server at a time: LibreHardwareMonitor frees a static buffer on Close, so two in one process corrupt its memory
[Collection("server")]
public class RegressionAuditTests
{
    static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    [Fact]
    public void Wake_shutdown_test_requires_real_os_boot_after_test_start()
    {
        var started = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);
        var test = new Wake.Test(started.ToUnixTimeMilliseconds());

        // Service restart without OS reboot: OS booted earlier than test start -> still pending (null)
        Assert.Null(Wake.EvaluateShutdown(test, started.AddHours(-2)));

        // Real OS boot 3 minutes after shutdown test started -> "online"
        var online = Wake.EvaluateShutdown(test, started.AddMinutes(3));
        Assert.NotNull(online);
        Assert.Equal("online", online!.Result);

        // OS boot 45 minutes later -> "late"
        var late = Wake.EvaluateShutdown(test, started.AddMinutes(45));
        Assert.NotNull(late);
        Assert.Equal("late", late!.Result);
    }

    [Fact]
    public void Remote_routing_and_stale_move_dedup()
    {
        Assert.Equal((byte)2, RemoteApi.Route([1, 1, 0, 0], false)); // Video -> ch 2
        Assert.Equal((byte)0, RemoteApi.Route([2, 0, 0, 0], false)); // Small CursorShape -> ch 0
        var bigCursor = new byte[65 * 1024];
        bigCursor[0] = 2;
        Assert.Null(RemoteApi.Route(bigCursor, false)); // Oversized CursorShape stays on WS
        Assert.Equal((byte)1, RemoteApi.Route([3, 1, 0, 0], false)); // CursorPos -> ch 1
        Assert.Equal((byte)3, RemoteApi.Route([6, 0, 0, 0], false)); // Opus audio -> ch 3
        Assert.Null(RemoteApi.Route("{\"t\":\"clip\",\"s\":\"hi\"}"u8.ToArray(), true)); // Clipboard stays on WS
        Assert.Null(RemoteApi.Route("{\"t\":\"kicked\"}"u8.ToArray(), true)); // Kicked stays on WS
        Assert.Equal((byte)0, RemoteApi.Route("{\"t\":\"pong\",\"ts\":1}"u8.ToArray(), true));

        var last = double.NegativeInfinity;
        Assert.False(RemoteApi.Stale(1, ref last));
        Assert.False(RemoteApi.Stale(5, ref last));
        Assert.True(RemoteApi.Stale(3, ref last)); // out-of-order UDP packet ignored
        Assert.True(RemoteApi.Stale(5, ref last)); // duplicate ignored
        Assert.False(RemoteApi.Stale(6, ref last));
    }

    /// Open pages used to hold the shutdown until its time was up: the Windows service then ended with an unhandled exception.
    [Fact]
    public async Task Open_pages_do_not_hold_the_shutdown()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-stop-");
        var port = FreePort();
        var app = Server.Build(new Options("run", dir.FullName, port, Path.Combine(dir.FullName, "wwwroot")));
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            http.DefaultRequestHeaders.Add("X-PCC", "1");
            var code = (await File.ReadAllTextAsync(Path.Combine(dir.FullName, "setup-code.txt"))).Trim();
            var setup = await http.PostAsJsonAsync("/api/auth/setup", new { code, password = "regression-password-1" });
            var cookie = setup.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("pcc_session=")).Split(';')[0];
            using ClientWebSocket hub = new(), phone = new();
            foreach (var (ws, path) in new[] { (hub, "/ws"), (phone, "/ws/u/phone") })
            {
                ws.Options.SetRequestHeader("Cookie", cookie);
                await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}{path}"), CancellationToken.None);
            }
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var t = System.Diagnostics.Stopwatch.StartNew();
            await app.StopAsync(limit.Token);
            Assert.InRange(t.Elapsed.TotalSeconds, 0, 3.5); // the service has 4
        }
        finally { await app.DisposeAsync(); try { dir.Delete(true); } catch (IOException) { } }
    }

    [Fact]
    public async Task End_to_end_server_auth_diagnostics_phone_wake_and_files_regressions()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-reg-");
        var sandbox = Directory.CreateTempSubdirectory().FullName; // not in the data folder, which is closed to the file manager
        var port = FreePort();
        var app = Server.Build(new Options("run", dir.FullName, port, Path.Combine(dir.FullName, "wwwroot")));
        await app.StartAsync();
        try
        {
            var baseUri = new Uri($"http://127.0.0.1:{port}");
            using var http = new HttpClient { BaseAddress = baseUri };

            // 1. Auth gate & CSRF protection
            var unauth = await http.GetAsync("/api/diagnostics");
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            var code = (await File.ReadAllTextAsync(Path.Combine(dir.FullName, "setup-code.txt"))).Trim();
            using var setupReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/setup")
            { Content = JsonContent.Create(new { code, password = "regression-password-1" }) };
            setupReq.Headers.Add("X-PCC", "1");
            var setupRes = await http.SendAsync(setupReq);
            Assert.Equal(HttpStatusCode.OK, setupRes.StatusCode);
            // .NET CookieContainer drops Secure cookies over http://127.0.0.1 (browsers allow localhost): forward the cookie explicitly.
            var setCookie = setupRes.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("pcc_session="));
            var sessionCookie = setCookie["pcc_session=".Length..].Split(';')[0];
            http.DefaultRequestHeaders.Add("Cookie", $"pcc_session={sessionCookie}");

            // Missing X-PCC header on POST must be rejected (403)
            var noCsrf = await http.PostAsJsonAsync("/api/mode", new { mode = "active" });
            Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);

            http.DefaultRequestHeaders.Add("X-PCC", "1");
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/auth/confirm", new { password = "regression-password-1" })).StatusCode);

            // 2. Phone WS survives malformed JSON & Diagnostics does not misreport remoteDesktop=true
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Cookie", $"pcc_session={sessionCookie}");
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws/u/phone"), CancellationToken.None);

            // Verify diagnostics reports streams.phone=true and streams.remoteDesktop=false
            using (var diagDoc = JsonDocument.Parse(await http.GetStringAsync("/api/diagnostics")))
            {
                var streams = diagDoc.RootElement.GetProperty("streams");
                Assert.True(streams.GetProperty("phone").GetBoolean());
                Assert.False(streams.GetProperty("remoteDesktop").GetBoolean());
                Assert.True(diagDoc.RootElement.GetProperty("uptimeSec").GetInt64() >= 0);
            }

            // Send malformed JSON followed by valid ping; server must stay connected and send periodic state frame
            await ws.SendAsync("{bad-json"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
            await ws.SendAsync("{\"t\":\"ping\"}"u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
            var rxBuf = new byte[4096];
            using var rxCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var rx = await ws.ReceiveAsync(rxBuf, rxCts.Token);
            Assert.Equal(WebSocketMessageType.Text, rx.MessageType);
            Assert.Contains("\"state\"", Encoding.UTF8.GetString(rxBuf, 0, rx.Count));
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);

            // 3. Wake-on-LAN send API rejects public IP and malformed MAC, accepts LAN broadcast with awakeVerified=false
            var badIp = await http.PostAsJsonAsync("/api/power/wake/send", new { mac = "02:00:5E:10:00:01", broadcast = "8.8.8.8" });
            Assert.Equal(HttpStatusCode.BadRequest, badIp.StatusCode);
            var badMac = await http.PostAsJsonAsync("/api/power/wake/send", new { mac = "INVALID", broadcast = "192.168.1.255" });
            Assert.Equal(HttpStatusCode.BadRequest, badMac.StatusCode);
            var okWake = await http.PostAsJsonAsync("/api/power/wake/send", new { mac = "02:00:5E:10:00:01", broadcast = "192.168.178.255" });
            Assert.Equal(HttpStatusCode.OK, okWake.StatusCode);
            using (var wakeDoc = JsonDocument.Parse(await okWake.Content.ReadAsStringAsync()))
            {
                Assert.True(wakeDoc.RootElement.GetProperty("packetSent").GetBoolean());
                Assert.False(wakeDoc.RootElement.GetProperty("awakeVerified").GetBoolean());
                Assert.Equal("02:00:5E:10:00:01", wakeDoc.RootElement.GetProperty("mac").GetString());
            }

            // 4. File transfer roundtrip + sandbox CSP header + protected folder check
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync("/api/u/files/mkdir", new { path = sandbox, name = "sub" })).StatusCode);
            var sub = Path.Combine(sandbox, "sub");
            var upRes = await http.PostAsync($"/api/u/files/upload?dir={Uri.EscapeDataString(sub)}&name=test.html",
                new ByteArrayContent("<h1>hi</h1>"u8.ToArray()));
            Assert.Equal(HttpStatusCode.OK, upRes.StatusCode);

            var rawRes = await http.GetAsync($"/api/u/files/raw?path={Uri.EscapeDataString(Path.Combine(sub, "test.html"))}");
            Assert.Equal(HttpStatusCode.OK, rawRes.StatusCode);
            Assert.Equal("<h1>hi</h1>", await rawRes.Content.ReadAsStringAsync());
            Assert.StartsWith("text/plain", rawRes.Content.Headers.ContentType?.ToString()); // active HTML served as text/plain
            Assert.Contains("sandbox", rawRes.Headers.GetValues("Content-Security-Policy").First());

            var badPath = await http.PostAsJsonAsync("/api/u/files/mkdir", new { path = @"C:\Windows", name = "pcc-blocked" });
            Assert.Equal(HttpStatusCode.BadRequest, badPath.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            try { dir.Delete(true); Directory.Delete(sandbox, true); } catch { }
        }
    }
}
