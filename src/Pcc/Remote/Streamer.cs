using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Pcc.Remote;

public sealed record StreamConfig(int MaxW, int MaxH, int Fps, int Kbps, bool Hardware = true, int Monitor = 0, string? Device = null);

/// Binary messages to the viewer. Byte 0 is the type.
static class Msg
{
    public const byte Video = 1;       // [1][flags: 1=key][f64 capture ms][Annex-B]
    public const byte CursorShape = 2; // [2][u16 w][u16 h][u16 hotX][u16 hotY][RGBA]
    public const byte CursorPos = 3;   // [3][u8 visible][f32 x][f32 y]  (0..1 of the screen)
    public const byte Audio = 4;       // [4][u32 rate][u8 channels][s16 PCM]
    public const byte Opus = 6;        // [6][one 20 ms Opus packet, 48 kHz stereo]
}

/// Captures the primary monitor, converts to NV12 on the GPU and encodes H.264 on a dedicated thread.
/// Follows the input desktop (lock screen, UAC): on a switch the whole pipeline is rebuilt on the new desktop.
public sealed class Streamer : IDisposable
{
    readonly Action<byte[]> _send;
    readonly Action<object> _info;
    readonly ILogger _log;
    readonly Thread _thread;
    readonly Queue<(double Ts, int Size, int Load, int Burst)> _inFlight = new(); // Load and Burst (RateControl) count those still on their way when it left
    readonly Stopwatch _clock = Stopwatch.StartNew();
    volatile StreamConfig _cfg;
    volatile bool _stop, _restart, _forceKey;
    volatile RateControl _rate;
    volatile int _newKbps; // set by acks, applied by the capture thread
    volatile Adapt _adapt = new();
    volatile object? _last; // the last info sent
    double _hardwareAt; // when the hardware encoder may be tried (again)
    double _lastNet;
    // per-second diagnostics, guarded by _inFlight: capture delay (present → acquired), encode time, time spent waiting for the viewer
    double _capSum, _encSum, _heldMs; int _capN, _encN;
    double _probeUntil; // one frame at a time until then: see RateControl.Probe

    sealed record ScreenRect(int X, int Y, int W, int H);
    static volatile ScreenRect _screen = new(0, 0, 0, 0);
    static long _lastInputTick;

    /// Signals that user input reached the PC: if DXGI stays silent afterwards (e.g. monitor turned off mid-session), the streamer falls back to GDI.
    public static void NotifyInput() => Volatile.Write(ref _lastInputTick, Environment.TickCount64);

    /// Screen rectangle being streamed, in virtual-desktop pixels (for input mapping). Atomic reference swap avoids torn reads.
    public static (int X, int Y, int W, int H) Screen
    {
        get { var s = _screen; return (s.X, s.Y, s.W, s.H); }
        internal set => _screen = new(value.X, value.Y, value.W, value.H);
    }

    public Streamer(StreamConfig cfg, Action<byte[]> send, Action<object> info, ILogger log)
    {
        _cfg = cfg; _send = send; _info = info; _log = log;
        _rate = new RateControl(cfg.Kbps);
        Desk.DpiAware();
        _thread = new Thread(Run) { IsBackground = true, Name = "pcc-capture" };
        _thread.Start();
    }

