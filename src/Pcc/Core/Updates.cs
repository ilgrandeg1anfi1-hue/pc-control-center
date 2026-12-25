using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Auth;

namespace Pcc.Core;

/// New versions from the project's GitHub releases: checked at start and once a day, installed on request (password confirmed)
/// or by themselves (on until turned off in Settings) when the PC is idle and with no active remote sessions/jobs/fullscreen apps.
/// The installer is accepted only from this repository's release downloads, only if SHA256SUMS.txt carries a valid signature by the
/// release key (SHA256SUMS.txt.sig) and only if the installer's SHA-256 matches the signed list.
/// The installer itself stops the service, backs up the current version and restores it if the new one does not start (installer\pcc.iss).
public sealed class Updates(Options o, Events events, ILogger<Updates> log, Db? db = null, Mode? mode = null, Jobs.Runner? runner = null, Devices.Calls? calls = null, Hub? hub = null) : BackgroundService
{
    public const string Repo = "ilgrandeg1anfi1-hue/pc-control-center";
    const string Downloads = $"https://github.com/{Repo}/releases/download/";
    const string AutoConfigKey = "auto_update_config";
    const string AutoFailKey = "auto_update_last_fail_at";
    const string RolledBackKey = "auto_update_rolled_back"; // "<version> <times>"
    const int MaxRollbacks = 3;
    public static readonly string Current = typeof(Updates).Assembly.GetName().Version!.ToString(3);

    public sealed record Release(string Version, string Notes, string Page, string? Setup, string? Sums, string? Sig = null);
    public sealed record AutoUpdateConfig(
        bool Enabled = true,
        bool IdleOnly = true,
        int IdleMinutes = 10,
        bool QuietHoursEnabled = false, // a PC that is off at night would never update
        int QuietStartHour = 2,
        int QuietEndHour = 6,
        int CooldownMinutes = 360);
    public sealed record AutoUpdateContext(
        bool IsService,
        bool HasNewer,
        bool Installing,
        bool HasValidAssets,
        bool HasSigningKey,
        bool Paused,
        int RunningJobs,
        bool ActiveStream,
        bool FullscreenApp,
        int? IdleSeconds,
        DateTime LocalNow,
        long? LastFailureAtMs,
        int Rollbacks = 0);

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
    static readonly HttpClient LoopbackHttp = MakeLoopbackClient();
    readonly Lock _gate = new();
    Release? _latest;
    long? _checkedAt;
    string? _error;
    bool _installing;
    string? _lastDeferReason;
    string? _deferTold;
    long? _lastFailureAtMs;
    AutoUpdateConfig? _autoConfigCache;

    string Dir => Path.Combine(o.DataDir, "updates");
    string Pending => Path.Combine(Dir, "pending.json");

