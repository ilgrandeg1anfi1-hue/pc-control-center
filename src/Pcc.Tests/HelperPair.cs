using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pcc;
using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Tests;

/// The service with its real gate, sign-in and proxy, and the user helper behind a named pipe, in this process: what `run` never shows.
/// No process is started, no port but a random one on loopback.
sealed class HelperPair : IAsyncDisposable
{
    public required WebApplication Service, Helper;
    public required Db Db, UserDb;
    public required HttpClient Http;
    public required string Owner;
    public required Helpers Helpers;
    public required HelperConn Conn;
    public const string Password = "test-password-123";
    static readonly System.Reflection.PropertyInfo User = typeof(Helpers).GetProperty(nameof(Pcc.Core.Helpers.User))!;

    public static StringContent Json(string body)
    {
        var c = new StringContent(body);
        c.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return c;
    }
    public static HttpRequestMessage Req(HttpMethod m, string url, string? cookie, HttpContent? content = null)
    {
        var r = new HttpRequestMessage(m, url) { Content = content };
        r.Headers.Add("X-PCC", "1");
        if (cookie is not null) r.Headers.Add("Cookie", cookie);
        return r;
    }
    static string CookieOf(HttpResponseMessage r) => r.Headers.GetValues("Set-Cookie").First(c => c.StartsWith(AuthApi.Cookie + "=")).Split(';')[0];

    /// `map`: the routes of the helper.
    public static async Task<HelperPair> Start(Action<WebApplication> map, Action<IServiceCollection>? add = null)
    {
        var dir = Directory.CreateTempSubdirectory("pcc-test-pair-").FullName;
        var pipe = "pcc-test-" + Guid.NewGuid().ToString("N");
        var hb = WebApplication.CreateSlimBuilder();
        hb.WebHost.UseNamedPipes(p => p.CurrentUserOnly = true);
        hb.WebHost.ConfigureKestrel(k => { k.ListenNamedPipe(pipe); k.Limits.MaxRequestBodySize = null; });
        hb.Logging.ClearProviders();
        var userDb = new Db(Path.Combine(dir, "user.db"));
        var userHub = new Hub();
        hb.Services.AddSingleton(new Options("user", dir, 0, dir, pipe));
        hb.Services.AddSingleton(userDb);
        hb.Services.AddSingleton(userHub);
        hb.Services.AddSingleton(new Mode());
        hb.Services.AddSingleton(new Events(userDb, userHub, relay: true));
        hb.Services.AddSingleton<Pcc.Jobs.Runner>();
        hb.Services.AddSingleton<Pcc.Apps.Media>(); // not hosted: nothing starts
        add?.Invoke(hb.Services);
        var helper = hb.Build();
        map(helper);
        await helper.StartAsync();

        var sb = WebApplication.CreateSlimBuilder();
        sb.WebHost.ConfigureKestrel(k => { k.Listen(IPAddress.Loopback, 0); k.Limits.MaxRequestBodySize = 8 * 1024 * 1024; }); // as in Server.Build
        sb.Logging.ClearProviders();
        var db = new Db(Path.Combine(dir, "pcc.db"));
        sb.Services.AddSingleton(new Options("service", dir, 0, dir));
        sb.Services.AddSingleton(db);
        sb.Services.AddSingleton<Hub>();
        sb.Services.AddSingleton(sp => new Events(db, sp.GetRequiredService<Hub>()));
        sb.Services.AddSingleton(new Sessions(db));
        sb.Services.AddSingleton(new AgentTokens(db));
        sb.Services.AddSingleton(new Totp(db));
        sb.Services.AddSingleton(new Passkeys(db));
        sb.Services.AddSingleton(new ShareKeys(db));
        sb.Services.AddSingleton(new LoginLimiter());
        sb.Services.AddSingleton(new Mode(db: db));
        sb.Services.AddSingleton<Helpers>(); // not hosted: it starts no process
        var service = sb.Build();
        service.UseWebSockets();
        service.UseGate();
        AuthApi.Map(service, dir);
        HelperProxy.Map(service);
        Codes.Ensure(dir);
        await service.StartAsync();

        var helpers = service.Services.GetRequiredService<Helpers>();
        var conn = HelperConn.Connect(Process.GetCurrentProcess(), pipe, 1);
        User.SetValue(helpers, conn);
        var http = new HttpClient { BaseAddress = new Uri(service.Urls.First()) };
        var code = (await File.ReadAllTextAsync(Path.Combine(dir, "setup-code.txt"))).Trim();
        var setup = await http.SendAsync(Req(HttpMethod.Post, "/api/auth/setup", null, Json($$"""{"code":"{{code}}","password":"{{Password}}"}""")));
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var pair = new HelperPair { Service = service, Helper = helper, Db = db, UserDb = userDb, Http = http, Owner = CookieOf(setup), Helpers = helpers, Conn = conn };
        await pair.Confirm(pair.Owner);
        return pair;
    }

    public async Task Confirm(string cookie) =>
        Assert.Equal(HttpStatusCode.OK, (await Http.SendAsync(Req(HttpMethod.Post, "/api/auth/confirm", cookie, Json($$"""{"password":"{{Password}}"}""")))).StatusCode);

    /// Another device, signed in and with the password just entered.
    public async Task<string> Login()
    {
        var r = await Http.SendAsync(Req(HttpMethod.Post, "/api/auth/login", null, Json($$"""{"password":"{{Password}}"}""")));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cookie = CookieOf(r);
        await Confirm(cookie);
        return cookie;
    }

    public async ValueTask DisposeAsync()
    {
        User.SetValue(Helpers, null); // never disposed: HelperConn.Dispose kills its process, which here is the test itself
        Conn.Invoker.Dispose();
        Http.Dispose();
        await Service.StopAsync();
        await Helper.StopAsync();
    }
}

/// Sends the first byte, waits for the gate and the proxy to have seen the headers, runs onGap, then sends the rest.
sealed class HeldBody : HttpContent
{
    readonly byte[] _body; readonly Func<Task> _onGap;
    public HeldBody(string json, Func<Task> onGap) { (_body, _onGap) = (System.Text.Encoding.UTF8.GetBytes(json), onGap); Headers.ContentType = new MediaTypeHeaderValue("application/json"); }
    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        await stream.WriteAsync(_body.AsMemory(0, 1));
        await stream.FlushAsync();
        await Task.Delay(500);
        await _onGap();
        await stream.WriteAsync(_body.AsMemory(1));
        await stream.FlushAsync();
    }
    protected override bool TryComputeLength(out long length) { length = _body.Length; return true; }
}
