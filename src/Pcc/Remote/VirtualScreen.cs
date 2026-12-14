using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pcc.Remote;

/// The viewer's device as a second monitor of the PC: a virtual display that exists only while someone watches it. Needs the Parsec Virtual
/// Display Driver (signed, installed apart); its interface is the one documented by github.com/nomi-san/parsec-vdd.
/// The driver unplugs the display by itself about a second after the last ping: it never outlives this process.
public static class VirtualScreen
{
    const uint Add = 0x22E004, Remove = 0x22A008, Ping = 0x22A00C;
    static readonly Guid Interface = new("00b41627-04c4-429e-a26e-0265cf50c8fa");
    static readonly TimeSpan Linger = TimeSpan.FromSeconds(5); // a viewer that reconnects finds its windows where they were

    static readonly Lock Gate = new();
    static SafeFileHandle? _driver;
    static Thread? _pinger;
    static CancellationTokenSource? _pingCts;
    static int _index, _users;
    static string? _device;
    static System.Threading.Timer? _unplug;

    public static bool Installed => DriverPath() is not null;

    /// One more viewer wants it: every call needs its Release.
    public static void Acquire() { lock (Gate) { _users++; _unplug?.Dispose(); _unplug = null; } }

    /// now: the viewer left for good, nobody is about to reconnect. Either way it stays if another viewer has it by then.
    public static void Release(bool now = false)
    {
        lock (Gate)
        {
            if (_users <= 0) return;
            if (--_users > 0) return;
            _unplug?.Dispose();
            _unplug = new(_ => { lock (Gate) if (_users == 0) { Unplug(); _unplug?.Dispose(); _unplug = null; } }, null, now ? TimeSpan.Zero : Linger, Timeout.InfiniteTimeSpan);
        }
    }

    /// Plugs it in if needed and sets its size (taller than wide = portrait) and its side of the PC's monitors. Returns its Windows name (\\.\DISPLAYn).
    public static string Show(int width, int height, string side)
    {
        lock (Gate)
        {
            if (_device is null || !Display.Attached().Any(d => d.Name == _device)) { Unplug(); Plug(); }
            if (Display.Place(_device!, width, height, side) is { } error) throw new InvalidOperationException(error);
            return _device!;
        }
    }

    static void Plug()
    {
        var path = DriverPath() ?? throw new InvalidOperationException("The PC is missing the virtual monitor driver (Parsec Virtual Display Driver)");
        var h = CreateFile(path, 0xC0000000 /* read + write */, 3, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
        if (h.IsInvalid) throw new InvalidOperationException($"The virtual monitor driver does not respond (code {Marshal.GetLastPInvokeError()})");
        var before = Display.Attached().Select(d => d.Name).ToHashSet();
        _driver = h;
        // refused for a moment after one was unplugged (leaving and coming straight back)
        for (var i = 0; (_index = Control(h, Add, 0)) < 0 && i < 15; i++) Thread.Sleep(200);
        if (_index < 0) { h.Dispose(); _driver = null; throw new InvalidOperationException("The driver did not create the virtual monitor"); }
        var cts = new CancellationTokenSource();
        _pingCts = cts;
        var token = cts.Token;
        _pinger = new Thread(() =>
        {
            try { while (!token.IsCancellationRequested) { Control(h, Ping, 0); Thread.Sleep(100); } }
            catch (ObjectDisposedException) { }
        }) { IsBackground = true, Name = "pcc-vdd" };
        _pinger.Start();
        for (var i = 0; i < 50; i++)
        {
            Thread.Sleep(100);
            if (Display.Attached().FirstOrDefault(d => !before.Contains(d.Name) && d.Adapter.Contains("Parsec", StringComparison.OrdinalIgnoreCase)) is { Name: not null } d) { _device = d.Name; return; }
            if (i == 14) Display.Extend(); // Windows remembered it as duplicated or off
        }
        Unplug();
        throw new InvalidOperationException("Windows did not activate the virtual monitor");
    }

    static void Unplug()
    {
        if (_driver is not { } h) return;
        Control(h, Remove, (_index & 0xFF) << 8 | _index >> 8 & 0xFF); // 16-bit big-endian index
        var cts = _pingCts;
        _pingCts = null;
        cts?.Cancel();
        _pinger?.Join(1000);
        cts?.Dispose();
        h.Dispose();
        var device = _device;
        _driver = null; _device = null;
        for (var i = 0; i < 20 && device is not null && Display.Attached().Any(d => d.Name == device); i++) Thread.Sleep(100); // Windows takes a moment to let it go
    }

    static int Control(SafeFileHandle h, uint code, int data)
    {
        var input = new byte[32];
        BitConverter.TryWriteBytes(input, data);
        return DeviceIoControl(h, code, input, input.Length, out var result, 4, out _, IntPtr.Zero) ? result : -1;
    }

    static string? DriverPath()
    {
        var id = Interface;
        if (CM_Get_Device_Interface_List_Size(out var len, ref id, null, 0) != 0 || len <= 1) return null;
        var buf = new char[len];
        if (CM_Get_Device_Interface_List(ref id, null, buf, len, 0) != 0) return null;
        var first = new string(buf).Split('\0')[0];
        return first.Length > 0 ? first : null;
    }

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_Size(out int len, ref Guid id, string? device, uint flags);
    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List(ref Guid id, string? device, [Out] char[] buf, int len, uint flags);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int inLen, out int output, int outLen, out int returned, IntPtr overlapped);
}
