using Pcc.Files;

public class FilesTests
{
    [Theory]
    [InlineData(@"C:\Users\x\..\y", @"C:\Users\y")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData(@"C:\a\b\", @"C:\a\b")]
    public void Paths_are_normalized(string input, string expected) => Assert.Equal(expected, FilesApi.Check(input));

    [Fact]
    public void Short_names_are_expanded() => Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), FilesApi.Check(@"C:\PROGRA~1"), ignoreCase: true);

    [Fact]
    public void System_drive_has_a_recycle_bin() => Assert.Null(FilesApi.NoRecycleBin(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "x")));

    [Theory]
    [InlineData(@"\\?\C:\Windows")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"\\server\share\x")]
    [InlineData(@"relative\path")]
    [InlineData(@"C:\file.txt:secret")]
    [InlineData(@"C:")]
    [InlineData(@"C:\*")]
    [InlineData(@"C:\Program Files*")]
    [InlineData(@"C:\docs\a?b")]
    [InlineData(@"C:\docs\foo.")]
    [InlineData(@"C:\docs\ ")]
    [InlineData(@"C:\docs.\foo")]
    [InlineData("")]
    public void Unsafe_paths_are_rejected(string input) => Assert.Throws<ArgumentException>(() => FilesApi.Check(input));

    [Theory]
    [InlineData("..")]
    [InlineData(@"a\b")]
    [InlineData("a/b")]
    [InlineData("x:y")]
    [InlineData("name.")]
    [InlineData("  ")]
    [InlineData("NUL")]
    [InlineData("nul.txt")]
    [InlineData("Con")]
    [InlineData("aux.tar.gz")]
    [InlineData("COM1")]
    [InlineData("lpt9.log")]
    public void Unsafe_names_are_rejected(string name) => Assert.Throws<ArgumentException>(() => FilesApi.CheckName(name));

    [Theory]
    [InlineData("console.log")]
    [InlineData("nullable")]
    [InlineData("COM10")]
    [InlineData("auxiliary.txt")]
    public void Names_like_devices_are_allowed(string name) => Assert.Equal(name, FilesApi.CheckName(name));

    [Fact]
    public void System_folders_and_other_profiles_are_protected()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var users = Path.GetDirectoryName(home)!;
        Assert.True(FilesApi.IsProtected(@"C:\Windows\System32"));
        Assert.True(FilesApi.IsProtected(@"C:\Program Files"));
        Assert.True(FilesApi.IsProtected(@"C:\ProgramData\PCControlCenter\pcc.db"));
        Assert.True(FilesApi.IsProtected(users));
        Assert.True(FilesApi.IsProtected(Path.Combine(users, "altro-utente", "Documents")));
        Assert.False(FilesApi.IsProtected(Path.Combine(home, "Desktop")));
        Assert.False(FilesApi.IsProtected(Path.Combine(users, "Public", "Documents")));
        Assert.False(FilesApi.IsProtected(@"C:\WindowsApps-like"));
        Assert.False(FilesApi.IsProtected(@"D:\Giochi"));
    }
}

public class ToolsTests
{
    [Fact]
    public void Action_args_split_like_windows()
    {
        Assert.Equal(["--message", "{input}", @"C:\Program Files\x", "a b"], Pcc.Jobs.ToolsApi.SplitArgs(@"--message {input} ""C:\Program Files\x"" ""a b"""));
        Assert.Equal([""], Pcc.Jobs.ToolsApi.SplitArgs("\"\""));
        Assert.Empty(Pcc.Jobs.ToolsApi.SplitArgs("   "));
    }

    [Theory]
    [InlineData("haiku", true)]
    [InlineData("claude-opus-5-5[1m]", true)]
    [InlineData("4f6b1c2e-0d9a-4c51-8e2f-3b7a9d0c1e22", true)]
    [InlineData(null, true)]
    [InlineData("--dangerously-skip-permissions", false)]
    [InlineData("-p", false)]
    [InlineData("haiku --verbose", false)]
    public void Agent_cli_values_cannot_become_flags(string? v, bool ok) => Assert.Equal(ok, Pcc.Agents.AgentsApi.ValidArg(v));

    [Fact]
    public void Terminal_transcript_drops_escape_sequences()
    {
        var raw = "\u001b[?25l\u001b[2J\u001b[HMicrosoft\u001b]0;C:\\cmd.exe\u0007\r\nC:\\>\u001b[?25hdir\r\n\u001b[32mok\u001b[0m";
        Assert.Equal("Microsoft\nC:\\>dir\nok", Pcc.Agents.Terminals.PlainText(System.Text.Encoding.UTF8.GetBytes(raw)));
    }
}
