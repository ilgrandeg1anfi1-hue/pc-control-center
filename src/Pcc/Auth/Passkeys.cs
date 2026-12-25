using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pcc.Core;

namespace Pcc.Auth;

/// Face ID, a fingerprint or Windows Hello in place of the password (WebAuthn). The private key stays in the device, or in the account that keeps its
/// passwords; the PC has the public half. A key works only from the Tailscale device that added it, also when Apple or Google copy it to the owner's
/// other devices: each of those enters the password once, and one disconnected in Settings cannot come back without it.
public sealed class Passkeys(Db db, Func<DateTime>? clock = null)
{
    /// The browser's answer, in base64url. Signature: when a key is used; Key (SubjectPublicKeyInfo) and Alg: when it is added.
    public record Reply(string? Id, string? ClientData, string? AuthData, string? Signature = null, string? Key = null, int Alg = 0, bool Remember = false);
    public record Info(string Id, string Node, string? Name, long Created, long LastUsed);

    readonly Func<DateTime> _now = clock ?? (() => DateTime.UtcNow);
    readonly ConcurrentDictionary<string, (string Challenge, DateTime Until)> _asked = new();
    long Now => new DateTimeOffset(_now()).ToUnixTimeSeconds();

    /// A new question for `who` (a device, or a session adding a key): it takes the place of the one before and is good for one answer.
    public string Ask(string who)
    {
        var challenge = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        _asked[who] = (challenge, _now().AddMinutes(5));
        return challenge;
    }
    string? Asked(string who) => _asked.TryRemove(who, out var a) && a.Until > _now() ? a.Challenge : null;

    public bool Any(string rp) => db.Scalar("select 1 from passkeys where rp=$rp limit 1", ("$rp", rp)) is not null;

    /// The keys this device can use at this address (`rp`: the name the page was opened with; a key belongs to one).
    public List<string> For(string? node, string rp) => node is null ? [] :
        db.Query("select id from passkeys where node=$n and rp=$rp", r => r.GetString(0), ("$n", node), ("$rp", rp));

    public List<Info> List() => db.Query("select id,node,name,created,last_used from passkeys order by last_used desc",
        r => new Info(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt64(3), r.GetInt64(4)));

    /// Forgets the keys of those devices; returns how many.
    public int Drop(Func<string, bool> node) => List().Select(k => k.Node).Distinct().Where(node).Sum(n => db.Exec("delete from passkeys where node=$n", ("$n", n)));

    /// No attestation: the key is the one the page says, and the page had to give the password first (RequireConfirm on the question).
    public bool Add(Reply r, string who, string node, string origin, string rp, string? name)
    {
        if (Asked(who) is not { } challenge || Bytes(r.Id) is not { Length: > 0 and <= 1023 } id || Bytes(r.ClientData) is not { } client
            || Bytes(r.AuthData) is not { } auth || Bytes(r.Key) is not { } key) return false;
        if (!Genuine(client, auth, "webauthn.create", challenge, origin, rp)) return false;
        // after the 37 bytes common to every answer: the authenticator's model (16), the length of the id (2), the id
        if ((auth[32] & 0x40) == 0 || auth.Length < 55 + id.Length || BinaryPrimitives.ReadUInt16BigEndian(auth.AsSpan(53)) != id.Length || !auth.AsSpan(55, id.Length).SequenceEqual(id)) return false;
        try { using var _ = PublicKey(r.Alg, key); }
        catch (CryptographicException) { return false; }
        return db.Exec("insert or ignore into passkeys(id,node,rp,alg,key,count,name,created,last_used) values($id,$n,$rp,$a,$k,$c,$name,$t,$t)", // an id already here stays as it is
            ("$id", Base64Url.EncodeToString(id)), ("$n", node), ("$rp", rp), ("$a", r.Alg), ("$k", Convert.ToBase64String(key)), ("$c", Count(auth)), ("$name", name), ("$t", Now)) == 1;
    }

    /// True when a key of this device signed the question asked to it, after recognizing its owner.
    public bool Check(Reply r, string node, string origin, string rp)
    {
        if (Asked(node) is not { } challenge || Bytes(r.Id) is not { } id || Bytes(r.ClientData) is not { } client || Bytes(r.AuthData) is not { } auth || Bytes(r.Signature) is not { } signature) return false;
        var known = Base64Url.EncodeToString(id);
        var key = db.Query("select alg,key,count from passkeys where id=$id and node=$n and rp=$rp", x => (Alg: x.GetInt32(0), Key: x.GetString(1), Count: x.GetInt64(2)),
            ("$id", known), ("$n", node), ("$rp", rp)).FirstOrDefault();
        if (key.Key is null || !Genuine(client, auth, "webauthn.get", challenge, origin, rp) || !Signed(key.Alg, Convert.FromBase64String(key.Key), auth, client, signature)) return false;
        // keys kept in an account always say 0; any other counts its uses, and one that goes back was copied
        if (Count(auth) is var count && (count != 0 || key.Count != 0) && count <= key.Count) return false;
        db.Exec("update passkeys set count=$c,last_used=$t where id=$id", ("$c", count), ("$t", Now), ("$id", known));
        return true;
    }

    /// The answer is to this question, comes from this page and not from a frame inside another, and the device recognized its owner (a tap alone is not enough).
    internal static bool Genuine(byte[] clientData, byte[] authData, string type, string challenge, string origin, string rp)
    {
        if (authData.Length < 37 || !authData.AsSpan(0, 32).SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes(rp)))) return false;
        if ((authData[32] & 0x05) != 0x05 || (authData[32] & 0x18) == 0x10) return false; // present and recognized; "backed up" makes sense only for a key that can be
        try
        {
            using var doc = JsonDocument.Parse(clientData);
            var c = doc.RootElement;
            return c.GetProperty("type").GetString() == type && c.GetProperty("challenge").GetString() == challenge && c.GetProperty("origin").GetString() == origin
                && !(c.TryGetProperty("crossOrigin", out var cross) && cross.ValueKind != JsonValueKind.False);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return false; }
    }

    internal static bool Signed(int alg, byte[] key, byte[] authData, byte[] clientData, byte[] signature)
    {
        byte[] data = [.. authData, .. SHA256.HashData(clientData)];
        try
        {
            using var k = PublicKey(alg, key);
            return k is ECDsa ec ? ec.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)
                : ((RSA)k).VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException) { return false; }
    }

    /// ES256 (phones, Mac, most of the others) or RS256 (Windows Hello on some PCs): the two the page asks for.
    static AsymmetricAlgorithm PublicKey(int alg, byte[] spki)
    {
        AsymmetricAlgorithm k = alg switch { -7 => ECDsa.Create(), -257 => RSA.Create(), _ => throw new CryptographicException("algorithm") };
        try
        {
            k.ImportSubjectPublicKeyInfo(spki, out var read);
            if (read != spki.Length || (alg == -7 ? k.KeySize != 256 : k.KeySize is < 2048 or > 8192)) throw new CryptographicException("key");
            return k;
        }
        catch (Exception e)
        {
            k.Dispose();
            if (e is NotSupportedException) throw new CryptographicException("key", e); // how Windows refuses a point that is not on the curve
            throw;
        }
    }

    static long Count(byte[] authData) => BinaryPrimitives.ReadUInt32BigEndian(authData.AsSpan(33));

    static byte[]? Bytes(string? s)
    {
        if (s is null || s.Length > 8192) return null;
        try { return Base64Url.DecodeFromChars(s); }
        catch (FormatException) { return null; }
    }
}
