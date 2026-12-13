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
    static readonly Lock Gate = new();
    static readonly SemaphoreSlim CamLock = new(1, 1);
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
        try
        {
            await CamLock.WaitAsync(cts.Token);
            held = true;
            using var devices = Devices(); // owns the activation objects: kept until the stream ends
            var all = devices.ToList();
            var pick = all.FirstOrDefault(d => Describe(d).Id == wanted) ?? all.FirstOrDefault();
            if (pick is null) { await Send(ws, "{\"t\":\"error\",\"message\":\"No webcam connected to the PC\"}"); return; }
            var name = Describe(pick).Name;
            events.Add("info", "webcam", $"Webcam \"{name}\" opened by {client}");
            await Send(ws, System.Text.Json.JsonSerializer.Serialize(new { t = "info", name }));
            var reader = Task.Run(() => Capture(pick, ws, cts.Token, log));
            try
            {
                // the viewer only closes: keep reading so the close is noticed
                var buf = new byte[1024];
                while (!cts.IsCancellationRequested && ws.State == WebSocketState.Open)
                    if ((await ws.ReceiveAsync(buf, cts.Token)).MessageType == WebSocketMessageType.Close) break;
            }
            finally
            {
                // also when replaced by a new viewer (cancelled receive): capture must stop before `devices` releases the COM objects it uses
                cts.Cancel();
                await reader;
            }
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
            if (me.KickMessage is { } msg && ws.State == WebSocketState.Open) await Close(ws, msg);
            lock (Gate) if (_viewer == me) _viewer = null;
        }
    }

    static void Capture(IMFActivate act, WebSocket ws, CancellationToken ct, ILogger log)
    {
        IMFMediaSource? source = null;
        try
        {
            source = act.ActivateObject<IMFMediaSource>();
            using var attrs = MediaFactory.MFCreateAttributes(1);
            attrs.Set(SourceReaderAttributeKeys.EnableVideoProcessing, 1u); // lets the reader convert YUY2/NV12/MJPG to RGB32
            using var reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, attrs);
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
                using var sample = reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None, out _, out var flags, out _);
                if ((flags & SourceReaderFlag.EndOfStream) != 0 || (flags & SourceReaderFlag.Error) != 0) break;
                // slow network: frames are dropped while the previous one is still being sent, and capped at MaxFps
                if (sample is null || !sending.IsCompleted || Environment.TickCount64 - last < 1000 / MaxFps) continue;
                last = Environment.TickCount64;
                byte[] frame;
                using (var buf = sample.ConvertToContiguousBuffer())
                {
                    buf.Lock(out var p, out _, out _);
                    try
                    {
                        var scan0 = stride < 0 ? p + (h - 1) * -stride : p; // bottom-up rows
                        using var bmp = new Bitmap(w, h, stride, PixelFormat.Format32bppRgb, scan0);
                        using var ms = new MemoryStream();
                        bmp.Save(ms, jpeg, q);
                        frame = ms.ToArray();
                    }
                    finally { buf.Unlock(); }
                }
                sending = ws.SendAsync(frame, WebSocketMessageType.Binary, true, ct);
            }
            try { sending.Wait(1000); } catch { }
        }
        catch (Exception e) when (e is OperationCanceledException or AggregateException or WebSocketException) { }
        catch (Exception e)
        {
            log.LogWarning(e, "webcam capture");
            if (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                try { Send(ws, "{\"t\":\"error\",\"message\":\"The webcam stopped\"}").Wait(1000); } catch { }
        }
        finally
        {
            try { source?.Shutdown(); } catch { }
            source?.Dispose();
            try { act.ShutdownObject(); } catch { }
        }
    }

    static Task Send(WebSocket ws, string text) => ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, default);

    static async Task Close(WebSocket ws, string message)
    {
        try
        {
            await Send(ws, message);
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "replaced", default);
        }
        catch { }
    }
}
