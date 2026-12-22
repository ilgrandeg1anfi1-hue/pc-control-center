using System.Runtime.InteropServices;

namespace Pcc.Remote.Control;

/// Native Windows 10 1809+ multi-touch injection via CreateSyntheticPointerDevice + InjectSyntheticPointerInput.
/// Tracks active contacts and exposes stale contacts for the 1500 ms anti-stuck Touch Watchdog.
public sealed class SyntheticTouch : IDisposable
{
    public const int WatchdogTimeoutMs = 1500;
    const uint PtTouch = 0x02;
    const uint PointerFeedbackDefault = 1;

    const uint PointerFlagNew = 0x00000001;
    const uint PointerFlagInRange = 0x00000002;
    const uint PointerFlagInContact = 0x00000004;
    const uint PointerFlagDown = 0x00010000;
    const uint PointerFlagUpdate = 0x00020000;
    const uint PointerFlagUp = 0x00040000;
    const uint PointerFlagCanceled = 0x00008000;
    const uint TouchMaskContactArea = 0x00000001;
    const uint TouchMaskPressure = 0x00000004;

    readonly struct ActiveContact
    {
        public readonly uint PointerId;
        public readonly int X;
        public readonly int Y;
        public readonly long LastTick;

        public ActiveContact(uint pointerId, int x, int y, long lastTick)
        {
            PointerId = pointerId;
            X = x;
            Y = y;
            LastTick = lastTick;
        }
    }

    readonly Lock _gate = new();
    readonly Dictionary<byte, ActiveContact> _active = new();
    IntPtr _device;
    bool _available;
    bool _disposed;

    public bool Available => _available;
    public int ActiveCount { get { lock (_gate) return _active.Count; } }

