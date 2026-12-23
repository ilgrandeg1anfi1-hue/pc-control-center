using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using NAudio.CoreAudioApi;
using Pcc.Core;

namespace Pcc.Apps;

/// "Adesso": what is in the foreground on the PC (pushed as "context"), the AI agents' token usage read from their local
/// session logs, recent Windows notifications and the master volume. Runs in the user helper: it sees the real desktop.
public sealed class Context(Hub hub, Mode mode, ILogger<Context> log) : BackgroundService
{
    public sealed record Fg(string Process, string? Exe, string Title, bool Fullscreen, long Since);
    public record VolumeReq(int? Level, bool? Muted);
    public record SettingsReq(bool Toasts);

    public Fg? Current { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await mode.WaitActive(ct);
                try
                {
                    var f = Read();
                    if (f is not null)
                    {
                        var cur = Current;
                        if (cur is not null && cur.Process == f.Process) f = f with { Since = cur.Since }; // time in the same app, across tab or title changes
                        if (cur is null || cur.Process != f.Process || cur.Title != f.Title || cur.Fullscreen != f.Fullscreen) { Current = f; hub.Broadcast("context", f); }
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogDebug(e, "foreground poll"); }
                await Task.Delay(TimeSpan.FromSeconds(mode.HasViewers ? 1 : 5), ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    static Fg? Read()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return null;
        GetWindowThreadProcessId(h, out var pid);
        string name = "?"; string? exe = null;
        try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); name = p.ProcessName; } catch { }
        var ph = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (ph != IntPtr.Zero)
        {
            var sb = new StringBuilder(1024); var len = sb.Capacity;
            if (QueryFullProcessImageName(ph, 0, sb, ref len)) exe = sb.ToString();
            CloseHandle(ph);
        }
        var tl = GetWindowTextLength(h);
        var title = new StringBuilder(tl + 1);
        GetWindowText(h, title, title.Capacity);
        var full = false;
        if (GetWindowRect(h, out var r))
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(MonitorFromWindow(h, 2 /* NEAREST */), ref mi))
                full = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top && r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom
                       && name is not ("explorer" or "ShellExperienceHost" or "LockApp"); // the desktop itself covers the screen too
        }
        return new Fg(name, exe, title.ToString(), full, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public static void Map(WebApplication app)
    {
        var ctx = app.Services.GetRequiredService<Context>();
        var db = app.Services.GetRequiredService<Db>();
        app.MapGet("/api/u/context", () => ctx.Current is { } c ? Results.Ok(c) : Results.NoContent());
        var (runner, terms, claude) = (app.Services.GetRequiredService<Jobs.Runner>(), app.Services.GetRequiredService<Agents.Terminals>(), app.Services.GetRequiredService<Agents.Claude>());
        app.MapGet("/api/u/context/idle", () => Results.Ok(new { idleSeconds = IdleSeconds(), fullscreen = ctx.Current?.Fullscreen == true, busy = runner.RunningCount + terms.OpenCount + claude.BusyCount }));
        app.MapGet("/api/u/context/agents", (CancellationToken ct) => AgentUsage.ReadAsync(ct));
        app.MapGet("/api/u/context/toasts", (string? app) =>
            db.Get("win_toasts") == "0" ? Results.Ok(new { available = false, reason = "off", items = Array.Empty<object>() }) : Results.Ok(Toasts.Read(app)));
        app.MapPost("/api/u/context/settings", (SettingsReq r) => { db.Set("win_toasts", r.Toasts ? "1" : "0"); return Results.Ok(); });
        app.MapGet("/api/u/context/settings", () => new { toasts = db.Get("win_toasts") != "0" });
        app.MapGet("/api/u/context/volume", () => Volume(null) is { } v ? Results.Ok(v) : Results.NotFound(new { error = "No audio device" }));
        app.MapPost("/api/u/context/volume", (VolumeReq r) => Volume(r) is { } v ? Results.Ok(v) : Results.NotFound(new { error = "No audio device" }));
    }

    internal static object? Volume(VolumeReq? r)
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var v = dev.AudioEndpointVolume;
            if (r?.Level is { } l) v.MasterVolumeLevelScalar = Math.Clamp(l, 0, 100) / 100f;
            if (r?.Muted is { } m) v.Mute = m;
            return new { level = (int)Math.Round(v.MasterVolumeLevelScalar * 100), muted = v.Mute, device = dev.FriendlyName };
        }
        catch (COMException) { return null; } // no output device connected
    }

    public static int? IdleSeconds()
    {
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref lii)) return null;
        var elapsedMs = unchecked((uint)Environment.TickCount - lii.dwTime);
        return (int)(elapsedMs / 1000);
    }

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO lii);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder s, ref int n);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}

