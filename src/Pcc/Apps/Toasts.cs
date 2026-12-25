using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace Pcc.Apps;

/// Recent Windows notifications (WhatsApp, Discord, …), read-only from the user's notification store: the Action Center's own list.
/// Each one is attributed by the identity Windows keeps for it, the AppUserModelID (AUMID) of the handler that posted it, never by
/// its text: Windows' own name for that AUMID, or, for a browser, the site on the toast's attribution line.
/// shortcut: reads wpndatabase.db directly (UserNotificationListener needs package identity this app does not have); upgrade if the schema changes.
public static class Toasts
{
    /// `Site`: the web page that sent it through a browser. `Icon`: the app has an icon in the Start menu (served by /api/u/apps/icon?id=Aumid).
    public sealed record Toast(long Id, string App, string Aumid, string? Site, string? Title, string? Body, long Ts, bool Icon);

    static string DbPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");

    public static object Read(string? app)
    {
        var path = DbPath;
        if (!File.Exists(path)) return new { available = false, reason = "missing", items = Array.Empty<Toast>() };
        try { return new { available = true, reason = (string?)null, items = Query(path, app, Name, Own) }; }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { return new { available = false, reason = e.Message, items = Array.Empty<Toast>() }; }
    }

    /// The newest toasts, attributed, without the helper's own tray balloons and without repeats; only `app`'s when given.
    /// `name` resolves an AUMID to the app's display name (Windows' registry and Start menu in production, a table in tests).
    internal static List<Toast> Query(string path, string? app, Func<string, (string Name, bool Icon)> name, Func<string, bool> own)
    {
        var raw = new List<(long Id, string Aumid, string Payload, long Arrival)>();
        // Pooling=False: a pooled connection would keep Windows' notification database open for the life of the helper.
        // Read raw rows first and close wpndatabase.db immediately before invoking ShellImage.Name (which can take seconds).
        using (var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False;Default Timeout=2"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT n.Id, h.PrimaryId, n.Payload, n.ArrivalTime FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId WHERE n.Type = 'toast' ORDER BY n.ArrivalTime DESC LIMIT 300";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(1) || r.IsDBNull(2)) continue;
                var aumid = r.GetString(1);
                if (own(aumid)) continue; // the tray's own balloons: already in the list as PC Control Center's events
                var payload = r.GetValue(2) switch { byte[] b => Encoding.UTF8.GetString(b), string s => s, _ => "" };
                var arrival = r.IsDBNull(3) ? 0L : r.GetInt64(3);
                raw.Add((r.GetInt64(0), aumid, payload, arrival));
            }
        }
        var items = new List<Toast>();
        foreach (var (id, aumid, payload, arrival) in raw)
        {
            if (items.Count >= 30) break;
            if (Parse(payload) is not { } p) continue;
            var (display, icon) = name(aumid);
            var (who, site) = Attribute(aumid, display, p.Attribution);
            if (app is not null && !Matches(who, app)) continue;
            long ts = 0;
            try { if (arrival > 0) ts = new DateTimeOffset(DateTime.FromFileTimeUtc(arrival)).ToUnixTimeMilliseconds(); } catch { }
            var t = new Toast(id, who, aumid, site, p.Title, p.Body, ts, icon && site is null);
            // the same message twice: an app and its web version both open, or an app that posts it again
            if (items.Any(k => k.App == t.App && k.Title == t.Title && k.Body == t.Body && k.Ts - t.Ts < 120_000)) continue;
            items.Add(t);
        }
        return items;
    }

    internal sealed record Content(string Title, string? Body, string? Attribution);

    /// Title, body and attribution line of a toast's XML. Only the first binding: legacy toasts repeat the same text in a second one.
    internal static Content? Parse(string payload)
    {
        XElement root;
        try { root = XDocument.Parse(payload).Root!; } catch { return null; }
        var binding = root.Descendants("binding").FirstOrDefault() ?? root;
        string? attribution = null;
        var texts = new List<string>();
        foreach (var t in binding.Descendants("text"))
        {
            var v = t.Value.Trim();
            if (v.Length == 0) continue;
            if ((string?)t.Attribute("placement") == "attribution") attribution ??= v;
            else texts.Add(v);
        }
        if (texts.Count == 0) return null;
        return new Content(texts[0], texts.Count > 1 ? string.Join("\n", texts.Skip(1)) : null, attribution);
    }

    // AUMIDs these apps give themselves (Store package family names, or the ID an Electron app sets), so they keep one
    // name whatever their shortcut or package is called; any other app takes the name Windows shows for it
    static readonly (string App, string[] Prefixes)[] Known =
    [
        ("WhatsApp", ["5319275A.WhatsAppDesktop_"]),
        ("Discord", ["com.squirrel.Discord.Discord", "com.squirrel.DiscordPTB.DiscordPTB", "com.squirrel.DiscordCanary.DiscordCanary"]),
        ("Teams", ["MSTeams_", "com.squirrel.Teams.Teams"]),
        ("Telegram", ["TelegramMessengerLLP.TelegramDesktop_", "Telegram.TelegramDesktop"]),
        ("Slack", ["com.squirrel.slack.slack", "91750D7E.Slack_"]),
        ("Signal", ["org.whispersystems.signal-desktop"]),
    ];

    // web apps whose notifications come through a browser: the browser is only the carrier
    static readonly (string App, string Host)[] Sites =
    [
        ("WhatsApp", "web.whatsapp.com"), ("Discord", "discord.com"), ("Telegram", "web.telegram.org"), ("Teams", "teams.microsoft.com"),
        ("Teams", "teams.live.com"), ("Teams", "teams.cloud.microsoft"), ("Slack", "app.slack.com"), ("Messenger", "messenger.com"),
        ("Instagram", "instagram.com"), ("Signal", "signal.org"), ("Gmail", "mail.google.com"), ("Outlook", "outlook.live.com"), ("Outlook", "outlook.office.com"),
    ];

    static readonly Regex Browsers = new(@"^(Google Chrome|Chrome|Chromium|Microsoft Edge|Edge|Firefox|Mozilla Firefox|Brave|Opera|Opera GX|Vivaldi|Arc|Zen|LibreWolf|Waterfox)\b", RegexOptions.IgnoreCase);
    static readonly Regex Host = new(@"(?<![\w.-])((?:[a-z0-9-]+\.)+[a-z]{2,})(?![\w-])", RegexOptions.IgnoreCase);

    /// The app a toast is from, and the site when a browser carried it. `display`: Windows' name for the AUMID.
    internal static (string App, string? Site) Attribute(string aumid, string display, string? attribution)
    {
        foreach (var (app, prefixes) in Known)
            if (prefixes.Any(p => aumid.StartsWith(p, StringComparison.OrdinalIgnoreCase))) return (app, null);
        var browser = Browsers.IsMatch(display) || IsBrowserAumid(aumid);
        if (browser && attribution is not null && Host.Match(attribution) is { Success: true } m)
        {
            var host = m.Groups[1].Value.ToLowerInvariant();
            if (host.StartsWith("www.")) host = host[4..];
            var known = Sites.FirstOrDefault(s => host == s.Host || host.EndsWith("." + s.Host)).App;
            return (known ?? host, host);
        }
        return (display, null);
    }

    // a browser's own AUMID ("Chrome", "Chrome.ABC123", "MSEdge", "Brave"); "Chrome._crx_<id>" is an installed web app with its own name
    static bool IsBrowserAumid(string aumid) =>
        !aumid.Contains("._crx_", StringComparison.OrdinalIgnoreCase)
        && Regex.IsMatch(aumid, @"^(Chrome|MSEdge|Brave|Chromium|Vivaldi|Opera)(\.[A-Z0-9]+)?$", RegexOptions.IgnoreCase);

    /// `app` as the "Now" screen names it (Discord, WhatsApp, Teams): the same app, as a whole word ("Teams" is "Microsoft Teams").
    internal static bool Matches(string who, string app) =>
        who.Equals(app, StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(who, $@"(?<![\w]){Regex.Escape(app)}(?![\w])", RegexOptions.IgnoreCase);

    // ---- AUMID → name, the way Windows itself resolves it ----

    static readonly Dictionary<string, (string Name, bool Icon)> Names = new(StringComparer.OrdinalIgnoreCase);

    internal static (string, bool) Name(string aumid)
    {
        lock (Names) if (Names.TryGetValue(aumid, out var hit)) return hit;
        // the Start menu entry: Store apps and desktop apps whose shortcut carries the AUMID (also its icon)
        var shell = ShellImage.Name("shell:AppsFolder\\" + aumid);
        var name = Registered(aumid) ?? shell ?? Packaged(aumid) ?? Fallback(aumid);
        var r = (name, shell is not null);
        lock (Names) { if (Names.Count > 500) Names.Clear(); Names[aumid] = r; }
        return r;
    }

    /// Desktop apps that send toasts without a Start menu entry register a DisplayName under Classes\AppUserModelId; the tray's
    /// balloons get a "NotifyIconGeneratedAumid_…" registered there with the program's file name.
    static string? Registered(string aumid)
    {
        if (aumid.Contains('\\')) return null;
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var k = hive.OpenSubKey(@"Software\Classes\AppUserModelId\" + aumid);
            if (k?.GetValue("DisplayName") is not string v || v.Length == 0) continue;
            if (!v.StartsWith('@')) return v;
            var sb = new StringBuilder(512); // "@dll,-id" or "@{package?ms-resource://…}": Windows' own string resources
            if (SHLoadIndirectString(v, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0) return sb.ToString();
        }
        return null;
    }

    static string? Packaged(string aumid)
    {
        var bang = aumid.IndexOf('!');
        if (bang <= 0 || !aumid[..bang].Contains('_')) return null;
        try { return new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", aumid[..bang]).FirstOrDefault()?.DisplayName; }
        catch { return null; }
    }

    /// No name anywhere: "Publisher.App_hash!Entry" → "App", "Vendor.Product" → "Product"; Windows' own handlers → "Windows".
    internal static string Fallback(string aumid)
    {
        if (aumid.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase) || aumid.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase)
            || aumid.StartsWith("NotifyIconGeneratedAumid_", StringComparison.OrdinalIgnoreCase)) return "Windows";
        var s = aumid.Split('!')[0].Split('_')[0].TrimEnd('.');
        s = s.Contains('.') ? s[(s.LastIndexOf('.') + 1)..] : s;
        return s.Length > 0 ? s : aumid;
    }

    /// The helper's own tray balloons: Windows names their generated AUMID after this program's file.
    static bool Own(string aumid) =>
        aumid.StartsWith("NotifyIconGeneratedAumid_", StringComparison.OrdinalIgnoreCase)
        && string.Equals(Registered(aumid), Path.GetFileNameWithoutExtension(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string source, StringBuilder buf, int size, IntPtr reserved);
}
