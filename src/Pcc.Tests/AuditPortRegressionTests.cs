using Pcc.Apps;
using Pcc.Auth;
using Pcc.Remote;

namespace Pcc.Tests;

public sealed class AuditPortRegressionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("pbkdf2$0$AAAA$BBBB")]
    [InlineData("pbkdf2$-5$AAAA$BBBB")]
    [InlineData("pbkdf2$10000001$AAAA$BBBB")]
    [InlineData("pbkdf2$1000$!!!$BBBB")]
    [InlineData("pbkdf2$1000$AAAA$!!!")]
    [InlineData("pbkdf2$1000$$BBBB")]
    [InlineData("pbkdf2$1000$AAAA$")]
    public void Passwords_Verify_RejectsMalformedStoredHashes(string? stored)
    {
        Assert.False(Passwords.Verify("secret-password", stored));
    }

    [Fact]
    public void Passwords_Verify_AcceptsValidHash()
    {
        var hash = Passwords.Hash("correct-horse-battery", iterations: 1000);
        Assert.True(Passwords.Verify("correct-horse-battery", hash));
        Assert.False(Passwords.Verify("wrong-password", hash));
    }

    [Fact]
    public void RemoteApi_Stale_RejectsNonFiniteSequenceNumbers()
    {
        double last = 10;
        Assert.True(RemoteApi.Stale(double.NaN, ref last));
        Assert.True(RemoteApi.Stale(double.PositiveInfinity, ref last));
        Assert.True(RemoteApi.Stale(double.NegativeInfinity, ref last));
        Assert.Equal(10, last);
        Assert.True(RemoteApi.Stale(9, ref last));
        Assert.False(RemoteApi.Stale(11, ref last));
        Assert.Equal(11, last);
    }

    [Fact]
    public void Media_SafeImageMime_BlocksActiveSvgAndFallsBackToMagicBytes()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        byte[] webp = [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50];
        byte[] gif = [0x47, 0x49, 0x46, 0x38];
        byte[] bmp = [0x42, 0x4D, 0, 0];
        byte[] other = [0x3C, 0x73, 0x76, 0x67];

        Assert.Equal("image/png", Media.SafeImageMime("image/PNG", other));
        Assert.Equal("image/jpeg", Media.SafeImageMime("image/svg+xml", other));
        Assert.Equal("image/png", Media.SafeImageMime("image/svg+xml", png));
        Assert.Equal("image/webp", Media.SafeImageMime(null, webp));
        Assert.Equal("image/gif", Media.SafeImageMime("", gif));
        Assert.Equal("image/bmp", Media.SafeImageMime("text/html", bmp));
    }

    [Theory]
    [InlineData(@"\\server\share\repo", false)]
    [InlineData(@"\\?\C:\Windows", false)]
    [InlineData(@"\\.\pipe\test", false)]
    [InlineData(@"C:\Users\test\project", true)]
    public void AppsApi_IsSafeLocalFolderPath_BlocksUncAndDevicePaths(string path, bool expected)
    {
        Assert.Equal(expected, AppsApi.IsSafeLocalFolderPath(path));
    }

    [Fact]
    public void AuthApi_PurgeCaches_AcceptsAliveSet()
    {
        AuthApi.PurgeCaches(new HashSet<string> { "active-session" });
    }
}
