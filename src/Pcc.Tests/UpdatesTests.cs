using System.Text.Json.Nodes;
using Pcc.Core;

public class UpdatesTests
{
    const string Dl = "https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/download/";

    [Fact]
    public void A_version_that_was_rolled_back_waits_before_the_next_automatic_try()
    {
        var dir = Directory.CreateTempSubdirectory("pcc-updates-");
        try
        {
            var db = new Db(Path.Combine(dir.FullName, "pcc.db"));
            var updates = new Updates(new Pcc.Options("service", dir.FullName, 0, ""), new Events(db, new Hub()), Microsoft.Extensions.Logging.Abstractions.NullLogger<Updates>.Instance, db);
            Directory.CreateDirectory(Path.Combine(dir.FullName, "updates"));
            File.WriteAllText(Path.Combine(dir.FullName, "updates", "pending.json"), "{\"from\":\"1.0.0\",\"to\":\"999.0.0\",\"auto\":true}");
            updates.Report();
            Assert.NotNull(db.Get("auto_update_last_fail_at"));
            // three times in a row and it stops: the installer needs a minute or two without PCC every time. Another version starts from zero
            foreach (var (version, saved) in new[] { ("999.0.0", "999.0.0 2"), ("999.0.0", "999.0.0 3"), ("999.0.1", "999.0.1 1") })
            {
                File.WriteAllText(Path.Combine(dir.FullName, "updates", "pending.json"), $$"""{"from":"1.0.0","to":"{{version}}","auto":true}""");
                updates.Report();
                Assert.Equal(saved, db.Get("auto_update_rolled_back"));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { dir.Delete(true); } catch { }
        }
    }

    /// The PC sleeps, or the network goes, halfway through the download: nothing more arrives and nothing says so. It has to end by itself,
    /// or "update in progress" stays until the service restarts and not even the button in Settings works.
    [Fact]
    public async Task A_download_that_stops_arriving_ends()
    {
        var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        server.Start();
        var open = new List<System.Net.Sockets.TcpClient>(); // never closed, nor collected
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var c = await server.AcceptTcpClientAsync();
                open.Add(c);
                await c.GetStream().ReadAtLeastAsync(new byte[4096], 1);
                await c.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\nhalf"u8.ToArray());
            }
        });
        var url = $"http://127.0.0.1:{((System.Net.IPEndPoint)server.LocalEndpoint).Port}/";
        var file = Path.Combine(Directory.CreateTempSubdirectory("pcc-updates-").FullName, "setup.exe");
        Updates.Stall = TimeSpan.FromMilliseconds(300);
        try
        {
            var limit = TimeSpan.FromSeconds(5);
            Assert.StartsWith("No data", (await Assert.ThrowsAsync<TimeoutException>(() => Updates.ReadBoundedAsync(url, 5000, default).WaitAsync(limit))).Message);
            Assert.StartsWith("No data", (await Assert.ThrowsAsync<TimeoutException>(() => Updates.DownloadBoundedAsync(url, file, 5000, default).WaitAsync(limit))).Message);
        }
        finally { Updates.Stall = TimeSpan.FromMinutes(1); server.Stop(); open.ForEach(c => c.Dispose()); }
    }

    [Fact]
    public void Compares_versions_numerically()
    {
        Assert.True(Updates.IsNewer("0.10.0", "0.9.1"));
        Assert.True(Updates.IsNewer("1.0.0", "0.6.0"));
        Assert.False(Updates.IsNewer("0.6.0", "0.6.0"));
        Assert.False(Updates.IsNewer("0.5.0", "0.6.0"));
        Assert.False(Updates.IsNewer("latest", "0.6.0"));
    }

    [Fact]
    public void Parses_a_release_and_finds_its_assets()
    {
        var json = JsonNode.Parse($$"""
            {"tag_name":"v0.7.0","body":"notes","html_url":"https://github.com/x/releases/tag/v0.7.0","assets":[
              {"name":"PCControlCenter-Portable-0.7.0.zip","browser_download_url":"{{Dl}}v0.7.0/PCControlCenter-Portable-0.7.0.zip"},
              {"name":"PCControlCenter-Setup-0.7.0.exe","browser_download_url":"{{Dl}}v0.7.0/PCControlCenter-Setup-0.7.0.exe"},
              {"name":"SHA256SUMS.txt","browser_download_url":"{{Dl}}v0.7.0/SHA256SUMS.txt"},
              {"name":"SHA256SUMS.txt.sig","browser_download_url":"{{Dl}}v0.7.0/SHA256SUMS.txt.sig"}]}
            """)!;
        var r = Updates.Parse(json);
        Assert.Equal("0.7.0", r.Version);
        Assert.Equal("notes", r.Notes);
        Assert.Equal($"{Dl}v0.7.0/PCControlCenter-Setup-0.7.0.exe", r.Setup);
        Assert.Equal($"{Dl}v0.7.0/SHA256SUMS.txt", r.Sums);
        Assert.Equal($"{Dl}v0.7.0/SHA256SUMS.txt.sig", r.Sig);

        // an older release without checksums (v0.5.0): no installable update
        var old = Updates.Parse(JsonNode.Parse("""{"tag_name":"v0.5.0","assets":[{"name":"PCControlCenter-Setup-0.5.0.exe","browser_download_url":"x"}]}""")!);
        Assert.Null(old.Sums);
    }

    [Fact]
    public void Accepts_downloads_only_from_this_repositorys_releases()
    {
        Assert.True(Updates.Allowed($"{Dl}v0.7.0/PCControlCenter-Setup-0.7.0.exe"));
        Assert.False(Updates.Allowed(null));
        Assert.False(Updates.Allowed("https://github.com/someone-else/pc-control-center/releases/download/v1/x.exe"));
        Assert.False(Updates.Allowed("http://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/download/v1/x.exe"));
        Assert.False(Updates.Allowed($"{Dl}../../../evil/releases/download/v1/x.exe"));
        Assert.False(Updates.Allowed("https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/download.evil.com/x.exe"));
    }

    [Fact]
    public void Parses_sha256sum_files()
    {
        var h = new string('a', 64);
        var sums = Updates.ParseSums($"{h}  PCControlCenter-Setup-0.7.0.exe\r\n{new string('B', 64)} *PCControlCenter-Portable-0.7.0.zip\nbad line\n");
        Assert.Equal(h, sums["PCControlCenter-Setup-0.7.0.exe"]);
        Assert.Equal(new string('b', 64), sums["PCControlCenter-Portable-0.7.0.zip"]);
        Assert.Equal(2, sums.Count);
    }

    /// A list with two different sums for the installer says nothing about which one was checked before signing.
    [Fact]
    public void Refuses_a_sums_file_that_contradicts_itself()
    {
        string a = new('a', 64), b = new('b', 64);
        Assert.Empty(Updates.ParseSums($"{a}  x.exe\n{b} *X.exe\n"));
        Assert.Single(Updates.ParseSums($"{a}  x.exe\n{a}  x.exe\n"));
    }

    /// SHA256SUMS.txt is trusted only with a valid signature by the embedded release key: a list rewritten by whoever controls the
    /// release, a signature by another key, a garbled or missing one and a non-P-256 key are all refused.
    [Fact]
    public void Accepts_only_checksums_signed_by_the_release_key()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        using var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var sums = System.Text.Encoding.UTF8.GetBytes($"{new string('a', 64)}  PCControlCenter-Setup-1.0.0.exe\n");
        string Sign(System.Security.Cryptography.ECDsa k, byte[] data) => Convert.ToBase64String(k.SignData(data, System.Security.Cryptography.HashAlgorithmName.SHA256));

        Assert.True(Updates.Signed(sums, Sign(key, sums) + "\r\n", pub));
        var tampered = (byte[])sums.Clone(); tampered[0] = (byte)'b';
        Assert.False(Updates.Signed(tampered, Sign(key, sums), pub));
        Assert.False(Updates.Signed(sums, Sign(other, sums), pub));
        Assert.False(Updates.Signed(sums, "not base64!", pub));
        Assert.False(Updates.Signed(sums, "", pub));
        Assert.False(Updates.Signed(sums, Sign(key, sums), ""));              // no key in the build: nothing passes
        using var p384 = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP384);
        Assert.False(Updates.Signed(sums, Sign(p384, sums), Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo())));
    }

    /// The build carries the real release key: a P-256 public key with the published fingerprint, and nothing signed by any
    /// other key, or not signed at all, passes the default check the installed app uses.
    [Fact]
    public void Build_embeds_the_release_key()
    {
        var spki = Convert.FromBase64String(Updates.SigningKey);
        using var k = System.Security.Cryptography.ECDsa.Create();
        k.ImportSubjectPublicKeyInfo(spki, out var read);
        Assert.Equal(spki.Length, read);
        Assert.Equal(256, k.KeySize);
        Assert.Equal("06e011910b964c73292fc959deb6722fa6cc10b8b05c0c57a277deda7ab43171", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(spki)));

        using var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var sums = System.Text.Encoding.UTF8.GetBytes($"{new string('a', 64)}  PCControlCenter-Setup-1.0.1.exe\n");
        Assert.False(Updates.Signed(sums, Convert.ToBase64String(other.SignData(sums, System.Security.Cryptography.HashAlgorithmName.SHA256))));
        Assert.False(Updates.Signed(sums, ""));
        Assert.False(Updates.Allowed(null)); // a release without SHA256SUMS.txt.sig: Install refuses it
    }

    [Fact]
    public void Auto_update_quiet_hours_handle_normal_and_overnight_windows()
    {
        Assert.True(Updates.InQuietHours(3, 2, 6));
        Assert.False(Updates.InQuietHours(6, 2, 6));
        Assert.False(Updates.InQuietHours(1, 2, 6));
        // Overnight wrap: 23:00 -> 06:00
        Assert.True(Updates.InQuietHours(23, 23, 6));
        Assert.True(Updates.InQuietHours(2, 23, 6));
        Assert.False(Updates.InQuietHours(12, 23, 6));
        // Equal start/end means all day
        Assert.True(Updates.InQuietHours(14, 4, 4));
    }

    /// On for whoever never chose, at any hour; a choice already saved stays; Away's own pause does not count as a pause.
    [Fact]
    public void Auto_update_is_on_by_default_and_keeps_a_saved_choice()
    {
        var dir = Directory.CreateTempSubdirectory();
        var db = new Db(Path.Combine(dir.FullName, "u.db"));
        Updates Make() => new(new Pcc.Options("service", dir.FullName, 0, ""), new Events(db, new Hub()), Microsoft.Extensions.Logging.Abstractions.NullLogger<Updates>.Instance, db);
        Assert.True(Make().GetAutoConfig() is { Enabled: true, IdleOnly: true, QuietHoursEnabled: false });
        Make().SetAutoConfig(new(Enabled: false));
        Assert.False(Make().GetAutoConfig().Enabled);
        db.Set("auto_update_config", "{broken");
        Assert.False(Make().GetAutoConfig().Enabled);

        Assert.False(Pcc.Power.Away.Active(db));
        db.Set("away", System.Text.Json.JsonSerializer.Serialize(new Pcc.Power.Away.State("guid", 1, 1), Hub.Json));
        Assert.True(Pcc.Power.Away.Active(db));
    }

    [Fact]
    public void Auto_update_defer_rules_enforce_safety_and_cooldown()
    {
        var baseCfg = new Updates.AutoUpdateConfig(Enabled: true, IdleOnly: true, IdleMinutes: 10, QuietHoursEnabled: true, QuietStartHour: 2, QuietEndHour: 6, CooldownMinutes: 360);
        var night = new DateTime(2026, 12, 21, 3, 0, 0, DateTimeKind.Local);
        var baseCtx = new Updates.AutoUpdateContext(
            IsService: true,
            HasNewer: true,
            Installing: false,
            HasValidAssets: true,
            HasSigningKey: true,
            Paused: false,
            RunningJobs: 0,
            ActiveStream: false,
            FullscreenApp: false,
            IdleSeconds: 900,
            LocalNow: night,
            LastFailureAtMs: null);

        Assert.Null(Updates.DeferReason(baseCfg, baseCtx));
        Assert.Equal("disabled", Updates.DeferReason(baseCfg with { Enabled = false }, baseCtx));
        Assert.Equal("not_service", Updates.DeferReason(baseCfg, baseCtx with { IsService = false }));
        Assert.Equal("already_installing", Updates.DeferReason(baseCfg, baseCtx with { Installing = true }));
        Assert.Equal("up_to_date", Updates.DeferReason(baseCfg, baseCtx with { HasNewer = false }));
        Assert.Equal("missing_signing_key", Updates.DeferReason(baseCfg, baseCtx with { HasSigningKey = false }));
        Assert.Equal("invalid_assets", Updates.DeferReason(baseCfg, baseCtx with { HasValidAssets = false }));
        Assert.Equal("paused", Updates.DeferReason(baseCfg, baseCtx with { Paused = true }));
        Assert.Equal("outside_quiet_hours", Updates.DeferReason(baseCfg, baseCtx with { LocalNow = new DateTime(2026, 12, 21, 14, 0, 0, DateTimeKind.Local) }));
        Assert.Equal("jobs_running", Updates.DeferReason(baseCfg, baseCtx with { RunningJobs = 1 }));
        Assert.Equal("in_use_from_another_device", Updates.DeferReason(baseCfg, baseCtx with { ActiveStream = true }));
        Assert.Equal("fullscreen_app", Updates.DeferReason(baseCfg, baseCtx with { FullscreenApp = true }));
        Assert.Equal("not_idle", Updates.DeferReason(baseCfg, baseCtx with { IdleSeconds = 120 }));
        Assert.Equal("not_idle", Updates.DeferReason(baseCfg, baseCtx with { IdleSeconds = null }));

        var recentFail = new DateTimeOffset(night.ToUniversalTime().AddMinutes(-30)).ToUnixTimeMilliseconds();
        Assert.Equal("cooldown", Updates.DeferReason(baseCfg, baseCtx with { LastFailureAtMs = recentFail }));
        var oldFail = new DateTimeOffset(night.ToUniversalTime().AddHours(-12)).ToUnixTimeMilliseconds();
        Assert.Null(Updates.DeferReason(baseCfg, baseCtx with { LastFailureAtMs = oldFail }));
        // Future LastFailureAtMs (backward clock jump) must not permanently freeze auto-update
        var futureFail = new DateTimeOffset(night.ToUniversalTime().AddHours(2)).ToUnixTimeMilliseconds();
        Assert.Null(Updates.DeferReason(baseCfg, baseCtx with { LastFailureAtMs = futureFail }));
        Assert.Null(Updates.DeferReason(baseCfg, baseCtx with { Rollbacks = 2 }));
        Assert.Equal("keeps_failing", Updates.DeferReason(baseCfg, baseCtx with { Rollbacks = 3 }));

        // Normalization clamps out-of-range settings
        var norm = Updates.NormalizeAutoConfig(new Updates.AutoUpdateConfig(true, true, 0, true, 99, -1, 1));
        Assert.Equal(1, norm.IdleMinutes);
        Assert.Equal(23, norm.QuietStartHour);
        Assert.Equal(0, norm.QuietEndHour);
        Assert.Equal(15, norm.CooldownMinutes);
    }
}
