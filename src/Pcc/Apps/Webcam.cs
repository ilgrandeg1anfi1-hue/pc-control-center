using System.Drawing;
using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using Pcc.Core;
using Vortice.MediaFoundation;

namespace Pcc.Apps;

/// The PC's webcam as a stream of JPEG frames (Media Foundation source reader, RGB32 → JPEG), in the user helper:
/// camera privacy settings apply to the signed-in user, not to SYSTEM. One viewer at a time; the camera light is on while streaming,
/// the tray shows who is watching and every opening goes to the event log.
/// shortcut: MJPEG uses more bandwidth than H.264 (about 1–2 Mbit/s at 720p, 15 fps); reuse Remote.Encoder if that matters.
public static class Webcam
{
    public sealed record Device(string Id, string Name);

    const int MaxFps = 15;
    const int CannotStart = unchecked((int)0xC00D3704); // MF_E_HW_MFT_FAILED_START_STREAMING: in use by another program, or the device is stuck
    const string Stuck = "{\"t\":\"error\",\"message\":\"Windows cannot start the webcam: close the programs that use it, or unplug it and plug it back in\"}";
    static readonly Lock Gate = new();
    internal static readonly SemaphoreSlim CamLock = new(1, 1);
    sealed class Viewer(WebSocket ws, CancellationTokenSource cts)
    {
        public readonly WebSocket Ws = ws;
        public readonly CancellationTokenSource Cts = cts;
        public volatile string? KickMessage;
    }
    static Viewer? _viewer;
    static readonly Lazy<bool> Started = new(() => { MediaFactory.MFStartup(false).CheckError(); return true; });

    public static void Map(WebApplication app)
    {
        var events = app.Services.GetRequiredService<Events>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("webcam");
        app.MapGet("/api/u/webcam", () => { try { return Results.Ok(List().Select(d => new { d.Id, d.Name })); } catch (Exception) { return Results.Ok(Array.Empty<object>()); } });
        app.Map("/ws/u/webcam", ctx => Stream(ctx, events, log));
        app.MapPost("/api/u/webcam/kick", (string? by) => { Kick(by); return Results.Ok(); });
        app.Services.GetRequiredService<Hub>().OnKick(Kick);
    }

    public static void Kick(string? by)
    {
        lock (Gate)
            if (_viewer is { } v)
            {
                v.KickMessage = by == "pause" ? "{\"t\":\"kicked\",\"by\":\"pause\"}" : "{\"t\":\"kicked\",\"by\":\"pc\"}";
                try { v.Cts.Cancel(); } catch (ObjectDisposedException) { }
            }
    }

    static IMFActivateCollection Devices()
    {
        _ = Started.Value;
        using var attrs = MediaFactory.MFCreateAttributes(1);
        attrs.Set(CaptureDeviceAttributeKeys.SourceType, CaptureDeviceAttributeKeys.SourceTypeVidcap);
        return MediaFactory.MFEnumDeviceSources(attrs);
    }

    static Device Describe(IMFActivate a) =>
        new(a.GetAllocatedString(CaptureDeviceAttributeKeys.SourceTypeVidcapSymbolicLink) ?? "", a.GetAllocatedString(CaptureDeviceAttributeKeys.FriendlyName)?.Trim() ?? "Webcam"); // drivers pad the name with spaces

    static List<Device> List()
    {
        using var all = Devices();
        return all.Select(Describe).ToList();
    }

    static async Task Stream(HttpContext ctx, Events events, ILogger log)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var me = new Viewer(ws, cts);
        lock (Gate)
        {
            if (_viewer is { } old)
            {
                old.KickMessage = "{\"t\":\"kicked\"}";
                try { old.Cts.Cancel(); } catch (ObjectDisposedException) { }
            }
            _viewer = me;
        }
        var client = Pcc.Auth.AuthApi.ClientFor(ctx);
        var wanted = ctx.Request.Query["id"].ToString();
        var held = false;
        var ownedByCapture = false;
        try
        {
            // the viewer before has 5 s to let go of the camera: after that its driver hangs, and may do so for ever
            if (!await CamLock.WaitAsync(8000, cts.Token)) { await Send(ws, Stuck); return; }
            held = true;
            var devices = Devices(); // owns the activation objects: ownership transfers to Capture once started
            try
            {
                var all = devices.ToList();
                var pick = all.FirstOrDefault(d => Describe(d).Id == wanted) ?? all.FirstOrDefault();
                if (pick is null) { await Send(ws, "{\"t\":\"error\",\"message\":\"No webcam connected to the PC\"}"); return; }
                var name = Describe(pick).Name;
                events.Add("info", "webcam", $"Webcam \"{name}\" opened by {client}");
                await Send(ws, System.Text.Json.JsonSerializer.Serialize(new { t = "info", name }));
                ownedByCapture = true;
                var camLockTransferred = false;
                var reader = Task.Run(() => CaptureAsync(devices, pick, ws, cts.Token, ctx.RequestAborted, log, () => CamLock.Release()));
                camLockTransferred = true;
                held = false;
                if (!await Watch(ws, reader, cts, () => me.KickMessage, ctx.RequestAborted))
                    log.LogWarning("webcam capture did not stop within 5 s after cancel");
                if (!camLockTransferred) held = true;
            }
            finally { if (!ownedByCapture) devices.Dispose(); }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
        catch (Exception e)
        {
            log.LogWarning(e, "webcam");
            try { await Send(ws, System.Text.Json.JsonSerializer.Serialize(new { t = "error", message = "Webcam unavailable: " + e.Message })); } catch { }
        }
        finally
        {
            if (held) CamLock.Release();
            if (!ownedByCapture && ws.State == WebSocketState.Open) // with the reply, as in Watch
                await Task.WhenAny(Task.WhenAll(Close(ws, me.KickMessage), Closed(ws, ctx.RequestAborted)), Task.Delay(1000));
            lock (Gate) if (_viewer == me) _viewer = null;
        }
    }

