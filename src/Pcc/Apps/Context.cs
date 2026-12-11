using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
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
        using var t = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            await mode.WaitActive(ct);
            try
            {
                var f = Read();
                if (f is null) continue;
                var cur = Current;
                if (cur is not null && cur.Process == f.Process) f = f with { Since = cur.Since }; // time in the same app, across tab or title changes
                if (cur is null || cur.Process != f.Process || cur.Title != f.Title || cur.Fullscreen != f.Fullscreen) { Current = f; hub.Broadcast("context", f); }
            }
            catch (Exception e) { log.LogDebug(e, "foreground poll"); }
        } while (await t.WaitForNextTickAsync(ct));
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
        app.MapGet("/api/u/context/agents", () => AgentUsage.Read());
        app.MapGet("/api/u/context/toasts", (string? app) =>
            db.Get("win_toasts") == "0" ? Results.Ok(new { available = false, reason = "off", items = Array.Empty<object>() }) : Results.Ok(Toasts.Read(app)));
        app.MapPost("/api/u/context/settings", (SettingsReq r) => { db.Set("win_toasts", r.Toasts ? "1" : "0"); return Results.Ok(); });
        app.MapGet("/api/u/context/settings", () => new { toasts = db.Get("win_toasts") != "0" });
        app.MapGet("/api/u/context/volume", () => Volume(null));
        app.MapPost("/api/u/context/volume", (VolumeReq r) => Volume(r));
    }

    static object Volume(VolumeReq? r)
    {
        using var en = new MMDeviceEnumerator();
        using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var v = dev.AudioEndpointVolume;
        if (r?.Level is { } l) v.MasterVolumeLevelScalar = Math.Clamp(l, 0, 100) / 100f;
        if (r?.Muted is { } m) v.Mute = m;
        return new { level = (int)Math.Round(v.MasterVolumeLevelScalar * 100), muted = v.Mute, device = dev.FriendlyName };
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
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

    public sealed record Usage(string Agent, string? Model, long Context, long? Window, long Input, long Output, int Turns, string? Cwd, long Updated);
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

    public static object Read()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<Usage>();
        var claude = Newest(Path.Combine(home, ".claude", "projects"), "*.jsonl", SearchOption.AllDirectories);
        if (claude is not null) list.Add(Load("Claude Code", claude, FeedClaude));
        var codexDir = Path.Combine(home, ".codex", "sessions");
        var codex = Directory.Exists(codexDir)
            ? Directory.EnumerateDirectories(codexDir).OrderDescending().Take(1) // this year, then the newest month and days only: the tree grows forever
                .SelectMany(y => Directory.EnumerateDirectories(y).OrderDescending().Take(1))
                .SelectMany(mo => Directory.EnumerateDirectories(mo).OrderDescending().Take(2))
                .Select(day => Newest(day, "rollout-*.jsonl", SearchOption.TopDirectoryOnly)).FirstOrDefault(f => f is not null)
            : null;
        if (codex is not null) list.Add(Load("Codex", codex, FeedCodex));
        string[] names = ["claude", "codex", "gemini", "ollama", "aider", "antigravity"];
        var running = names.Where(n => { var ps = System.Diagnostics.Process.GetProcessesByName(n); foreach (var p in ps) p.Dispose(); return ps.Length > 0; }).ToArray();
        // asked only when it runs: a refused loopback connection takes Windows ~2 s, so every poll waited for the 1 s timeout
        return new { sessions = list, running, ollama = running.Contains("ollama") ? OllamaModels() : [] };
    }

    static string? Newest(string dir, string pattern, SearchOption opt)
    {
        if (!Directory.Exists(dir)) return null;
        var f = new DirectoryInfo(dir).EnumerateFiles(pattern, opt).MaxBy(f => f.LastWriteTimeUtc);
        return f is not null && DateTime.UtcNow - f.LastWriteTimeUtc < Recent ? f.FullName : null;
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
            return new Usage(agent, acc.Model, acc.Context, acc.Window, acc.Input, acc.Output, acc.Turns, acc.Cwd, acc.Updated);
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
            if (end < 0) { if (have == buf.Length) Array.Resize(ref buf, buf.Length * 2); continue; } // a line longer than the buffer
            foreach (var line in Encoding.UTF8.GetString(buf, 0, end + 1).Split('\n'))
            {
                if (line.Length < 2) continue;
                try { feed(acc, line); } catch (JsonException) { }
            }
            offset += end + 1;
            have -= end + 1;
            Buffer.BlockCopy(buf, end + 1, buf, 0, have);
        }
        return offset;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(1) };

    static List<Ollama> OllamaModels()
    {
        try
        {
            using var d = JsonDocument.Parse(Http.GetStringAsync("http://127.0.0.1:11434/api/ps").GetAwaiter().GetResult());
            return d.RootElement.GetProperty("models").EnumerateArray()
                .Select(m => new Ollama(m.GetProperty("name").GetString() ?? "?", m.TryGetProperty("size_vram", out var v) ? v.GetInt64() : 0, m.TryGetProperty("size", out var s) ? s.GetInt64() : 0)).ToList();
        }
        catch { return []; } // not installed or not running
    }
}

