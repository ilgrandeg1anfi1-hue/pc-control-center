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

    internal static async Task<(WebApplication App, string Base, Sessions Sessions)> Start(Action<WebApplication> map, HttpMessageHandler? pushServer = null)
    {
        var dir = Temp();
        var db = new Db(Path.Combine(dir, "pcc.db"));
        var hub = new Hub();
        var o = new Options("service", dir, 0, dir);
        var b = WebApplication.CreateSlimBuilder();
        var sessions = new Sessions(db);
        var push = new Push(db, hub, sessions, NullLogger<Push>.Instance, pushServer);
        var events = new Events(db, hub, push: push);
        var mode = new Mode();
        b.Services.AddSingleton(o).AddSingleton(db).AddSingleton(hub).AddSingleton(sessions).AddSingleton(events).AddSingleton(push);
        b.Services.AddSingleton(new Totp(db)).AddSingleton(new Passkeys(db)).AddSingleton(new ShareKeys(db)).AddSingleton(new LoginLimiter()).AddSingleton(mode);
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

    /// A file on its way is one long request: signing the device out, or blocking remote access from the tray, has to stop it as it stops a socket,
    /// and never with a proper end, which would make half a file look whole.
    [Fact]
    public async Task A_file_on_its_way_stops_with_its_session()
    {
        var (app, url, sessions) = await Start(a =>
        {
            a.MapGet("/api/u/files/raw", async (HttpContext ctx) =>
            {
                while (!ctx.RequestAborted.IsCancellationRequested) { await ctx.Response.Body.WriteAsync(new byte[1000]); await Task.Delay(20); }
            });
            a.MapPost("/api/u/files/upload", (HttpContext ctx) => Task.Delay(Timeout.Infinite, ctx.RequestAborted));
        });
        await using var _ = app;
        var token = sessions.Create("127.0.0.1", "a");
        var hash = sessions.Validate(token)!.Hash;
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={token}");
        await using var body = await http.GetStreamAsync(url + "/api/u/files/raw");
        Assert.NotEqual(0, await body.ReadAsync(new byte[100]));
        Assert.True(AuthApi.HasOpenStream("/api/u/files/")); // the automatic update waits for it
        Assert.Contains(hash, AuthApi.InUse); // nor does the session expire meanwhile
        Assert.DoesNotContain(hash, AuthApi.OpenStreams); // but it is not a remote desktop
        AuthApi.CloseWhere(h => h == hash);
        await Assert.ThrowsAnyAsync<IOException>(() => body.CopyToAsync(Stream.Null).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(AuthApi.HasOpenStream("/api/u/files/"));

        // an upload stops with an exception: that is a cut as well, not an error to answer with
        http.DefaultRequestHeaders.Add("X-PCC", "1");
        var upload = http.PostAsync(url + "/api/u/files/upload", null);
        for (var i = 0; i < 100 && !AuthApi.HasOpenStream("/api/u/files/upload"); i++) await Task.Delay(20);
        AuthApi.CloseWhere(h => h == hash);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => upload.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    /// One video over 4G takes longer than the 10 minutes in which files can be written: the next one of the queue must not ask for the password.
    [Fact]
    public async Task A_long_upload_does_not_make_the_next_one_ask_for_the_password()
    {
        var (app, url, sessions) = await Start(a =>
        {
            AuthApi.Map(a, Temp());
            a.MapPost("/api/u/files/upload", async () => { await Task.Delay(600); return Results.Ok(); }).RequireControl();
            a.MapGet("/api/u/files/list", async () => { await Task.Delay(600); return Results.Ok(); });
        });
        await using var _ = app;
        var token = sessions.Create("127.0.0.1", "a");
        var hash = sessions.Validate(token)!.Hash;
        using var http = new HttpClient { BaseAddress = new Uri(url) };
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={token}");
        http.DefaultRequestHeaders.Add("X-PCC", "1");
        async Task<int> Post(string path) => (int)(await http.PostAsync(path, null)).StatusCode;
        AuthApi.GrantControl(hash, TimeSpan.FromMilliseconds(300));
        Assert.Equal(200, await Post("/api/u/files/upload"));
        Assert.Equal(200, await Post("/api/auth/control"));
        // looking at folders does not renew it
        AuthApi.GrantControl(hash, TimeSpan.FromMilliseconds(300));
        await http.GetAsync("/api/u/files/list");
        Assert.Equal(403, await Post("/api/auth/control"));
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
        using var invoker = InvokerFor(fake);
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
        // no helper.Dispose(): that kills its process, here the test runner
    }

    // the real invoker reaches the helper's pipe at ws://helper/...: here the same name goes to the fake helper's port
    static HttpClient InvokerFor(WebApplication fake)
    {
        var fakeUrl = new Uri(fake.Urls.First());
        return new(new SocketsHttpHandler { ConnectCallback = async (_, ct) =>
        {
            var s = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            await s.ConnectAsync(fakeUrl.Host, fakeUrl.Port, ct);
            return new System.Net.Sockets.NetworkStream(s, true);
        } });
    }

    /// A terminal can be used only by its session or after the password: what it printed must not be free to read once it is closed.
    [Fact]
    public async Task The_transcript_of_a_closed_terminal_needs_the_password()
    {
        Runner? runner = null;
        Db? db = null;
        var (app, url, sessions) = await Start(a =>
        {
            db = a.Services.GetRequiredService<Db>();
            runner = new Runner(db, a.Services.GetRequiredService<Hub>(), a.Services.GetRequiredService<Options>());
            ToolsApi.MapJobs(a, runner, "/api/u/jobs");
        });
        await using var _ = app;
        using var __ = runner;
        foreach (var kind in new[] { "terminal", "agent", "cleanup" })
            db!.Exec("insert into jobs(ts,kind,title,status,exit_code,output) values(1,$k,'t','done',0,'secret')", ("$k", kind));
        var token = sessions.Create("127.0.0.1", "test");
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={token}");
        async Task<HttpStatusCode> Get(int id) { using var r = await http.GetAsync($"{url}/api/u/jobs/{id}"); return r.StatusCode; }
        Assert.Equal([HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.OK], [await Get(1), await Get(2), await Get(3)]);
        sessions.Confirm(sessions.Validate(token)!.Hash);
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], [await Get(1), await Get(2)]);
    }

    /// The databases, the agent token and the window's cookies are in PCC's own folders: the file manager neither shows nor touches them,
    /// and a protected folder is refused also as the result of a new name.
    [Fact]
    public async Task The_file_manager_stays_out_of_pccs_own_data()
    {
        string? data = null;
        var (app, url, sessions) = await Start(a => { data = a.Services.GetRequiredService<Options>().DataDir; Pcc.Files.FilesApi.MapUser(a); });
        await using var _ = app;
        var token = sessions.Create("127.0.0.1", "test");
        sessions.Confirm(sessions.Validate(token)!.Hash);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Add("Cookie", $"{AuthApi.Cookie}={token}");
        http.DefaultRequestHeaders.Add("X-PCC", "1");
        async Task<HttpStatusCode> Raw(string path) { using var r = await http.GetAsync($"{url}/api/u/files/raw?path={Uri.EscapeDataString(path)}"); return r.StatusCode; }
        static string Note(string dir, string name) { var f = Path.Combine(dir, name); File.WriteAllText(f, "x"); return f; }
        var other = Note(Temp(), "note.txt");
        Assert.Equal(HttpStatusCode.OK, await Raw(other));
        Assert.Equal(HttpStatusCode.BadRequest, await Raw(Note(data!, "user.db")));
        Assert.Equal(HttpStatusCode.BadRequest, await Raw(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter", "user.db")));
        // the service's folder: Windows keeps users out, but not a user of a PC with UAC off
        using (var r = await http.GetAsync($"{url}/api/u/files/raw?path={Uri.EscapeDataString(Path.Combine(Options.ServiceDataDir, "pcc.db"))}"))
            Assert.Contains("own data", await r.Content.ReadAsStringAsync());
        var link = Path.Combine(Path.GetDirectoryName(other)!, "link");
        using (var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{data}\"") { CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(File.Exists(Path.Combine(link, "user.db")));
        Assert.Equal(HttpStatusCode.BadRequest, await Raw(Path.Combine(link, "user.db")));
        // nor onto the clipboard, from where any program could take it (refused before the clipboard is touched)
        foreach (var path in new[] { Path.Combine(data!, "user.db"), Path.Combine(link, "user.db"), @"\\server\share\x" })
        {
            using var clip = await http.PostAsync($"{url}/api/u/files/clipboard", System.Net.Http.Json.JsonContent.Create(new { paths = new[] { path } }));
            Assert.Equal(HttpStatusCode.BadRequest, clip.StatusCode);
        }
        // nor with the folder above it. The destination does not exist: a test that fails copies nothing
        foreach (var copy in new[] { true, false })
        {
            using var whole = await http.PostAsync($"{url}/api/u/files/transfer", System.Net.Http.Json.JsonContent.Create(new { paths = new[] { Path.GetDirectoryName(data!)! }, dest = Path.Combine(Path.GetDirectoryName(other)!, "missing"), copy }));
            Assert.Equal(HttpStatusCode.BadRequest, whole.StatusCode);
        }
        // "C:\ProgramData" may be written, "PCControlCenter" in it may not
        using var mk = await http.PostAsync($"{url}/api/u/files/mkdir", System.Net.Http.Json.JsonContent.Create(new { path = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), name = "PCControlCenter" }));
        Assert.Equal(HttpStatusCode.BadRequest, mk.StatusCode);
    }

    /// The webcam's kick cancels the capture, not the socket: the viewer gets the reason, also with a frame on its way.
    [Fact]
    public async Task A_kicked_webcam_viewer_is_told_why()
    {
        string? why = null;
        CancellationTokenSource? kick = null;
        var (app, url, sessions) = await Start(a => a.Map("/ws/u/webcam", async (HttpContext ctx) =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            kick = cts;
            var capture = Task.Run(async () => { while (!cts.IsCancellationRequested) await ws.SendAsync(new byte[50_000], WebSocketMessageType.Binary, true, ctx.RequestAborted); });
            await Pcc.Apps.Webcam.Watch(ws, capture, cts, () => why, ctx.RequestAborted);
        }));
        await using var _ = app;
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Cookie", $"{AuthApi.Cookie}={sessions.Create("127.0.0.1", "test")}");
        await ws.ConnectAsync(new Uri(url.Replace("http", "ws") + "/ws/u/webcam"), CancellationToken.None);
        var buf = new byte[64 * 1024];
        await ws.ReceiveAsync(buf, CancellationToken.None);
        why = "kicked";
        kick!.Cancel();
        string? last = null;
        while (await ws.ReceiveAsync(buf, CancellationToken.None) is { MessageType: not WebSocketMessageType.Close } r)
            if (r.MessageType == WebSocketMessageType.Text) last = System.Text.Encoding.UTF8.GetString(buf, 0, r.Count);
        Assert.Equal("kicked", last);
    }

    /// A camera whose driver hangs is never given back: who opens it next is told, instead of waiting for ever.
    [Fact]
    public async Task A_webcam_that_hangs_does_not_keep_the_next_viewer_waiting()
    {
        var (app, url, sessions) = await Start(Pcc.Apps.Webcam.Map);
        await using var _ = app;
        await Pcc.Apps.Webcam.CamLock.WaitAsync();
        try
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Cookie", $"{AuthApi.Cookie}={sessions.Create("127.0.0.1", "test")}");
            await ws.ConnectAsync(new Uri(url.Replace("http", "ws") + "/ws/u/webcam"), CancellationToken.None);
            var buf = new byte[1024];
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var r = await ws.ReceiveAsync(buf, limit.Token);
            Assert.Contains("Windows cannot start the webcam", System.Text.Encoding.UTF8.GetString(buf, 0, r.Count));
            Assert.Equal(WebSocketMessageType.Close, (await ws.ReceiveAsync(buf, limit.Token)).MessageType); // or the service resets the page's connection, and the message is lost
        }
        finally { Pcc.Apps.Webcam.CamLock.Release(); }
    }

    /// "Close from the PC" and Pause: the helper says "kicked" and closes. If the service resets the connection instead of passing both on,
    /// the page takes it for a network drop and reopens the screen or the webcam by itself.
    [Fact]
    public async Task The_helpers_last_message_and_close_reach_the_page()
    {
        var fake = WebApplication.CreateSlimBuilder().Build();
        fake.Urls.Add("http://127.0.0.1:0");
        fake.UseWebSockets();
        fake.Map("/ws/u/webcam", async (HttpContext ctx) =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await ws.SendAsync("kicked"u8.ToArray(), WebSocketMessageType.Text, true, default);
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "replaced", default);
            var buf = new byte[64];
            try { while ((await ws.ReceiveAsync(buf, ctx.RequestAborted)).MessageType != WebSocketMessageType.Close) { } } catch { }
        });
        await fake.StartAsync();
        await using var __ = fake;
        using var invoker = InvokerFor(fake);
        var helper = new HelperConn { Process = Process.GetCurrentProcess(), Pipe = "", Session = 0, Invoker = invoker };
        var (app, url, sessions) = await Start(a => a.Map("/ws/u/webcam", ctx => HelperProxy.ForwardSocket(ctx, helper, "no helper", () => { })));
        await using var _ = app;
        var token = sessions.Create("127.0.0.1", "test");
        for (var i = 0; i < 20; i++) // the loss was a race: most rounds, not all
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Cookie", $"{AuthApi.Cookie}={token}");
            await ws.ConnectAsync(new Uri(url.Replace("http", "ws") + "/ws/u/webcam"), CancellationToken.None);
            await ws.SendAsync(new byte[32], WebSocketMessageType.Binary, true, default); // the page may still be sending when it is closed
            await Task.Delay(20); // a page that reads a little later
            var buf = new byte[64];
            var r = await ws.ReceiveAsync(buf, CancellationToken.None);
            Assert.Equal("kicked", System.Text.Encoding.UTF8.GetString(buf, 0, r.Count));
            Assert.Equal(WebSocketMessageType.Close, (await ws.ReceiveAsync(buf, CancellationToken.None)).MessageType);
        }
    }
}