    public SyntheticTouch()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            _available = false;
            return;
        }
        try
        {
            _device = CreateSyntheticPointerDevice(PtTouch, BinaryInputProtocol.MaxTouchContacts, PointerFeedbackDefault);
            _available = _device != IntPtr.Zero;
        }
        catch (EntryPointNotFoundException)
        {
            _available = false;
        }
        catch (DllNotFoundException)
        {
            _available = false;
        }
    }

    /// Injects a batch of contacts mapped to physical virtual-desktop pixel coordinates.
    public bool Inject(ReadOnlySpan<TouchContact> contacts, int screenX, int screenY, int screenW, int screenH)
    {
        if (!_available || _disposed || contacts.IsEmpty || screenW <= 0 || screenH <= 0)
            return false;

        var now = Environment.TickCount64;
        var list = new List<POINTER_TYPE_INFO>(contacts.Length);

        lock (_gate)
        {
            if (_disposed) return false;

            foreach (var c in contacts)
            {
                var px = screenX + (int)Math.Round(c.X / 65535.0 * Math.Max(1, screenW - 1));
                var py = screenY + (int)Math.Round(c.Y / 65535.0 * Math.Max(1, screenH - 1));
                var pid = (uint)c.Id;

                uint flags;
                switch (c.State)
                {
                    case TouchContactState.Down:
                        flags = PointerFlagDown | PointerFlagInRange | PointerFlagInContact | PointerFlagNew;
                        _active[c.Id] = new ActiveContact(pid, px, py, now);
                        break;
                    case TouchContactState.Move:
                        // moves travel on the unordered channel: one that arrives after its own release must not press again
                        if (!_active.ContainsKey(c.Id)) continue;
                        flags = PointerFlagUpdate | PointerFlagInRange | PointerFlagInContact;
                        _active[c.Id] = new ActiveContact(pid, px, py, now);
                        break;
                    case TouchContactState.Up:
                        // already lifted by the watchdog: Windows refuses the whole frame, with the other fingers in it
                        if (!_active.Remove(c.Id)) continue;
                        flags = PointerFlagUp;
                        break;
                    case TouchContactState.Cancel:
                    default:
                        if (!_active.Remove(c.Id)) continue;
                        flags = PointerFlagUp | PointerFlagCanceled;
                        break;
                }

                var halfW = Math.Max(2, (int)c.Width / 2);
                var halfH = Math.Max(2, (int)c.Height / 2);
                var info = new POINTER_TYPE_INFO
                {
                    type = PtTouch,
                    touchInfo = new POINTER_TOUCH_INFO
                    {
                        pointerInfo = new POINTER_INFO
                        {
                            pointerType = PtTouch,
                            pointerId = pid,
                            pointerFlags = flags,
                            ptPixelLocation = new POINT { X = px, Y = py },
                        },
                        touchMask = TouchMaskContactArea | TouchMaskPressure,
                        rcContact = new RECT
                        {
                            Left = px - halfW,
                            Top = py - halfH,
                            Right = px + halfW,
                            Bottom = py + halfH,
                        },
                        pressure = c.Pressure == 0 ? 512u : (uint)(c.Pressure * 4),
                    }
                };
                list.Add(info);
            }

            if (list.Count == 0) return true;
            // a touch frame describes every finger on the screen: the ones that did not change go in as updates
            foreach (var ac in _active.Values)
                if (!list.Exists(i => i.touchInfo.pointerInfo.pointerId == ac.PointerId))
                    list.Add(MakeInfo(ac, PointerFlagUpdate | PointerFlagInRange | PointerFlagInContact));
            var arr = list.ToArray();
            return InjectSyntheticPointerInput(_device, arr, (uint)arr.Length);
        }
    }

    /// Releases contacts that received no updates for more than WatchdogTimeoutMs (1500 ms).
    public int CancelStaleContacts(long? nowTick = null)
    {
        if (!_available || _disposed) return 0;
        var now = nowTick ?? Environment.TickCount64;
        var stale = new List<POINTER_TYPE_INFO>();

        lock (_gate)
        {
            if (_disposed || _active.Count == 0) return 0;
            List<byte>? removeIds = null;
            foreach (var (id, ac) in _active)
            {
                if (now - ac.LastTick >= WatchdogTimeoutMs)
                {
                    removeIds ??= [];
                    removeIds.Add(id);
                    stale.Add(MakeInfo(ac, PointerFlagUp | PointerFlagCanceled));
                }
            }
            if (removeIds is not null)
            {
                foreach (var id in removeIds) _active.Remove(id);
            }
            if (stale.Count > 0)
            {
                var arr = stale.ToArray();
                InjectSyntheticPointerInput(_device, arr, (uint)arr.Length);
            }
        }
        return stale.Count;
    }

    /// Immediately cancels every active synthetic touch contact (disconnect / RELEASE_ALL).
    public void CancelAll()
    {
        if (!_available || _disposed) return;
        lock (_gate)
        {
            if (_active.Count == 0) return;
            var arr = new POINTER_TYPE_INFO[_active.Count];
            var i = 0;
            foreach (var ac in _active.Values) arr[i++] = MakeInfo(ac, PointerFlagUp | PointerFlagCanceled);
            _active.Clear();
            InjectSyntheticPointerInput(_device, arr, (uint)arr.Length);
        }
    }

    static POINTER_TYPE_INFO MakeInfo(ActiveContact ac, uint flags) => new()
    {
        type = PtTouch,
        touchInfo = new POINTER_TOUCH_INFO
        {
            pointerInfo = new POINTER_INFO
            {
                pointerType = PtTouch,
                pointerId = ac.PointerId,
                pointerFlags = flags,
                ptPixelLocation = new POINT { X = ac.X, Y = ac.Y },
            }
        }
    };

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            CancelAll();
            _disposed = true;
            if (_device != IntPtr.Zero)
            {
                try { DestroySyntheticPointerDevice(_device); } catch { }
                _device = IntPtr.Zero;
            }
            _available = false;
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_INFO
    {
        public uint pointerType;
        public uint pointerId;
        public uint frameId;
        public uint pointerFlags;
        public IntPtr sourceDevice;
        public IntPtr hwndTarget;
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public uint dwTime;
        public uint historyCount;
        public int InputData;
        public uint dwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_TOUCH_INFO
    {
        public POINTER_INFO pointerInfo;
        public uint touchFlags;
        public uint touchMask;
        public RECT rcContact;
        public RECT rcContactRaw;
        public uint orientation;
        public uint pressure;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_TYPE_INFO
    {
        public uint type;
        public POINTER_TOUCH_INFO touchInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr CreateSyntheticPointerDevice(uint pointerType, uint maxCount, uint mode);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool InjectSyntheticPointerInput(IntPtr device, POINTER_TYPE_INFO[] pointerInfo, uint count);

    [DllImport("user32.dll")]
    static extern void DestroySyntheticPointerDevice(IntPtr device);
}