    /// Rebuilds the stream with other settings. The page sends them all again also to turn the sound on or after a lost connection: the same ones
    /// only give it its info back. moved: the second screen has the same name but another place.
    public void Configure(StreamConfig cfg, bool moved = false)
    {
        if (cfg == _cfg && !moved && _last is { } last) { _info(last); return; }
        _cfg = cfg; _rate = new RateControl(cfg.Kbps); _adapt = new(); _restart = true;
    }
    public void KeyFrame() { lock (_inFlight) _inFlight.Clear(); _forceKey = true; }
    /// Called when the transport drops a video delta frame: requests a recovery keyframe and notifies ABR.
    public void VideoDrop()
    {
        lock (_inFlight) _inFlight.Clear();
        if (_rate.OnDrop(Now) is { } k) _newKbps = k;
        _forceKey = true;
    }
    public void Ack(double ts, double lossPct = 0)
    {
        if (!double.IsFinite(ts)) return;
        int size = 0, load = 0, burst = 0;
        lock (_inFlight) while (_inFlight.Count > 0 && _inFlight.Peek().Ts <= ts) (_, size, load, burst) = _inFlight.Dequeue();
        var rate = _rate;
        if (rate.Sample(Math.Max(0, Now - ts), Now, lossPct, burst) is { } k) _newKbps = k;
        if (rate.Arrived(size, load, Now - ts)) _restart = true;
        // the pipeline is rebuilt at the new size; the bitrate controller is kept, so the stream does not jump back to the target
        var adapt = _adapt;
        var was = adapt.Level;
        if (adapt.Update(rate.Kbps, rate.Min, rate.Target, Now) is { } level && Adapt.Apply(_cfg, level) != Adapt.Apply(_cfg, was)) _restart = true;
        if (Now - _lastNet < 1000) return;
        double cap, enc, held, span = _lastNet == 0 ? 1000 : Now - _lastNet;
        lock (_inFlight)
        {
            (cap, enc, held) = (_capN > 0 ? _capSum / _capN : 0, _encN > 0 ? _encSum / _encN : 0, _heldMs);
            _capSum = _encSum = _heldMs = 0; _capN = _encN = 0;
        }
        _lastNet = Now;
        if (rate.Probe(held / span, Now) is > 0 and var ms) Volatile.Write(ref _probeUntil, Now + ms);
        _info(new { t = "net", rtt = Math.Round(rate.Rtt), kbps = rate.Kbps, cap = Math.Round(cap, 1), enc = Math.Round(enc, 1), held = (int)Math.Round(100 * held / span), page = rate.Page / 1024 });
    }
    public void Dispose() { _stop = true; _thread.Join(3000); }

    double Now => _clock.Elapsed.TotalMilliseconds;