/// Token usage of the AI agents running on this PC, from their own session logs (no network, no API keys).
public static class AgentUsage
{
    public sealed class Acc
    {
        public string? Model, Cwd, LastId;
        public long Context, Input, Output, LastOut, Updated;
        public long? Window;
        public int Turns;
    }

    public sealed record Usage(string Id, string Agent, string? Model, long Context, long? Window, long Input, long Output, int Turns, string? Cwd, long Updated);
    public sealed record Ollama(string Name, long Vram, long Size);

    static readonly Dictionary<string, (long Offset, Acc Acc)> Files = [];
    static readonly TimeSpan Recent = TimeSpan.FromMinutes(30);

    /// One line of a Claude Code session (.claude/projects/*/<id>.jsonl). A reply split over several lines repeats its usage: counted once.
    public static void FeedClaude(Acc a, string line)
    {
        using var d = JsonDocument.Parse(line);
        var o = d.RootElement;
        if (o.TryGetProperty("cwd", out var cwd) && cwd.ValueKind == JsonValueKind.String) a.Cwd = cwd.GetString();
        if (!o.TryGetProperty("type", out var t) || t.GetString() != "assistant" || !o.TryGetProperty("message", out var m)
            || !m.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return;
        long N(string k) => u.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
        var id = m.TryGetProperty("id", out var i) ? i.GetString() : null;
        var output = N("output_tokens");
        if (id is not null && id == a.LastId) a.Output -= a.LastOut; // same reply as the previous line: replace, do not add
        else { a.Turns++; a.Input += N("input_tokens") + N("cache_creation_input_tokens"); }
        a.Output += output; a.LastOut = output; a.LastId = id;
        a.Context = N("input_tokens") + N("cache_read_input_tokens") + N("cache_creation_input_tokens");
        if (m.TryGetProperty("model", out var md) && md.GetString() is { } model && !model.StartsWith('<')) a.Model = model;
    }

    /// One line of a Codex CLI session (.codex/sessions/YYYY/MM/DD/rollout-*.jsonl): totals come ready-made in "token_count".
    public static void FeedCodex(Acc a, string line)
    {
        using var d = JsonDocument.Parse(line);
        var o = d.RootElement;
        if (!o.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return;
        var type = o.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (type == "turn_context")
        {
            if (p.TryGetProperty("model", out var md) && md.ValueKind == JsonValueKind.String) a.Model = md.GetString();
            if (p.TryGetProperty("cwd", out var c) && c.ValueKind == JsonValueKind.String) a.Cwd = c.GetString();
            a.Turns++;
        }
        if (type != "event_msg" || !p.TryGetProperty("type", out var pt) || pt.GetString() != "token_count"
            || !p.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) return;
        long N(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
        if (info.TryGetProperty("total_token_usage", out var tot)) { a.Input = N(tot, "input_tokens") - N(tot, "cached_input_tokens"); a.Output = N(tot, "output_tokens"); }
        if (info.TryGetProperty("last_token_usage", out var last)) a.Context = N(last, "input_tokens") + N(last, "output_tokens");
        if (info.TryGetProperty("model_context_window", out var w) && w.ValueKind == JsonValueKind.Number) a.Window = w.GetInt64();
    }

    public static object Read() => ReadAsync(CancellationToken.None).GetAwaiter().GetResult();

    public static async Task<object> ReadAsync(CancellationToken ct)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<Usage>();
        foreach (var f in ClaudeSessions(Path.Combine(home, ".claude", "projects")))
            if (TryLoad("Claude Code", f, FeedClaude) is { } u) list.Add(u);
        var codexDir = Path.Combine(home, ".codex", "sessions");
        var codex = Directory.Exists(codexDir)
            ? Directory.EnumerateDirectories(codexDir).OrderDescending().Take(1) // this year, then the newest month and days only: the tree grows forever
                .SelectMany(y => Directory.EnumerateDirectories(y).OrderDescending().Take(1))
                .SelectMany(mo => Directory.EnumerateDirectories(mo).OrderDescending().Take(2))
                .Select(day => Newest(day, "rollout-*.jsonl", SearchOption.TopDirectoryOnly)).FirstOrDefault(f => f is not null)
            : null;
        if (codex is not null && TryLoad("Codex", codex, FeedCodex) is { } cu) list.Add(cu);
        PruneFiles();
        var found = Running();
        var running = found.Select(f => f.Name).Distinct().ToArray();
        var cli = found.Where(f => f.Cli).Select(f => f.Name).Distinct().ToArray();
        // asked only when it runs: a refused loopback connection takes Windows ~2 s, so every poll waited for the 1 s timeout
        return new { sessions = list.OrderByDescending(u => u.Updated), running, cli, ollama = running.Contains("Ollama") ? await OllamaModelsAsync(ct) : [] };
    }

    static void PruneFiles()
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-24).ToUnixTimeMilliseconds();
        lock (Files)
            foreach (var k in Files.Where(kv => kv.Value.Acc.Updated < cutoff).Select(kv => kv.Key).ToList())
                Files.Remove(k);
    }