    /// Until the viewer closes, the capture ends or a kick: stops the capture, tells a kicked viewer why and closes. False: the capture hangs.
    /// `stop` never reaches the socket: a cancelled receive or send aborts it, "kicked" is lost and the page reopens the camera by itself.
    internal static async Task<bool> Watch(WebSocket ws, Task capture, CancellationTokenSource stop, Func<string?> kicked, CancellationToken gone)
    {
        var closed = Closed(ws, gone);
        await Task.WhenAny(closed, capture, Task.Delay(Timeout.Infinite, stop.Token));
        // Async SourceReader aborts its wait immediately on cancel; bound teardown in case a kernel driver hangs on Dispose.
        stop.Cancel();
        if (await Task.WhenAny(capture, Task.Delay(5000)) != capture) return false;
        // then the viewer's close reply: ending the request before it resets the connection
        await Task.WhenAny(Task.WhenAll(Close(ws, kicked()), closed), Task.Delay(1000));
        return true;
    }

    // the viewer only closes: keep reading so the close is noticed
    static async Task Closed(WebSocket ws, CancellationToken gone)
    {
        var buf = new byte[1024];
        try { while ((await ws.ReceiveAsync(buf, gone)).MessageType != WebSocketMessageType.Close) { } }
        catch { }
    }

