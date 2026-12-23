using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc;
using Pcc.Auth;
using Pcc.Core;
using Pcc.Jobs;

/// Regressions of the 0.9.1 security review.
/// In the "server" collection because the open sockets are one static list: a server stopping in a class run in parallel closes these too.
[Collection("server")]
public class SecurityTests
{
    static string Temp() => Directory.CreateTempSubdirectory("pcc-test").FullName;

    static async Task<(WebApplication App, string Base, Sessions Sessions)> Start(Action<WebApplication> map)
    {
        var dir = Temp();
        var db = new Db(Path.Combine(dir, "pcc.db"));
        var hub = new Hub();
        var o = new Options("service", dir, 0, dir);
        var b = WebApplication.CreateSlimBuilder();
        var sessions = new Sessions(db);
        var events = new Events(db, hub);
        var mode = new Mode();
        b.Services.AddSingleton(o).AddSingleton(db).AddSingleton(hub).AddSingleton(sessions).AddSingleton(events);
        b.Services.AddSingleton(new Totp(db)).AddSingleton(new LoginLimiter()).AddSingleton(mode);
        b.Services.AddSingleton(new Helpers(o, hub, events, db, mode, NullLogger<Helpers>.Instance)); // not started: no helper process
        var app = b.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseWebSockets();
        app.UseGate();
        map(app);
        await app.StartAsync();
        return (app, app.Urls.First(), sessions);
    }

