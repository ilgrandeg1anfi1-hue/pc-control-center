using Pcc.Apps;

public class ContextTests
{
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

    [Theory]
    [InlineData("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", "WhatsApp")]
    [InlineData("com.squirrel.Discord.Discord", "Discord")]
    [InlineData("Windows.Defender.SecurityCenter", "Defender")]
    [InlineData("Windows.SystemToast.CameraTroubleshooter", "CameraTroubleshooter")]
    public void Toast_app_names_are_readable(string aumid, string name) => Assert.Equal(name, Toasts.AppName(aumid));
}
