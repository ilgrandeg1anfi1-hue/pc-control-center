using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using Pcc.Core;

namespace Pcc.Agents;

/// Web terminal: ConPTY sessions in the user helper. Sessions outlive the browser (reconnect replays the recent output);
/// when a session ends its text is saved to the history (jobs table, kind "terminal").
public sealed class Terminals(Db db, Hub hub) : IDisposable
{
    public sealed record Shell(string Id, string Name, string File, string Args, bool Agent = false);
    public sealed record CustomAgent(string Id, string Name, string Command);

    readonly ConcurrentDictionary<int, Pty> _sessions = new();
    int _next;

    // AI agent CLIs offered when found on the PATH: command → name
    static readonly (string Cmd, string Name)[] KnownAgents =
    [
        ("codex", "Codex"), ("gemini", "Gemini CLI"), ("aider", "Aider"), ("opencode", "OpenCode"), ("qwen", "Qwen Code"),
        ("copilot", "GitHub Copilot CLI"), ("cursor-agent", "Cursor Agent"), ("goose", "Goose"), ("crush", "Crush"), ("amp", "Amp"),
    ];

    public static List<Shell> Shells(IEnumerable<CustomAgent>? custom = null)
    {
        var list = new List<Shell>();
        if (Which("pwsh.exe") is { } pwsh) list.Add(new("pwsh", "PowerShell 7", pwsh, "-NoLogo"));
        list.Add(new("powershell", "Windows PowerShell", Proc.SystemExe("powershell.exe"), "-NoLogo"));
        list.Add(new("cmd", "Command Prompt", Proc.SystemExe("cmd.exe"), ""));
        if (Which("wsl.exe") is { } wsl && Directory.Exists(@"C:\Windows\System32\lxss") ) list.Add(new("wsl", "WSL", wsl, ""));
        if (Claude.Exe() is { } claude) list.Add(new("claude", "Claude Code", claude, "", true));
        else if (Which("claude.cmd") is { } npm) list.Add(Launch("claude", "Claude Code", npm)); // installed with npm
        foreach (var (cmd, name) in KnownAgents)
            if ((Which(cmd + ".exe") ?? Which(cmd + ".cmd")) is { } path) list.Add(Launch(cmd, name, path));
        foreach (var c in custom ?? []) list.Add(LaunchCustom("custom-" + c.Id, c.Name, c.Command));
        return list;
    }

