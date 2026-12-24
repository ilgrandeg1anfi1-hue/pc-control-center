using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pcc.Core;

namespace Pcc.Auth;

/// Optional second factor: TOTP (RFC 6238, SHA-1, 6 digits, 30 s) with one-time recovery codes.
/// The secret is stored encrypted with DPAPI (machine scope); recovery codes only as hashes.
public sealed class Totp(Db db)
{
    public bool Enabled => db.Get("totp_secret") is not null;

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);

    public static string Uri(byte[] secret, string account) =>
        $"otpauth://totp/PC%20Control%20Center:{System.Uri.EscapeDataString(account)}?secret={Base32(secret)}&issuer=PC%20Control%20Center";

    public static string Code(byte[] secret, long step)
    {
        var msg = new byte[8];
        for (var i = 7; i >= 0; i--) { msg[i] = (byte)step; step >>= 8; }
        var h = HMACSHA1.HashData(secret, msg);
        var o = h[^1] & 0xf;
        var bin = (h[o] & 0x7f) << 24 | h[o + 1] << 16 | h[o + 2] << 8 | h[o + 3];
        return (bin % 1_000_000).ToString("D6");
    }

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;

    /// Accepts the current step ±1 (clock drift); returns the matching step, or null.
    public static long? Match(byte[] secret, string? code, long now)
    {
        code = code?.Replace(" ", "");
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit)) return null;
        for (var d = -1; d <= 1; d++)
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, now + d)), Encoding.ASCII.GetBytes(code))) return now + d;
        return null;
    }

    /// Checks a TOTP code (each code works once) or a recovery code (removed when used).
    public bool Verify(string? code, out bool usedRecovery)
    {
        usedRecovery = false;
        if (db.Get("totp_secret") is not { } stored || string.IsNullOrWhiteSpace(code)) return false;
        lock (this)
        {
            byte[]? secret = null;
            var legacy = false;
            try { secret = Unprotect(stored, out legacy); }
            catch (Exception e) when (e is CryptographicException or FormatException) { } // the data came from another PC, or Windows was reinstalled: only the recovery codes are left
            if (secret is not null && Match(secret, code, Now) is { } s)
            {
                if (long.TryParse(db.Get("totp_last"), out var last) && s <= last) return false; // replay
                db.Set("totp_last", s.ToString());
                if (legacy) db.Set("totp_secret", Protect(secret)); // any program of the PC could read the old one
                return true;
            }
            var hashes = Recovery();
            var h = Passwords.Sha256(NormalizeRecovery(code));
            if (!hashes.Remove(h)) return false;
            db.Set("totp_recovery", JsonSerializer.Serialize(hashes));
            usedRecovery = true;
            return true;
        }
    }

    public int RecoveryLeft => Recovery().Count;
    List<string> Recovery()
    {
        if (db.Get("totp_recovery") is not { } j) return [];
        try { return JsonSerializer.Deserialize<List<string>>(j) ?? []; }
        catch (JsonException) { return []; }
    }

    /// Stores the secret and returns fresh recovery codes (shown once).
    public string[] Enable(byte[] secret, long? usedStep = null)
    {
        var codes = Enumerable.Range(0, 8).Select(_ => Passwords.NewCode(10)).ToArray();
        db.Set("totp_secret", Protect(secret));
        db.Set("totp_last", (usedStep ?? Now).ToString());
        db.Set("totp_recovery", JsonSerializer.Serialize(codes.Select(c => Passwords.Sha256(c)).ToList()));
        return codes.Select(c => $"{c[..5]}-{c[5..]}").ToArray();
    }

    public void Disable()
    {
        foreach (var k in new[] { "totp_secret", "totp_last", "totp_recovery" }) db.Set(k, null);
    }

    static string NormalizeRecovery(string code) => code.Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");

    static string Protect(byte[] secret) => Convert.ToBase64String(ProtectedData.Protect(secret, null, DataProtectionScope.CurrentUser));
    static byte[] Unprotect(string stored, out bool legacy)
    {
        var raw = Convert.FromBase64String(stored);
        // the blob itself says which scope it has and Unprotect ignores the one asked for: dwFlags, 4 bytes after version, provider, key version and key
        legacy = raw.Length > 44 && (BitConverter.ToInt32(raw, 40) & 4) != 0;
        return ProtectedData.Unprotect(raw, null, DataProtectionScope.CurrentUser);
    }

    public static string Base32(byte[] data)
    {
        const string a = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = buffer << 8 | b; bits += 8;
            while (bits >= 5) { sb.Append(a[buffer >> (bits - 5) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(a[buffer << (5 - bits) & 31]);
        return sb.ToString();
    }
}
