using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Pcc;
using Pcc.Auth;

namespace Pcc.Tests;

/// S2: a RequireConfirm request whose body is held back until after the session is revoked must be refused.
/// The gate validates the session when the headers arrive; the body (and so the endpoint filter) runs later.
[Collection("server")]
public sealed class ConfirmRevalidationTests
{
    /// Streams one byte, waits so the gate validates the still-live session, runs onGap (which revokes it), then sends the rest.
    sealed class HeldBody(byte[] body, Action onGap) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            await stream.WriteAsync(body.AsMemory(0, 1));
            await stream.FlushAsync();
            await Task.Delay(300); // the gate runs sessions.Validate during this, while the session is still live
            onGap();
            await stream.WriteAsync(body.AsMemory(1));
            await stream.FlushAsync();
        }
        protected override bool TryComputeLength(out long length) { length = body.Length; return true; }
    }

    [Fact]
    public async Task A_revoked_session_cannot_finish_a_held_confirm_request()
    {
        var dataDir = Directory.CreateTempSubdirectory("pcc-s2-data").FullName;
        var webRoot = Directory.CreateTempSubdirectory("pcc-s2-web").FullName;
        await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), "<!doctype html>");
        var app = Server.Build(new Options("run", dataDir, 0, webRoot));
        await app.StartAsync();
        try
        {
            var baseUrl = app.Urls.First();
            // the session cookie is Secure; over plain-HTTP loopback (production is behind tailscale serve / https) HttpClient's jar drops it, so carry it by hand as curl does
            using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
            http.DefaultRequestHeaders.Add("X-PCC", "1");

            var code = (await File.ReadAllTextAsync(Path.Combine(dataDir, "setup-code.txt"))).Trim();
            var setup = await http.PostAsync("/api/auth/setup", Json($"{{\"code\":\"{code}\",\"password\":\"test-password-123\"}}"));
            Assert.True(setup.StatusCode == HttpStatusCode.OK, $"setup {setup.StatusCode}: {await setup.Content.ReadAsStringAsync()}");
            var setCookie = setup.Headers.GetValues("Set-Cookie").First(c => c.StartsWith(AuthApi.Cookie + "="));
            var cookie = setCookie.Split(';')[0]; // "pcc_session=VALUE"
            var token = cookie[(AuthApi.Cookie.Length + 1)..];
            http.DefaultRequestHeaders.Add("Cookie", cookie);

            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/auth/confirm", Json("{\"password\":\"test-password-123\"}"))).StatusCode);
            // sanity: with the session confirmed, creating an agent token works
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/agent-tokens", Json("{\"name\":\"first\",\"scopes\":[\"read\"]}"))).StatusCode);

            var sessions = app.Services.GetRequiredService<Sessions>();
            // the held request: its body finishes only after the session is deleted (as a revoke/password-change from the owner would)
            var held = new HttpRequestMessage(HttpMethod.Post, "/api/agent-tokens")
            {
                Content = new HeldBody(System.Text.Encoding.UTF8.GetBytes("{\"name\":\"sneaked\",\"scopes\":[\"danger\"]}"),
                    () => sessions.Delete(Passwords.Sha256(token))),
            };
            held.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            held.Headers.Add("X-PCC", "1");
            held.Headers.Add("Cookie", cookie);
            var res = await http.SendAsync(held);

            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode); // RequireConfirm re-reads the store and finds the session gone

            var created = app.Services.GetRequiredService<AgentTokens>().List();
            Assert.Contains(created, t => t.Name == "first");
            Assert.DoesNotContain(created, t => t.Name == "sneaked"); // the revoked session did not slip one through
        }
        finally { await app.StopAsync(); try { Directory.Delete(dataDir, true); Directory.Delete(webRoot, true); } catch { } }
    }

    static StringContent Json(string body)
    {
        var c = new StringContent(body);
        c.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return c;
    }
}
