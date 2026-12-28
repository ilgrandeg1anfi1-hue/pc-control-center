using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Pcc;
using Pcc.Auth;
using Pcc.Core;
using Pcc.Files;

/// Finding files by name, and what a phone shares with the PC.
[Collection("server")] // Nodes.Whois, TailscaleProxy.Check and FilesApi.Downloads are static
public class ShareTests
{
    const string Phone = "100.99.0.1", Tablet = "100.99.0.2";
    static string Temp() => Directory.CreateTempSubdirectory("pcc-test").FullName;
    static void Junction(string link, string target)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.True(Directory.Exists(link));
    }

    [Fact]
    public void The_nearest_come_first_and_links_are_not_followed()
    {
        var root = Temp();
        var deep = Directory.CreateDirectory(Path.Combine(root, "a", "b")).FullName;
        var secret = Directory.CreateDirectory(Path.Combine(root, "own")).FullName;
        foreach (var f in new[] { Path.Combine(deep, "Photo sea 1.jpg"), Path.Combine(root, "sea PHOTO.png"), Path.Combine(root, "photo.png"), Path.Combine(secret, "photo sea.txt") }) File.WriteAllText(f, "x");
        var hidden = Path.Combine(root, "a", "photo sea hidden.jpg");
        File.WriteAllText(hidden, "x");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Junction(Path.Combine(deep, "round"), root);
        string[] Names(bool h = false, CancellationToken ct = default) => [.. Search.Find(root, ["photo", "SEA"], h, d => d == secret, ct).Select(x => x.Name)];
        Assert.Equal(["sea PHOTO.png", "Photo sea 1.jpg"], Names());
        Assert.Equal(["sea PHOTO.png", "photo sea hidden.jpg", "Photo sea 1.jpg"], Names(h: true));
        Assert.Empty(Names(ct: new CancellationToken(true)));
        Assert.Equal(["round"], Search.Find(root, ["round"], false, _ => false, default).Select(x => x.Name)); // the link itself is found
        Assert.Empty(Search.Find(Path.Combine(root, "gone"), ["x"], false, _ => false, default));
    }

    [Theory]
    [InlineData("IMG_0001.HEIC", "IMG_0001.HEIC")]
    [InlineData(@"..\..\Startup\run.bat", "run.bat")]
    [InlineData("../../run.bat", "run.bat")]
    [InlineData("C:run.bat", "C_run.bat")]
    [InlineData("a.txt:stream", "a.txt_stream")]
    [InlineData(".gitignore", ".gitignore")]
    [InlineData("nul.txt", "file")]
    [InlineData(" .. ", "file")]
    public void A_received_name_stays_in_its_folder(string sent, string expected) => Assert.Equal(expected, FilesApi.ReceivedName(sent));

    [Fact]
    public void A_long_received_name_keeps_its_extension()
    {
        var name = FilesApi.ReceivedName(new string('x', 300) + ".jpg");
        Assert.True(name.Length == 200 && name.EndsWith(".jpg"));
    }

    [Fact]
    public async Task The_key_of_an_iphone_sends_files_and_nothing_else()
    {
        var (whois, check, downloads) = (Nodes.Whois, TailscaleProxy.Check, FilesApi.Downloads);
        var folder = Temp();
        var known = true;
        Nodes.Whois = ip => !known ? null : ip switch { Phone => "share-phone", Tablet => "share-tablet", _ => null };
        TailscaleProxy.Check = _ => true;
        FilesApi.Downloads = () => folder;
        try
        {
            string? data = null;
            Db? db = null;
            var (app, url, sessions) = await SecurityTests.Start(a =>
            {
                data = a.Services.GetRequiredService<Options>().DataDir;
                db = a.Services.GetRequiredService<Db>();
                AuthApi.Map(a, data);
                FilesApi.MapUser(a);
            });
            await using var _ = app;
            using var http = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new Uri(url) };
            async Task<(HttpStatusCode Status, string Body)> Send(string method, string path, string ip, string? key = null, string? cookie = null, HttpContent? body = null)
            {
                using var m = new HttpRequestMessage(new HttpMethod(method), path) { Content = body };
                m.Headers.Host = "pc.tail1.ts.net";
                m.Headers.Add("X-Forwarded-For", ip);
                if (key is not null) m.Headers.Add("Authorization", "Bearer " + key);
                if (cookie is not null) { m.Headers.Add("Cookie", $"{AuthApi.Cookie}={cookie}"); m.Headers.Add("X-PCC", "1"); }
                using var r = await http.SendAsync(m);
                return (r.StatusCode, await r.Content.ReadAsStringAsync());
            }
            static HttpContent Form(params (string Name, string Text)[] files)
            {
                var f = new MultipartFormDataContent();
                foreach (var (name, text) in files) f.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "file", name);
                return f;
            }

            // made with the password, on the device that will use it
            var phone = sessions.Create(Phone, "iPhone", "share-phone");
            var tablet = sessions.Create(Tablet, "iPad", "share-tablet");
            Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", "/api/auth/share/new", Phone, cookie: phone)).Status);
            sessions.Confirm(sessions.Validate(phone)!.Hash);
            async Task<string> New() => JsonDocument.Parse((await Send("POST", "/api/auth/share/new", Phone, cookie: phone)).Body).RootElement.GetProperty("key").GetString()!;
            var old = await New();
            var key = await New();
            Assert.Contains("\"on\":true", (await Send("GET", "/api/auth/share", Phone, cookie: phone)).Body);
            Assert.Contains("\"on\":false", (await Send("GET", "/api/auth/share", Tablet, cookie: tablet)).Body);

            // files arrive, none is replaced, none leaves the folder
            var sent = await Send("POST", ShareKeys.Route, Phone, key, body: Form(("image.jpg", "one"), ("image.jpg", "two"), (@"..\out.txt", "three")));
            Assert.Equal(HttpStatusCode.OK, sent.Status);
            Assert.Equal(["image (2).jpg", "image.jpg", "out.txt"], Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));
            Assert.Equal("two", File.ReadAllText(Path.Combine(folder, "image (2).jpg")));
            Assert.Equal(HttpStatusCode.BadRequest, (await Send("POST", ShareKeys.Route, Phone, key, body: new MultipartFormDataContent { { new StringContent(""), "other" } })).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await Send("POST", ShareKeys.Route, Phone, key, body: new StringContent("{}", Encoding.UTF8, "application/json"))).Status);

            // the key in the address is enough, and there it opens this route only
            var there = ShareKeys.Route + "?key=" + key;
            var chosen = Temp();
            async Task<HttpStatusCode> Choose(string path) => (await Send("POST", "/api/u/files/share-folder", Phone, cookie: phone, body: new StringContent(JsonSerializer.Serialize(new { path }), Encoding.UTF8, "application/json"))).Status;
            async Task<string> Where() => JsonDocument.Parse((await Send("GET", "/api/u/files/roots", Phone, cookie: phone)).Body).RootElement.GetProperty("share").GetString()!;
            Assert.Equal(folder, await Where());
            Assert.Equal(HttpStatusCode.OK, await Choose(chosen));
            Assert.Equal(chosen, await Where());
            Assert.Equal(HttpStatusCode.NotFound, await Choose(Path.Combine(chosen, "missing")));
            Assert.Equal(HttpStatusCode.BadRequest, await Choose(Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
            Assert.Empty(Directory.GetFiles(chosen)); // nothing left by the trial
            Assert.Equal(HttpStatusCode.OK, (await Send("POST", there, Phone, body: Form(("a.txt", "x")))).Status);
            var photo = new ByteArrayContent([1, 2, 3]);
            photo.Headers.ContentType = new("image/jpeg"); // the photo alone, as the whole body: it has no name
            Assert.Equal(HttpStatusCode.OK, (await Send("POST", there, Phone, body: photo)).Status);
            Assert.Equal([".jpg", ".txt"], Directory.GetFiles(chosen).Select(f => Path.GetExtension(f)).Order());
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send("POST", there + "0", Phone, body: Form(("a", "x")))).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send("POST", there, Tablet, body: Form(("a", "x")))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", "/api/u/files/mkdir?key=" + key, Phone)).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send("GET", "/api/u/files/roots?key=" + key, Phone)).Status);
            // a folder that is there no more (a drive taken out): Download, nothing is lost
            Directory.Delete(chosen, true);
            Assert.Equal(folder, await Where());

            // nothing else opens with it, not even together with a signed-in cookie
            foreach (var (method, path) in new[] { ("GET", ShareKeys.Route), ("GET", "/api/u/files/roots"), ("POST", "/api/u/files/upload?dir=C:%5C&name=x"), ("POST", "/api/u/files/mkdir"), ("GET", "/api/auth/sessions"), ("POST", "/api/u/files/share/../delete") })
                Assert.Equal(HttpStatusCode.Forbidden, (await Send(method, path, Phone, key, phone)).Status);
            // nor from elsewhere, nor the one before, nor while Tailscale cannot tell who it is
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send("POST", ShareKeys.Route, Tablet, key, body: Form(("a", "x")))).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send("POST", ShareKeys.Route, Phone, old, body: Form(("a", "x")))).Status);
            known = false;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Send("POST", ShareKeys.Route, "100.99.0.3", key, body: Form(("a", "x")))).Status);
            known = true;
            AuthApi.SetPaused(db!, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Send("POST", ShareKeys.Route, Phone, key, body: Form(("a", "x")))).Status);
            AuthApi.SetPaused(db!, 0);
            // a signed-in page without the password just entered cannot write here either
            Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", ShareKeys.Route, Tablet, cookie: tablet, body: Form(("a", "x")))).Status);

            // too large: nothing stays, not even the part that came
            db!.Set("upload_max_mb", "1");
            var large = await Send("POST", ShareKeys.Route, Phone, key, body: Form(("small", "x"), ("big", new string('x', 1024 * 1024 + 1))));
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.Status);
            Assert.Contains("\"files\":[\"small\"]", large.Body); // what did arrive is said
            Assert.Equal(4, Directory.GetFiles(folder).Length);

            // the search stays out of PCC's own data, also from above and through a link
            var above = Temp();
            var word = Guid.NewGuid().ToString("N"); // the folder above the data is %TEMP%, with what earlier runs left
            File.WriteAllText(Path.Combine(data!, word + " own.txt"), "x");
            File.WriteAllText(Path.Combine(above, word + " other.txt"), "x");
            Junction(Path.Combine(above, "link"), Path.GetDirectoryName(data!)!);
            async Task<string> Find(string path) => (await Send("GET", $"/api/u/files/search?q={word}&path={Uri.EscapeDataString(path)}", Phone, cookie: phone)).Body;
            var found = (await Find(above)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, found.Length);
            Assert.Contains($"\"name\":\"{word} other.txt\"", found[0]);
            Assert.Equal("{\"end\":\"all\"}", found[1]);
            var below = await Find(Path.Combine(above, "link"));
            Assert.Contains("other.txt", below); // it did look there
            Assert.DoesNotContain("own.txt", below);
            Assert.Contains("error", await Find(data!));

            // disconnected from another device while signed out: the key goes too
            await Send("POST", "/api/auth/logout", Phone, cookie: phone);
            sessions.Confirm(sessions.Validate(tablet)!.Hash);
            var id = JsonDocument.Parse((await Send("GET", "/api/auth/sessions", Tablet, cookie: tablet)).Body).RootElement.EnumerateArray().Single(s => s.GetProperty("signedOut").GetBoolean()).GetProperty("id").GetString();
            Assert.StartsWith("share:", id);
            Assert.Equal(HttpStatusCode.OK, (await Send("POST", "/api/auth/sessions/revoke", Tablet, cookie: tablet, body: new StringContent($"{{\"id\":\"{id}\"}}", Encoding.UTF8, "application/json"))).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Send("POST", ShareKeys.Route, Phone, key, body: Form(("a", "x")))).Status);
        }
        finally { (Nodes.Whois, TailscaleProxy.Check, FilesApi.Downloads) = (whois, check, downloads); }
    }
}
