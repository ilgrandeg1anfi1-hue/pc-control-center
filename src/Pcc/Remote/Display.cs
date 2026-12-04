using System.Runtime.InteropServices;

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
        var cur = Read(-1 /* ENUM_CURRENT_SETTINGS */) ?? throw new InvalidOperationException("Monitor non trovato");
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
        if (match is not { } dm) return "Modalità non supportata dal monitor";
        dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_BITSPERPEL;
        var r = ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, 0 /* dynamic, not saved */, IntPtr.Zero);
        if (r != 0) return $"Cambio non riuscito (codice {r})";
        lock (Gate)
        {
            _pending?.Cancel();
            var cts = _pending = new CancellationTokenSource();
            _deadline = Environment.TickCount64 + RevertSeconds * 1000;
            _ = Task.Delay(RevertSeconds * 1000, cts.Token).ContinueWith(t =>
            {
                if (t.IsCanceled) return;
                lock (Gate) if (_pending == cts) _pending = null; else return;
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
            if (_pending is null) return "Nessun cambio da confermare";
            _pending.Cancel();
            _pending = null;
        }
        var cur = Read(-1)!.Value;
        cur.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY | DM_BITSPERPEL;
        var r = ChangeDisplaySettingsEx(null, ref cur, IntPtr.Zero, 0x1 /* CDS_UPDATEREGISTRY */, IntPtr.Zero);
        return r == 0 ? null : $"Salvataggio non riuscito (codice {r})";
    });

    public static void Revert() => OnDesk(() =>
    {
        lock (Gate) { _pending?.Cancel(); _pending = null; }
        return ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
    });

    static DEVMODE? Read(int i)
    {
        var dm = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
        return EnumDisplaySettings(null, i, ref dm) ? dm : null;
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

    const uint DM_BITSPERPEL = 0x40000, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string? device, int mode, ref DEVMODE dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr param);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string? device, IntPtr dm, IntPtr hwnd, uint flags, IntPtr param);
}
