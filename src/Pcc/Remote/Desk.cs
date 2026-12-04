using System.Runtime.InteropServices;
using System.Text;

namespace Pcc.Remote;

/// Follows the input desktop (Default ↔ Winlogon for lock screen and UAC). Capture and input threads call Attach before working.
public static class Desk
{
    [ThreadStatic] static IntPtr _handle;
    [ThreadStatic] static string? _name;
    [ThreadStatic] static IntPtr _initial;

    /// Attaches the calling thread to the current input desktop. Returns its name, or null if not reachable right now.
    public static string? Attach()
    {
        var d = OpenInputDesktop(0, false, 0x10000000 /* GENERIC_ALL */);
        if (d == IntPtr.Zero) return null;
        var name = Name(d);
        if (name == _name && _handle != IntPtr.Zero) { CloseDesktop(d); return name; }
        if (_initial == IntPtr.Zero) _initial = GetThreadDesktop(GetCurrentThreadId()); // not to be closed
        if (!SetThreadDesktop(d)) { CloseDesktop(d); return null; }
        if (_handle != IntPtr.Zero) CloseDesktop(_handle); // the old one is no longer this thread's desktop
        _handle = d;
        _name = name;
        return name;
    }

    /// Call at the end of a thread that attached: the handle outlives the thread otherwise. A thread cannot close the
    /// desktop it is on, so it goes back to its initial one first (fails, and keeps the handle, if it owns windows there).
    public static void Detach()
    {
        if (_handle == IntPtr.Zero) return;
        if (SetThreadDesktop(_initial)) CloseDesktop(_handle);
        _handle = IntPtr.Zero;
        _name = null;
    }

    /// Name of the desktop currently receiving input ("Default", "Winlogon", "Screen-saver"), or null.
    public static string? Current()
    {
        var d = OpenInputDesktop(0, false, 0x0001 /* DESKTOP_READOBJECTS */);
        if (d == IntPtr.Zero) return null;
        try { return Name(d); } finally { CloseDesktop(d); }
    }

    static string Name(IntPtr d)
    {
        var sb = new StringBuilder(256);
        GetUserObjectInformation(d, 2 /* UOI_NAME */, sb, sb.Capacity * 2, out _);
        return sb.ToString();
    }

    /// Physical pixels everywhere (DXGI and SendInput coordinates); harmless if already set.
    public static void DpiAware() => SetProcessDpiAwarenessContext(-4 /* PER_MONITOR_AWARE_V2 */);

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr desk);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desk);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint threadId);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int index, StringBuilder buf, int len, out int needed);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
}