    void Run()
    {
        var pause = 30_000;
        var lost = 5; // seconds before looking for the second screen again
        // frame pacing sleeps a few ms: at the default 15.6 ms timer tick 30 fps came out as 21 and 60 as 32.
        // Windows 11 ignores timeBeginPeriod for a process it deems in the background unless the process opts out first
        var pt = new PowerThrottling { Version = 1, ControlMask = 4 /* IGNORE_TIMER_RESOLUTION */, StateMask = 0 };
        SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, ref pt, Marshal.SizeOf<PowerThrottling>());
        timeBeginPeriod(1);
        // MMCSS "Games" profile lowers scheduling jitter for the capture thread without using unsafe REALTIME priority.
        uint mmcssTask = 0;
        var mmcss = AvSetMmThreadCharacteristicsW("Games", ref mmcssTask);
        try
        {
            while (!_stop)
            {
                var desk = Desk.Attach();
                if (desk is null) { Thread.Sleep(200); continue; }
                _restart = false;
                string? second = null;
                if (_cfg.Device is not null)
                    try
                    {
                        second = VirtualScreen.Restore();
                        if (second is null) { Thread.Sleep(500); continue; } // on its way out
                        lost = 5;
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        // the page shows the last picture and would look alive
                        _log.LogWarning(e, "second screen");
                        _info(new { t = "extra-error", message = e.Message });
                        for (var i = 0; i < lost * 10 && !_stop && !_restart; i++) Thread.Sleep(100);
                        lost = Math.Min(lost * 2, 60);
                        continue;
                    }
                var hardware = _cfg.Hardware && Now >= _hardwareAt;
                try { Pipeline(desk, hardware, second); }
                catch (Exception e) when (hardware && e is SharpGenException or InvalidOperationException && e.Message.Contains("ncod", StringComparison.OrdinalIgnoreCase))
                {
                    // after a graphics driver reset it fails once and then works: tried again later, less and less often
                    _log.LogWarning(e, "hardware encoder failed, using software for {Seconds} s", pause / 1000);
                    _hardwareAt = Now + pause;
                    pause = Math.Min(pause * 2, 600_000);
                }
                catch (Exception e)
                {
                    if (e is TimeoutException or IOException) _log.LogWarning(e, "encoder failed, rebuilding the pipeline"); // a GPU reset: visible in the event log
                    else _log.LogDebug(e, "capture pipeline ended");
                    Thread.Sleep(e is SharpGenException ? 150 : 500);
                }
            }
        }
        finally
        {
            Desk.Detach();
            if (mmcss != IntPtr.Zero) AvRevertMmThreadCharacteristics(mmcss);
            timeEndPeriod(1);
        }
    }

    void Pipeline(string desk, bool hardware, string? second)
    {
        var (adapter, output, rect, monitors) = Output(_cfg.Monitor, second);
        using var _a = adapter;
        using var _o = output;
        Screen = rect;
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
            [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out ID3D11Device? device, out ID3D11DeviceContext? ctx).CheckError();
        using var _d = device!;
        using var _c = ctx!;
        using (var mt = device!.QueryInterface<ID3D11Multithread>()) mt.SetMultithreadProtected(true);
        // Best-effort elevated GPU scheduling priority (valid range -7..7) so background GPU work doesn't stall capture/encode.
        try { using var dxgiDev = device!.QueryInterface<IDXGIDevice>(); dxgiDev.GPUThreadPriority = 7; } catch { }
        using var o1 = output?.QueryInterface<IDXGIOutput1>();
        IDXGIOutputDuplication? dupl = null;
        if (o1 is not null)
            try { dupl = o1.DuplicateOutput(device); }
            catch (SharpGenException e) { _log.LogWarning(e, "DXGI duplication unavailable, using GDI fallback"); }
        using var _dupl = dupl;
        // a turned monitor (portrait) is captured lying down: rawW x rawH, turned upright by the video processor
        var turned = dupl?.Description.Rotation ?? ModeRotation.Identity;
        var sideways = turned is ModeRotation.Rotate90 or ModeRotation.Rotate270;
        int srcW = rect.Item3, srcH = rect.Item4;
        int rawW = sideways ? srcH : srcW, rawH = sideways ? srcW : srcH;
        var cfg = Adapt.Apply(_cfg, _adapt.Level);
        int longSide = Math.Max(cfg.MaxW, cfg.MaxH), shortSide = Math.Min(cfg.MaxW, cfg.MaxH);
        var scale = srcH > srcW ? Math.Min(1.0, Math.Min((double)shortSide / srcW, (double)longSide / srcH)) : Math.Min(1.0, Math.Min((double)cfg.MaxW / srcW, (double)cfg.MaxH / srcH));
        int outW = Math.Max(2, (int)(srcW * scale) & ~1), outH = Math.Max(2, (int)(srcH * scale) & ~1);

        using var vdev = device.QueryInterface<ID3D11VideoDevice>();
        using var vctx = ctx!.QueryInterface<ID3D11VideoContext>();
        var content = new VideoProcessorContentDescription
        {
            InputFrameFormat = VideoFrameFormat.Progressive, InputWidth = (uint)rawW, InputHeight = (uint)rawH,
            OutputWidth = (uint)outW, OutputHeight = (uint)outH, InputFrameRate = new Rational((uint)cfg.Fps, 1), OutputFrameRate = new Rational((uint)cfg.Fps, 1),
            Usage = VideoUsage.PlaybackNormal,
        };
        vdev.CreateVideoProcessorEnumerator(ref content, out var vpEnum).CheckError();
        using var _e = vpEnum!;
        vdev.CreateVideoProcessor(vpEnum!, 0, out var vp).CheckError();
        using var _v = vp!;
        vctx.VideoProcessorSetStreamRotation(vp!, 0, turned > ModeRotation.Identity, (VideoProcessorRotation)Math.Max(0, (int)turned - 1));
        SetColours(vctx, vp!);
        using var bgra = device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)rawW, Height = (uint)rawH, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new(1, 0), Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget,
        });
        vdev.CreateVideoProcessorInputView(bgra, vpEnum!, new VideoProcessorInputViewDescription { ViewDimension = VideoProcessorInputViewDimension.Texture2D }, out var inView).CheckError();
        using var _i = inView!;
        // small ring: the async encoder may still read a frame while the next one is written
        var nv12 = new ID3D11Texture2D[3];
        var outViews = new ID3D11VideoProcessorOutputView[3];
        try
        {
            for (var i = 0; i < nv12.Length; i++)
            {
                nv12[i] = device.CreateTexture2D(new Texture2DDescription
                {
                    Width = (uint)outW, Height = (uint)outH, MipLevels = 1, ArraySize = 1, Format = Format.NV12,
                    SampleDescription = new(1, 0), Usage = ResourceUsage.Default, BindFlags = BindFlags.RenderTarget,
                });
                vdev.CreateVideoProcessorOutputView(nv12[i], vpEnum!, new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D }, out outViews[i]!).CheckError();
            }
            _newKbps = 0; // meant for the encoder before this one: the new one starts from _rate
            Encoder enc;
            var page = _rate.Page;
            try { enc = new Encoder(device, outW, outH, cfg.Fps, _rate.Kbps, hardware, page); }
            catch (Exception e) when (hardware) { throw new InvalidOperationException("Hardware encoder not available", e); }
            using var _enc = enc;
            _info(_last = new { t = "info", w = outW, h = outH, srcW, srcH, desktop = desk, encoder = enc.Name, hardware = enc.Async, fps = cfg.Fps, kbps = _rate.Kbps, monitor = cfg.Monitor >= 0 && cfg.Monitor < monitors ? cfg.Monitor : 0, monitors, extra = cfg.Device is not null });
            _log.LogInformation("stream {Desk} {SrcW}x{SrcH} -> {W}x{H} @{Fps} {Kbps} kbps, {Enc}", desk, srcW, srcH, outW, outH, cfg.Fps, cfg.Kbps, enc.Name);
            lock (_inFlight) _inFlight.Clear();
            _forceKey = true;
            // DXGI reports the pointer only when it moves: send where it is now
            SendCursorPos(true, rect);

            var ring = 0;
            var captured = new Queue<(double Ts, bool Again)>();
            var interval = 1000.0 / cfg.Fps;
            var hz = dupl?.Description.ModeDescription.RefreshRate ?? default;
            var refresh = hz.Numerator > 0 ? 1000.0 * hz.Denominator / hz.Numerator : 0; // of the screen, ms
            var drift = 0.0; // correction to the next capture, ms
            double lastFeed = -interval, lastDeskCheck = Now, pipeStart = Now, lastDxgiProbe = 0;
            long lastDxgiTick = Environment.TickCount64;
            var haveImage = false;
            var gdiFallback = dupl is null;
            var gdiIdleFrames = 0;
            GdiCapture? gdi = null;
            var repeats = 0; // frames re-fed since the last real change (software encoder only)
            var cursorBuf = new byte[0];
            // The encoder gives each frame its share of bits, and a still screen has none: a page stayed as soft as its first frame until something
            // moved, and the next one was softer still. After a large frame the same picture is encoded again for a second.
            double sharpenUntil = 0, lastNew = 0;
            var again = false; // the last frame was such a one

            // Returns when a frame should be encoded; false = leave (stop, reconfigure, desktop switch, access lost).
            bool WaitFrame()
            {
                var resent = again;
                again = false;
                while (true)
                {
                    if (_stop || _restart) return false;
                    if (Now - lastDeskCheck > 250)
                    {
                        lastDeskCheck = Now;
                        if (Desk.Current() is { } cur && cur != desk) return false;
                        if (!hardware && _cfg.Hardware && Now >= _hardwareAt) return false;
                    }
                    var wait = lastFeed + interval - Now;
                    if (wait > 1 && (!resent || gdiFallback)) Thread.Sleep((int)wait); // what is new does not queue behind the same picture again
                    bool busy; lock (_inFlight) busy = _inFlight.Count >= (Now < Volatile.Read(ref _probeUntil) ? 1 : _rate.InFlight(cfg.Fps));
                    if (busy && !_forceKey) { Thread.Sleep(4); lock (_inFlight) _heldMs += 4; continue; }

                    // only after 100 ms with nothing new: a film at 24 fps keeps its pace
                    var sharpenAt = haveImage && Now < sharpenUntil ? Math.Max(lastNew + 100, lastFeed + interval) : double.MaxValue;
                    if (dupl is not null && (!gdiFallback || Now - lastDxgiProbe >= 500))
                    {
                        if (gdiFallback) lastDxgiProbe = Now;
                        var hr = dupl.AcquireNextFrame(gdiFallback ? 0u : (uint)Math.Clamp(Math.Ceiling(sharpenAt - Now), 0, 100), out var info, out var res);
                        if (hr.Success)
                        {
                            var fresh = false;
                            using (res)
                            {
                                if (info.LastPresentTime != 0)
                                {
                                    using var tex = res!.QueryInterface<ID3D11Texture2D>();
                                    ctx.CopyResource(bgra, tex);
                                    var late = (Stopwatch.GetTimestamp() - info.LastPresentTime) * 1000.0 / Stopwatch.Frequency;
                                    if (late is >= 0 and < 1000) lock (_inFlight) { _capSum += late; _capN++; }
                                    if (refresh > 0) drift = Drift(late, refresh);
                                    fresh = haveImage = true;
                                    lastNew = Now;
                                    repeats = 0;
                                    lastDxgiTick = Environment.TickCount64;
                                    if (gdiFallback)
                                    {
                                        gdiFallback = false;
                                        _log.LogInformation("DXGI capture resumed on {Desk}", desk);
                                    }
                                }
                                if (info.LastMouseUpdateTime != 0 || info.PointerShapeBufferSize > 0)
                                {
                                    lastDxgiTick = Environment.TickCount64;
                                    SendCursor(dupl, info, rect, ref cursorBuf);
                                }
                            }
                            dupl.ReleaseFrame();
                            if (fresh) return true;
                        }
                        else if (hr.Code != Vortice.DXGI.ResultCode.WaitTimeout.Code)
                        {
                            return false; // access lost: mode change, desktop switch, monitor power-on, full-screen app
                        }
                        // also when only the pointer moved: a keyframe asked for meanwhile would wait until it stops
                        if (!gdiFallback)
                        {
                            var nowTick = Environment.TickCount64;
                            var inputTick = Volatile.Read(ref _lastInputTick);
                            var stalledInit = !haveImage && Now - pipeStart >= 150;
                            var stalledAfterInput = haveImage && inputTick > lastDxgiTick && nowTick - inputTick >= 400 && nowTick - lastDxgiTick >= 600;
                            if (stalledInit || stalledAfterInput)
                            {
                                gdiFallback = true;
                                _log.LogInformation("DXGI silent ({Reason}), switching to GDI fallback on {Desk} {W}x{H}",
                                    stalledInit ? "no initial frame" : "no updates after input", desk, srcW, srcH);
                            }
                            else
                            {
                                if (_forceKey && haveImage) return true; // nothing changed on screen, but the viewer needs a picture now
                                if (Now >= sharpenAt) return again = true;
                                // the software MFT holds a few frames before its first output: on a still screen DXGI sends no more,
                                // so the picture never came out (0 frames). Re-feed the last image a few times to push it through.
                                if (!enc.Async && haveImage && captured.Count > 0 && repeats < 8) { repeats++; return true; }
                                continue;
                            }
                        }
                    }

                    if (dupl is null && output is null && Now - lastDxgiProbe >= 500)
                    {
                        lastDxgiProbe = Now;
                        if (GetSystemMetrics(0) != srcW || GetSystemMetrics(1) != srcH) return false;
                    }
                    // GDI fallback capture (monitor off / DPMS / DisplayPort standby / headless display)
                    gdi ??= new GdiCapture(rect.Item1, rect.Item2, srcW, srcH, turned);
                    gdi.PollCursor(_send);
                    var needSoftwareFlush = !enc.Async && haveImage && captured.Count > 0 && repeats < 8;
                    if (gdi.Capture(ctx, bgra, force: !haveImage || _forceKey || needSoftwareFlush))
                    {
                        if (needSoftwareFlush && !_forceKey) repeats++; else repeats = 0;
                        gdiIdleFrames = 0;
                        haveImage = true;
                        lastNew = Now;
                        return true;
                    }
                    if (Now >= sharpenAt) return again = true;
                    if (gdiIdleFrames < 12) gdiIdleFrames++;
                    var recentInput = Environment.TickCount64 - Volatile.Read(ref _lastInputTick) < 500;
                    Thread.Sleep(!recentInput && gdiIdleFrames >= 10 ? 50 : Math.Max(4, (int)(interval / 2)));
                }
            }

            void Feed()
            {
                vctx.VideoProcessorBlt(vp!, outViews[ring], 0, 1, [new VideoProcessorStream { Enable = true, InputSurface = inView! }]);
                if (_forceKey) { _forceKey = false; enc.RequestKeyFrame(); }
                if (_newKbps is > 0 and var k) { _newKbps = 0; enc.SetBitrate(k); }
                captured.Enqueue((Now, again));
                enc.Input(nv12[ring]);
                ring = (ring + 1) % nv12.Length;
                var due = lastFeed + interval;
                lastFeed = (Math.Abs(Now - due) < interval / 2 ? due : Now) - drift;
                drift = 0;
            }

            void Emit(byte[] annexB)
            {
                var (ts, same) = captured.Count > 0 ? captured.Dequeue() : (Now, false);
                int size = annexB.Length, share = _rate.Kbps * 1000 / 8 / cfg.Fps; // of a frame, bytes
                int Over(int bytes) => Math.Max(0, bytes - 2 * share);
                if (!same && size > share / 2) sharpenUntil = Now + 1000; // not for a caret or a letter
                var msg = new byte[10 + annexB.Length];
                msg[0] = Msg.Video;
                msg[1] = (byte)(IsKey(annexB) ? 1 : 0);
                BinaryPrimitives.WriteDoubleLittleEndian(msg.AsSpan(2), ts);
                annexB.CopyTo(msg, 10);
                lock (_inFlight) { _inFlight.Enqueue((ts, size, size + _inFlight.Sum(f => f.Size), Over(size) + _inFlight.Sum(f => Over(f.Size)))); _encSum += Now - ts; _encN++; }
                _send(msg);
            }

            try
            {
                if (enc.Async)
                    while (true)
                    {
                        if (enc.WaitEvent()) { if (!WaitFrame()) return; Feed(); }
                        else enc.Output(Emit);
                    }
                while (WaitFrame()) { Feed(); enc.Output(Emit); }
            }
            finally { gdi?.Dispose(); }
        }
        finally
        {
            foreach (var v in outViews) v?.Dispose();
            foreach (var t in nv12) t?.Dispose();
        }
    }

    /// The screen changes at its own pace: captures fell anywhere between two refreshes and found a picture 8 ms old on average (60 Hz). Moving each
    /// one a little towards 2 ms after a refresh brings them there in a second or so, and leaves the frame rate as asked on any screen.
    /// late: age of the picture just captured. Returns how much earlier the next one should be, ms.
    internal static double Drift(double late, double refresh)
    {
        var off = (late - 2) % refresh;
        return 0.15 * (off > refresh / 2 ? off - refresh : off);
    }

    /// The screen's 0-255 RGB in, BT.709 16-235 out: what every browser takes a stream for when it does not say. Left alone each driver picks its
    /// own (NVIDIA 0-255): the light grey of a window came out white and the dark one almost black.
    internal static void SetColours(ID3D11VideoContext vctx, ID3D11VideoProcessor vp)
    {
        vctx.VideoProcessorSetStreamColorSpace(vp, 0, new VideoProcessorColorSpace { Nominal_Range = (uint)VideoProcessorNominalRange.Range_0_255 });
        vctx.VideoProcessorSetOutputColorSpace(vp, new VideoProcessorColorSpace { YCbCr_Matrix = 1 /* BT.709 */, Nominal_Range = (uint)VideoProcessorNominalRange.Range_16_235 });
    }

    static bool IsKey(byte[] b)
    {
        for (var i = 0; i + 3 < b.Length && i < 256; i++)
            if (b[i] == 0 && b[i + 1] == 0 && b[i + 2] == 1 && ((b[i + 3] & 0x1f) is 5 or 7)) return true;
        return false;
    }

    /// The point the pointer points at. Not DXGI's PointerPosition: that is the corner of its image, and the page takes the hotspot off by itself.
    void SendCursorPos(bool visible, (int X, int Y, int W, int H) screen)
    {
        if (!GetCursorPos(out var p) && visible) return;
        var pos = new byte[10];
        pos[0] = Msg.CursorPos;
        pos[1] = (byte)(visible ? 1 : 0);
        BinaryPrimitives.WriteSingleLittleEndian(pos.AsSpan(2), (float)(p.X - screen.X) / screen.W);
        BinaryPrimitives.WriteSingleLittleEndian(pos.AsSpan(6), (float)(p.Y - screen.Y) / screen.H);
        _send(pos);
    }

    void SendCursor(IDXGIOutputDuplication dupl, OutduplFrameInfo info, (int, int, int, int) screen, ref byte[] buf)
    {
        SendCursorPos(info.PointerPosition.Visible, screen);
        if (info.PointerShapeBufferSize == 0) return;
        if (buf.Length < info.PointerShapeBufferSize) buf = new byte[info.PointerShapeBufferSize];
        var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            dupl.GetFramePointerShape(info.PointerShapeBufferSize, h.AddrOfPinnedObject(), out _, out var shape);
            if (Cursor.ToRgba(buf, shape) is { } msg) _send(msg);
        }
        catch (SharpGenException) { }
        finally { h.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [StructLayout(LayoutKind.Sequential)] struct PowerThrottling { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottling info, int size);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern IntPtr AvSetMmThreadCharacteristicsW(string taskName, ref uint taskIndex);
    [DllImport("avrt.dll")] static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);

    /// Monitor number `index` (0 = primary, the one at desktop origin 0,0; then left to right), its virtual-desktop rectangle
    /// and how many there are. An index past the last one gives the primary. `device` (\\.\DISPLAYn) wins over the number while it exists.
    static (IDXGIAdapter1, IDXGIOutput?, (int, int, int, int), int) Output(int index, string? device)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        var adapters = new List<IDXGIAdapter1>();
        var all = new List<(IDXGIAdapter1 A, IDXGIOutput O, (int X, int Y, int W, int H) R)>();
        for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
        {
            adapters.Add(adapter);
            for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
            {
                var r = output.Description.DesktopCoordinates;
                all.Add((adapter, output, (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)));
            }
        }
        all = [.. all.OrderBy(m => m.R is { X: 0, Y: 0 } ? 0 : 1).ThenBy(m => m.R.X).ThenBy(m => m.R.Y)];
        if (device is not null && all.FindIndex(m => m.O.Description.DeviceName == device) is >= 0 and var at) index = at;
        (IDXGIAdapter1 A, IDXGIOutput O, (int, int, int, int) R)? pick = all.Count == 0 ? null : all[index >= 0 && index < all.Count ? index : 0];
        // one wrapper per adapter, shared by its outputs: only the ones not returned are released
        foreach (var m in all) if (m.O != pick?.O) m.O.Dispose();
        if (pick is { } p)
        {
            foreach (var a in adapters) if (a != p.A) a.Dispose();
            return (p.A, p.O, p.R, all.Count);
        }
        // headless fallback: no DXGI output enumerated, but GDI still exposes a virtual desktop
        var sw = GetSystemMetrics(0);
        var sh = GetSystemMetrics(1);
        if (adapters.Count > 0 && sw > 0 && sh > 0)
        {
            for (var i = 1; i < adapters.Count; i++) adapters[i].Dispose();
            return (adapters[0], null, (0, 0, sw, sh), 1);
        }
        foreach (var a in adapters) a.Dispose();
        throw new InvalidOperationException("No screen connected");
    }
}

