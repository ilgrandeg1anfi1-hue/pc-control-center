using Pcc.Auth;
using Pcc.Core;

public class AuthTests
{
    [Fact]
    public void Password_hash_roundtrip()
    {
        var h = Passwords.Hash("correct horse battery", 1000);
        Assert.True(Passwords.Verify("correct horse battery", h));
        Assert.False(Passwords.Verify("correct horse batterz", h));
        Assert.False(Passwords.Verify("x", null));
        Assert.False(Passwords.Verify("x", "garbage"));
        Assert.NotEqual(h, Passwords.Hash("correct horse battery", 1000)); // salted
    }

    [Fact]
    public void Password_policy()
    {
        Assert.NotNull(Passwords.Problem("short"));
        Assert.NotNull(Passwords.Problem(null));
        Assert.Null(Passwords.Problem("abcdefghij"));
    }

    [Fact]
    public void Limiter_locks_per_ip_with_backoff_and_resets_on_success()
    {
        var now = new DateTime(2026, 1, 1);
        var l = new LoginLimiter(() => now);
        for (var i = 0; i < LoginLimiter.FreePerIp; i++) { Assert.Equal(0, l.RetryAfter("a")); l.Fail("a"); }
        Assert.Equal(0, l.RetryAfter("a"));
        Assert.True(l.Fail("a"));                 // 6th failure locks
        Assert.Equal(30, l.RetryAfter("a"));
        Assert.Equal(0, l.RetryAfter("b"));       // other IPs unaffected
        now = now.AddSeconds(31);
        l.Fail("a");                              // 7th: doubles
        Assert.Equal(60, l.RetryAfter("a"));
        l.Success("a");
        Assert.Equal(0, l.RetryAfter("a"));
    }

    [Fact]
    public void Limiter_forgets_addresses_idle_for_a_day()
    {
        var now = new DateTime(2026, 1, 1);
        var l = new LoginLimiter(() => now);
        for (var i = 0; i <= LoginLimiter.FreePerIp; i++) l.Fail("a"); // locked
        now = now.AddDays(2);
        Assert.False(l.Fail("a"));                // counted from 1 again, not an instant longer lockout
        Assert.Equal(0, l.RetryAfter("a"));
    }

    [Fact]
    public void Limiter_global_lock_against_rotating_ips()
    {
        var now = new DateTime(2026, 1, 1);
        var l = new LoginLimiter(() => now);
        for (var i = 0; i < LoginLimiter.GlobalMax; i++) l.Fail("ip" + i);
        Assert.True(l.RetryAfter("fresh") > 0);
        now = now.AddMinutes(6);
        Assert.Equal(0, l.RetryAfter("fresh"));
    }

    /// Another device failing on purpose locks out the untrusted world, never a device that signed in recently; that device still has its own
    /// lock, and its own failures do not feed the global one.
    [Fact]
    public void Limiter_global_lock_spares_trusted_devices()
    {
        var now = new DateTime(2026, 1, 1);
        var l = new LoginLimiter(() => now);
        for (var i = 0; i < LoginLimiter.GlobalMax; i++) l.Fail("attacker" + i);
        Assert.True(l.RetryAfter("fresh") > 0);
        Assert.Equal(0, l.RetryAfter("owner-phone", trusted: true));
        for (var i = 0; i < LoginLimiter.FreePerIp; i++) Assert.False(l.Fail("owner-phone", trusted: true));
        Assert.True(l.Fail("owner-phone", trusted: true));          // its own exponential lock still applies
        Assert.Equal(30, l.RetryAfter("owner-phone", trusted: true));

        now = now.AddMinutes(11);
        var fresh = new LoginLimiter(() => now);
        for (var i = 0; i < LoginLimiter.GlobalMax * 2; i++) fresh.Fail("phone" + (i % 3), trusted: true);
        Assert.Equal(0, fresh.RetryAfter("someone-else"));            // trusted failures are not counted globally
    }

    [Fact]
    public void Sessions_expire_on_idle_and_absolute_and_confirm_window()
    {
        var dir = Directory.CreateTempSubdirectory();
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var db = new Db(Path.Combine(dir.FullName, "t.db"));
        var s = new Sessions(db, () => now);
        var tok = s.Create("1.2.3.4", "ua");
        var sess = s.Validate(tok)!;
        Assert.NotNull(sess);
        Assert.Null(s.Validate(tok + "x"));
        Assert.False(s.IsConfirmed(sess));
        s.Confirm(sess.Hash);
        Assert.True(s.IsConfirmed(s.Validate(tok)!));
        now = now.AddMinutes(6);
        Assert.False(s.IsConfirmed(s.Validate(tok)!));

        // keep active every 20 min up to the absolute limit
        for (var i = 0; i < 40; i++) { now = now.AddMinutes(20); if (s.Validate(tok) is null) break; }
        Assert.Null(s.Validate(tok));

        var tok2 = s.Create("ip", null);
        now = now.AddMinutes(31);
        Assert.Null(s.Validate(tok2)); // idle
    }

