using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Pcc;
using Pcc.Auth;

namespace Pcc.Tests;

/// What crosses from the service to the user helper: in development both are one process, and this is never seen.
[Collection("server")]
public sealed class HelperBoundaryTests
{
    // what "Block remote access" in the tray does (Helpers.SyncTray)
    static void Block(Pcc.Core.Db db)
    {
        AuthApi.SetPaused(db, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600);
        AuthApi.CloseWhere(_ => true);
    }

    [Fact]
    public async Task Blocking_remote_access_stops_a_held_request_to_the_helper()
    {
        await using var pair = await HelperPair.Start(Pcc.Jobs.ToolsApi.MapUser);
        var other = await pair.Login();
        var after = HttpStatusCode.OK;
        var body = new HeldBody("""{"name":"sneaked","file":"x.exe"}""", async () =>
        {
            Block(pair.Db);
            after = (await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Get, "/api/u/actions", other))).StatusCode;
        });
        var res = await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/actions", other, body));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, after); // the block is on
        var saved = pair.UserDb.Query("select name from actions", r => r.GetString(0));
        Assert.True(!saved.Contains("sneaked"), $"remote access is blocked and the held request got {(int)res.StatusCode}; custom actions now: {string.Join(", ", saved)}");
    }

    [Fact]
    public async Task A_revoked_session_cannot_finish_a_held_request_to_the_helper()
    {
        await using var pair = await HelperPair.Start(Pcc.Jobs.ToolsApi.MapUser);
        var other = await pair.Login();
        var body = new HeldBody("""{"name":"sneaked","file":"x.exe"}""", async () =>
            Assert.Equal(HttpStatusCode.OK, (await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/auth/sessions/revoke", pair.Owner, HelperPair.Json("""{"all":true}""")))).StatusCode));
        var res = await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/actions", other, body));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Empty(pair.UserDb.Query("select name from actions", r => r.GetString(0)));
        // the one who revoked it goes on
        Assert.Equal(HttpStatusCode.OK, (await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/actions", pair.Owner, HelperPair.Json("""{"name":"mine","file":"x.exe"}""")))).StatusCode);
    }

    [Fact]
    public async Task A_held_request_does_not_stretch_the_five_minutes_of_the_password()
    {
        await using var pair = await HelperPair.Start(Pcc.Jobs.ToolsApi.MapUser);
        var other = await pair.Login();
        var body = new HeldBody("""{"name":"late","file":"x.exe"}""", () => { pair.Db.Exec("update sessions set confirmed_at = confirmed_at - 3600"); return Task.CompletedTask; });
        var res = await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/actions", other, body));
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Empty(pair.UserDb.Query("select name from actions", r => r.GetString(0)));
    }

    [Fact]
    public async Task A_revoked_session_does_not_change_the_password_with_a_held_request()
    {
        await using var pair = await HelperPair.Start(Pcc.Jobs.ToolsApi.MapUser);
        var other = await pair.Login();
        var body = new HeldBody($$"""{"current":"{{HelperPair.Password}}","password":"another-password-456"}""", async () =>
            Assert.Equal(HttpStatusCode.OK, (await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/auth/sessions/revoke", pair.Owner, HelperPair.Json("""{"all":true}""")))).StatusCode));
        Assert.Equal(HttpStatusCode.Unauthorized, (await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/auth/password", other, body))).StatusCode);
        Assert.True(Passwords.Verify(HelperPair.Password, pair.Db.Get("password")));
    }

    // no helper in between: files want RequireControl, not RequireConfirm
    [Fact]
    public Task A_revoked_session_does_not_write_files_with_a_held_request_in_the_portable_version() => Portable(async (http, app, cookie) =>
    {
        var parent = Directory.CreateTempSubdirectory("pcc-test-held-").FullName;
        HeldBody Held(string name, Action gap) => new(System.Text.Json.JsonSerializer.Serialize(new { path = parent, name }), () => { gap(); return Task.CompletedTask; });
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/files/mkdir", cookie, Held("fine", () => { })))).StatusCode);
        var res = await http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/files/mkdir", cookie, Held("sneaked", () => app.Services.GetRequiredService<Pcc.Core.Db>().Exec("delete from sessions"))));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(["fine"], Directory.GetDirectories(parent).Select(Path.GetFileName));
    });

    [Fact]
    public Task Blocking_remote_access_stops_a_held_request_to_the_service() => Portable(async (http, app, cookie) =>
    {
        var after = HttpStatusCode.OK;
        var body = new HeldBody("""{"name":"sneaked","scopes":["danger"]}""", async () =>
        {
            Block(app.Services.GetRequiredService<Pcc.Core.Db>());
            after = (await http.SendAsync(HelperPair.Req(HttpMethod.Get, "/api/agent-tokens", cookie))).StatusCode;
        });
        var res = await http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/agent-tokens", cookie, body));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, after);
        Assert.True(app.Services.GetRequiredService<AgentTokens>().List().All(t => t.Name != "sneaked"), $"remote access is blocked and the held request got {(int)res.StatusCode}: a danger token was made");
    });

    /// The version in one process, with a session that has just confirmed the password.
    static async Task Portable(Func<HttpClient, WebApplication, string, Task> test)
    {
        var dir = Directory.CreateTempSubdirectory("pcc-test-block-").FullName;
        await File.WriteAllTextAsync(Path.Combine(dir, "index.html"), "<!doctype html>");
        var app = Server.Build(new Options("run", dir, 0, dir));
        await app.StartAsync();
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            var code = (await File.ReadAllTextAsync(Path.Combine(dir, "setup-code.txt"))).Trim();
            var setup = await http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/auth/setup", null, HelperPair.Json($$"""{"code":"{{code}}","password":"{{HelperPair.Password}}"}""")));
            var cookie = setup.Headers.GetValues("Set-Cookie").First(c => c.StartsWith(AuthApi.Cookie + "=")).Split(';')[0];
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/auth/confirm", cookie, HelperPair.Json($$"""{"password":"{{HelperPair.Password}}"}""")))).StatusCode);
            await test(http, app, cookie);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task A_body_too_large_is_told_as_such()
    {
        await using var pair = await HelperPair.Start(h => h.MapPost("/api/u/test", async (HttpContext c) =>
        {
            using var r = new StreamReader(c.Request.Body);
            return Results.Ok(new { got = (await r.ReadToEndAsync()).Length });
        }));
        Assert.Equal(HttpStatusCode.OK, (await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/test", pair.Owner, HelperPair.Json(new string('x', 7 << 20))))).StatusCode);
        var res = await pair.Http.SendAsync(HelperPair.Req(HttpMethod.Post, "/api/u/test", pair.Owner, HelperPair.Json(new string('x', 9 << 20))));
        Assert.True(res.StatusCode == HttpStatusCode.RequestEntityTooLarge, $"{(int)res.StatusCode} {await res.Content.ReadAsStringAsync()}");
    }
}
