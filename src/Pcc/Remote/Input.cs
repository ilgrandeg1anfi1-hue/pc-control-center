using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Pcc.Remote;

/// Injects mouse and keyboard on a dedicated thread attached to the input desktop (works on the lock screen and UAC too).
public sealed class Input : IDisposable
{
    readonly BlockingCollection<INPUT[]> _queue = new(256);
    readonly Thread _thread;
    long _lastAttach;

    public Input()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "pcc-input" };
        _thread.Start();
    }

    void Run()
    {
        foreach (var batch in _queue.GetConsumingEnumerable())
        {
            if (Environment.TickCount64 - _lastAttach > 200) { Desk.Attach(); _lastAttach = Environment.TickCount64; }
            if (SendInput((uint)batch.Length, batch, Marshal.SizeOf<INPUT>()) == 0)
            {
                Desk.Attach(); // the desktop may have just switched: retry once on the new one
                _lastAttach = Environment.TickCount64;
                SendInput((uint)batch.Length, batch, Marshal.SizeOf<INPUT>());
            }
        }
        Desk.Detach();
    }

    // keys and buttons held down by the viewer: released when the session ends (a dropped connection would leave them stuck on the PC)
    readonly HashSet<string> _keys = [];
    readonly HashSet<int> _buttons = [];

    public void Dispose()
    {
        ReleaseAll();
        _queue.CompleteAdding();
        if (_thread.Join(1000)) _queue.Dispose();
    }

    /// Also on a transport switch: a key-up in flight on the old transport may never arrive.
    public void ReleaseAll()
    {
        lock (_keys)
        {
            foreach (var c in _keys) PostKey(Keys.Map[c], false);
            foreach (var b in _buttons) PostMust(MouseButton(b, false));
            _keys.Clear(); _buttons.Clear();
        }
    }

    // moves and wheel steps may be dropped when the queue is full (the next one supersedes them); buttons and keys wait for
    // room: a lost button-up or key-up would leave it held down on the PC
    void Post(params INPUT[] batch) { try { _queue.TryAdd(batch); } catch (InvalidOperationException) { } }
    void PostMust(params INPUT[] batch) { try { _queue.TryAdd(batch, 2000); } catch (InvalidOperationException) { } }

    const int MaxDelta = 8192;

    /// x, y in 0..1 of the streamed screen.
    public void Move(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return;
        var (sx, sy, sw, sh) = Streamer.Screen;
        if (sw == 0) return;
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        var px = sx + Math.Clamp(x, 0, 1) * (sw - 1);
        var py = sy + Math.Clamp(y, 0, 1) * (sh - 1);
        Post(Mouse(0x0001 | 0x8000 | 0x4000, (int)Math.Round((px - vx) * 65535 / Math.Max(1, vw - 1)), (int)Math.Round((py - vy) * 65535 / Math.Max(1, vh - 1)), 0));
    }

    /// Relative mouse movement in virtual-desktop pixels (avoids absolute quantization and cursor desync).
    public void MoveDelta(int dx, int dy)
    {
        dx = Math.Clamp(dx, -MaxDelta, MaxDelta);
        dy = Math.Clamp(dy, -MaxDelta, MaxDelta);
        if (dx == 0 && dy == 0) return;
        Post(Mouse(0x0001, dx, dy, 0));
    }

    /// button 0 left, 1 middle, 2 right, 3 back, 4 forward (browser numbering).
    public void Button(int button, bool down)
    {
        if (button is < 0 or > 4) return;
        lock (_keys) { if (down) _buttons.Add(button); else _buttons.Remove(button); }
        PostMust(MouseButton(button, down));
    }

    static INPUT MouseButton(int button, bool down) => button switch
    {
        1 => Mouse(down ? 0x0020u : 0x0040u, 0, 0, 0),
        2 => Mouse(down ? 0x0008u : 0x0010u, 0, 0, 0),
        3 or 4 => Mouse(down ? 0x0080u : 0x0100u, 0, 0, button - 2), // XDOWN/XUP, XBUTTON1 = back, XBUTTON2 = forward
        _ => Mouse(down ? 0x0002u : 0x0004u, 0, 0, 0),
    };

    public void Wheel(int dy, int dx)
    {
        if (dy != 0) Post(Mouse(0x0800, 0, 0, -dy));
        if (dx != 0) Post(Mouse(0x1000, 0, 0, dx));
    }

    /// KeyboardEvent.code → scan code: the physical key, interpreted by the PC's own keyboard layout.
    public bool Key(string code, bool down)
    {
        if (code == "Pause") { PostMust(KeyVk(0x13, down)); return true; }
        if (!Keys.Map.TryGetValue(code, out var k)) return false;
        lock (_keys) { if (down) _keys.Add(code); else _keys.Remove(code); }
        PostKey(k, down);
        return true;
    }

    void PostKey((ushort Scan, bool Extended) k, bool down) =>
        PostMust(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = k.Scan, dwFlags = 0x0008u | (k.Extended ? 0x0001u : 0) | (down ? 0 : 0x0002u) } } });

    const int MaxTextChars = 16_384;

    /// Text from phone keyboards and paste: sent as Unicode characters, Enter/Tab as keys.
    /// Surrogate pairs (emoji, supplementary planes) stay intact in the same SendInput batch; lone surrogates and control chars are skipped.
    public void Text(string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        if (s.Length > MaxTextChars)
        {
            var cut = MaxTextChars;
            if (char.IsHighSurrogate(s[cut - 1])) cut--; // never split a surrogate pair on truncation
            s = s[..cut];
        }
        var batches = BuildTextBatches(s);
        // a long paste waits for the input thread to drain instead of overflowing the queue (it would lose text)
        try { foreach (var batch in batches) if (!_queue.TryAdd(batch, 2000)) break; }
        catch (InvalidOperationException) { }
    }

    internal static List<INPUT[]> BuildTextBatches(string s, int maxPerBatch = 64)
    {
        var batches = new List<INPUT[]>();
        var cur = new List<INPUT>(Math.Min(maxPerBatch, s.Length * 2));
        void Flush()
        {
            if (cur.Count == 0) return;
            batches.Add([.. cur]);
            cur.Clear();
        }
        var normalized = s.Replace("\r\n", "\n");
        for (int i = 0; i < normalized.Length; i++)
        {
            var ch = normalized[i];
            if (ch == '\n' || ch == '\t')
            {
                if (cur.Count + 2 > maxPerBatch) Flush();
                var k = Keys.Map[ch == '\n' ? "Enter" : "Tab"];
                cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = k.Scan, dwFlags = 0x0008 } } });
                cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = k.Scan, dwFlags = 0x0008 | 0x0002 } } });
                continue;
            }
            if (ch == '\r' || ch < 0x20 || ch == 0x7F) continue;
            if (char.IsHighSurrogate(ch))
            {
                if (i + 1 < normalized.Length && char.IsLowSurrogate(normalized[i + 1]))
                {
                    if (cur.Count + 4 > maxPerBatch) Flush();
                    var low = normalized[++i];
                    cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 } } });
                    cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = low, dwFlags = 0x0004 } } });
                    cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 | 0x0002 } } });
                    cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = low, dwFlags = 0x0004 | 0x0002 } } });
                }
                continue; // skip lone high surrogate
            }
            if (char.IsLowSurrogate(ch)) continue; // skip lone low surrogate
            if (cur.Count + 2 > maxPerBatch) Flush();
            cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 } } });
            cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 | 0x0002 } } });
        }
        Flush();
        return batches;
    }

    internal static INPUT Mouse(uint flags, int dx, int dy, int data) =>
        new() { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } } };

    static INPUT KeyVk(ushort vk, bool down) =>
        new() { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = down ? 0 : 0x0002u } } };

    [StructLayout(LayoutKind.Sequential)] internal struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Explicit)] internal struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] internal struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] internal struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
}

