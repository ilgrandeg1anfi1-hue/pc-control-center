using System.Runtime.InteropServices;

namespace Pcc.Remote;

/// What Windows' SendInput takes. The mouse and the keyboard of the remote desktop are in Control/ControlEngine.cs.
static class Input
{
    /// One shortcut: pressed in order, let go in reverse. The codes are in Keys.Map.
    public static INPUT[] Shortcut(string[] codes)
    {
        INPUT Of(string code, bool down) { var (scan, extended) = Keys.Map[code]; return Key(scan, extended, down); }
        return [.. codes.Select(c => Of(c, true)), .. codes.Reverse().Select(c => Of(c, false))];
    }

    /// For the program in front, on a thread of its own attached to the desktop that has the input: it works on the lock screen and UAC too.
    public static void Press(INPUT[] all)
    {
        var t = new Thread(() => { Desk.Attach(); SendInput((uint)all.Length, all, Marshal.SizeOf<INPUT>()); Desk.Detach(); }) { IsBackground = true, Name = "pcc-keys" };
        t.Start();
        t.Join(1000);
    }

    public static INPUT Mouse(uint flags, int dx, int dy, int data) =>
        new() { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } } };

    public static INPUT Key(ushort scan, bool extended, bool down) =>
        new() { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = scan, dwFlags = 0x0008u | (extended ? 0x0001u : 0) | (down ? 0 : 0x0002u) } } };

    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Explicit)] public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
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
