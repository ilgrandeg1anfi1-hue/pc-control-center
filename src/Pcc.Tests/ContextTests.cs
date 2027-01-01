using Pcc.Apps;

public class ContextTests
{
    [Theory]
    [InlineData(@"C:\Program Files\obs-studio\bin\64bit\obs64.exe", "", "obs64")]
    [InlineData(@"C:\Users\x\AppData\Local\Discord\Update.exe", "--processStart Discord.exe", "Discord")]
    [InlineData(@"C:\Users\x\AppData\Local\App\Update.exe", "--processStart=\"My App.exe\"", null)] // shortcut: names with a space are not read, a parser when somebody needs one
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe", "--app-id=x", null)] // a web app: this ends at once
    [InlineData(@"C:\Windows\System32\cmd.exe", "/k x.bat", null)] // closing it would close every prompt
    [InlineData(null, null, null)]
    [InlineData(@"C:\Windows\notes.txt", "", null)]
    public void The_program_behind_a_Start_menu_entry(string? target, string? args, string? process) => Assert.Equal(process, Launcher.ProcessOf(target, args));

    [Fact]
    public void Claude_usage_counts_a_split_reply_once_and_keeps_the_last_context()
    {
        var a = new AgentUsage.Acc();
        AgentUsage.FeedClaude(a, """{"type":"user","cwd":"C:\\proj","message":{"role":"user"}}""");
        AgentUsage.FeedClaude(a, """{"type":"assistant","message":{"id":"m1","model":"claude-x","usage":{"input_tokens":10,"cache_creation_input_tokens":100,"cache_read_input_tokens":1000,"output_tokens":5}}}""");
        // the same reply streamed on a second line: its usage repeats, with the final output count
        AgentUsage.FeedClaude(a, """{"type":"assistant","message":{"id":"m1","model":"claude-x","usage":{"input_tokens":10,"cache_creation_input_tokens":100,"cache_read_input_tokens":1000,"output_tokens":40}}}""");
        AgentUsage.FeedClaude(a, """{"type":"assistant","message":{"id":"m2","model":"<synthetic>","usage":{"input_tokens":2,"cache_creation_input_tokens":50,"cache_read_input_tokens":1110,"output_tokens":7}}}""");

        Assert.Equal(2, a.Turns);
        Assert.Equal(110 + 52, a.Input);
        Assert.Equal(40 + 7, a.Output);
        Assert.Equal(2 + 50 + 1110, a.Context);
        Assert.Equal("claude-x", a.Model);  // placeholder model names are ignored
        Assert.Equal(@"C:\proj", a.Cwd);
    }

    [Fact]
    public void Codex_usage_reads_totals_context_and_window()
    {
        var a = new AgentUsage.Acc();
        AgentUsage.FeedCodex(a, """{"type":"turn_context","payload":{"model":"gpt-x","cwd":"C:\\w"}}""");
        AgentUsage.FeedCodex(a, """{"type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"input_tokens":300,"cached_input_tokens":200,"output_tokens":20},"last_token_usage":{"input_tokens":120,"output_tokens":8},"model_context_window":258400}}}""");
        AgentUsage.FeedCodex(a, """{"type":"event_msg","payload":{"type":"token_count","info":null}}""");

        Assert.Equal("gpt-x", a.Model);
        Assert.Equal(@"C:\w", a.Cwd);
        Assert.Equal(100, a.Input);
        Assert.Equal(20, a.Output);
        Assert.Equal(128, a.Context);
        Assert.Equal(258400, a.Window);
        Assert.Equal(1, a.Turns);
    }

    [Fact]
    public void Session_log_is_read_in_chunks_without_losing_or_repeating_lines()
    {
        // 3 MB of lines (more than one chunk), one line longer than a chunk, and a last line still being written
        var turn = """{"type":"assistant","message":{"id":"ID","usage":{"input_tokens":1,"output_tokens":2}}}""";
        var lines = Enumerable.Range(0, 30_000).Select(i => turn.Replace("ID", "m" + i)).ToList();
        lines.Insert(100, $$"""{"type":"user","pad":"{{new string('x', 1_500_000)}}"}""");
        var text = string.Join("\n", lines) + "\n" + """{"type":"assist""";
        using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        var a = new AgentUsage.Acc();

        var offset = AgentUsage.Feed(ms, 0, a, AgentUsage.FeedClaude);

        Assert.Equal(30_000, a.Turns);
        Assert.Equal(60_000, a.Output);
        Assert.Equal(text.LastIndexOf('\n') + 1, offset); // the partial line is read next time
        Assert.Equal(offset, AgentUsage.Feed(ms, offset, a, AgentUsage.FeedClaude));
        Assert.Equal(30_000, a.Turns);
    }

    [Fact]
    public void A_line_with_unexpected_types_is_skipped_not_fatal()
    {
        var text = """
            {"type":5}
            {"type":"assistant","message":{"id":"a","usage":{"input_tokens":1.5}}}
            {"type":"assistant","message":{"id":"b","usage":{"input_tokens":1,"output_tokens":2}}}

            """;
        using var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        var a = new AgentUsage.Acc();
        Assert.Equal(ms.Length, AgentUsage.Feed(ms, 0, a, AgentUsage.FeedClaude));
        Assert.Equal("b", a.LastId);
        Assert.Equal(2, a.Output);
    }

    [Fact]
    public void Claude_sessions_are_the_main_logs_newest_first_never_a_subagent()
    {
        var root = Directory.CreateTempSubdirectory("pcc-claude-").FullName;
        try
        {
            string Log(string rel, int minutesAgo)
            {
                var f = Path.Combine(root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                File.WriteAllText(f, "{}\n");
                File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-minutesAgo));
                return f;
            }
            var older = Log(@"C--proj-a\s1.jsonl", 10);
            var newer = Log(@"C--proj-b\s2.jsonl", 2);
            Log(@"C--proj-a\s1\subagents\agent-x.jsonl", 0); // a subagent at work: the newest file, not a session
            Log(@"C--proj-a\s1\subagents\workflows\wf_1\agent-y.jsonl", 0);
            Log(@"C--proj-c\old.jsonl", 90); // finished long ago
            Assert.Equal([newer, older], AgentUsage.ClaudeSessions(root));
            Assert.Empty(AgentUsage.ClaudeSessions(Path.Combine(root, "missing")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\nodejs\\node.exe\" C:\\Users\\u\\AppData\\Roaming\\npm\\node_modules\\@google\\gemini-cli\\dist\\index.js", "Gemini CLI")]
    [InlineData("node C:\\Users\\u\\AppData\\Roaming\\npm\\node_modules\\@anthropic-ai\\claude-code\\cli.js", "Claude Code")]
    [InlineData("node /usr/lib/node_modules/@openai/codex/bin/codex.js", "Codex")]
    [InlineData("\"C:\\Program Files\\WindowsApps\\OpenAI.CodexPrimaryRuntime_1.0_x64\\node.exe\" @openai/codex app-server", null)] // the Codex app's own node
    [InlineData("node C:\\work\\vite\\bin\\vite.js", null)]
    [InlineData(null, null)]
    public void Node_agents_are_told_apart_by_their_package(string? cmd, string? agent) => Assert.Equal(agent, AgentUsage.NodeAgent(cmd));
}
