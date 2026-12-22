using System.Net;
using Pcc;

namespace Pcc.Tests;

[Collection("server")]
public sealed class ServerConnectivityTests
{
    [Fact]
    public async Task StaticFiles_And_Fallback_ReturnSafeHeadersAnd404ForMissingAssets()
    {
        var dataDir = Directory.CreateTempSubdirectory("pcc-conn-data").FullName;
        var webRoot = Directory.CreateTempSubdirectory("pcc-conn-web").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
            Directory.CreateDirectory(Path.Combine(webRoot, "fonts"));
            await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), "<!doctype html><html><body>app</body></html>");
            await File.WriteAllTextAsync(Path.Combine(webRoot, "sw.js"), "// sw");
            await File.WriteAllTextAsync(Path.Combine(webRoot, "assets", "App-abc.js"), "console.log(1);");
            await File.WriteAllTextAsync(Path.Combine(webRoot, "fonts", "geist.woff2"), "font");

            var app = Server.Build(new Options("run", dataDir, 0, webRoot));
            await app.StartAsync();
            try
            {
                var baseUrl = app.Urls.First();
                using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

                // sw.js must never be cached by Safari/iOS
                var swRes = await http.GetAsync("/sw.js");
                Assert.Equal(HttpStatusCode.OK, swRes.StatusCode);
                var swCc = swRes.Headers.CacheControl?.ToString() ?? "";
                Assert.Contains("no-cache", swCc);
                Assert.Contains("no-store", swCc);

                // Hashed assets & fonts are immutable
                var assetRes = await http.GetAsync("/assets/App-abc.js");
                Assert.Equal(HttpStatusCode.OK, assetRes.StatusCode);
                Assert.Contains("immutable", assetRes.Headers.CacheControl?.ToString() ?? "");

                var fontRes = await http.GetAsync("/fonts/geist.woff2");
                Assert.Equal(HttpStatusCode.OK, fontRes.StatusCode);
                Assert.Contains("immutable", fontRes.Headers.CacheControl?.ToString() ?? "");

                // Missing hashed assets & fonts must return 404 (never 200 text/html SPA fallback)
                foreach (var missing in new[] { "/assets/old-chunk.js", "/fonts/missing.woff2" })
                {
                    var r = await http.GetAsync(missing);
                    Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
                }

                // Unauthenticated /api and /ws paths are gated with 401 (never SPA fallback)
                foreach (var gated in new[] { "/ws/missing", "/api/missing" })
                {
                    var r = await http.GetAsync(gated);
                    Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
                }

                // SPA client-side routes still serve index.html with no-cache
                var spaRes = await http.GetAsync("/desktop");
                Assert.Equal(HttpStatusCode.OK, spaRes.StatusCode);
                Assert.Contains("text/html", spaRes.Content.Headers.ContentType?.ToString() ?? "");
                Assert.Contains("no-cache", spaRes.Headers.CacheControl?.ToString() ?? "");
            }
            finally
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
        }
        finally
        {
            try { Directory.Delete(dataDir, true); } catch { }
            try { Directory.Delete(webRoot, true); } catch { }
        }
    }
}