/// Recent Windows notifications (WhatsApp, Discord, …), read-only from the user's notification store.
/// shortcut: reads wpndatabase.db directly (UserNotificationListener needs package identity this app does not have); upgrade if the schema changes.
public static class Toasts
{
    public sealed record Toast(string App, string? Title, string? Body, long Ts);

    public static object Read(string? app)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
        if (!File.Exists(path)) return new { available = false, reason = "missing", items = Array.Empty<Toast>() };
        var items = new List<Toast>();
        try
        {
            using var c = new SqliteConnection($"Data Source={path};Mode=ReadOnly");
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT h.PrimaryId, n.Payload, n.ArrivalTime FROM Notification n JOIN NotificationHandler h ON h.RecordId = n.HandlerId WHERE n.Type = 'toast' ORDER BY n.ArrivalTime DESC LIMIT 200";
            using var r = cmd.ExecuteReader();
            while (r.Read() && items.Count < 30)
            {
                var name = AppName(r.GetString(0));
                if (app is not null && !name.Contains(app, StringComparison.OrdinalIgnoreCase)) continue;
                var payload = r.GetValue(1) switch { byte[] b => Encoding.UTF8.GetString(b), string s => s, _ => "" };
                string[] texts;
                try { texts = XDocument.Parse(payload).Descendants("text").Select(t => t.Value.Trim()).Where(t => t.Length > 0).ToArray(); }
                catch { continue; }
                if (texts.Length == 0) continue;
                long ts = 0;
                try { ts = new DateTimeOffset(DateTime.FromFileTimeUtc(r.GetInt64(2))).ToUnixTimeMilliseconds(); } catch { }
                items.Add(new Toast(name, texts[0], texts.Length > 1 ? string.Join("\n", texts.Skip(1)) : null, ts));
            }
        }
        catch (SqliteException e) { return new { available = false, reason = e.Message, items = Array.Empty<Toast>() }; }
        return new { available = true, reason = (string?)null, items };
    }

    /// "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App" → "WhatsApp", "com.squirrel.Discord.Discord" → "Discord".
    public static string AppName(string aumid)
    {
        string[] known = ["WhatsApp", "Discord", "Telegram", "Signal", "Teams", "Slack", "Messenger", "Instagram", "Claude", "Codex", "Spotify", "Outlook", "Steam", "Defender"];
        foreach (var k in known) if (aumid.Contains(k, StringComparison.OrdinalIgnoreCase)) return k;
        var s = aumid.Split('!')[0].Split('_')[0];
        s = s.Contains('.') ? s[(s.LastIndexOf('.') + 1)..] : s;
        return s.Length > 0 ? s : aumid;
    }
}