    static async Task CaptureAsync(IMFActivateCollection devices, IMFActivate act, WebSocket ws, CancellationToken ct, CancellationToken gone, ILogger log, Action releaseLock)
    {
        try
        {
            await CaptureFrames(act, (frame, _) => ws.SendAsync(frame, WebSocketMessageType.Binary, true, gone), ct);
        }
        catch (Exception e) when (ct.IsCancellationRequested || e is OperationCanceledException or AggregateException or WebSocketException or ObjectDisposedException) { }
        catch (Exception e)
        {
            log.LogWarning(e, "webcam capture");
            if (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                try { await Send(ws, e.HResult == CannotStart ? Stuck : "{\"t\":\"error\",\"message\":\"The webcam stopped\"}"); } catch { }
        }
        finally
        {
            devices.Dispose();
            releaseLock();
        }
    }

    /// Reads RGB32 frames asynchronously via IMFSourceReaderCallback and encodes them as JPEG, honouring CancellationToken without blocking.
    internal static async Task CaptureFrames(IMFActivate act, Func<byte[], CancellationToken, Task> onFrame, CancellationToken ct)
    {
        IMFMediaSource? source = null;
        IMFSourceReader? reader = null;
        var cb = new ReaderCallback();
        try
        {
            source = act.ActivateObject<IMFMediaSource>();
            using var attrs = MediaFactory.MFCreateAttributes(2);
            attrs.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u); // lets the reader convert YUY2/NV12/MJPG to RGB32
            using (var cbCom = new SharpGen.Runtime.ComObject(Marshal.GetIUnknownForObject(cb)))
                attrs.Set(SourceReaderAttributeKeys.AsyncCallback, cbCom);

            reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, attrs);
            using (var type = MediaFactory.MFCreateMediaType())
            {
                type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                type.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
                reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, type);
            }
            int w, h, stride;
            using (var cur = reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream))
            {
                var size = cur.GetUInt64(MediaTypeAttributeKeys.FrameSize);
                w = (int)(size >> 32); h = (int)(size & 0xffffffff);
                try { stride = (int)cur.GetUInt32(MediaTypeAttributeKeys.DefaultStride); } catch (SharpGen.Runtime.SharpGenException) { stride = w * 4; }
            }
            var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var q = new EncoderParameters(1);
            q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
            var last = 0L;
            Task sending = Task.CompletedTask;
            while (!ct.IsCancellationRequested)
            {
                if (sending.IsFaulted) { _ = sending.Exception; break; }
                var waitSample = cb.Prepare();
                RequestSampleAsync(reader);
                (int hr, SourceReaderFlag flags, IMFSample? sample) res;
                try
                {
                    res = await waitSample.WaitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    cb.Close();
                    if (waitSample.IsCompletedSuccessfully) res.sample = waitSample.Result.Sample;
                    else res.sample = null;
                    res.sample?.Dispose();
                    break;
                }
                using (res.sample)
                {
                    if (res.hr < 0)
                    {
                        if (ct.IsCancellationRequested) break;
                        Marshal.ThrowExceptionForHR(res.hr);
                    }
                    if ((res.flags & (SourceReaderFlag.EndOfStream | SourceReaderFlag.Error)) != 0) throw new IOException("The camera ended the stream");
                    // slow network: frames are dropped while the previous one is still being sent, and capped at MaxFps
                    if (res.sample is null || !sending.IsCompleted || Environment.TickCount64 - last < 1000 / MaxFps) continue;
                    last = Environment.TickCount64;
                    byte[] frame;
                    using (var buf = res.sample.ConvertToContiguousBuffer())
                    {
                        buf.Lock(out var p, out _, out var len);
                        try
                        {
                            if (len < (long)h * Math.Abs(stride)) continue; // a cut sample: the bitmap would read past its end
                            var scan0 = stride < 0 ? p + (h - 1) * -stride : p; // bottom-up rows
                            using var bmp = new Bitmap(w, h, stride, PixelFormat.Format32bppRgb, scan0);
                            using var ms = new MemoryStream();
                            bmp.Save(ms, jpeg, q);
                            frame = ms.ToArray();
                        }
                        finally { buf.Unlock(); }
                    }
                    sending = onFrame(frame, ct);
                }
            }
            try { await sending.WaitAsync(TimeSpan.FromMilliseconds(1000), CancellationToken.None); } catch { }
        }
        finally
        {
            cb.Close();
            reader?.Dispose();
            try { source?.Shutdown(); } catch { }
            source?.Dispose();
            try { act.ShutdownObject(); } catch { }
        }
    }

    // Async IMFSourceReader::ReadSample (vtable slot 9) requires NULL for all [out] pointers; Vortice only exposes the sync signature.
    static unsafe void RequestSampleAsync(IMFSourceReader reader)
    {
        var hr = ((delegate* unmanaged[Stdcall]<nint, int, int, nint, nint, nint, nint, int>)(*(nint**)reader.NativePointer)[9])(
            reader.NativePointer, (int)SourceReaderIndex.FirstVideoStream, 0, 0, 0, 0, 0);
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    [ComImport, Guid("deec8d99-fa1d-4d82-84c2-2c8969944867"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISourceReaderCallback
    {
        [PreserveSig] int OnReadSample(int hrStatus, int streamIndex, int streamFlags, long timestamp, nint sample);
        [PreserveSig] int OnFlush(int streamIndex);
        [PreserveSig] int OnEvent(int streamIndex, nint mediaEvent);
    }

    sealed class ReaderCallback : ISourceReaderCallback
    {
        readonly Lock _gate = new();
        TaskCompletionSource<(int Hr, SourceReaderFlag Flags, IMFSample? Sample)>? _pending;
        bool _closed;

        public Task<(int Hr, SourceReaderFlag Flags, IMFSample? Sample)> Prepare()
        {
            lock (_gate)
            {
                var tcs = new TaskCompletionSource<(int, SourceReaderFlag, IMFSample?)>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pending = tcs;
                return tcs.Task;
            }
        }

        public void Close()
        {
            lock (_gate)
            {
                _closed = true;
                if (_pending is { } p)
                {
                    _pending = null;
                    p.TrySetCanceled();
                }
            }
        }

        public int OnReadSample(int hrStatus, int streamIndex, int streamFlags, long timestamp, nint samplePtr)
        {
            lock (_gate)
            {
                if (_closed || _pending is null) return 0;
                var p = _pending;
                _pending = null;
                IMFSample? sample = null;
                if (samplePtr != 0)
                {
                    Marshal.AddRef(samplePtr); // OnReadSample lends the pointer: take our own ref for the managed wrapper
                    sample = new IMFSample(samplePtr);
                }
                if (!p.TrySetResult((hrStatus, (SourceReaderFlag)streamFlags, sample))) sample?.Dispose();
            }
            return 0;
        }

        public int OnFlush(int streamIndex) => 0;
        public int OnEvent(int streamIndex, nint mediaEvent) => 0;
    }

    static Task Send(WebSocket ws, string text) => ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, default);

    static async Task Close(WebSocket ws, string? message)
    {
        try
        {
            if (message is not null) await Send(ws, message);
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "replaced", default);
        }
        catch { }
    }
}