    [Fact]
    public void An_open_stream_keeps_its_session_alive_until_the_absolute_limit()
    {
        // the remote desktop sends no HTTP request: its session expired after 30 min and the stream was closed mid-use
        var dir = Directory.CreateTempSubdirectory();
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var s = new Sessions(new Db(Path.Combine(dir.FullName, "t.db")), () => now);
        var streaming = s.Create("phone", null);
        var idle = s.Create("laptop", null);
        string[] open = [Passwords.Sha256(streaming)];
        for (var i = 0; i < 6; i++) { now = now.AddMinutes(10); s.Purge(open); } // Housekeeping runs every 30 s; 10 min steps are enough here
        Assert.NotNull(s.Validate(streaming));
        Assert.Null(s.Validate(idle));
        for (var i = 0; i < 80; i++) { now = now.AddMinutes(10); s.Purge(open); }
        Assert.Null(s.Validate(streaming)); // 12 h: the absolute limit still ends it
    }

    [Fact]
    public void Setup_code_check_is_normalised_and_single_use()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var code = Codes.Ensure(dir);
        Assert.Equal(code, Codes.Ensure(dir));
        Assert.True(Codes.Check(dir, code.ToLowerInvariant()[..4] + "-" + code[4..]));
        Assert.False(Codes.Check(dir, "WRONG123"));
        Codes.Clear(dir);
        Assert.False(Codes.Check(dir, code));
    }

    /// The PC lost power while the file was written: an empty code must not open the setup, and a new one replaces it.
    [Fact]
    public void An_empty_setup_code_file_never_matches_and_is_replaced()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, "setup-code.txt"), "");
        Assert.False(Codes.Check(dir, ""));
        Assert.False(Codes.Check(dir, "-"));
        var code = Codes.Ensure(dir);
        Assert.NotEmpty(code);
        Assert.True(Codes.Check(dir, code));
    }

    [Fact]
    public void Totp_matches_rfc6238_vectors()
    {
        var secret = System.Text.Encoding.ASCII.GetBytes("12345678901234567890");
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", Totp.Base32(secret));
        Assert.Equal("287082", Totp.Code(secret, 59 / 30));
        Assert.Equal("081804", Totp.Code(secret, 1111111109 / 30));
        Assert.Equal(37037036, Totp.Match(secret, "081 804", 37037037)); // one step of drift accepted
        Assert.Null(Totp.Match(secret, "081804", 37037040));
        Assert.Null(Totp.Match(secret, "abcdef", 37037036));
    }

    /// A secret saved by an old version can be read by every program of the PC (machine scope): the first good code saves it again for the service only.
    [Fact]
    public void An_old_totp_secret_is_saved_again_for_this_account_only()
    {
        var db = new Db(Path.Combine(Directory.CreateTempSubdirectory().FullName, "t.db"));
        var secret = Totp.NewSecret();
        var old = Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(secret, null, System.Security.Cryptography.DataProtectionScope.LocalMachine));
        db.Set("totp_secret", old);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        Assert.True(new Totp(db).Verify(Totp.Code(secret, now), out _));
        var saved = db.Get("totp_secret");
        Assert.NotEqual(old, saved);
        Assert.True(new Totp(db).Verify(Totp.Code(secret, now + 1), out _));
        Assert.Equal(saved, db.Get("totp_secret")); // once
    }

    /// Windows' key for the secret is gone (data brought from another PC, Windows reinstalled): the recovery codes are there for this.
    [Fact]
    public void Recovery_codes_work_when_the_secret_cannot_be_read()
    {
        var db = new Db(Path.Combine(Directory.CreateTempSubdirectory().FullName, "t.db"));
        var totp = new Totp(db);
        var recovery = totp.Enable(Totp.NewSecret());
        foreach (var unreadable in new[] { Convert.ToBase64String(new byte[100]), "not base64!" })
        {
            db.Set("totp_secret", unreadable);
            Assert.False(totp.Verify("123456", out _));
            Assert.True(totp.Verify(recovery[totp.RecoveryLeft - 1], out var used) && used);
        }
        Assert.Equal(6, totp.RecoveryLeft);
    }

    [Fact]
    public void Totp_codes_and_recovery_codes_work_once()
    {
        var dir = Directory.CreateTempSubdirectory();
        var totp = new Totp(new Db(Path.Combine(dir.FullName, "t.db")));
        Assert.False(totp.Enabled);
        var secret = Totp.NewSecret();
        var recovery = totp.Enable(secret);
        Assert.True(totp.Enabled);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
        // enabling marks the current step as used, so the next one is the first valid code
        Assert.False(totp.Verify(Totp.Code(secret, now), out _));
        Assert.True(totp.Verify(Totp.Code(secret, now + 1), out var r1) && !r1);
        Assert.False(totp.Verify(Totp.Code(secret, now + 1), out _));
        Assert.True(totp.Verify(recovery[0].ToLowerInvariant(), out var r2) && r2);
        Assert.False(totp.Verify(recovery[0], out _));
        Assert.Equal(7, totp.RecoveryLeft);
        totp.Disable();
        Assert.False(totp.Enabled);
        Assert.False(totp.Verify(recovery[1], out _));
    }
}
