using System.Security.Cryptography;
using Pcc.Core;

namespace Pcc.Auth;

/// The key an iPhone shortcut sends with what is shared from another app (Safari gives web apps no place in the share sheet). One per Tailscale device,
/// good only from that device and only for Route: files into the folder chosen in the Share page without replacing any, text onto the clipboard.
public sealed class ShareKeys(Db db)
{
    public const string Route = "/api/u/files/share";
    const string Prefix = "pcc_sh_";
    public record Info(string Id, string Node, string? Name, long Created, long LastUsed);

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// Who a request made with the key of this device counts as, among the open connections.
    public static string Owner(string node) => "share:" + node;

    /// The key a request carries, null when there is none: in the address, so that a shortcut has one thing only to be given, or in the
    /// Authorization header, as the first shortcuts had it.
    public static string? From(HttpRequest r)
    {
        var header = r.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer " + Prefix, StringComparison.OrdinalIgnoreCase)) return header["Bearer ".Length..].Trim();
        return r.Path == Route && r.Query["key"].ToString() is var key && key.StartsWith(Prefix, StringComparison.Ordinal) ? key : null;
    }

    /// It takes the place of the device's old one.
    public string Create(string node, string? name)
    {
        var key = Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        db.Exec("insert or replace into share_keys(node,hash,name,created,last_used) values($n,$h,$name,$t,$t)",
            ("$n", node), ("$h", Passwords.Sha256(key)), ("$name", name), ("$t", Now));
        return key;
    }

    public bool Check(string key, string node) =>
        db.Exec("update share_keys set last_used=$t where node=$n and hash=$h", ("$t", Now), ("$n", node), ("$h", Passwords.Sha256(key))) == 1;

    public List<Info> List() => db.Query("select substr(hash,1,12),node,name,created,last_used from share_keys order by last_used desc",
        r => new Info(r.GetString(0).ToLowerInvariant(), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt64(3), r.GetInt64(4)));

    /// Forgets the keys of those devices; returns the devices.
    public List<string> Drop(Func<string, bool> node)
    {
        var gone = List().Select(k => k.Node).Where(node).ToList();
        foreach (var n in gone) db.Exec("delete from share_keys where node=$n", ("$n", n));
        return gone;
    }
}
