using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Auth;

namespace Pcc.Core;

/// New versions from the project's GitHub releases: checked at start and once a day, installed only on request (password confirmed).
/// The installer is accepted only from this repository's release downloads, only if SHA256SUMS.txt carries a valid signature by the
/// release key (SHA256SUMS.txt.sig) and only if the installer's SHA-256 matches the signed list.
/// The installer itself stops the service, backs up the current version and restores it if the new one does not start (installer\pcc.iss).
public sealed class Updates(Options o, Events events, ILogger<Updates> log) : BackgroundService
{
    public const string Repo = "ilgrandeg1anfi1-hue/pc-control-center";
    const string Downloads = $"https://github.com/{Repo}/releases/download/";
    public static readonly string Current = typeof(Updates).Assembly.GetName().Version!.ToString(3);

    public sealed record Release(string Version, string Notes, string Page, string? Setup, string? Sums, string? Sig = null);

    /// Public half of the release signing key (ECDSA P-256, SubjectPublicKeyInfo, base64). The private half never touches GitHub:
    /// the maintainer signs SHA256SUMS.txt offline (installer\sign-release.ps1), so whoever takes over the repository, its Actions
    /// or its releases can still not pass an installer off as an update. Empty would refuse every update.
    /// SHA-256 fingerprint (printed by sign-release.ps1 after signing): 06e011910b964c73292fc959deb6722fa6cc10b8b05c0c57a277deda7ab43171
    public const string SigningKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEjkKBwFzDiHRUPlFtxSZT+sGwXUPn8+gfQCAwqtN+fk4PQBbm8v8oBThIiNxM8MPcM4IQz85bAHilnu60Y8aJ8Q==";

    /// SHA256SUMS.txt signed by the release key: `sig` is the base64 of the IEEE P1363 signature (r‖s, 64 bytes) over its exact bytes.
    public static bool Signed(byte[] sums, string sig, string publicKey = SigningKey)
    {
        if (publicKey.Length == 0) return false;
        try
        {
            using var k = ECDsa.Create();
            k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            return k.KeySize == 256 && k.VerifyData(sums, Convert.FromBase64String(sig.Trim()), HashAlgorithmName.SHA256);
        }
        catch (FormatException) { return false; } // not base64
        catch (CryptographicException) { return false; }
    }

    static readonly HttpClient Http = MakeClient();
    readonly Lock _gate = new();
    Release? _latest;
    long? _checkedAt;
    string? _error;
    bool _installing;

    string Dir => Path.Combine(o.DataDir, "updates");
    string Pending => Path.Combine(Dir, "pending.json");

