using System.Diagnostics;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Pcc.Agents;
using Pcc.Core;

namespace Pcc.Tests;

/// The page lets one write to Claude while it works. The CLI answers in a turn of its own when the one before was already ending
/// (code.claude.com/docs/en/agent-sdk/streaming-input: "If the turn ends first, Claude starts a new turn for it"), each turn with its `result`.
public sealed class ClaudeTurnTests
{
    static JsonObject Result() => new() { ["type"] = "result", ["subtype"] = "success", ["is_error"] = false, ["total_cost_usd"] = 0.01 };
    static JsonObject Tool() => new() { ["type"] = "assistant", ["message"] = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "tool_use", ["id"] = "t1", ["name"] = "Bash", ["input"] = new JsonObject { ["command"] = "x" } }) } };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_message_written_while_Claude_works_is_work_too(bool stop)
    {
        var db = new Db(Path.Combine(Directory.CreateTempSubdirectory("pcc-test-claude-").FullName, "pcc.db"));
        var hub = new Hub();
        var events = new Events(db, hub);
        using var claude = new Claude(db, hub, events, NullLogger<Claude>.Instance);
        // something that only reads its input, in place of the CLI; it ends when that is closed
        using var cli = Process.Start(new ProcessStartInfo("sort.exe") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var s = new Claude.Session { Id = "s", Cwd = @"C:\x", Profile = "full", Title = "first" };
        s.Proc = cli;
        var all = (System.Collections.Concurrent.ConcurrentDictionary<string, Claude.Session>)typeof(Claude).GetField("_sessions", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(claude)!;
        all[s.Id] = s;
        try
        {
            claude.Send(s, "first");
            claude.Send(s, "second");
            if (stop) claude.Stop(s); // "Messages you sent before the interrupt that Claude hadn't read yet still reach Claude once the interrupted response ends"
            claude.Handle(s, Result()); // the first is answered (or interrupted)
            claude.Handle(s, Tool());   // and it goes on with the second, running a command
            Assert.True(s.Status == "working" && claude.BusyCount == 1 && s.Awake is not null,
                $"Claude is running a command and PCC says \"{s.Status}\": busy for the updates {claude.BusyCount}, PC kept awake {s.Awake is not null}. Events: {string.Join(" / ", events.List().Select(e => e.Message))}");
        }
        finally { all.Clear(); cli.StandardInput.Close(); cli.WaitForExit(5000); s.Awake?.Dispose(); }
    }
}
