using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Pcc.Remote.Control;

/// Dedicated high-priority input engine implementing the v1.5 binary protocol:
/// - Sequence guard on DC_FAST opcodes (u16 wrap-safe)
/// - SendInput (Mouse Rel/Abs Virtual Desktop, Wheel V/H, Scancode + Extended, Unicode surrogate pairs)
/// - SyntheticTouch (PT_TOUCH native multi-touch + 1500 ms watchdog)
/// - ActiveInputs state machine with reverse-order ReleaseAll (TOUCH_CANCEL -> MOUSE_UP -> KEY_UP)
/// - Ctrl+Alt+Del is only reported as available here: it goes through /api/remote/sas, which needs only the session (SECURITY.md) and logs it
/// - HOST_CURSOR_STATE (0x40) feedback emitter
public sealed class ControlEngine : IDisposable
{
    readonly struct WorkItem
    {
        public readonly Action Run;
        public WorkItem(Action run) => Run = run;
    }

    readonly BlockingCollection<WorkItem> _queue = new(512);
    readonly Thread _thread;
    readonly System.Threading.Timer _watchdog;
    readonly SyntheticTouch _touch;
    readonly Action<byte[]>? _emitCursor;
    readonly Lock _stateGate = new();

    // Active input tracking for anti-stuck release
    readonly HashSet<(ushort Scan, bool Extended)> _heldKeys = [];
    readonly HashSet<byte> _heldButtons = [];

    // Per-opcode u16 sequence guards for unreliable DC_FAST packets
    ushort _lastMoveRelSeq, _lastMoveAbsSeq, _lastWheelSeq, _cursorSeq;
    bool _hasMoveRelSeq, _hasMoveAbsSeq, _hasWheelSeq;

    long _lastAttach;
    // input thread only
    long _lastCursorEmit;
    bool _cursorDirty;
    int _cursorWaitMs = 16;
    bool _disposed;

    // Modifier scancode table matching spec KEY_MOD_SYNC mask bit order:
    // bit0=CtrlL, bit1=ShiftL, bit2=AltL, bit3=WinL, bit4=CtrlR, bit5=ShiftR, bit6=AltR, bit7=WinR
    static readonly (ushort Scan, bool Extended)[] ModScancodes =
    [
        (0x1D, false), // CtrlL
        (0x2A, false), // ShiftL
        (0x38, false), // AltL
        (0x5B, true),  // WinL
        (0x1D, true),  // CtrlR
        (0x36, false), // ShiftR
        (0x38, true),  // AltR
        (0x5C, true),  // WinR
    ];

    public bool NativeTouchAvailable => _touch.Available;
    public bool SasAvailable => CanSendSas();
    public int HeldKeyCount { get { lock (_stateGate) return _heldKeys.Count; } }
    public int HeldButtonCount { get { lock (_stateGate) return _heldButtons.Count; } }

    public ControlEngine(Action<byte[]>? emitCursor = null)
    {
        _emitCursor = emitCursor;
        _touch = new SyntheticTouch();
        _thread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "pcc-control-input",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
        _watchdog = new System.Threading.Timer(_ => OnWatchdogTick(), null, 500, 500);
    }

