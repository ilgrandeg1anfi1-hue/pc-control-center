// Spike (throwaway): can a SYSTEM process in the console session capture the lock screen / UAC
// (Winlogon secure desktop) with DXGI duplication, and inject input there?
//   lockscreen launch   -> run as SYSTEM in session 0 (scheduled task): starts "capture" as SYSTEM in the console session
//   lockscreen capture  -> follows the input desktop for 10 minutes, logs stats only (no images saved)
// Log: C:\ProgramData\PCCSpike\lockscreen.log
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

var logDir = @"C:\ProgramData\PCCSpike"; Directory.CreateDirectory(logDir);
var logPath = Path.Combine(logDir, "lockscreen.log");
void Log(string s) { var l = $"{DateTime.Now:HH:mm:ss.fff} [{Environment.ProcessId}] {s}"; Console.WriteLine(l); File.AppendAllText(logPath, l + Environment.NewLine); }

if (args.Length > 0 && args[0] == "launch") {
    try {
        Log($"launch as {Environment.UserName}, session {Native.ProcessSession()}");
        if (!Native.OpenProcessToken(Native.GetCurrentProcess(), 0x02 | 0x08 | 0x01 | 0x100 /*DUPLICATE|QUERY|ASSIGN_PRIMARY|ADJUST_DEFAULT*/, out var tok)) throw new Win32Exception();
        if (!Native.DuplicateTokenEx(tok, 0x02000000 /*MAXIMUM_ALLOWED*/, IntPtr.Zero, 2 /*Impersonation*/, 1 /*Primary*/, out var dup)) throw new Win32Exception();
        uint session = Native.WTSGetActiveConsoleSessionId();
        if (!Native.SetTokenInformation(dup, 12 /*TokenSessionId*/, ref session, 4)) throw new Win32Exception();
        var si = new Native.STARTUPINFO { cb = Marshal.SizeOf<Native.STARTUPINFO>(), lpDesktop = @"winsta0\default" };
        var cmd = new StringBuilder($"\"{Environment.ProcessPath}\" capture");
        if (!Native.CreateProcessAsUser(dup, null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000 /*CREATE_NO_WINDOW*/, IntPtr.Zero, null, ref si, out var pi)) throw new Win32Exception();
        Log($"capture helper started in console session {session}, pid {pi.dwProcessId}");
    } catch (Exception e) { Log("launch failed: " + e.Message); }
    return;
}

// ---------- capture mode ----------
Log($"capture as {Environment.UserName}, session {Native.ProcessSession()}");
var end = DateTime.Now.AddMinutes(10);
string lastDesk = "";
while (DateTime.Now < end) {
    var desk = Native.OpenInputDesktop(0, false, 0x10000000 /*GENERIC_ALL*/);
    if (desk == IntPtr.Zero) { Log($"OpenInputDesktop failed {Marshal.GetLastWin32Error()}"); Thread.Sleep(500); continue; }
    if (!Native.SetThreadDesktop(desk)) { Log($"SetThreadDesktop failed {Marshal.GetLastWin32Error()}"); Native.CloseDesktop(desk); Thread.Sleep(500); continue; }
    var name = Native.DesktopName(desk);
    if (name != lastDesk) { Log($"input desktop -> {name}"); lastDesk = name; }
    try { CaptureUntilLost(name); }
    catch (Exception e) { Log($"[{name}] capture error: {e.Message}"); Thread.Sleep(500); }
    Native.CloseDesktop(desk);
}
Log("capture helper exiting (10 min elapsed)");