/// DXGI pointer shapes → straight RGBA for the browser overlay.
static class Cursor
{
    public static byte[]? ToRgba(byte[] src, OutduplPointerShapeInfo s)
    {
        int w = (int)s.Width, h = (int)s.Height, pitch = (int)s.Pitch;
        if (s.Type == 1) h /= 2; // monochrome: AND mask on top of XOR mask
        if (w <= 0 || h <= 0 || w > 256 || h > 256 || pitch <= 0) return null;
        var need = s.Type == 1 ? (2 * h - 1) * pitch + (w + 7) / 8 : (h - 1) * pitch + w * 4;
        if (src.Length < need) return null;
        var msg = new byte[9 + w * h * 4];
        msg[0] = Msg.CursorShape;
        BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(1), (ushort)w);
        BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(3), (ushort)h);
        BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(5), (ushort)s.HotSpot.X);
        BinaryPrimitives.WriteUInt16LittleEndian(msg.AsSpan(7), (ushort)s.HotSpot.Y);
        var dst = msg.AsSpan(9);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var d = dst.Slice((y * w + x) * 4, 4);
                if (s.Type == 1)
                {
                    var bit = 0x80 >> (x % 8);
                    var and = (src[y * pitch + x / 8] & bit) != 0;
                    var xor = (src[(y + h) * pitch + x / 8] & bit) != 0;
                    // and+xor = invert the screen: drawn black so it stays visible on light backgrounds
                    (d[0], d[1], d[2], d[3]) = (and, xor) switch
                    {
                        (true, false) => ((byte)0, (byte)0, (byte)0, (byte)0),
                        (false, false) => ((byte)0, (byte)0, (byte)0, (byte)255),
                        (false, true) => ((byte)255, (byte)255, (byte)255, (byte)255),
                        _ => ((byte)0, (byte)0, (byte)0, (byte)255),
                    };
                }
                else
                {
                    var o = y * pitch + x * 4;
                    byte b = src[o], g = src[o + 1], r = src[o + 2], a = src[o + 3];
                    if (s.Type == 4) a = (byte)(a == 0 ? 255 : (r | g | b) == 0 ? 0 : 255); // masked color: alpha 0 = opaque, 0xFF = XOR
                    (d[0], d[1], d[2], d[3]) = (r, g, b, a);
                }
            }
        return msg;
    }
}
