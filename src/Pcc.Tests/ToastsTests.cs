using Microsoft.Data.Sqlite;
using Pcc.Apps;

/// Windows notifications are attributed by the AUMID of the handler that posted them (or the site, through a browser): a
/// notification must never be shown under another app. The database mirrors the columns of Windows' wpndatabase.db.
public class ToastsTests : IDisposable
{
    const string WhatsApp = "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", Discord = "com.squirrel.Discord.Discord",
        Chrome = "Chrome", Edge = "MSEdge", Teams = "MSTeams_8wekyb3d8bbwe!MSTeams", Own = "NotifyIconGeneratedAumid_9657634371602240335",
        Spotify = "Spotify.desktop.client", Pwa = "Chrome._crx_hnpfjngllnobngcgfapefoaidbinmjnm", Lookalike = "com.squirrel.DiscordBotStudio.DiscordBotStudio";

    static readonly Dictionary<string, string> Names = new()
    {
        [WhatsApp] = "WhatsApp", [Discord] = "Discord", [Chrome] = "Google Chrome", [Edge] = "Microsoft Edge", [Teams] = "Microsoft Teams",
        [Own] = "pcc", [Spotify] = "Spotify", [Pwa] = "WhatsApp Web", [Lookalike] = "DiscordBotStudio",
    };

    readonly string _db = Path.Combine(Path.GetTempPath(), $"pcc-toasts-{Guid.NewGuid():N}.db");
    long _t = DateTime.UtcNow.ToFileTimeUtc();
    int _n;

