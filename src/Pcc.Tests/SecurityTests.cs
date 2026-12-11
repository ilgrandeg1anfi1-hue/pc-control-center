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
}