    /// Processes a raw binary packet from WebRTC DataChannel (chan 0 = reliable, chan 1 = fast) or WebSocket binary fallback.
    public bool HandlePacket(ReadOnlySpan<byte> data, bool unreliable)
    {
        if (_disposed || !BinaryInputProtocol.TryDecode(data, out var msg)) return false;

        switch (msg.Opcode)
        {
            case InputOpcode.MouseMoveRel:
                if (!AcceptSeq(msg.Seq, ref _lastMoveRelSeq, ref _hasMoveRelSeq) && unreliable) return true; // as below
                EnqueueFast(() => { InjectMouseRel(msg.Dx, msg.Dy); _cursorDirty = true; });
                Streamer.NotifyInput();
                return true;

            case InputOpcode.MouseMoveAbs:
                // the reliable ones count too: a move left behind on the fast channel must not pull the pointer back after a click
                if (!AcceptSeq(msg.Seq, ref _lastMoveAbsSeq, ref _hasMoveAbsSeq) && unreliable) return true;
                EnqueueFast(() => { InjectMouseAbs(msg.X, msg.Y); _cursorDirty = true; });
                Streamer.NotifyInput();
                return true;

            case InputOpcode.MouseWheel:
                if (unreliable && !AcceptSeq(msg.Seq, ref _lastWheelSeq, ref _hasWheelSeq)) return true;
                EnqueueFast(() => InjectWheel(msg.Dx, msg.Dy));
                Streamer.NotifyInput();
                return true;

            case InputOpcode.MouseButton:
                EnqueueMust(() => InjectMouseButton(msg.Button, msg.Down));
                Streamer.NotifyInput();
                return true;

            case InputOpcode.KeyScancode:
                EnqueueMust(() => InjectScancode(msg.Scancode, msg.Extended, msg.Down));
                Streamer.NotifyInput();
                return true;

            case InputOpcode.KeyUnicode:
                if (!string.IsNullOrEmpty(msg.Text))
                {
                    var text = msg.Text;
                    EnqueueMust(() => InjectUnicode(text));
                    Streamer.NotifyInput();
                }
                return true;

            case InputOpcode.KeyModSync:
                EnqueueMust(() => SyncModifiers(msg.ModMask));
                return true;

            case InputOpcode.TouchFrame:
                if (msg.Contacts is { Length: > 0 } contacts)
                {
                    var hasDiscrete = false;
                    foreach (var c in contacts)
                    {
                        if (c.State != TouchContactState.Move) { hasDiscrete = true; break; }
                    }
                    void DoTouch()
                    {
                        var (sx, sy, sw, sh) = Streamer.Screen;
                        if (sw <= 0 || sh <= 0) return;
                        EnsureDeskAttached();
                        _touch.Inject(contacts, sx, sy, sw, sh);
                    }
                    if (hasDiscrete) EnqueueMust(DoTouch);
                    else EnqueueFast(DoTouch);
                    Streamer.NotifyInput();
                }
                return true;

            case InputOpcode.SystemCmd:
                HandleSystemCommand(msg.SysCmd);
                return true;

            default:
                return false;
        }
    }

    /// Resets sequence guards after a transport reconnect so new u16 sequences are never dropped.
    public void ResetSequences()
    {
        lock (_stateGate)
        {
            _hasMoveRelSeq = false;
            _hasMoveAbsSeq = false;
            _hasWheelSeq = false;
        }
    }

    /// Releases every active input in reverse safety order: TOUCH_CANCEL -> MOUSE_UP -> KEY_UP.
    public void ReleaseAll() => EnqueueMust(ReleaseHeld);

    /// On the input thread, so presses still in the queue when the release was asked for are released too.
    void ReleaseHeld()
    {
        List<byte> buttons;
        List<(ushort Scan, bool Extended)> keys;
        lock (_stateGate)
        {
            buttons = [.. _heldButtons];
            keys = [.. _heldKeys];
            _heldButtons.Clear();
            _heldKeys.Clear();
        }

        EnsureDeskAttached();
        _touch.CancelAll();
        foreach (var b in buttons) SendBatch(MakeMouseButton(b, false));
        foreach (var k in keys) SendBatch(MakeKeyScancode(k.Scan, k.Extended, false));
    }

    void HandleSystemCommand(SystemCommand cmd)
    {
        switch (cmd)
        {
            case SystemCommand.ReleaseAll:
                ReleaseAll();
                break;
            case SystemCommand.SendSas: // only through /api/remote/sas, which writes it to the event log
            case SystemCommand.SwitchMonitor: // JSON cfg
                break;
        }
    }

    void OnWatchdogTick()
    {
        // on the input thread: injection needs the desktop it is attached to
        if (!_disposed && _touch.ActiveCount > 0) EnqueueFast(() => { EnsureDeskAttached(); _touch.CancelStaleContacts(); });
    }

    bool AcceptSeq(ushort seq, ref ushort lastSeen, ref bool hasSeen)
    {
        lock (_stateGate)
        {
            if (!BinaryInputProtocol.IsSeqNewer(seq, lastSeen, hasSeen)) return false;
            lastSeen = seq;
            hasSeen = true;
            return true;
        }
    }