    public ToastsTests()
    {
        using var c = Open();
        Exec(c, """
            CREATE TABLE [NotificationHandler] ([RecordId] INTEGER PRIMARY KEY, [PrimaryId] TEXT NOT NULL COLLATE NOCASE);
            CREATE TABLE [Notification] ([Order] INTEGER NOT NULL PRIMARY KEY, [Id] INTEGER NOT NULL, [HandlerId] INTEGER, [Type] TEXT NOT NULL, [Payload] BLOB, [ArrivalTime] INT64, UNIQUE([Id]) ON CONFLICT REPLACE);
            """);
        var id = 1;
        foreach (var a in Names.Keys) Exec(c, $"INSERT INTO NotificationHandler VALUES ({id++}, '{a}')");
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); try { File.Delete(_db); } catch { } }

    SqliteConnection Open() { var c = new SqliteConnection($"Data Source={_db};Pooling=False"); c.Open(); return c; }
    static void Exec(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }

    /// Adds a toast `secondsAgo` before the test's start; `attribution`: the line a browser puts under a web page's notification.
    void Add(string aumid, string title, string? body, string? attribution = null, int secondsAgo = 0, string type = "toast", bool legacy = false)
    {
        string T(string s) => System.Security.SecurityElement.Escape(s);
        var texts = $"<text>{T(title)}</text>" + (body is null ? "" : $"<text>{T(body)}</text>") + (attribution is null ? "" : $"<text placement=\"attribution\">{T(attribution)}</text>");
        var xml = $"<toast><visual><binding template=\"ToastGeneric\">{texts}</binding>{(legacy ? $"<binding template=\"ToastText02\">{texts}</binding>" : "")}</visual></toast>";
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO Notification VALUES ($o, $id, (SELECT RecordId FROM NotificationHandler WHERE PrimaryId = $a), $type, $p, $ts)";
        _n++;
        cmd.Parameters.AddWithValue("$o", _n); cmd.Parameters.AddWithValue("$id", 1000 + _n); cmd.Parameters.AddWithValue("$a", aumid);
        cmd.Parameters.AddWithValue("$type", type); cmd.Parameters.AddWithValue("$p", System.Text.Encoding.UTF8.GetBytes(xml));
        cmd.Parameters.AddWithValue("$ts", _t - secondsAgo * 10_000_000L);
        cmd.ExecuteNonQuery();
    }

    List<Toasts.Toast> Query(string? app) => Toasts.Query(_db, app, a => (Names.TryGetValue(a, out var n) ? n : Toasts.Fallback(a), true), a => a == Own);

    void Mixed()
    {
        Add(WhatsApp, "Anna", "See you at 8", secondsAgo: 10);
        Add(Discord, "#general", "Marco: ready?", secondsAgo: 20);
        Add(Chrome, "Luca", "Sent a photo", "web.whatsapp.com", secondsAgo: 30);
        Add(Edge, "Server", "@you deploy done", "discord.com", secondsAgo: 40);
        Add(Chrome, "Inbox", "New mail", "mail.google.com", secondsAgo: 50);
        Add(Teams, "Giulia", "Call at 3?", secondsAgo: 60);
        Add(Own, "Remote desktop started", null, secondsAgo: 70);
        Add(Spotify, "Now playing", "Song", secondsAgo: 80);
        Add(Lookalike, "Bot", "Build ok", secondsAgo: 90);
        Add(Pwa, "Sara", "Hi", secondsAgo: 100);
    }

    [Fact]
    public void Discord_shows_only_discords_notifications()
    {
        Mixed();
        var l = Query("Discord");
        Assert.Equal(["Marco: ready?", "@you deploy done"], l.Select(t => t.Body));
        Assert.All(l, t => Assert.Equal("Discord", t.App));
        Assert.Equal("discord.com", l[1].Site); // the browser only carried it
    }

    [Fact]
    public void WhatsApp_shows_only_whatsapps_notifications_from_the_app_the_web_and_its_installed_web_app()
    {
        Mixed();
        var l = Query("WhatsApp");
        Assert.Equal(["Anna", "Luca", "Sara"], l.Select(t => t.Title));
        Assert.DoesNotContain(l, t => t.Aumid == Discord || t.Aumid == Edge || t.Aumid == Teams);
    }

    [Fact]
    public void Every_notification_keeps_its_own_app_and_the_trays_own_balloons_are_left_out()
    {
        Mixed();
        var l = Query(null);
        Assert.Equal(["WhatsApp", "Discord", "WhatsApp", "Discord", "Gmail", "Teams", "Spotify", "DiscordBotStudio", "WhatsApp Web"], l.Select(t => t.App));
        Assert.DoesNotContain(l, t => t.Aumid == Own);
        Assert.All(l.Where(t => t.Site is not null), t => Assert.False(t.Icon)); // the browser's icon would be the wrong app's
    }

    [Fact]
    public void An_app_matches_as_a_whole_word_only()
    {
        Mixed();
        Assert.Equal(["Giulia"], Query("Teams").Select(t => t.Title)); // "Microsoft Teams" counts, by its AUMID
        Assert.DoesNotContain(Query("Discord"), t => t.App == "DiscordBotStudio");
        Assert.Empty(Query("Signal"));
        Assert.True(Toasts.Matches("Microsoft Teams", "Teams"));
        Assert.False(Toasts.Matches("DiscordBotStudio", "Discord"));
        Assert.False(Toasts.Matches("Telegram", "Gram"));
    }

    [Fact]
    public void The_same_message_twice_is_shown_once()
    {
        Add(WhatsApp, "Anna", "See you at 8", secondsAgo: 5);
        Add(Chrome, "Anna", "See you at 8", "https://web.whatsapp.com", secondsAgo: 6); // app and web both open
        Add(WhatsApp, "Anna", "See you at 8", secondsAgo: 600); // the same words ten minutes earlier: another message
        Add(WhatsApp, "Anna", "Ok", secondsAgo: 7, legacy: true); // text repeated in a legacy binding
        var l = Query("WhatsApp");
        Assert.Equal(3, l.Count);
        Assert.Equal("Ok", l.Single(t => t.Body == "Ok").Body);
        Assert.Equal(l.Count, l.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void Only_toasts_with_text_are_read()
    {
        Add(WhatsApp, "Anna", "Hi", type: "badge");
        Add(WhatsApp, "Anna", "Hi", type: "tile");
        using (var c = Open()) Exec(c, "INSERT INTO Notification VALUES (900, 900, 1, 'toast', X'3C6E6F742D786D6C', 1)"); // "<not-xml"
        Assert.Empty(Query(null));
    }

    [Fact]
    public void A_browser_notification_without_a_site_stays_the_browsers_and_an_unknown_site_is_named_by_its_host()
    {
        Assert.Equal(("Google Chrome", null), Toasts.Attribute(Chrome, "Google Chrome", null));
        Assert.Equal(("calendar.example.org", "calendar.example.org"), Toasts.Attribute(Chrome, "Google Chrome", "via calendar.example.org"));
        Assert.Equal(("WhatsApp", "web.whatsapp.com"), Toasts.Attribute("Chrome.ABCDEF", "Google Chrome", "www.web.whatsapp.com"));
        Assert.Equal(("Discord", "ptb.discord.com"), Toasts.Attribute(Edge, "Microsoft Edge", "ptb.discord.com"));
        // a native app's attribution line is not a site: the app stays itself
        Assert.Equal(("Spotify", null), Toasts.Attribute(Spotify, "Spotify", "open.spotify.com"));
        Assert.Equal(("Discord", null), Toasts.Attribute(Discord, "Whatever the shortcut says", "web.whatsapp.com"));
    }

    [Fact]
    public void Parse_separates_title_body_and_attribution()
    {
        var p = Toasts.Parse("<toast><visual><binding template=\"ToastGeneric\"><text>Anna</text><text>Line 1</text><text>Line 2</text><text placement=\"attribution\">web.whatsapp.com</text></binding></visual></toast>")!;
        Assert.Equal(("Anna", "Line 1\nLine 2", "web.whatsapp.com"), (p.Title, p.Body, p.Attribution));
        Assert.Null(Toasts.Parse("<toast><visual><binding template=\"ToastGeneric\"><text> </text></binding></visual></toast>"));
    }

    [Theory]
    [InlineData("Microsoft.Windows.Explorer", "Windows")]
    [InlineData("Windows.SystemToast.CameraTroubleshooter", "Windows")]
    [InlineData("NotifyIconGeneratedAumid_123", "Windows")]
    [InlineData("Contoso.Chat_abc123!App", "Chat")]
    [InlineData("Vendor.Product", "Product")]
    [InlineData("plainid", "plainid")]
    public void Unresolved_ids_get_a_readable_name(string aumid, string name) => Assert.Equal(name, Toasts.Fallback(aumid));
}