    /// Launches a custom agent directly when it resolves to an .exe with no shell operators; falls back to cmd.exe /c for scripts/shell syntax.
    internal static Shell LaunchCustom(string id, string name, string command)
    {
        var cmd = command.Trim();
        if (cmd.IndexOfAny(['|', '&', '>', '<', '^', '%']) < 0)
        {
            string exe, args;
            if (cmd.StartsWith('"') && cmd.IndexOf('"', 1) is > 1 and var end)
            {
                exe = cmd[1..end];
                args = cmd[(end + 1)..].Trim();
            }
            else
            {
                var sp = cmd.IndexOf(' ');
                exe = sp < 0 ? cmd : cmd[..sp];
                args = sp < 0 ? "" : cmd[(sp + 1)..].Trim();
            }
            var resolved = File.Exists(exe) ? exe : (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Which(exe) : Which(exe + ".exe"));
            if (resolved is not null && resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                return new(id, name, resolved, args, true);
        }
        return new(id, name, Proc.SystemExe("cmd.exe"), "/c " + cmd, true);
    }

    /// npm installs CLIs as .cmd scripts, which CreateProcess cannot start directly: cmd.exe runs them.
    internal static Shell Launch(string id, string name, string path) =>
        path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ? new(id, name, Proc.SystemExe("cmd.exe"), $"/c \"{path}\"", true) : new(id, name, path, "", true);

    /// The user's own agents (name + command line), kept in the settings table.
    public static List<CustomAgent> Custom(Db db)
    {
        if (db.Get("custom_agents") is not { } j) return [];
        try { return JsonSerializer.Deserialize<List<CustomAgent>>(j, Hub.Json) ?? []; }
        catch (JsonException) { return []; }
    }
    public static void SaveCustom(Db db, List<CustomAgent> list) => db.Set("custom_agents", JsonSerializer.Serialize(list, Hub.Json));

    internal static string? CustomError(string? name, string? command) =>
        string.IsNullOrWhiteSpace(name) || name.Trim().Length > 40 ? "Name must be 1 to 40 characters"
        : string.IsNullOrWhiteSpace(command) || command.Trim().Length > 300 ? "Command must be 1 to 300 characters"
        : name.Contains('\n') || command.Contains('\n') || command.Contains('\r') ? "The command must be on one line" : null;

    internal static string? Which(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().Trim('"')).Where(d => d.Length > 0)
            .Select(d => Path.Combine(d, exe)).FirstOrDefault(File.Exists);

    public int OpenCount => _sessions.Values.Count(s => s.Exited is null);

    /// mine: owned by the calling session. The others show up (to take over with the password), their output does not.
    public object List(string? owner) => _sessions.Values.OrderBy(s => s.Id).Select(s => new { id = s.Id, title = s.Title, cwd = s.Cwd, started = s.Started, exited = s.Exited, exitCode = s.ExitCode, mine = owner is not null && s.Owner == owner });

    /// A terminal belongs to the session that opened it (password re-entered to open it). Only that session attaches without asking;
    /// any other one, a new sign-in of the same person included, must re-enter the password (Claim) and then owns it.
    public static bool CanAttach(Pty pty, string? owner) => owner is not null && pty.Owner == owner;

    /// The sessions ended on purpose (sign-out, revocation, password change): their terminals are closed, process tree included.
    /// Only what these terminals started: nothing of other terminals, other users or other Windows sessions.
    /// After an expiry they stay (a long agent run must not die because the phone slept) but nobody attaches without the password.
    public int CloseOwnedBy(IEnumerable<string> owners)
    {
        var set = owners.ToHashSet();
        var gone = _sessions.Values.Where(p => p.Owner is { } o && set.Contains(o)).Select(p => p.Id).ToList();
        foreach (var id in gone) Close(id);
        return gone.Count;
    }

    public Pty Open(string shellId, string? cwd, int cols, int rows, string? owner = null)
    {
        if (_sessions.Count(s => s.Value.Exited is null) >= 8) throw new InvalidOperationException("Too many terminals open: close one first");
        var shell = Shells(Custom(db)).FirstOrDefault(s => s.Id == shellId) ?? throw new ArgumentException("Shell not available");
        cwd = string.IsNullOrWhiteSpace(cwd) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : cwd;
        if (!Directory.Exists(cwd)) throw new ArgumentException("Folder not found");
        var id = Interlocked.Increment(ref _next);
        // given to the constructor: a shell that exits at once must still leave its record
        var pty = new Pty(id, shell.Name, cwd, $"\"{shell.File}\" {shell.Args}".Trim(), Math.Clamp(cols, 20, 400), Math.Clamp(rows, 5, 200), p =>
        {
            db.Exec("insert into jobs(ts,kind,title,status,exit_code,output) values($t,'terminal',$n,'done',$c,$o)",
                ("$t", p.Started), ("$n", $"Terminal: {p.Title} ({p.Cwd})"), ("$c", p.ExitCode), ("$o", PlainText(p.Scrollback())));
            hub.Broadcast("term", new { id, exited = true, exitCode = p.ExitCode });
        });
        pty.Owner = owner;
        _sessions[id] = pty;
        // Evict oldest exited terminals beyond 20 so scrollback buffers don't accumulate indefinitely.
        foreach (var old in _sessions.Values.Where(s => s.Exited is not null).OrderByDescending(s => s.Exited).Skip(20).Select(s => s.Id).ToList())
            if (_sessions.TryRemove(old, out var gone)) gone.Dispose();
        return pty;
    }

    public Pty? Get(int id) => _sessions.GetValueOrDefault(id);

    public void Close(int id)
    {
        if (_sessions.TryRemove(id, out var p)) p.Dispose();
    }

    public void Dispose()
    {
        foreach (var id in _sessions.Keys.ToList()) Close(id);
    }

    const int MaxMessage = 1024 * 1024; // a big paste; more is not typing

    /// Browser ⇄ PTY: binary frames carry output; text frames carry {"t":"i","d":"…"} input or {"t":"r","c":80,"r":24} resize.
    public static async Task Attach(Pty pty, WebSocket ws, CancellationToken ct)
    {
        // a client that cannot keep up is dropped rather than buffered without limit: it reconnects and gets the scrollback
        var outbox = System.Threading.Channels.Channel.CreateBounded<byte[]>(new System.Threading.Channels.BoundedChannelOptions(512) { SingleReader = true });
        using var attachCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var replay = pty.Subscribe(b => { if (!outbox.Writer.TryWrite(b)) ws.Abort(); }, out var unsubscribe);
        Task send = Task.CompletedTask;
        try
        {
            if (replay.Length > 0) await ws.SendAsync(replay, WebSocketMessageType.Binary, true, attachCts.Token);
            send = Task.Run(async () =>
            {
                try
                {
                    await foreach (var b in outbox.Reader.ReadAllAsync(attachCts.Token))
                        await ws.SendAsync(b, WebSocketMessageType.Binary, true, attachCts.Token);
                }
                catch { attachCts.Cancel(); }
            });
            var buf = new byte[64 * 1024];
            while (ws.State == WebSocketState.Open && !attachCts.IsCancellationRequested)
            {
                using var ms = new MemoryStream();
                ValueWebSocketReceiveResult r;
                do { r = await ws.ReceiveAsync(buf.AsMemory(), attachCts.Token); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage && ms.Length < MaxMessage);
                if (r.MessageType == WebSocketMessageType.Close || !r.EndOfMessage) break;
                try
                {
                    using var doc = JsonDocument.Parse(ms.ToArray());
                    var m = doc.RootElement;
                    switch (m.GetProperty("t").GetString())
                    {
                        case "i": pty.Write(m.GetProperty("d").GetString() ?? ""); break;
                        case "r": pty.Resize(m.GetProperty("c").GetInt32(), m.GetProperty("r").GetInt32()); break;
                    }
                }
                // a malformed message is dropped, it does not close the terminal; IOException: typed while the shell was exiting (pipe closed)
                catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IOException) { }
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            unsubscribe();
            outbox.Writer.TryComplete();
            attachCts.Cancel();
            // Let send finish before `using var ws` disposes the WebSocket in the caller.
            await Task.WhenAny(send, Task.Delay(500));
        }
    }

    // ANSI escape sequences out, so the saved transcript reads as text
    static readonly Regex Ansi = new(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[@-Z\\-_])", RegexOptions.Compiled);
    internal static string PlainText(byte[] bytes) => Ansi.Replace(Encoding.UTF8.GetString(bytes), "").Replace("\r\n", "\n").Replace("\r", "");
}

/// One pseudo console and its process.
public sealed class Pty : IDisposable
{
    public int Id { get; }
    public string Title { get; }
    public string Cwd { get; }
    /// Public id of the session that owns it (AuthApi.Owner); null: nobody, attachable only after the password.
    public string? Owner { get; set; }
    public long Started { get; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long? Exited { get; private set; }
    public int? ExitCode { get; private set; }
    readonly Action<Pty>? _onExit;

    const int ScrollbackMax = 256 * 1024;
    IntPtr _hpc;
    readonly FileStream _in, _out;
    bool _inDisposed;
    readonly Process _proc;
    readonly MemoryStream _scroll = new();
    readonly List<Action<byte[]>> _subs = [];
    readonly Lock _gate = new();

    public Pty(int id, string title, string cwd, string commandLine, int cols, int rows, Action<Pty>? onExit = null)
    {
        Id = id; Title = title; Cwd = cwd; _onExit = onExit;
        SafeFileHandle? inRead = null, inWrite = null, outRead = null, outWrite = null;
        try
        {
            if (!CreatePipe(out inRead, out inWrite, IntPtr.Zero, 0) || !CreatePipe(out outRead, out outWrite, IntPtr.Zero, 0)) throw new Win32Exception();
            var hr = CreatePseudoConsole(new COORD { X = (short)cols, Y = (short)rows }, inRead, outWrite, 0, out _hpc);
            if (hr != 0) throw new Win32Exception(hr);
            inRead.Dispose(); inRead = null;
            outWrite.Dispose(); outWrite = null; // conhost holds its own copies

            var size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            var attrs = Marshal.AllocHGlobal(size);
            try
            {
                if (!InitializeProcThreadAttributeList(attrs, 1, 0, ref size)) throw new Win32Exception();
                if (!UpdateProcThreadAttribute(attrs, 0, (IntPtr)0x00020016 /* PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE */, _hpc, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();
                var si = new STARTUPINFOEX { lpAttributeList = attrs };
                si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
                // with redirected std handles in this process the child would inherit them instead of the pseudo console
                si.StartupInfo.dwFlags = 0x100; // STARTF_USESTDHANDLES, all handles null
                if (!CreateProcess(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false, 0x00080000 /* EXTENDED_STARTUPINFO_PRESENT */, IntPtr.Zero, cwd, ref si, out var pi))
                    throw new Win32Exception();
                CloseHandle(pi.hThread);
                _proc = Process.GetProcessById(pi.dwProcessId);
                CloseHandle(pi.hProcess);
            }
            finally { DeleteProcThreadAttributeList(attrs); Marshal.FreeHGlobal(attrs); }

            _in = new FileStream(inWrite, FileAccess.Write, 1); inWrite = null;
            _out = new FileStream(outRead, FileAccess.Read, 1); outRead = null;
        }
        catch
        {
            inRead?.Dispose(); inWrite?.Dispose(); outRead?.Dispose(); outWrite?.Dispose();
            CloseHpc();
            throw;
        }
        new Thread(ReadLoop) { IsBackground = true, Name = $"pty-{id}" }.Start();
        _ = _proc.WaitForExitAsync().ContinueWith(_ =>
        {
            ExitCode = _proc.HasExited ? _proc.ExitCode : null;
            Exited = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _proc.Dispose();
            lock (_in) { _inDisposed = true; try { _in.Dispose(); } catch { } }
            CloseHpc(); // ends the read loop once the output is drained
        });
    }

    void CloseHpc()
    {
        IntPtr h;
        lock (_gate) { h = _hpc; _hpc = IntPtr.Zero; }
        // outside the lock: before Windows 11 24H2 it waits for the output to be drained, and ReadLoop needs the lock to do it
        if (h != IntPtr.Zero) ClosePseudoConsole(h);
    }

    void ReadLoop()
    {
        var buf = new byte[16 * 1024];
        try
        {
            int n;
            while ((n = _out.Read(buf, 0, buf.Length)) > 0)
            {
                var chunk = buf[..n];
                lock (_gate)
                {
                    _scroll.Write(chunk);
                    if (_scroll.Length > ScrollbackMax * 2) Trim();
                    foreach (var s in _subs) try { s(chunk); } catch { }
                }
            }
        }
        catch { }
        _out.Dispose();
        try { _onExit?.Invoke(this); } catch { } // the history row is best effort: a DB error must not crash the helper from this thread
    }

    void Trim()
    {
        var all = _scroll.ToArray();
        _scroll.SetLength(0);
        _scroll.Write(all, all.Length - ScrollbackMax, ScrollbackMax);
    }

    public byte[] Scrollback() { lock (_gate) return _scroll.ToArray(); }

    public byte[] Subscribe(Action<byte[]> onData, out Action unsubscribe)
    {
        lock (_gate)
        {
            _subs.Add(onData);
            unsubscribe = () => { lock (_gate) _subs.Remove(onData); };
            return _scroll.ToArray();
        }
    }

    public void Write(string text)
    {
        if (Exited is not null) return;
        var b = Encoding.UTF8.GetBytes(text);
        lock (_in) { if (_inDisposed) return; _in.Write(b); _in.Flush(); }
    }

    public void Resize(int cols, int rows)
    {
        lock (_gate)
            if (Exited is null && _hpc != IntPtr.Zero) ResizePseudoConsole(_hpc, new COORD { X = (short)Math.Clamp(cols, 20, 400), Y = (short)Math.Clamp(rows, 5, 200) });
    }

    public void Dispose()
    {
        try { if (Exited is null && !_proc.HasExited) _proc.Kill(entireProcessTree: true); } catch { } // after the exit _proc is disposed
        lock (_in) { _inDisposed = true; try { _in.Dispose(); } catch { } }
        CloseHpc();
    }

    [StructLayout(LayoutKind.Sequential)] struct COORD { public short X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr attrs, int size);
    [DllImport("kernel32.dll")] static extern int CreatePseudoConsole(COORD size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr hpc);
    [DllImport("kernel32.dll")] static extern int ResizePseudoConsole(IntPtr hpc, COORD size);
    [DllImport("kernel32.dll")] static extern void ClosePseudoConsole(IntPtr hpc);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr ret);
    [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string cwd, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
