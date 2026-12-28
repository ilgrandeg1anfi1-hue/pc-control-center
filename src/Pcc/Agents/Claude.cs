using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pcc.Core;

namespace Pcc.Agents;

/// Structured Claude Code sessions: `claude -p` with stream-json in and out and permission prompts over stdio
/// (verified in spikes/claude). Events are normalized and pushed to clients as "agent" messages; tool permissions
/// are decided by the project's profile or by the user from the phone.
/// shortcut: the control protocol is the Agent SDK's, not a documented CLI API; if it changes, sessions show raw events.
public sealed class Claude(Db db, Hub hub, Events events, ILogger<Claude> log) : IDisposable
{
    public static string? Exe() =>
        Terminals.Which("claude.exe") ?? new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @".local\bin\claude.exe") }.FirstOrDefault(File.Exists);

    /// Tools allowed without asking, by profile. Anything else waits for the user's answer.
    /// WebFetch asks: a page or file Claude reads could make it send what it read to any address.
    static readonly Dictionary<string, string[]> Profiles = new()
    {
        ["ask"] = [],
        ["read"] = ["Read", "Glob", "Grep", "LS", "WebSearch", "TodoWrite", "NotebookRead", "Task", "BashOutput"],
        ["full"] = ["*"], // everything, commands included: only for projects the user chose it for
        ["edit"] = ["Read", "Glob", "Grep", "LS", "WebSearch", "TodoWrite", "NotebookRead", "Task", "BashOutput", "Edit", "MultiEdit", "Write", "NotebookEdit"],
    };

    public sealed class Session
    {
        public required string Id { get; init; }
        public required string Cwd { get; init; }
        public required string Profile { get; init; }
        public required string Title { get; init; }
        public long Started { get; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        volatile string _status = "starting"; // starting, working, waiting, idle, exited
        public string Status { get => _status; set => _status = value; }
        public string? SessionId { get; set; }
        public string? Model { get; set; }
        public double Cost { get; set; }
        internal readonly List<JsonObject> Events = [];
        internal readonly Dictionary<string, JsonObject> Pending = [];
        internal Process? Proc;
        internal KeepAwake? Awake;
        internal int Turn;
        internal volatile bool Stopped; // by the user: its end is no news
        internal readonly Lock Gate = new();
        public object Summary() { lock (Gate) return new { id = Id, cwd = Cwd, profile = Profile, title = Title, started = Started, status = Status, sessionId = SessionId, model = Model, cost = Cost, pending = Pending.Count }; }
    }

    readonly ConcurrentDictionary<string, Session> _sessions = new();
    readonly Lock _historyGate = new();

    public void Dispose()
    {
        foreach (var id in _sessions.Keys.ToList())
            if (_sessions.TryRemove(id, out var s))
                try { s.Proc?.Kill(true); } catch { }
    }

    public IEnumerable<object> List() => _sessions.Values.OrderByDescending(s => s.Started).Select(s => s.Summary());
    public int BusyCount => _sessions.Values.Count(s => s.Status is not ("idle" or "exited"));
    public Session? Get(string id) => _sessions.GetValueOrDefault(id);
    public List<JsonObject> Events(Session s) { lock (s.Gate) return [.. s.Events]; }

    public Session Start(string cwd, string profile, string prompt, string? resume, string? model)
    {
        var exe = Exe() ?? throw new InvalidOperationException("Claude Code is not installed for this user");
        if (!Directory.Exists(cwd)) throw new ArgumentException("Project folder not found");
        if (!Profiles.ContainsKey(profile)) throw new ArgumentException("Invalid profile");
        if (_sessions.Values.Count(s => s.Status != "exited") >= 6) throw new InvalidOperationException("Too many active sessions: end one first");
        var s = new Session { Id = Guid.NewGuid().ToString("N")[..12], Cwd = cwd, Profile = profile, Title = prompt.Length > 80 ? prompt[..80] + "…" : prompt };
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in new[] { "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--permission-prompt-tool", "stdio" }) psi.ArgumentList.Add(a);
        if (!string.IsNullOrWhiteSpace(resume)) { psi.ArgumentList.Add("--resume"); psi.ArgumentList.Add(resume); }
        if (!string.IsNullOrWhiteSpace(model)) { psi.ArgumentList.Add("--model"); psi.ArgumentList.Add(model); }
        s.Proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Claude Code");
        _sessions[s.Id] = s;
        events.Add("info", "agent", $"Claude started in {s.Cwd} (profile {s.Profile}): {s.Title}");
        var stderrTask = Task.Run(async () =>
        {
            try
            {
                string? line;
                while ((line = await s.Proc.StandardError.ReadLineAsync()) is not null)
                    if (line.Trim().Length > 0) Emit(s, new() { ["k"] = "stderr", ["text"] = line });
            }
            catch { }
        });
        _ = ReadLoop(s, stderrTask);
        try { Send(s, prompt); }
        catch
        {
            _sessions.TryRemove(s.Id, out _);
            try { s.Proc?.Kill(true); } catch { }
            throw;
        }
        return s;
    }

    public void Send(Session s, string text)
    {
        Emit(s, new() { ["k"] = "user", ["text"] = text });
        if (!Write(s, new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = text } }))
            throw new InvalidOperationException("Claude session is no longer accepting input");
        Interlocked.Increment(ref s.Turn);
        s.Stopped = false;
        SetStatus(s, "working");
    }

    public bool Answer(Session s, string requestId, bool allow, string? message)
    {
        JsonObject? req;
        lock (s.Gate) { if (!s.Pending.Remove(requestId, out req)) return false; }
        Respond(s, requestId, req, allow, message ?? "The user declined from the phone", auto: false);
        return true;
    }

    /// Interrupts the current turn (the session stays open); the process tree is killed if the CLI does not answer.
    public void Stop(Session s)
    {
        var turn = Volatile.Read(ref s.Turn);
        s.Stopped = true;
        // Deny any pending permission requests so a session stuck in "waiting" can unwind cleanly.
        List<(string Id, JsonObject Req)> pending;
        lock (s.Gate) { pending = s.Pending.Select(kv => (kv.Key, kv.Value)).ToList(); s.Pending.Clear(); }
        foreach (var (reqId, req) in pending) Respond(s, reqId, req, allow: false, "Interrupted by the user", auto: false);
        Write(s, new JsonObject { ["type"] = "control_request", ["request_id"] = "int-" + Guid.NewGuid().ToString("N")[..8], ["request"] = new JsonObject { ["subtype"] = "interrupt" } });
        var p = s.Proc;
        _ = Task.Delay(8000).ContinueWith(_ =>
        {
            if (Volatile.Read(ref s.Turn) == turn && s.Status is "working" or "waiting")
                try { if (p is { HasExited: false }) p.Kill(true); } catch { }
        });
    }

    public void Close(string id)
    {
        if (!_sessions.TryRemove(id, out var s)) return;
        try { s.Proc?.StandardInput.Close(); } catch { }
        var p = s.Proc;
        _ = Task.Delay(3000).ContinueWith(_ => { try { if (p is { HasExited: false }) p.Kill(true); } catch { } });
    }

    async Task ReadLoop(Session s, Task stderrTask)
    {
        var exitCode = (int?)null;
        try
        {
            string? line;
            while ((line = await s.Proc!.StandardOutput.ReadLineAsync()) is not null)
            {
                if (line.Length == 0) continue;
                JsonObject? o;
                try { o = JsonNode.Parse(line) as JsonObject; } catch { o = null; }
                if (o is null) { Emit(s, new() { ["k"] = "raw", ["text"] = line }); continue; }
                try { Handle(s, o); }
                catch (Exception e) { Emit(s, new() { ["k"] = "raw", ["text"] = line }); log.LogDebug(e, "claude message"); } // one odd message must not stop reading (the CLI would wait forever)
            }
        }
        catch (Exception e) { log.LogDebug(e, "claude read"); }
        finally
        {
            try
            {
                if (s.Proc is { } p)
                {
                    await p.WaitForExitAsync();
                    exitCode = p.ExitCode;
                }
            }
            catch { }
            try { await Task.WhenAny(stderrTask, Task.Delay(1000)); } catch { }
            lock (s.Gate) s.Pending.Clear();
            Emit(s, new() { ["k"] = "exit", ["code"] = exitCode });
            if (s.Status is "working" or "waiting" && _sessions.ContainsKey(s.Id)) Finished(s, error: true); // not closed by the user: it died halfway
            SetStatus(s, "exited");
            SaveHistory(s, exitCode);
            Process? proc;
            lock (s.Gate) { proc = s.Proc; s.Proc = null; }
            try { proc?.Dispose(); } catch { }
            // Keep at most 20 exited sessions in memory (full transcripts are already saved in SQLite jobs).
            foreach (var old in _sessions.Values.Where(x => x.Status == "exited").OrderByDescending(x => x.Started).Skip(20).Select(x => x.Id).ToList())
                _sessions.TryRemove(old, out _);
        }
    }

    internal void Handle(Session s, JsonObject o)
    {
        switch ((string?)o["type"])
        {
            case "system" when (string?)o["subtype"] == "init":
                s.SessionId = (string?)o["session_id"];
                s.Model = (string?)o["model"];
                Emit(s, new() { ["k"] = "init", ["sessionId"] = s.SessionId, ["model"] = s.Model });
                break;
            case "system" when (string?)o["subtype"] == "permission_denied":
                Emit(s, new() { ["k"] = "denied", ["text"] = o.ToJsonString() });
                break;
            case "assistant":
                if (s.Status == "idle") SetStatus(s, "working"); // a message written while it worked gets a turn of its own, after the end of the one before
                foreach (var c in o["message"]?["content"] is JsonArray aArr ? aArr : [])
                {
                    switch ((string?)c?["type"])
                    {
                        case "text": Emit(s, new() { ["k"] = "text", ["text"] = (string?)c["text"] }); break;
                        case "tool_use": Emit(s, new() { ["k"] = "tool", ["id"] = (string?)c["id"], ["name"] = (string?)c["name"], ["input"] = Clip(c["input"]?.ToJsonString(), 2000) }); break;
                    }
                }
                break;
            case "user":
                foreach (var c in o["message"]?["content"] is JsonArray arr ? arr : [])
                    if ((string?)c?["type"] == "tool_result")
                        Emit(s, new() { ["k"] = "toolResult", ["id"] = (string?)c["tool_use_id"], ["error"] = (bool?)c["is_error"] ?? false, ["text"] = Clip(ResultText(c["content"]), 3000) });
                break;
            case "control_request" when ((string?)o["request"]?["subtype"] == "can_use_tool"):
                if (o["request_id"] is not JsonValue rid || !rid.TryGetValue<string>(out var id) || o["request"] is not JsonObject req) break; // malformed: nothing can answer it
                var tool = (string?)req["tool_name"] ?? "";
                if (Profiles[s.Profile] is ["*"] || Profiles[s.Profile].Contains(tool)) { Respond(s, id, req, true, null, auto: true); break; }
                lock (s.Gate) s.Pending[id] = req;
                Emit(s, new() { ["k"] = "permission", ["requestId"] = id, ["tool"] = tool, ["input"] = Clip(req["input"]?.ToJsonString(), 4000), ["description"] = (string?)req["description"] });
                SetStatus(s, "waiting");
                events.Add("warn", "agent", $"Claude asks permission for {tool} ({Path.GetFileName(s.Cwd.TrimEnd(Path.DirectorySeparatorChar))})", notify: true);
                break;
            case "control_response":
                break; // interrupt acknowledged; the result event follows
            case "result":
                // the total is of the whole session so far, not of this turn; 0 after a crash
                var before = s.Cost;
                s.Cost = Math.Max(before, (double?)o["total_cost_usd"] ?? 0);
                var error = (bool?)o["is_error"] ?? false;
                Emit(s, new() { ["k"] = "result", ["subtype"] = (string?)o["subtype"], ["error"] = error, ["cost"] = s.Cost - before, ["ms"] = (long?)o["duration_ms"] });
                SetStatus(s, "idle");
                Finished(s, error);
                break;
            case "system":
                break; // hook and status events of the user's own setup: not shown
            default:
                Emit(s, new() { ["k"] = "raw", ["text"] = Clip(o.ToJsonString(), 1000) });
                break;
        }
    }

    void Finished(Session s, bool error)
    {
        if (!s.Stopped) events.Add(error ? "warn" : "info", "agent", error ? (EventText)$"Claude stopped with an error: {s.Title}" : $"Claude has finished: {s.Title}", notify: true);
    }

    void Respond(Session s, string requestId, JsonObject req, bool allow, string? message, bool auto)
    {
        var response = allow
            ? new JsonObject { ["behavior"] = "allow", ["updatedInput"] = req["input"]?.DeepClone() ?? new JsonObject() }
            : new JsonObject { ["behavior"] = "deny", ["message"] = message };
        Write(s, new JsonObject
        {
            ["type"] = "control_response",
            ["response"] = new JsonObject { ["subtype"] = "success", ["request_id"] = requestId, ["response"] = response },
        });
        Emit(s, new() { ["k"] = "decision", ["requestId"] = requestId, ["tool"] = (string?)req["tool_name"], ["allow"] = allow, ["auto"] = auto });
        bool any;
        lock (s.Gate) any = s.Pending.Count > 0;
        if (!any && s.Status == "waiting") SetStatus(s, "working");
    }

    bool Write(Session s, JsonObject o)
    {
        try
        {
            lock (s.Gate)
            {
                if (s.Proc is not { } p) return false;
                p.StandardInput.WriteLine(o.ToJsonString());
                p.StandardInput.Flush();
            }
            return true;
        }
        catch (Exception e) { Emit(s, new() { ["k"] = "stderr", ["text"] = "Session unreachable: " + e.Message }); return false; }
    }

    void Emit(Session s, JsonObject ev)
    {
        ev["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (s.Gate) { s.Events.Add(ev); if (s.Events.Count > 2000) s.Events.RemoveRange(0, 500); }
        hub.Broadcast("agent", new { id = s.Id, ev });
    }

    internal void SetStatus(Session s, string status)
    {
        lock (s.Gate)
        {
            if (s.Status == "exited") return; // it ended while a message was on its way: "working" would stay for good, and hold back the updates
            s.Status = status;
            if (status is "idle" or "exited") { s.Awake?.Dispose(); s.Awake = null; }
            else s.Awake ??= new KeepAwake("Claude Code"); // also while it waits for an answer: from a PC asleep the question cannot be read
        }
        hub.Broadcast("agent", new { id = s.Id, summary = s.Summary() });
    }

    // the transcript goes to the history; the Claude session id lets the user resume it later
    void SaveHistory(Session s, int? exitCode)
    {
        var sb = new StringBuilder();
        foreach (var e in Events(s))
            switch ((string?)e["k"])
            {
                case "user": sb.Append("\n> ").AppendLine((string?)e["text"]); break;
                case "text": sb.AppendLine((string?)e["text"]); break;
                case "tool": sb.Append("[").Append((string?)e["name"]).AppendLine("]"); break;
            }
        var text = sb.ToString();
        db.Exec("insert into jobs(ts,kind,title,status,exit_code,output) values($t,'agent',$n,'done',$c,$o)",
            ("$t", s.Started), ("$n", "Claude: " + s.Title), ("$c", exitCode), ("$o", text.Length > 65536 ? text[^65536..] : text));
        if (s.SessionId is null) return;
        lock (_historyGate)
        {
            var list = Recent();
            list.RemoveAll(r => r.SessionId == s.SessionId);
            list.Insert(0, new Past(s.SessionId, s.Cwd, s.Profile, s.Title, s.Started));
            db.Set("agent_history", JsonSerializer.Serialize(list.Take(30), Hub.Json));
        }
    }

    public sealed record Past(string SessionId, string Cwd, string Profile, string Title, long Started);
    public List<Past> Recent()
    {
        if (db.Get("agent_history") is not { } j) return [];
        try { return JsonSerializer.Deserialize<List<Past>>(j, Hub.Json) ?? []; }
        catch (JsonException) { return []; }
    }

    static string? Clip(string? s, int max) => s is null || s.Length <= max ? s : s[..max] + "…";

    static string? ResultText(JsonNode? content) => content switch
    {
        JsonValue v => (string?)v,
        JsonArray a => string.Join("\n", a.Select(x => (string?)x?["text"]).Where(x => x is not null)),
        _ => content?.ToJsonString(),
    };
}