void CaptureUntilLost(string desk) {
    D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
        [FeatureLevel.Level_11_0], out ID3D11Device? device, out ID3D11DeviceContext? ctx).CheckError();
    using var _d = device; using var _c = ctx;
    using var dxgi = device!.QueryInterface<IDXGIDevice>();
    using var adapter = dxgi.GetAdapter();
    adapter.EnumOutputs(0, out IDXGIOutput? output).CheckError();
    using var o1 = output!.QueryInterface<IDXGIOutput1>();
    using var dupl = o1.DuplicateOutput(device);
    var w = dupl.Description.ModeDescription.Width; var h = dupl.Description.ModeDescription.Height;
    using var staging = device.CreateTexture2D(new Texture2DDescription {
        Width = w, Height = h, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0),
        Usage = ResourceUsage.Staging, CPUAccessFlags = CpuAccessFlags.Read });
    Log($"[{desk}] duplication OK {w}x{h}");
    int frames = 0, timeouts = 0; var t0 = DateTime.Now;
    while (DateTime.Now < end) {
        var hr = dupl.AcquireNextFrame(500, out var info, out var res);
        if (hr.Code == unchecked((int)0x887A0027)) { timeouts++; } // WAIT_TIMEOUT
        else if (hr.Failure) { Log($"[{desk}] AcquireNextFrame 0x{hr.Code:X8} (access lost / desktop switch) after {frames} frames"); return; }
        else {
            frames++;
            if (frames == 1 || frames % 50 == 0) {
                using (var tex = res!.QueryInterface<ID3D11Texture2D>()) ctx!.CopyResource(staging, tex);
                var m = ctx!.Map(staging, 0, MapMode.Read);
                long sum = 0, n = 0, nonBlack = 0;
                for (int y = 0; y < h; y += 16) for (int x = 0; x < w; x += 16) {
                    int px = Marshal.ReadInt32(m.DataPointer + y * (int)m.RowPitch + x * 4);
                    int lum = ((px >> 16) & 255) + ((px >> 8) & 255) + (px & 255);
                    sum += lum; n++; if (lum > 30) nonBlack++;
                }
                ctx.Unmap(staging, 0);
                Log($"[{desk}] frame {frames}: mean luminance {sum / n / 3}, non-black {100 * nonBlack / n}%, SendInput(mouse +0) -> {Native.NudgeMouse()} (err {Marshal.GetLastWin32Error()})");
            }
            res!.Dispose(); dupl.ReleaseFrame();
        }
        if ((DateTime.Now - t0).TotalSeconds > 10) { Log($"[{desk}] {frames} frames, {timeouts} timeouts in 10 s"); t0 = DateTime.Now; frames = 0; timeouts = 0; }
        // leave when the input desktop changes (duplication may not report it immediately)
        var cur = Native.OpenInputDesktop(0, false, 0x0001 /*DESKTOP_READOBJECTS*/);
        if (cur != IntPtr.Zero) { var cn = Native.DesktopName(cur); Native.CloseDesktop(cur); if (cn != desk) return; }
    }
}

static class Native {
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid, out uint session);
    public static uint ProcessSession() { ProcessIdToSessionId((uint)Environment.ProcessId, out var s); return s; }
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool DuplicateTokenEx(IntPtr tok, uint access, IntPtr attrs, int level, int type, out IntPtr newTok);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool SetTokenInformation(IntPtr tok, int cls, ref uint info, int len);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct STARTUPINFO { public int cb; public string? lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)] public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool CreateProcessAsUser(IntPtr tok, string? app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetThreadDesktop(IntPtr desk);
    [DllImport("user32.dll")] public static extern bool CloseDesktop(IntPtr desk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int index, StringBuilder buf, int len, out int needed);
    public static string DesktopName(IntPtr d) { var sb = new StringBuilder(256); GetUserObjectInformation(d, 2 /*UOI_NAME*/, sb, 512, out _); return sb.ToString(); }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public MOUSEINPUT mi; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    // zero-distance relative move: tests whether injection is accepted on this desktop without moving anything
    public static uint NudgeMouse() => SendInput(1, [new INPUT { type = 0, mi = new MOUSEINPUT { dwFlags = 0x0001 /*MOVE*/ } }], Marshal.SizeOf<INPUT>());
}