static class Keys
{
    public static readonly Dictionary<string, (ushort Scan, bool Extended)> Map = Build();

    static Dictionary<string, (ushort, bool)> Build()
    {
        var m = new Dictionary<string, (ushort, bool)>
        {
            ["Escape"] = (0x01, false), ["Minus"] = (0x0C, false), ["Equal"] = (0x0D, false), ["Backspace"] = (0x0E, false), ["Tab"] = (0x0F, false),
            ["BracketLeft"] = (0x1A, false), ["BracketRight"] = (0x1B, false), ["Enter"] = (0x1C, false), ["ControlLeft"] = (0x1D, false),
            ["Semicolon"] = (0x27, false), ["Quote"] = (0x28, false), ["Backquote"] = (0x29, false), ["ShiftLeft"] = (0x2A, false), ["Backslash"] = (0x2B, false),
            ["Comma"] = (0x33, false), ["Period"] = (0x34, false), ["Slash"] = (0x35, false), ["ShiftRight"] = (0x36, false), ["NumpadMultiply"] = (0x37, false),
            ["AltLeft"] = (0x38, false), ["Space"] = (0x39, false), ["CapsLock"] = (0x3A, false), ["NumLock"] = (0x45, true), ["ScrollLock"] = (0x46, false),
            ["Numpad7"] = (0x47, false), ["Numpad8"] = (0x48, false), ["Numpad9"] = (0x49, false), ["NumpadSubtract"] = (0x4A, false),
            ["Numpad4"] = (0x4B, false), ["Numpad5"] = (0x4C, false), ["Numpad6"] = (0x4D, false), ["NumpadAdd"] = (0x4E, false),
            ["Numpad1"] = (0x4F, false), ["Numpad2"] = (0x50, false), ["Numpad3"] = (0x51, false), ["Numpad0"] = (0x52, false), ["NumpadDecimal"] = (0x53, false),
            ["IntlBackslash"] = (0x56, false), ["F11"] = (0x57, false), ["F12"] = (0x58, false), ["IntlRo"] = (0x73, false), ["IntlYen"] = (0x7D, false),
            ["NumpadEnter"] = (0x1C, true), ["ControlRight"] = (0x1D, true), ["NumpadDivide"] = (0x35, true), ["PrintScreen"] = (0x37, true), ["AltRight"] = (0x38, true),
            ["Home"] = (0x47, true), ["ArrowUp"] = (0x48, true), ["PageUp"] = (0x49, true), ["ArrowLeft"] = (0x4B, true), ["ArrowRight"] = (0x4D, true),
            ["End"] = (0x4F, true), ["ArrowDown"] = (0x50, true), ["PageDown"] = (0x51, true), ["Insert"] = (0x52, true), ["Delete"] = (0x53, true),
            ["MetaLeft"] = (0x5B, true), ["MetaRight"] = (0x5C, true), ["ContextMenu"] = (0x5D, true), ["NumpadEqual"] = (0x59, false),
            // media keys: E0 scan codes, turned into VK_VOLUME_*/VK_MEDIA_* by the PC's keyboard layout
            ["AudioVolumeMute"] = (0x20, true), ["AudioVolumeDown"] = (0x2E, true), ["AudioVolumeUp"] = (0x30, true),
            ["MediaPlayPause"] = (0x22, true), ["MediaStop"] = (0x24, true), ["MediaTrackPrevious"] = (0x10, true), ["MediaTrackNext"] = (0x19, true),
            ["F24"] = (0x76, false),
        };
        for (var i = 1; i <= 9; i++) m["Digit" + i] = ((ushort)(0x01 + i), false);
        m["Digit0"] = (0x0B, false);
        foreach (var (row, start) in new[] { ("QWERTYUIOP", 0x10), ("ASDFGHJKL", 0x1E), ("ZXCVBNM", 0x2C) })
            for (var i = 0; i < row.Length; i++) m["Key" + row[i]] = ((ushort)(start + i), false);
        for (var i = 1; i <= 10; i++) m["F" + i] = ((ushort)(0x3A + i), false);
        for (var i = 13; i <= 23; i++) m["F" + i] = ((ushort)(0x64 + i - 13), false);
        return m;
    }
}
