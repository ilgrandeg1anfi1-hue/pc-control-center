using Pcc.Auth;
using Pcc.Core;

public class SessionListTests
{
    [Fact]
    public void List_returns_live_sessions_newest_first_with_short_ids()
    {
        var dir = Directory.CreateTempSubdirectory();
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var s = new Sessions(new Db(Path.Combine(dir.FullName, "t.db")), () => now);
        var a = s.Create("100.64.0.2", "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 Version/18.0 Mobile/15E148 Safari/604.1");
        now = now.AddMinutes(1);
        s.Create("127.0.0.1", null);

        var list = s.List();
        Assert.Equal(2, list.Count);
        Assert.Equal("127.0.0.1", list[0].Ip);
        Assert.Equal(Passwords.Sha256(a)[..12].ToLowerInvariant(), list[1].Id);
        Assert.Equal(12, list[1].Id.Length);

        now = now.AddMinutes(31); // idle: both expire and are purged
        Assert.Empty(s.List());
    }

    [Fact]
    public void List_preserves_active_streaming_sessions_across_idle_window()
    {
        var dir = Directory.CreateTempSubdirectory();
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var s = new Sessions(new Db(Path.Combine(dir.FullName, "t.db")), () => now);
        var tok = s.Create("100.64.0.2", null);
        var hash = Passwords.Sha256(tok);

        now = now.AddMinutes(25);
        var kept = s.List([hash]);
        Assert.Single(kept);
        now = now.AddMinutes(25); // 50 min total, but refreshed at 25 min because it is streaming
        Assert.Single(s.List([hash]));
    }

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "iPhone · Safari")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/131.0 Mobile/15E148 Safari/604.1", "iPhone · Chrome")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0", "Windows · Edge")]
    [InlineData("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36", "Android · Chrome")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14.5; rv:133.0) Gecko/20100101 Firefox/133.0", "Mac · Firefox")]
    [InlineData("curl/8.5.0", null)]
    [InlineData(null, null)]
    public void Device_from_user_agent(string? ua, string? expected) => Assert.Equal(expected, Sessions.Device(ua));
}