    void EnqueueFast(Action a) { try { _queue.TryAdd(new WorkItem(a)); } catch (InvalidOperationException) { } }
    void EnqueueMust(Action a) { try { _queue.TryAdd(new WorkItem(a), 250); } catch (InvalidOperationException) { } }

    void RunLoop()
    {
        while (true)
        {
            if (_queue.TryTake(out var item, _cursorDirty ? _cursorWaitMs : Timeout.Infinite))
            {
                try { item.Run(); } catch { }
                if (_cursorDirty && Environment.TickCount64 - _lastCursorEmit >= _cursorWaitMs) EmitCursor();
                continue;
            }
            if (_queue.IsCompleted) break;
            // the pointer came to rest: Windows applies SendInput a moment later, so only now is the position final
            if (EmitCursor()) _cursorDirty = false;
        }
        try { ReleaseHeld(); } catch { }
        Desk.Detach();
    }

    void EnsureDeskAttached()
    {
        if (Environment.TickCount64 - _lastAttach > 200)
        {
            Desk.Attach();
            _lastAttach = Environment.TickCount64;
        }
    }

    void SendBatch(params INPUT[] batch)
    {
        if (batch.Length == 0) return;
        EnsureDeskAttached();
        if (SendInput((uint)batch.Length, batch, Marshal.SizeOf<INPUT>()) == 0)
        {
            Desk.Attach();
            _lastAttach = Environment.TickCount64;
            SendInput((uint)batch.Length, batch, Marshal.SizeOf<INPUT>());
        }
    }

    void InjectMouseRel(int dx, int dy)
    {
        dx = Math.Clamp(dx, -8192, 8192);
        dy = Math.Clamp(dy, -8192, 8192);
        if (dx == 0 && dy == 0) return;
        SendBatch(Mouse(0x0001, dx, dy, 0));
    }