    /// The main sessions only, newest first: `<project>/<id>.jsonl`. Subagents and workflows write their own logs one level down
    /// (`<id>/subagents/...`), and while they work theirs are the newest files: their model and context are not the session's.
    internal static IEnumerable<string> ClaudeSessions(string projects) =>
        !Directory.Exists(projects) ? [] : new DirectoryInfo(projects).EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true })
            .SelectMany(d => d.EnumerateFiles("*.jsonl", new EnumerationOptions { IgnoreInaccessible = true }))
            .Where(f => DateTime.UtcNow - f.LastWriteTimeUtc < Recent).OrderByDescending(f => f.LastWriteTimeUtc).Take(4).Select(f => f.FullName);

    public sealed record Agent(string Name, bool Cli);

    // process name → agent, and whether it runs in a terminal. Store apps (Claude, Codex) live in WindowsApps: an app, not a CLI.
    static readonly Dictionary<string, (string Name, bool Cli)> Procs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["claude"] = ("Claude Code", true), ["codex"] = ("Codex", true), ["gemini"] = ("Gemini CLI", true), ["qwen"] = ("Qwen Code", true),
        ["aider"] = ("Aider", true), ["opencode"] = ("OpenCode", true), ["cursor-agent"] = ("Cursor Agent", true), ["copilot"] = ("Copilot CLI", true),
        ["goose"] = ("Goose", true), ["crush"] = ("Crush", true), ["amp"] = ("Amp", true), ["ollama"] = ("Ollama", false), ["antigravity"] = ("Antigravity", false),
    };
    // agents installed with npm run as node.exe: told apart by their package in the command line
    static readonly (string Package, string Name)[] NodeAgents =
    [
        ("@anthropic-ai/claude-code", "Claude Code"), ("@openai/codex", "Codex"), ("@google/gemini-cli", "Gemini CLI"), ("@qwen-code", "Qwen Code"),
        ("@github/copilot", "Copilot CLI"), ("@sourcegraph/amp", "Amp"), ("opencode-ai", "OpenCode"),
    ];
    static readonly Dictionary<int, string?> NodeSeen = [];

    static List<Agent> Running()
    {
        var found = new List<Agent>();
        var nodes = new List<int>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
            using (p)
            {
                if (p.ProcessName.Equals("node", StringComparison.OrdinalIgnoreCase)) { nodes.Add(p.Id); continue; }
                var app = p.ProcessName.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase) && ImagePath(p.Id) is { } cp && cp.Contains(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase);
                if (app) { found.Add(new("Codex", false)); continue; }
                if (!Procs.TryGetValue(p.ProcessName, out var a)) continue;
                var packaged = a.Cli && ImagePath(p.Id) is { } path && path.Contains(@"\WindowsApps", StringComparison.OrdinalIgnoreCase);
                found.Add(packaged ? new(p.ProcessName.Equals("claude", StringComparison.OrdinalIgnoreCase) ? "Claude" : a.Name, false) : new(a.Name, a.Cli));
            }
        lock (NodeSeen)
        {
            foreach (var gone in NodeSeen.Keys.Except(nodes).ToList()) NodeSeen.Remove(gone);
            if (nodes.Any(n => !NodeSeen.ContainsKey(n))) // the command line needs WMI (~0.1 s): asked only for new node processes
                try
                {
                    using var q = new System.Management.ManagementObjectSearcher("select ProcessId, CommandLine from Win32_Process where Name = 'node.exe'");
                    using var results = q.Get();
                    foreach (var o in results)
                        using (o)
                            NodeSeen[(int)(uint)o["ProcessId"]] = NodeAgent(o["CommandLine"] as string);
                    foreach (var n in nodes) NodeSeen.TryAdd(n, null);
                }
                catch { foreach (var n in nodes) NodeSeen.TryAdd(n, null); }
            found.AddRange(nodes.Select(n => NodeSeen.GetValueOrDefault(n)).OfType<string>().Select(n => new Agent(n, true)));
        }
        return found;
    }

    /// The coding agent a node.exe command line runs, if any. Apps that ship their own node (the Codex app) are not CLIs.
    internal static string? NodeAgent(string? cmd) =>
        cmd is null || cmd.Contains(@"\WindowsApps", StringComparison.OrdinalIgnoreCase) ? null
            : NodeAgents.FirstOrDefault(a => cmd.Replace('\\', '/').Contains(a.Package, StringComparison.OrdinalIgnoreCase)).Name;

    static string? ImagePath(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.MainModule?.FileName; } catch { return null; } // another user's or elevated
    }

    static string? Newest(string dir, string pattern, SearchOption opt)
    {
        if (!Directory.Exists(dir)) return null;
        var f = new DirectoryInfo(dir).EnumerateFiles(pattern, opt).MaxBy(f => f.LastWriteTimeUtc);
        return f is not null && DateTime.UtcNow - f.LastWriteTimeUtc < Recent ? f.FullName : null;
    }

    static Usage? TryLoad(string agent, string file, Action<Acc, string> feed)
    {
        try { return Load(agent, file, feed); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // log rotated or deleted mid-poll
    }

    static Usage Load(string agent, string file, Action<Acc, string> feed)
    {
        lock (Files)
        {
            var (offset, acc) = Files.TryGetValue(file, out var s) ? s : (0, new Acc());
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < offset) (offset, acc) = (0, new Acc()); // rewritten: start over
            offset = Feed(fs, offset, acc, feed);
            acc.Updated = new DateTimeOffset(File.GetLastWriteTimeUtc(file)).ToUnixTimeMilliseconds();
            Files[file] = (offset, acc);
            return new Usage(Path.GetFileNameWithoutExtension(file), agent, acc.Model, acc.Context, acc.Window, acc.Input, acc.Output, acc.Turns, acc.Cwd, acc.Updated);
        }
    }

    /// Feeds the complete lines after `offset`, at most 1 MB at a time (session logs reach tens of MB: the whole file in memory,
    /// then as one string, was a large, lasting spike of the helper's memory). Returns the offset after the last complete line.
    internal static long Feed(Stream fs, long offset, Acc acc, Action<Acc, string> feed)
    {
        if (fs.Length <= offset) return offset;
        fs.Position = offset;
        var buf = new byte[Math.Min(fs.Length - offset, 1 << 20)];
        int have = 0, n;
        while ((n = fs.Read(buf, have, buf.Length - have)) > 0)
        {
            have += n;
            var end = Array.LastIndexOf(buf, (byte)'\n', have - 1); // a line still being written is read next time
            if (end < 0)
            {
                if (have == buf.Length)
                {
                    if (buf.Length >= 16 << 20) return offset; // cap single incomplete/corrupt line at 16 MB to prevent OOM
                    Array.Resize(ref buf, Math.Min(16 << 20, buf.Length * 2));
                }
                continue;
            } // a line longer than the buffer
            foreach (var line in Encoding.UTF8.GetString(buf, 0, end + 1).Split('\n'))
            {
                if (line.Length < 2) continue;
                try { feed(acc, line); } catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { } // not JSON, or a field of another type
            }
            offset += end + 1;
            have -= end + 1;
            Buffer.BlockCopy(buf, end + 1, buf, 0, have);
        }
        return offset;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(1) };

    static async Task<List<Ollama>> OllamaModelsAsync(CancellationToken ct)
    {
        try
        {
            using var d = JsonDocument.Parse(await Http.GetStringAsync("http://127.0.0.1:11434/api/ps", ct));
            return d.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => new Ollama(m.GetProperty("name").GetString() ?? "?", m.TryGetProperty("size_vram", out var v) ? v.GetInt64() : 0, m.TryGetProperty("size", out var s) ? s.GetInt64() : 0)).ToList();
        }
        catch { return []; } // not installed or not running
    }
}