    static HttpClient MakeClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"PCControlCenter/{Current}");
        return h;
    }

    static HttpClient MakeLoopbackClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        h.DefaultRequestHeaders.Add("X-PCC", "1");
        h.DefaultRequestHeaders.Add("X-PCC-Internal", AuthApi.InternalKey);
        return h;
    }

    public static AutoUpdateConfig NormalizeAutoConfig(AutoUpdateConfig? c)
    {
        c ??= new AutoUpdateConfig();
        return new AutoUpdateConfig(
            Enabled: c.Enabled,
            IdleOnly: c.IdleOnly,
            IdleMinutes: Math.Clamp(c.IdleMinutes, 1, 240),
            QuietHoursEnabled: c.QuietHoursEnabled,
            QuietStartHour: Math.Clamp(c.QuietStartHour, 0, 23),
            QuietEndHour: Math.Clamp(c.QuietEndHour, 0, 23),
            CooldownMinutes: Math.Clamp(c.CooldownMinutes, 15, 10080));
    }

    public static bool InQuietHours(int hour, int startHour, int endHour)
    {
        hour = ((hour % 24) + 24) % 24;
        startHour = Math.Clamp(startHour, 0, 23);
        endHour = Math.Clamp(endHour, 0, 23);
        if (startHour == endHour) return true;
        return startHour < endHour ? hour >= startHour && hour < endHour : hour >= startHour || hour < endHour;
    }

    public static string? DeferReason(AutoUpdateConfig cfg, AutoUpdateContext ctx)
    {
        cfg = NormalizeAutoConfig(cfg);
        if (!cfg.Enabled) return "disabled";
        if (!ctx.IsService) return "not_service";
        if (ctx.Installing) return "already_installing";
        if (!ctx.HasNewer) return "up_to_date";
        if (!ctx.HasSigningKey) return "missing_signing_key";
        if (!ctx.HasValidAssets) return "invalid_assets";
        if (ctx.LastFailureAtMs is { } lf)
        {
            var elapsed = ctx.LocalNow.ToUniversalTime() - DateTimeOffset.FromUnixTimeMilliseconds(lf).UtcDateTime;
            if (elapsed >= TimeSpan.Zero && elapsed < TimeSpan.FromMinutes(cfg.CooldownMinutes)) return "cooldown";
        }
        if (ctx.Rollbacks >= MaxRollbacks) return "keeps_failing"; // it does not start on this PC: each try is a minute or two without PCC. The button in Settings still works
        if (ctx.Paused) return "paused";
        if (cfg.QuietHoursEnabled && !InQuietHours(ctx.LocalNow.Hour, cfg.QuietStartHour, cfg.QuietEndHour)) return "outside_quiet_hours";
        if (ctx.RunningJobs > 0) return "jobs_running";
        if (ctx.ActiveStream) return "in_use_from_another_device";
        if (ctx.FullscreenApp) return "fullscreen_app";
        if (cfg.IdleOnly && (ctx.IdleSeconds is null || ctx.IdleSeconds < cfg.IdleMinutes * 60)) return "not_idle";
        return null;
    }

    public AutoUpdateConfig GetAutoConfig()
    {
        lock (_gate)
        {
            if (_autoConfigCache is not null) return _autoConfigCache;
            if (db?.Get(AutoConfigKey) is { } raw)
            {
                try { _autoConfigCache = NormalizeAutoConfig(JsonSerializer.Deserialize<AutoUpdateConfig>(raw, Hub.Json)); }
                catch (JsonException) { _autoConfigCache = new AutoUpdateConfig(Enabled: false); } // unreadable: maybe it was turned off
            }
            else _autoConfigCache = new AutoUpdateConfig();
            return _autoConfigCache;
        }
    }

    public AutoUpdateConfig SetAutoConfig(AutoUpdateConfig input)
    {
        var normalized = NormalizeAutoConfig(input);
        lock (_gate)
        {
            _autoConfigCache = normalized;
            _lastDeferReason = null;
        }
        db?.Set(AutoConfigKey, JsonSerializer.Serialize(normalized, Hub.Json));
        events.Add("info", "system", normalized.Enabled
            ? (EventText)$"Auto-update enabled (quiet hours: {(normalized.QuietHoursEnabled ? $"{normalized.QuietStartHour:00}:00–{normalized.QuietEndHour:00}:00" : "–")}, idle-only: {(normalized.IdleOnly ? $"{normalized.IdleMinutes} min" : "–")})"
            : "Auto-update disabled");
        return normalized;
    }

    long? GetLastFailureAt()
    {
        lock (_gate)
        {
            if (_lastFailureAtMs is not null) return _lastFailureAtMs;
            if (long.TryParse(db?.Get(AutoFailKey), out var v) && v > 0) _lastFailureAtMs = v;
            return _lastFailureAtMs;
        }
    }

    void RecordFailure()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_gate) _lastFailureAtMs = now;
        try { db?.Set(AutoFailKey, now.ToString()); } catch { }
    }

    /// Times this version was installed here and the previous one came back.
    int Rollbacks(string? version) => db?.Get(RolledBackKey)?.Split(' ') is [var v, var n] && v == version && int.TryParse(n, out var times) ? times : 0;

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

    /// sha256sum format: "<hex>  <name>" (a '*' before the name marks binary mode). Two different sums for one name: nothing in the list is trusted.
    public static Dictionary<string, string> ParseSums(string text)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit)) {
                var (name, hash) = (parts[1].TrimStart('*'), parts[0].ToLowerInvariant());
                if (!d.TryAdd(name, hash) && d[name] != hash) return [];
            }
        }
        return d;
    }

    public object State()
    {
        var auto = GetAutoConfig();
        var lastFail = GetLastFailureAt();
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
                autoUpdate = new
                {
                    enabled = auto.Enabled,
                    idleOnly = auto.IdleOnly,
                    idleMinutes = auto.IdleMinutes,
                    quietHoursEnabled = auto.QuietHoursEnabled,
                    quietStartHour = auto.QuietStartHour,
                    quietEndHour = auto.QuietEndHour,
                    cooldownMinutes = auto.CooldownMinutes,
                    lastDeferReason = _lastDeferReason,
                    lastFailureAt = lastFail,
                },
            };
    }

    public async Task<bool> Check(CancellationToken ct)
    {
        try
        {
            var json = await Http.GetFromJsonAsync<JsonNode>($"https://api.github.com/repos/{Repo}/releases/latest", ct) ?? throw new InvalidDataException("empty response");
            var r = Parse(json);
            lock (_gate) { _latest = r; _error = null; _checkedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            lock (_gate) { _error = "Update check failed: " + e.Message; _checkedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
            return false;
        }
    }

    /// Downloads and verifies the installer, then starts it. Returns an error message, or null once the installer is running.
    public async Task<string?> Install(CancellationToken ct, bool auto = false)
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
            _error = null;
        }
        var file = Path.Combine(Dir, $"PCControlCenter-Setup-{r.Version}.exe");
        var started = false;
        try
        {
            Directory.CreateDirectory(Dir); // inside the data dir: SYSTEM and Administrators only
            var raw = await ReadBoundedAsync(r.Sums!, 64 * 1024, ct);
            var sigBytes = await ReadBoundedAsync(r.Sig!, 64 * 1024, ct);
            if (!Signed(raw, System.Text.Encoding.UTF8.GetString(sigBytes)))
            {
                RecordFailure();
                events.Add("warn", "system", $"Update to version {r.Version} refused: invalid ECDSA P-256 signature");
                return "The release signature is not valid: update refused";
            }
            var sums = ParseSums(System.Text.Encoding.UTF8.GetString(raw));
            if (!sums.TryGetValue(Path.GetFileName(file), out var expected))
            {
                RecordFailure();
                return "SHA256SUMS.txt does not list the installer";
            }
            await DownloadBoundedAsync(r.Setup!, file, 512L * 1024 * 1024, ct);
            string actual;
            await using (var f = File.OpenRead(file)) actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct));
            if (actual != expected)
            {
                try { File.Delete(file); } catch { }
                RecordFailure();
                events.Add("warn", "system", $"Update to version {r.Version} cancelled: SHA-256 mismatch");
                return "The downloaded file does not match the release checksum: update cancelled";
            }
            // the download took a while: somebody may be using the PC, or PCC, by now
            if (auto && await DeferAsync(r, installing: false, ct) is { } reason) return reason;

            var tmp = Path.Combine(Dir, "tmp");
            Directory.CreateDirectory(tmp);
            var pendingTmp = Pending + ".tmp";
            File.WriteAllText(pendingTmp, JsonSerializer.Serialize(new { from = Current, to = r.Version, auto }));
            File.Move(pendingTmp, Pending, overwrite: true);
            events.Add("info", "system", auto
                ? (EventText)$"Auto-updating to version {r.Version}: PC Control Center is restarting"
                : $"Updating to version {r.Version}: PC Control Center is restarting");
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
                RecordFailure();
                lock (_gate) { _installing = false; _error = $"The installer ended without updating (code {exitCode}). Details: {Path.Combine(Dir, "update.log")}"; }
                events.Add("warn", "system", $"Update to version {r.Version} failed (code {exitCode})");
            }, TaskScheduler.Default);
            return null;
        }
        catch (Exception e)
        {
            log.LogWarning(e, "update");
            RecordFailure();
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

    async Task<(int? IdleSeconds, bool Fullscreen, int Busy)> QueryUserIdleAsync(CancellationToken ct)
    {
        try
        {
            using var res = await LoopbackHttp.GetAsync($"http://127.0.0.1:{o.Port}/api/u/context/idle", ct);
            if (!res.IsSuccessStatusCode) return (null, false, 0);
            var json = await res.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: ct);
            var idle = json?["idleSeconds"]?.GetValue<int?>();
            var full = json?["fullscreen"]?.GetValue<bool>() ?? false;
            return (idle, full, json?["busy"]?.GetValue<int>() ?? 0);
        }
        catch { return (null, false, 0); }
    }

    async Task TryAutoInstallAsync(CancellationToken ct)
    {
        Release? latest;
        bool installing;
        lock (_gate) { latest = _latest; installing = _installing; }
        if (await DeferAsync(latest, installing, ct) is not null) return;
        if (await Install(ct, auto: true) is { } error)
            lock (_gate) if (_lastDeferReason is null) _error = error; // nobody pressed a button: Settings is where it shows
    }

    /// Why the automatic update waits now, or null when it can start.
    async Task<string?> DeferAsync(Release? latest, bool installing, CancellationToken ct)
    {
        var cfg = GetAutoConfig();
        if (!cfg.Enabled) { lock (_gate) _lastDeferReason = null; return "disabled"; }

        var hasNewer = latest is not null && IsNewer(latest.Version, Current);
        var hasValidAssets = latest is not null && Allowed(latest.Setup) && Allowed(latest.Sums) && Allowed(latest.Sig);
        var activeStream = HelperProxy.InUse("/ws/d/") || AuthApi.HasOpenStream("/ws/d/")
            || HelperProxy.InUse("/ws/u/webcam") || AuthApi.HasOpenStream("/ws/u/webcam")
            || HelperProxy.InUse("/ws/u/phone") || AuthApi.HasOpenStream("/ws/u/phone") || calls?.Active == true
            || AuthApi.HasOpenStream("/api/u/files/") || hub?.HasRemoteClients == true; // a file on its way, a page open in front of somebody
        var (idleSec, fullscreen, busy) = hasNewer && o.IsService ? await QueryUserIdleAsync(ct) : (null, false, 0);

        var ctx = new AutoUpdateContext(
            IsService: o.IsService,
            HasNewer: hasNewer,
            Installing: installing,
            HasValidAssets: hasValidAssets,
            HasSigningKey: SigningKey.Length > 0,
            Paused: mode?.Paused == true && !(db is not null && Power.Away.Active(db)), // Away pauses PCC too, and is the best time to update
            RunningJobs: (runner?.RunningCount ?? 0) + busy, // the update also restarts the user's helper, with its jobs, terminals and agents
            ActiveStream: activeStream,
            FullscreenApp: fullscreen,
            IdleSeconds: idleSec,
            LocalNow: DateTime.Now,
            LastFailureAtMs: GetLastFailureAt(),
            Rollbacks: Rollbacks(latest?.Version));

        var reason = DeferReason(cfg, ctx);
        if (reason is not null)
        {
            string? told;
            lock (_gate) { _lastDeferReason = reason; told = _deferTold; if (hasNewer) _deferTold = latest!.Version; }
            // once for each version: the reason changes all day long, and Settings shows the current one
            if (hasNewer && told != latest!.Version && reason is not "already_installing")
                events.Add("info", "system", $"Update to version {latest.Version} waiting for the right moment: Settings says why");
            return reason;
        }
        lock (_gate) _lastDeferReason = null;
        return null;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { Report(); } catch (Exception e) { log.LogWarning(e, "update report"); }
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), ct); // not during the busy start (helpers, sensors); also lets Inno Setup exit before deleting its .exe
            CleanupInstallers();
            var lastCheckUtc = DateTimeOffset.MinValue;
            using var t = new PeriodicTimer(TimeSpan.FromMinutes(15));
            do
            {
                try
                {
                    // one that failed is made again at the next tick: a minute after the start, or just out of sleep, the network may not be there yet
                    if (DateTimeOffset.UtcNow - lastCheckUtc >= TimeSpan.FromDays(1) && await Check(ct)) lastCheckUtc = DateTimeOffset.UtcNow;
                    await TryAutoInstallAsync(ct);
                }
                catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "automatic update"); } // e.g. the disk is full: leaving here would stop the whole service
            } while (await t.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
    }

    /// After an update the (new or restored) service says how it went, then drops the downloaded installer.
    internal void Report()
    {
        if (File.Exists(Pending))
        {
            string? to = null;
            try { to = JsonNode.Parse(File.ReadAllText(Pending))?["to"]?.GetValue<string>(); }
            catch (Exception e) when (e is JsonException or IOException) { }
            finally { try { File.Delete(Pending); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
            if (to == Current)
            {
                lock (_gate) _lastFailureAtMs = null;
                try { db?.Set(AutoFailKey, null); } catch { }
                events.Add("info", "system", $"PC Control Center updated to version {Current}");
            }
            else if (to is not null)
            {
                RecordFailure(); // or the automatic update would install the same broken version again every 15 minutes
                try { db?.Set(RolledBackKey, $"{to} {Rollbacks(to) + 1}"); } catch { }
                events.Add("warn", "system", $"Update to version {to} failed: version {Current} restored. Details: {Path.Combine(Dir, "update.log")}");
            }
        }
        CleanupInstallers();
    }

    internal static TimeSpan Stall = TimeSpan.FromMinutes(1); // a test shortens it

    /// HttpClient's own timeout ends with the headers: a connection that died while the PC slept would hold the update for ever.
    static async Task<int> ReadAsync(Stream src, byte[] buf, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(Stall);
        try { return await src.ReadAsync(buf, stall.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"No data for {Stall.TotalSeconds:0} seconds"); }
    }

    internal static async Task<byte[]> ReadBoundedAsync(string url, int maxBytes, CancellationToken ct)
    {
        using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException("Response exceeds size limit");
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[8192];
        int n;
        while ((n = await ReadAsync(src, buf, ct)) > 0)
        {
            if (ms.Length + n > maxBytes) throw new InvalidDataException("Response exceeds size limit");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    internal static async Task DownloadBoundedAsync(string url, string destPath, long maxBytes, CancellationToken ct)
    {
        using var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        if (res.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException("Installer exceeds size limit");
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(destPath);
        var buf = new byte[64 * 1024];
        long total = 0;
        int n;
        while ((n = await ReadAsync(src, buf, ct)) > 0)
        {
            total += n;
            if (total > maxBytes) throw new InvalidDataException("Installer exceeds size limit");
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
        }
    }

    void CleanupInstallers()
    {
        lock (_gate) if (_installing) return; // started in the first minute after the start: these are its files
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
        // not tied to the request: the download goes on if the phone disconnects
        app.MapPost("/api/update/install", async () =>
            await u.Install(app.Lifetime.ApplicationStopping) is { } error ? Results.BadRequest(new { error }) : Results.Ok(u.State())).RequireConfirm();
        app.MapPut("/api/update/auto", (AutoUpdateConfig req) =>
        {
            u.SetAutoConfig(req);
            return Results.Ok(u.State());
        }).RequireConfirm();
    }
}