    static HttpClient MakeClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"PCControlCenter/{Current}");
        return h;
    }

    /// Release JSON from the GitHub API → release; assets are looked up by name.
    public static Release Parse(JsonNode json)
    {
        var tag = (string?)json["tag_name"] ?? throw new InvalidDataException("tag_name missing");
        string? Asset(Func<string, bool> match) => json["assets"]?.AsArray()
            .FirstOrDefault(a => a?["name"]?.GetValue<string>() is { } n && match(n))?["browser_download_url"]?.GetValue<string>();
        var v = tag.TrimStart('v', 'V');
        var rawPage = (string?)json["html_url"];
        var page = rawPage is not null && rawPage.StartsWith($"https://github.com/{Repo}/releases/", StringComparison.OrdinalIgnoreCase)
            ? rawPage : $"https://github.com/{Repo}/releases/latest";
        return new Release(v, (string?)json["body"] ?? "", page,
            Asset(n => n.Equals($"PCControlCenter-Setup-{v}.exe", StringComparison.OrdinalIgnoreCase)),
            Asset(n => n.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)),
            Asset(n => n.Equals("SHA256SUMS.txt.sig", StringComparison.OrdinalIgnoreCase)));
    }

    public static bool IsNewer(string latest, string current) =>
        Version.TryParse(latest, out var l) && Version.TryParse(current, out var c) && l > c;

    /// Only files published in this repository's releases (redirects to GitHub's storage are followed by HttpClient).
    public static bool Allowed(string? url) =>
        url is not null && url.StartsWith(Downloads, StringComparison.Ordinal) && !url.Contains("..") && Uri.TryCreate(url, UriKind.Absolute, out _);

    /// sha256sum format: "<hex>  <name>" (a '*' before the name marks binary mode).
    public static Dictionary<string, string> ParseSums(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit)) d[parts[1].TrimStart('*')] = parts[0].ToLowerInvariant();
        }
        return d;
    }

    public object State()
    {
        lock (_gate)
            return new
            {
                current = Current,
                latest = _latest?.Version,
                notes = _latest?.Notes,
                page = _latest?.Page,
                available = _latest is { } l && IsNewer(l.Version, Current),
                checkedAt = _checkedAt,
                error = _error,
                installing = _installing,
                // only the installed service can run the installer; portable and dev builds show the download page
                canInstall = o.IsService,
            };
    }

    public async Task Check(CancellationToken ct)
    {
        try
        {
            var json = await Http.GetFromJsonAsync<JsonNode>($"https://api.github.com/repos/{Repo}/releases/latest", ct) ?? throw new InvalidDataException("empty response");
            var r = Parse(json);
            lock (_gate) { _latest = r; _error = null; _checkedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            lock (_gate) { _error = "Update check failed: " + e.Message; _checkedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
        }
    }

    /// Downloads and verifies the installer, then starts it. Returns an error message, or null once the installer is running.
    public async Task<string?> Install(CancellationToken ct)
    {
        Release r;
        lock (_gate)
        {
            if (!o.IsService) return "Updates can only be installed in the installed version: download the new version from the releases page.";
            if (_installing) return "Update already in progress";
            if (_latest is not { } l || !IsNewer(l.Version, Current)) return "No new version";
            if (SigningKey.Length == 0) return "This build has no update signing key: download the new version from the releases page.";
            if (!Allowed(l.Setup) || !Allowed(l.Sums)) return "The release does not contain a valid installer and SHA256SUMS.txt file";
            if (!Allowed(l.Sig)) return "The release is not signed (SHA256SUMS.txt.sig missing): update refused";
            r = l;
            _installing = true;
        }
        var file = Path.Combine(Dir, $"PCControlCenter-Setup-{r.Version}.exe");
        var started = false;
        try
        {
            Directory.CreateDirectory(Dir); // inside the data dir: SYSTEM and Administrators only
            var raw = await ReadBoundedAsync(r.Sums!, 64 * 1024, ct);
            var sigBytes = await ReadBoundedAsync(r.Sig!, 64 * 1024, ct);
            if (!Signed(raw, System.Text.Encoding.UTF8.GetString(sigBytes))) return "The release signature is not valid: update refused";
            var sums = ParseSums(System.Text.Encoding.UTF8.GetString(raw));
            if (!sums.TryGetValue(Path.GetFileName(file), out var expected)) return "SHA256SUMS.txt does not list the installer";
            await DownloadBoundedAsync(r.Setup!, file, 512L * 1024 * 1024, ct);
            string actual;
            await using (var f = File.OpenRead(file)) actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct));
            if (actual != expected) { try { File.Delete(file); } catch { } return "The downloaded file does not match the release checksum: update cancelled"; }

            var tmp = Path.Combine(Dir, "tmp");
            Directory.CreateDirectory(tmp);
            var pendingTmp = Pending + ".tmp";
            File.WriteAllText(pendingTmp, JsonSerializer.Serialize(new { from = Current, to = r.Version }));
            File.Move(pendingTmp, Pending, overwrite: true);
            events.Add("info", "system", $"Updating to version {r.Version}: PC Control Center is restarting");
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", $"/LOG={Path.Combine(Dir, "update.log")}" },
            };
            // Isolate Inno Setup extraction from C:\Windows\Temp (world-writable) into our SYSTEM/Admin-only data dir.
            psi.Environment["TEMP"] = tmp;
            psi.Environment["TMP"] = tmp;
            var p = Process.Start(psi)!;
            started = true;
            // an upgrade stops this service first: if the installer ends while we still run, it failed before touching anything
            _ = p.WaitForExitAsync(CancellationToken.None).ContinueWith(_ =>
            {
                int exitCode = -1;
                try { exitCode = p.ExitCode; } catch { }
                finally { p.Dispose(); }
                try { File.Delete(Pending); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                lock (_gate) { _installing = false; _error = $"The installer ended without updating (code {exitCode}). Details: {Path.Combine(Dir, "update.log")}"; }
                events.Add("warn", "system", $"Update to version {r.Version} failed (code {exitCode})");
            }, TaskScheduler.Default);
            return null;
        }
        catch (Exception e)
        {
            log.LogWarning(e, "update");
            if (!started)
            {
                try { File.Delete(Pending); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return "Update download failed: " + e.Message;
        }
        finally
        {
            // still installing only when the installer process was actually started
            if (!started) lock (_gate) _installing = false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { Report(); } catch (Exception e) { log.LogWarning(e, "update report"); }
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), ct); // not during the busy start (helpers, sensors); also lets Inno Setup exit before deleting its .exe
            CleanupInstallers();
            using var t = new PeriodicTimer(TimeSpan.FromDays(1));
            do await Check(ct); while (await t.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
    }

    /// After an update the (new or restored) service says how it went, then drops the downloaded installer.
    void Report()
    {
        if (File.Exists(Pending))
        {
            string? to = null;
            try { to = JsonNode.Parse(File.ReadAllText(Pending))?["to"]?.GetValue<string>(); }
            catch (Exception e) when (e is JsonException or IOException) { }
            finally { try { File.Delete(Pending); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
            if (to == Current) events.Add("info", "system", $"PC Control Center updated to version {Current}");
            else if (to is not null) events.Add("warn", "system", $"Update to version {to} failed: version {Current} restored. Details: {Path.Combine(Dir, "update.log")}");
        }
        CleanupInstallers();
    }

    static async Task<byte[]> ReadBoundedAsync(string url, int maxBytes, CancellationToken ct)
    {
        using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException("Response exceeds size limit");
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            if (ms.Length + n > maxBytes) throw new InvalidDataException("Response exceeds size limit");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    static async Task DownloadBoundedAsync(string url, string destPath, long maxBytes, CancellationToken ct)
    {
        using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException("Installer exceeds size limit");
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(destPath);
        var buf = new byte[64 * 1024];
        long total = 0;
        int n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            total += n;
            if (total > maxBytes) throw new InvalidDataException("Installer exceeds size limit");
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    void CleanupInstallers()
    {
        if (!Directory.Exists(Dir)) return;
        foreach (var f in Directory.GetFiles(Dir, "*.exe"))
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var tmp = Path.Combine(Dir, "tmp");
        if (Directory.Exists(tmp))
            try { Directory.Delete(tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Map(WebApplication app)
    {
        var u = app.Services.GetRequiredService<Updates>();
        app.MapGet("/api/update", () => u.State());
        app.MapPost("/api/update/check", async (CancellationToken ct) => { await u.Check(ct); return u.State(); });
        app.MapPost("/api/update/install", async (CancellationToken ct) =>
            await u.Install(ct) is { } error ? Results.BadRequest(new { error }) : Results.Ok(u.State())).RequireConfirm();
    }
}