    /// Answering the tray's channel consumes "block remote access": no remote session may reach it, even a signed-in one.
    [Fact]
    public async Task The_trays_channel_is_not_reachable_from_outside()
    {
        var (app, url, sessions) = await Start(HelperProxy.Map);
        await using var _ = app;
        using var http = new HttpClient { BaseAddress = new Uri(url) };
        http.DefaultRequestHeaders.Add("X-PCC", "1");
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={sessions.Create("127.0.0.1", "test")}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/api/u/whoami")).StatusCode); // signed in; there is no helper
        foreach (var path in new[] { "/api/u/tray/sync", "/api/U/Tray/sync", "/api/u/tray/sync/", "/api/u/tra%79/sync" })
            Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync(path, null)).StatusCode);
    }

    /// "%252e%252e" reaches the proxy as the text "%2e%2e": it must reach the helper as that text too, not as ".." towards a route
    /// that the token scopes and the blocked internal routes never saw.
    [Fact]
    public async Task The_helper_gets_the_path_the_service_checked()
    {
        var (app, url, sessions) = await Start(a => a.Map("/api/u/{**rest}", (HttpContext ctx) => HelperProxy.Target("http", ctx.Request.Path, ctx.Request.QueryString).AbsoluteUri));
        await using var _ = app;
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={sessions.Create("127.0.0.1", "test")}");
        foreach (var path in new[] { "/api/u/jobs/%252e%252e/files/raw?path=C%3A%5Cx", "/api/u/x/%252E%252e/%252e%252E/hub", "/api/u/jobs/12/stop", "/api/u/agents/perch%C3%A9%201" })
            Assert.Equal("http://helper" + path, await http.GetStringAsync(url + path));
    }

    /// Every address of 127.0.0.0/8 is this PC: a local program must not get five more guesses from each.
    [Fact]
    public async Task Wrong_passwords_from_any_loopback_address_count_together()
    {
        var (app, url, _) = await Start(a => AuthApi.Map(a, Temp()));
        await using var __ = app;
        var port = new Uri(url).Port;
        var last = HttpStatusCode.OK;
        for (var i = 1; i <= LoginLimiter.FreePerIp + 2; i++)
        {
            var from = new IPEndPoint(IPAddress.Parse($"127.0.0.{i + 1}"), 0);
            using var http = new HttpClient(new SocketsHttpHandler { ConnectCallback = async (_, ct) =>
            {
                var s = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
                s.Bind(from);
                await s.ConnectAsync(IPAddress.Loopback, port, ct);
                return new System.Net.Sockets.NetworkStream(s, true);
            } });
            http.DefaultRequestHeaders.Add("X-PCC", "1");
            last = (await http.PostAsync($"{url}/api/auth/login", System.Net.Http.Json.JsonContent.Create(new { password = "wrong" }))).StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    /// DNS rebinding (a page whose name resolves to 127.0.0.1: Origin and Host agree) and Tailscale Funnel (a public client) are refused
    /// before the public sign-in routes; loopback and tailnet names and clients still pass.
    [Fact]
    public async Task Only_loopback_and_tailnet_names_and_clients_reach_the_api()
    {
        var (app, url, _) = await Start(_ => { });
        await using var __ = app;
        using var http = new HttpClient { BaseAddress = new Uri(url) };
        async Task<HttpStatusCode> Get(string? host, string? xff)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/auth/state");
            req.Headers.ConnectionClose = true; // the proxy check is cached per connection
            if (host is not null) req.Headers.Host = host;
            if (xff is not null) req.Headers.Add("X-Forwarded-For", xff);
            return (await http.SendAsync(req)).StatusCode;
        }
        // no route is mapped: 404 means the gate let it through. X-Forwarded-For is believed only from tailscaled: the test client
        // is not, so it is refused until the check is stood in for
        Assert.Equal(HttpStatusCode.Forbidden, await Get("pc.tail1234.ts.net", "100.101.102.103"));
        var check = TailscaleProxy.Check;
        TailscaleProxy.Check = _ => true;
        try
        {
        foreach (var (host, xff) in new (string?, string?)[] { (null, null), ("localhost", null), ("[::1]", null), ("pc.tail1234.ts.net", "100.101.102.103"), ("100.101.102.103", "fd7a:115c:a1e0::1") })
            Assert.Equal(HttpStatusCode.NotFound, await Get(host, xff));
        foreach (var (host, xff) in new (string?, string?)[] { ("evil.example", null), ("evil.example:47100", null), ("pc.tail1234.ts.net.evil.example", null), ("pc.tail1234.ts.net", "203.0.113.7"), ("pc.tail1234.ts.net", "100.64.0.1, 8.8.8.8") })
            Assert.Equal(HttpStatusCode.Forbidden, await Get(host, xff));
        }
        finally { TailscaleProxy.Check = check; }
    }

    /// Signing out tells the terminals' owner check which session ended (its public id), so its terminals close with it.
    [Fact]
    public async Task Signing_out_ends_what_the_session_owns()
    {
        var (app, url, sessions) = await Start(a => AuthApi.Map(a, Temp()));
        await using var __ = app;
        var token = sessions.Create("127.0.0.1", null);
        var ended = new List<string>();
        void On(IReadOnlyCollection<string> ids) { lock (ended) ended.AddRange(ids); }
        AuthApi.SessionsEnded += On;
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(url) };
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
            req.Headers.Add("Cookie", $"{AuthApi.Cookie}={token}");
            req.Headers.Add("X-PCC", "1");
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(req)).StatusCode);
            lock (ended) Assert.Contains(AuthApi.Owner(Passwords.Sha256(token)), ended);
        }
        finally { AuthApi.SessionsEnded -= On; }
    }

    /// The process at the other end of a loopback connection is found in the TCP table (here: this test process, not tailscaled).
    [Fact]
    public void The_client_process_of_a_loopback_connection_is_identified()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        using var c = new System.Net.Sockets.TcpClient();
        c.Connect(IPAddress.Loopback, ((IPEndPoint)l.LocalEndpoint).Port);
        using var s = l.AcceptTcpClient();
        var client = (IPEndPoint)s.Client.RemoteEndPoint!;
        var server = (IPEndPoint)l.LocalEndpoint;
        Assert.Equal(Environment.ProcessId, TailscaleProxy.OwnerOf(client, server));
        Assert.Null(TailscaleProxy.OwnerOf(client, new IPEndPoint(IPAddress.Loopback, 1)));
        // same ports, another loopback address (a user bound 127.0.0.2 on tailscaled's source port): not that connection
        Assert.Null(TailscaleProxy.OwnerOf(new IPEndPoint(IPAddress.Parse("127.0.0.2"), client.Port), server));
        Assert.Equal(System.Diagnostics.Process.GetCurrentProcess().ProcessName + ".exe", TailscaleProxy.ParentAndName(Environment.ProcessId)!.Value.Name, StringComparer.OrdinalIgnoreCase);
        Assert.Null(TailscaleProxy.ServicePid("pcc-no-such-service"));
        Assert.NotNull(TailscaleProxy.ServicePid("RpcSs")); // always running
        l.Stop();
    }

    /// Any user may create C:\ProgramData\PCControlCenter before the first install and own it: such a folder, or a link, is not trusted.
    [Fact]
    public void A_data_folder_made_by_a_user_or_a_link_is_not_trusted()
    {
        var mine = new DirectoryInfo(Temp());
        var elevated = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        if (!elevated) Assert.True(Setup.Untrusted(mine)); // elevated, the owner of a new folder is Administrators
        var link = Path.Combine(Temp(), "link");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{mine.FullName}\"") { CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(Setup.Untrusted(new DirectoryInfo(link)));
        Assert.False(Setup.Untrusted(new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)))); // owned by SYSTEM
    }

    /// A file planted inside the data folder (a setup code, a database) makes the whole folder untrusted, at any depth; so does a link.
    [Fact]
    public void Content_planted_by_a_user_or_a_link_inside_is_not_trusted()
    {
        var elevated = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        var dir = new DirectoryInfo(Temp());
        Assert.False(Setup.UntrustedContent(dir)); // empty
        var sub = Directory.CreateDirectory(Path.Combine(dir.FullName, "a", "b"));
        var planted = Path.Combine(sub.FullName, "setup-code.txt");
        File.WriteAllText(planted, "X");
        Assert.Equal(!elevated, Setup.Untrusted(new FileInfo(planted))); // elevated, new files are owned by Administrators
        Assert.Equal(!elevated, Setup.UntrustedContent(dir));
        File.Delete(planted);
        var link = Path.Combine(sub.FullName, "link");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Temp()}\"") { CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(Setup.UntrustedContent(dir));
    }

    /// A revoked session loses what it has open at once (also without the service's proxy, as in the portable version); the others keep theirs.
    [Fact]
    public async Task Closing_a_session_ends_its_sockets_only()
    {
        var (app, url, sessions) = await Start(a => a.Map("/ws/u/term/{id:int}", async (HttpContext ctx) =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            try { await ws.ReceiveAsync(new byte[10], ctx.RequestAborted); } catch (OperationCanceledException) { }
        }));
        await using var _ = app;
        async Task<ClientWebSocket> Open(string token)
        {
            var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Cookie", $"{AuthApi.Cookie}={token}");
            await ws.ConnectAsync(new Uri(url.Replace("http", "ws") + "/ws/u/term/1"), default);
            return ws;
        }
        var (bad, good) = (sessions.Create("127.0.0.1", "a"), sessions.Create("127.0.0.1", "b"));
        using var one = await Open(bad);
        using var two = await Open(good);
        var gone = sessions.Validate(bad)!.Hash;
        var closed = one.ReceiveAsync(new byte[10], default);
        var open = two.ReceiveAsync(new byte[10], default);
        AuthApi.CloseWhere(h => h == gone);
        try { await closed.WaitAsync(TimeSpan.FromSeconds(5)); } catch (WebSocketException) { }
        Assert.True(closed.IsCompleted);
        await Task.Delay(200);
        Assert.False(open.IsCompleted);
    }

    /// Writing files runs code later: it needs the password, kept a while through /api/auth/control. The remote desktop only needs a session,
    /// and using it does not unlock the files.
    [Fact]
    public async Task Files_need_the_password_the_remote_desktop_only_a_session()
    {
        var (app, url, sessions) = await Start(a =>
        {
            AuthApi.Map(a, Temp());
            a.MapPost("/api/u/files/mkdir", () => Results.Ok()).RequireControl();
            a.Map("/ws/d/stream", async (HttpContext ctx) =>
            {
                using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, default);
            });
        });
        await using var _ = app;
        var db = app.Services.GetRequiredService<Db>();
        var token = sessions.Create("127.0.0.1", "a");
        var hash = sessions.Validate(token)!.Hash;
        using var http = new HttpClient { BaseAddress = new Uri(url) };
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={token}");
        http.DefaultRequestHeaders.Add("X-PCC", "1");
        async Task<int> Post(string path) => (int)(await http.PostAsync(path, null)).StatusCode;
        async Task<bool> Stream(string cookie)
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Cookie", $"{AuthApi.Cookie}={cookie}");
            try { await ws.ConnectAsync(new Uri(url.Replace("http", "ws") + "/ws/d/stream"), default); } catch (WebSocketException) { return false; }
            await ws.ReceiveAsync(new byte[10], default);
            return true;
        }
        Assert.False(await Stream("nobody"));
        Assert.True(await Stream(token));
        await Task.Delay(200); // the socket's request ends
        Assert.Equal(403, await Post("/api/u/files/mkdir"));
        Assert.Equal(403, await Post("/api/auth/control"));
        Assert.Contains("confirm", await (await http.PostAsync("/api/auth/control", null)).Content.ReadAsStringAsync());
        sessions.Confirm(hash);
        Assert.Equal(200, await Post("/api/auth/control"));
        // the password's 5 minutes are over: the queue of uploads goes on
        db.Exec("update sessions set confirmed_at=0 where hash=$h", ("$h", hash));
        Assert.Equal(200, await Post("/api/u/files/mkdir"));
        // another session gets nothing from it
        var other = sessions.Create("127.0.0.1", "b");
        using var http2 = new HttpClient { BaseAddress = new Uri(url) };
        http2.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={other}");
        http2.DefaultRequestHeaders.Add("X-PCC", "1");
        Assert.Equal(403, (int)(await http2.PostAsync("/api/u/files/mkdir", null)).StatusCode);
    }

    /// The cleanups run as SYSTEM over folders any user can write in: a link planted there must not lead them outside.
    [Fact]
    public void Cleanup_deletes_nothing_outside_its_folder()
    {
        var (root, outside) = (Temp(), Temp());
        string File1(string dir, string name) { Directory.CreateDirectory(dir); var f = Path.Combine(dir, name); File.WriteAllText(f, "x"); return f; }
        var precious = File1(outside, "precious.txt");
        var empty = Directory.CreateDirectory(Path.Combine(outside, "empty")).FullName;
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{root}\\link\" \"{outside}\"") { CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(File.Exists(Path.Combine(root, "link", "precious.txt")));

        Assert.False(SafeDelete.Try(Path.Combine(root, "link", "precious.txt"), root));
        Assert.False(SafeDelete.Try(Path.Combine(root, "link", "empty"), root));
        Assert.True(File.Exists(precious) && Directory.Exists(empty));

        var junk = File1(Path.Combine(root, "sub"), "junk.tmp");
        Assert.False(SafeDelete.Try(Path.Combine(root, "sub"), root)); // not empty
        Assert.True(SafeDelete.Try(junk, root));
        Assert.True(SafeDelete.Try(Path.Combine(root, "sub"), root));
        Assert.False(Directory.Exists(Path.Combine(root, "sub")));
        // through a moved folder (a %TEMP% that is itself a link) it still works
        Assert.True(SafeDelete.Try(File1(Path.Combine(outside), "old.tmp"), Path.Combine(root, "link")));
        Assert.False(SafeDelete.Try(Path.Combine(root, "nothing"), root));
        using (File.Open(File1(root, "busy.tmp"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.False(SafeDelete.Try(Path.Combine(root, "busy.tmp"), root));
    }

    /// The user helper refuses a terminal of another session with 403 (the page then asks for the password): the service passes it on,
    /// it does not turn it into 502 (security.sh: "another session cannot attach without the password").
    [Fact]
    public async Task A_refused_helper_socket_stays_403_through_the_service()
    {
        var fake = WebApplication.CreateSlimBuilder().Build();
        fake.Urls.Add("http://127.0.0.1:0");
        fake.UseWebSockets();
        string? asked = null;
        fake.Map("/ws/u/term/{id:int}", (HttpContext ctx) => { asked = ctx.Request.Headers["X-PCC-Session"]; ctx.Response.StatusCode = 403; });
        await fake.StartAsync();
        await using var __ = fake;
        var fakeUrl = new Uri(fake.Urls.First());
        // the real invoker reaches the helper's pipe at ws://helper/...: here the same name goes to the fake helper's port
        var invoker = new HttpClient(new SocketsHttpHandler { ConnectCallback = async (_, ct) =>
        {
            var s = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            await s.ConnectAsync(fakeUrl.Host, fakeUrl.Port, ct);
            return new System.Net.Sockets.NetworkStream(s, true);
        } });
        var helper = new HelperConn { Process = Process.GetCurrentProcess(), Pipe = "", Session = 0, Invoker = invoker };
        var (app, url, sessions) = await Start(a => a.Map("/ws/u/term/{id:int}", ctx => HelperProxy.ForwardSocket(ctx, helper, "no helper", () => { })));
        await using var _ = app;
        var token = sessions.Create("127.0.0.1", "test");
        using var ws = new ClientWebSocket();
        ws.Options.CollectHttpResponseDetails = true;
        ws.Options.SetRequestHeader("Cookie", $"{AuthApi.Cookie}={token}");
        await Assert.ThrowsAsync<WebSocketException>(() => ws.ConnectAsync(new Uri(url.Replace("http", "ws") + "/ws/u/term/1"), CancellationToken.None));
        Assert.Equal(HttpStatusCode.Forbidden, ws.HttpStatusCode);
        Assert.False(string.IsNullOrEmpty(asked)); // the helper was told who is attaching
        invoker.Dispose(); // not helper.Dispose(): that kills its process, here the test runner
    }
}
