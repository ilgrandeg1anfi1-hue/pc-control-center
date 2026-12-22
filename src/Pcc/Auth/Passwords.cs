using System.Security.Cryptography;

namespace Pcc.Auth;

/// PBKDF2-SHA256 (OWASP 2023: 600k iterations). Stored as "pbkdf2$iter$salt$hash" (base64).
public static class Passwords
{
    public const int MinLength = 10;
    const int Iterations = 600_000;

    public static string Hash(string password, int iterations = Iterations)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string? stored)
    {
        var p = stored?.Split('$');
        if (p is not { Length: 4 } || p[0] != "pbkdf2" || !int.TryParse(p[1], out var iter) || iter is < 1 or > 10_000_000) return false;
        try
        {
            var salt = Convert.FromBase64String(p[2]);
            var expected = Convert.FromBase64String(p[3]);
            if (salt.Length == 0 || expected.Length == 0) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }

    public static string? Problem(string? password) =>
        string.IsNullOrEmpty(password) || password.Length < MinLength ? $"The password must be at least {MinLength} characters" :
        password.Length > 256 ? "Password is too long" : null;

    /// Unambiguous one-time code shown on the PC (no 0/O/1/I/L).
    public static string NewCode(int length = 8)
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        return new string(RandomNumberGenerator.GetItems<char>(alphabet, length));
    }

    public static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)));
}
