using System.Runtime.InteropServices;

namespace Pcc.Core;

/// While it exists the PC does not go to sleep by itself: Windows only looks at mouse and keyboard, and would stop a file or a task half way with nobody
/// near to wake it. The screen can turn off and a sleep asked for works as usual. `powercfg /requests` shows the reason.
public sealed class KeepAwake : IDisposable
{
    IntPtr _request;

    public KeepAwake(string reason)
    {
        var context = new REASON_CONTEXT { Flags = 1 /* simple string */, Reason = "PC Control Center: " + reason };
        _request = PowerCreateRequest(ref context);
        if (_request != -1) PowerSetRequest(_request, 1 /* system required */);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _request, -1) is var r && r != -1) CloseHandle(r); // the request ends with it
    }

    [StructLayout(LayoutKind.Sequential)]
    struct REASON_CONTEXT { public uint Version, Flags; [MarshalAs(UnmanagedType.LPWStr)] public string Reason; public IntPtr Union1, Union2; } // as large as its other form
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT context);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerSetRequest(IntPtr request, int type);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
