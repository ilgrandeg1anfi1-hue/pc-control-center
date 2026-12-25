using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Pcc.Remote;

/// Primary monitor resolution. A change is applied without saving and reverted after 15 s unless confirmed,
/// so a mode the monitor cannot show never leaves the user with a black screen.
public static class Display
{
    public sealed record Mode(int Width, int Height, int Hz);
    public sealed record State(Mode Current, List<Mode> Modes, int? RevertIn);

    const int RevertSeconds = 15;
    static readonly Lock Gate = new();
    static CancellationTokenSource? _pending;
    static long _deadline;

    public static State Get() => OnDesk(() =>
    {
        var cur = Read(-1 /* ENUM_CURRENT_SETTINGS */) ?? throw new InvalidOperationException("Monitor not found");
        var modes = new List<Mode>();
        for (var i = 0; Read(i) is { } m; i++)
            if (m.dmBitsPerPel == 32 && m.dmPelsWidth >= 800) modes.Add(new Mode((int)m.dmPelsWidth, (int)m.dmPelsHeight, (int)m.dmDisplayFrequency));
        int? left;
        lock (Gate) left = _pending is null ? null : (int)Math.Max(0, (_deadline - Environment.TickCount64) / 1000);
        return new State(new Mode((int)cur.dmPelsWidth, (int)cur.dmPelsHeight, (int)cur.dmDisplayFrequency),
            modes.Distinct().OrderByDescending(m => m.Width * m.Height).ThenByDescending(m => m.Hz).ToList(), left);
    });

    /// Applies a mode for this session only; it reverts by itself unless Confirm() is called within 15 s.
    public static string? Set(Mode want) => OnDesk(() =>
    {
        DEVMODE? match = null;
        for (var i = 0; Read(i) is { } m; i++)
            if (m.dmBitsPerPel == 32 && m.dmPelsWidth == want.Width && m.dmPelsHeight == want.Height && m.dmDisplayFrequency == want.Hz) { match = m; break; }
        if (match is not { } dm) return "Mode not supported by the monitor";
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_BITSPERPEL;
        var r = ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, 0 /* dynamic, not saved */, IntPtr.Zero);
        if (r != 0) return $"Change failed (code {r})";
        lock (Gate)
        {
            var prev = _pending;
            var cts = _pending = new CancellationTokenSource();
            prev?.Cancel();
            prev?.Dispose();
            _deadline = Environment.TickCount64 + RevertSeconds * 1000;
            _ = Task.Delay(RevertSeconds * 1000, cts.Token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                lock (Gate) if (_pending == cts) _pending = null; else return;
                cts.Dispose();
                OnDesk(() => ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero)); // back to the saved mode
            }, TaskScheduler.Default);
        }
        return null;
    });

    /// Keeps the new mode (saved, survives reboot).
    public static string? Confirm() => OnDesk(() =>
    {
        lock (Gate)
        {
            if (_pending is null) return "No change to confirm";
            _pending.Cancel();
            _pending.Dispose();
            _pending = null;
        }
        if (Read(-1) is not { } cur) return "Monitor not found";
        cur.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_BITSPERPEL;
        var r = ChangeDisplaySettingsEx(null, ref cur, IntPtr.Zero, 0x1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero);
        return r == 0 ? null : $"Saving failed (code {r})";
    });

    public static void Revert() => OnDesk(() =>
    {
        lock (Gate) { _pending?.Cancel(); _pending?.Dispose(); _pending = null; }
        return ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
    });

    static DEVMODE? Read(int i, string? device = null)
    {
        var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(device, i, ref dm) ? dm : null;
    }

    /// Displays that are part of the desktop: Windows name (\\.\DISPLAYn), graphics adapter and the monitor's address on it.
    internal static List<(string Name, string Adapter, int Uid)> Attached()
    {
        var list = new List<(string, string, int)>();
        var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
            if ((d.StateFlags & 1 /* ATTACHED_TO_DESKTOP */) != 0)
            {
                var m = new DISPLAY_DEVICE { cb = d.cb };
                var uid = EnumDisplayDevices(d.DeviceName, 0, ref m, 1 /* its path: …&UID257#… */) ? Regex.Match(m.DeviceID, @"&UID(\d{1,9})#", RegexOptions.IgnoreCase) : Match.Empty;
                list.Add((d.DeviceName, d.DeviceString, uid.Success ? int.Parse(uid.Groups[1].Value) : -1));
            }
        return list;
    }

    /// All the connected monitors as one wide desktop.
    internal static void Extend() => OnDesk(() => SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, 0x84 /* SDC_APPLY | SDC_TOPOLOGY_EXTEND */));

    internal static readonly string[] Sides = ["right", "left", "above", "below"];

    /// Size of one display and its side of all the others (null: where it is), for this session only; taller than wide = turned to portrait. The others stay where they are.
    internal static string? Place(string device, int w, int h, string? side) => OnDesk(() =>
    {
        if (Read(-1, device) is not { } dm) return "Virtual monitor not found";
        var others = Attached().Where(d => d.Name != device).Select(d => Read(-1, d.Name)).OfType<DEVMODE>()
            .Select(m => new Rectangle(m.dmPositionX, m.dmPositionY, (int)m.dmPelsWidth, (int)m.dmPelsHeight)).ToList();
        var at = side is null ? new Point(dm.dmPositionX, dm.dmPositionY) : others.Count > 0 ? Beside(others, w, h, side) : Point.Empty;
        var portrait = h > w;
        if (dm.dmPelsWidth == w && dm.dmPelsHeight == h && (dm.dmDisplayOrientation == 1) == portrait && dm.dmPositionX == at.X && dm.dmPositionY == at.Y) return null;
        (dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayOrientation) = ((uint)w, (uint)h, portrait ? 1u : 0u); // 1 = DMDO_90
        (dm.dmPositionX, dm.dmPositionY) = (at.X, at.Y);
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYORIENTATION | DM_POSITION;
        var r = ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, 0, IntPtr.Zero);
        return r == 0 ? null : $"The virtual monitor did not accept this resolution or position (code {r})";
    });

    /// Top-left corner of a w x h display on one side of the monitors there are: past the outermost one, so it covers none, and centred on
    /// it, so the pointer can cross (the main monitor, at 0,0, when several reach as far).
    internal static Point Beside(List<Rectangle> others, int w, int h, string side)
    {
        Func<Rectangle, int> reach = side switch { "left" => r => -r.Left, "above" => r => -r.Top, "below" => r => r.Bottom, _ => r => r.Right };
        var m = others.OrderByDescending(reach).ThenBy(r => r.Location == Point.Empty ? 0 : 1).First();
        int x = m.X + (m.Width - w) / 2, y = m.Y + (m.Height - h) / 2;
        return side switch { "left" => new(m.Left - w, y), "above" => new(x, m.Top - h), "below" => new(x, m.Bottom), _ => new(m.Right, y) };
    }

    // display APIs act on the calling thread's desktop: run on a thread attached to the input desktop
    static T OnDesk<T>(Func<T> f)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() => { try { Desk.Attach(); result = f(); } catch (Exception e) { error = e; } finally { Desk.Detach(); } });
        t.Start();
        t.Join();
        if (error is not null) throw error;
        return result;
    }

    const uint DM_POSITION = 0x20, DM_DISPLAYORIENTATION = 0x80, DM_BITSPERPEL = 0x40000, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string? device, uint index, ref DISPLAY_DEVICE d, uint flags);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint paths, IntPtr p, uint modes, IntPtr m, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string? device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, IntPtr dm, IntPtr hwnd, uint flags, IntPtr param);
}
