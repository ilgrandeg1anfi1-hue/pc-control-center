using System.Text.Json.Nodes;
using Pcc.Core;

public class UpdatesTests
{
    const string Dl = "https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/download/";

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
              {"name":"SHA256SUMS.txt","browser_download_url":"{{Dl}}v0.7.0/SHA256SUMS.txt"}]}
            """)!;
        var r = Updates.Parse(json);
        Assert.Equal("0.7.0", r.Version);
        Assert.Equal("notes", r.Notes);
        Assert.Equal($"{Dl}v0.7.0/PCControlCenter-Setup-0.7.0.exe", r.Setup);
        Assert.Equal($"{Dl}v0.7.0/SHA256SUMS.txt", r.Sums);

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
}