    void InjectMouseAbs(ushort wireX, ushort wireY)
    {
        var (sx, sy, sw, sh) = Streamer.Screen;
        if (sw <= 0 || sh <= 0) return;
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77);
        int vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        var px = sx + (wireX / 65535.0) * Math.Max(1, sw - 1);
        var py = sy + (wireY / 65535.0) * Math.Max(1, sh - 1);
        var nx = (int)Math.Round((px - vx) * 65535.0 / Math.Max(1, vw - 1));
        var ny = (int)Math.Round((py - vy) * 65535.0 / Math.Max(1, vh - 1));
        SendBatch(Mouse(0x0001 | 0x8000 | 0x4000, nx, ny, 0));
    }

    void InjectMouseButton(byte button, bool down)
    {
        if (button > 4) return;
        lock (_stateGate)
        {
            if (down) _heldButtons.Add(button);
            else _heldButtons.Remove(button);
        }
        SendBatch(MakeMouseButton(button, down));
    }

    void InjectWheel(int dx, int dy)
    {
        // Note: Windows WHEEL_DELTA is 120 per notch. Spec sends standard Windows wheel units (+up / -down).
        if (dy != 0) SendBatch(Mouse(0x0800, 0, 0, dy));
        if (dx != 0) SendBatch(Mouse(0x1000, 0, 0, dx));
    }

    void InjectScancode(ushort scan, bool extended, bool down)
    {
        if (scan == 0) return;
        var key = (scan, extended);
        lock (_stateGate)
        {
            if (down) _heldKeys.Add(key);
            else _heldKeys.Remove(key);
        }
        SendBatch(MakeKeyScancode(scan, extended, down));
    }

    void InjectUnicode(string text)
    {
        var batches = BuildUnicodeBatches(text);
        foreach (var b in batches)
        {
            EnsureDeskAttached();
            SendInput((uint)b.Length, b, Marshal.SizeOf<INPUT>());
        }
    }

    internal static List<INPUT[]> BuildUnicodeBatches(string s, int maxPerBatch = 64)
    {
        var batches = new List<INPUT[]>();
        var cur = new List<INPUT>(Math.Min(maxPerBatch, s.Length * 2));
        void Flush() { if (cur.Count > 0) { batches.Add([.. cur]); cur.Clear(); } }

        var normalized = s.Replace("\r\n", "\n");
        for (var i = 0; i < normalized.Length; i++)
        {
            var ch = normalized[i];
            if (ch == '\n' || ch == '\t')
            {
                if (cur.Count + 2 > maxPerBatch) Flush();
                var scan = (ushort)(ch == '\n' ? 0x1C : 0x0F);
                cur.Add(MakeKeyScancode(scan, false, true));
                cur.Add(MakeKeyScancode(scan, false, false));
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
                continue;
            }
            if (char.IsLowSurrogate(ch)) continue;
            if (cur.Count + 2 > maxPerBatch) Flush();
            cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 } } });
            cur.Add(new INPUT { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = 0x0004 | 0x0002 } } });
        }
        Flush();
        return batches;
    }

    void SyncModifiers(byte mask)
    {
        var toSend = new List<(ushort Scan, bool Extended, bool Down)>();
        lock (_stateGate)
        {
            for (var i = 0; i < ModScancodes.Length; i++)
            {
                var mod = ModScancodes[i];
                var want = (mask & (1 << i)) != 0;
                var held = _heldKeys.Contains(mod);
                if (want && !held) { _heldKeys.Add(mod); toSend.Add((mod.Scan, mod.Extended, true)); }
                else if (!want && held) { _heldKeys.Remove(mod); toSend.Add((mod.Scan, mod.Extended, false)); }
            }
        }
        foreach (var (scan, ext, down) in toSend) SendBatch(MakeKeyScancode(scan, ext, down));
    }

    /// Emits the current Windows cursor position immediately (e.g., on session connect / transport switch).
    public void EmitCursorNow() => EnqueueFast(() => { _cursorDirty = true; _lastCursorEmit = 0; });

    /// False when the position is not known yet (no stream, secure desktop): tried again, less often.
    bool EmitCursor()
    {
        if (_emitCursor is null) return true;
        _lastCursorEmit = Environment.TickCount64;
        _cursorWaitMs = 250;
        var (sx, sy, sw, sh) = Streamer.Screen;
        if (sw <= 0 || sh <= 0) return false;
        EnsureDeskAttached();
        if (!GetCursorPos(out var pt)) return false;
        _cursorWaitMs = 16;

        var u = Math.Clamp((pt.X - sx) / (double)Math.Max(1, sw - 1), 0, 1);
        var v = Math.Clamp((pt.Y - sy) / (double)Math.Max(1, sh - 1), 0, 1);
        var seq = unchecked(++_cursorSeq);
        var packet = BinaryInputProtocol.EncodeHostCursorState(
            seq, visible: true, shape: 0,
            x: (ushort)Math.Round(u * 65535.0),
            y: (ushort)Math.Round(v * 65535.0),
            monitorId: 0);
        try { _emitCursor(packet); } catch { }
        return true;
    }

    /// Ctrl+Alt+Del can only come from the installed service.
    static bool CanSendSas()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return id.IsSystem;
        }
        catch
        {
            return false;
        }
    }

    // Spec §4.2 button numbering: 0=Left, 1=Right, 2=Middle, 3=X1, 4=X2
    static INPUT MakeMouseButton(byte button, bool down) => button switch
    {
        0 => Mouse(down ? 0x0002u : 0x0004u, 0, 0, 0),
        1 => Mouse(down ? 0x0008u : 0x0010u, 0, 0, 0),
        2 => Mouse(down ? 0x0020u : 0x0040u, 0, 0, 0),
        3 or 4 => Mouse(down ? 0x0080u : 0x0100u, 0, 0, button - 2),
        _ => Mouse(down ? 0x0002u : 0x0004u, 0, 0, 0),
    };

    static INPUT Mouse(uint flags, int dx, int dy, int data) =>
        new() { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } } };

    static INPUT MakeKeyScancode(ushort scan, bool extended, bool down) =>
        new() { type = 1, u = new InputUnion { ki = new KEYBDINPUT { wScan = scan, dwFlags = 0x0008u | (extended ? 0x0001u : 0) | (down ? 0 : 0x0002u) } } };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watchdog.Dispose();
        _queue.CompleteAdding();
        if (_thread.Join(1000)) _queue.Dispose();
        _touch.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] internal struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Explicit)] internal struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] internal struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] internal struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
}
