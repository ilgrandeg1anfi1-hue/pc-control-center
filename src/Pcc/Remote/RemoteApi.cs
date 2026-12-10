using System.Drawing;
using System.Drawing.Imaging;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Pcc.Core;

namespace Pcc.Remote;

public static class RemoteApi
{
    public record VolumeReq(int? Level, bool? Muted);
    public record KeysReq(string[]? Codes);

    static readonly Lock Gate = new();
    static (WebSocket Ws, Action<string> Kick)? _viewer;
    static readonly TimeSpan ViewerSilence = TimeSpan.FromSeconds(15);

    /// Desktop helper (SYSTEM in the console session) or dev process: stream, preview, volume.
    public static void MapDesktop(WebApplication app)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("remote");
        var events = app.Services.GetRequiredService<Events>();
        app.Map("/ws/d/stream", ctx => Stream(ctx, log, events));
        app.MapPost("/api/d/remote/kick", () =>
        {
            lock (Gate) _viewer?.Kick("{\"t\":\"kicked\",\"by\":\"pc\"}");
            return Results.Ok();
        });
        app.MapGet("/api/d/preview", () => Preview.Jpeg() is { } jpg ? Results.Bytes(jpg, "image/jpeg") : Results.NoContent());
        app.MapGet("/api/d/volume", () => Volume.Get() is { } v ? Results.Ok(v) : Results.NotFound(new { error = "Nessun dispositivo audio" }));
        app.MapGet("/api/d/display", () => Display.Get());
        app.MapPost("/api/d/display", (Display.Mode m) => Display.Set(m) is { } error ? Results.BadRequest(new { error }) : Results.Ok());
        app.MapPost("/api/d/display/confirm", () => Display.Confirm() is { } error ? Results.BadRequest(new { error }) : Results.Ok());
        app.MapPost("/api/d/display/revert", () => { Display.Revert(); return Results.Ok(); });
        // one shortcut for the app in front ("Adesso" pad): same input path as the remote desktop, which already gives full keyboard control
        app.MapPost("/api/d/keys", (KeysReq r) =>
        {
            if (r.Codes is not { Length: > 0 and <= 4 } codes || !codes.All(Keys.Map.ContainsKey)) return Results.BadRequest(new { error = "Tasti non validi" });
            using var input = new Input(); // Dispose lets the input thread finish the queued keys
            foreach (var c in codes) input.Key(c, true);
            foreach (var c in codes.Reverse()) input.Key(c, false);
            return Results.Ok();
        });
        app.MapPost("/api/d/volume", (VolumeReq r) => Volume.Set(r.Level, r.Muted) is { } v ? Results.Ok(v) : Results.NotFound(new { error = "Nessun dispositivo audio" }));
    }

    /// Service (LocalSystem): Ctrl+Alt+Del must come from a service (policy SoftwareSASGeneration, set by the installer).
    public static void MapSystem(WebApplication app)
    {
        var events = app.Services.GetRequiredService<Events>();
        app.MapPost("/api/remote/sas", () =>
        {
            try { SendSAS(false); events.Add("info", "remote", "Inviato Ctrl+Alt+Canc"); return Results.Ok(); }
            catch (Exception e) { return Results.BadRequest(new { error = "Ctrl+Alt+Canc non disponibile: " + e.Message }); }
        });
    }

    static async Task Stream(HttpContext ctx, ILogger log, Events events)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var client = ctx.Request.Headers["X-PCC-Client"].FirstOrDefault() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
        var outbox = Channel.CreateUnbounded<(byte[] Data, bool Text)>(new UnboundedChannelOptions { SingleReader = true });
        // the last message goes through the outbox: a WebSocket allows one send at a time, a direct send could be lost
        void Kick(string message) { outbox.Writer.TryWrite((Encoding.UTF8.GetBytes(message), true)); outbox.Writer.TryComplete(); cts.CancelAfter(1000); }
        lock (Gate)
        {
            // one viewer at a time: the newest takes over (e.g. phone after laptop)
            _viewer?.Kick("{\"t\":\"kicked\"}");
            _viewer = (ws, Kick);
        }
        events.Add("info", "remote", $"Desktop remoto aperto da {client}");
        var queued = 0;
        void SendBin(byte[] b)
        {
            // slow network: video is already limited by acks; audio and pointer updates are dropped rather than queued
            if (b[0] != Msg.Video && b[0] != Msg.CursorShape && Volatile.Read(ref queued) > 32) return;
            Interlocked.Increment(ref queued);
            outbox.Writer.TryWrite((b, false));
        }
        void SendJson(object o) => outbox.Writer.TryWrite((JsonSerializer.SerializeToUtf8Bytes(o, Hub.Json), true));

        var sender = Task.Run(async () =>
        {
            try
            {
                await foreach (var (data, text) in outbox.Reader.ReadAllAsync(cts.Token))
                {
                    if (!text) Interlocked.Decrement(ref queued);
                    await ws.SendAsync(data, text ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, cts.Token);
                }
                // only reached after Kick (otherwise cts is already cancelled). No cancel here: a cancelled receive aborts the socket,
                // and the reset would discard the "kicked" message still unread on the client. The receive loop sees its close reply.
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "replaced", cts.Token);
            }
            catch { cts.Cancel(); }
        });

        Streamer? streamer = null;
        AudioTap? audio = null;
        using var input = new Input();
        using var clip = new ClipboardSync(s => SendJson(new { t = "clip", s }));
        var buf = new byte[1024 * 1024]; // room for clipboard text
        // the viewer pings every second. Behind `tailscale serve` a vanished phone never closes the local connection, so
        // silence is the only sign: without this limit the session, and any key or button it held down, lived on for minutes
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        try
        {
            while (!cts.IsCancellationRequested)
            {
                idle.CancelAfter(ViewerSilence);
                var r = await ws.ReceiveAsync(buf.AsMemory(), idle.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                var len = r.Count;
                while (!r.EndOfMessage && len < buf.Length) { r = await ws.ReceiveAsync(buf.AsMemory(len), idle.Token); len += r.Count; }
                if (r.MessageType != WebSocketMessageType.Text || !r.EndOfMessage) continue;
                try { Handle(len); }
                catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
                {
                    log.LogDebug(e, "malformed viewer message ignored"); // one bad message must not end the session
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
        catch (Exception e) { log.LogWarning(e, "stream session"); }
        finally
        {
            cts.Cancel();
            streamer?.Dispose();
            audio?.Dispose();
            outbox.Writer.TryComplete();
            lock (Gate) if (_viewer?.Ws == ws) _viewer = null;
            await sender;
        }

        void Handle(int len)
        {
            using var doc = JsonDocument.Parse(buf.AsMemory(0, len));
            var m = doc.RootElement;
            double D(string k) => m.TryGetProperty(k, out var v) ? v.GetDouble() : 0;
            switch (m.GetProperty("t").GetString())
            {
                case "ack": streamer?.Ack(D("ts")); break;
                // heartbeat: a still screen sends nothing, so the viewer could not tell a dead link from a quiet one
                case "ping": SendJson(new { t = "pong", ts = D("ts") }); break;
                case "m": input.Move(D("x"), D("y")); break;
                case "b": input.Button((int)D("b"), m.GetProperty("d").GetBoolean()); break;
                case "w": input.Wheel((int)D("dy"), (int)D("dx")); break;
                case "k": input.Key(m.GetProperty("c").GetString() ?? "", m.GetProperty("d").GetBoolean()); break;
                case "txt": input.Text(m.GetProperty("s").GetString() ?? ""); break;
                case "key": streamer?.KeyFrame(); break;
                case "clip": clip.Set(m.GetProperty("s").GetString() ?? ""); break;
                case "cfg":
                    var cfg = new StreamConfig(
                        Math.Clamp((int)D("maxW"), 320, 7680), Math.Clamp((int)D("maxH"), 240, 4320),
                        Math.Clamp((int)D("fps"), 5, 60), Math.Clamp((int)D("kbps"), 300, 50000),
                        !(m.TryGetProperty("hw", out var hw) && hw.ValueKind == JsonValueKind.False), // hw:false forces the software encoder (diagnostics)
                        Math.Clamp((int)D("monitor"), 0, 15));
                    if (streamer is null) streamer = new Streamer(cfg, SendBin, SendJson, log);
                    else streamer.Configure(cfg);
                    var wantAudio = m.TryGetProperty("audio", out var a) && a.GetBoolean();
                    var opus = m.TryGetProperty("opus", out var op) && op.GetBoolean(); // the browser has an Opus decoder
                    if (wantAudio && audio is null)
                        try { audio = new AudioTap(SendBin, opus); }
                        catch (Exception e) { SendJson(new { t = "error", message = "Audio non disponibile: " + e.Message }); }
                    else if (!wantAudio && audio is not null) { audio.Dispose(); audio = null; }
                    break;
            }
        }
    }

    [DllImport("sas.dll")] static extern void SendSAS(bool asUser);
}

/// Small JPEG of the screen for the dashboard (GDI, on a thread attached to the input desktop).
static class Preview
{
    static readonly Lock Gate = new();
    static (long At, byte[]? Jpeg) _cache;

    public static byte[]? Jpeg()
    {
        lock (Gate)
        {
            if (Environment.TickCount64 - _cache.At < 1500) return _cache.Jpeg;
            byte[]? result = null;
            var t = new Thread(() =>
            {
                try
                {
                    Desk.DpiAware();
                    if (Desk.Attach() is null) return;
                    var (x, y, w, h) = Streamer.Screen;
                    if (w == 0) { x = y = 0; w = GetSystemMetrics(0); h = GetSystemMetrics(1); }
                    using var full = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(full)) g.CopyFromScreen(x, y, 0, 0, new Size(w, h));
                    const int tw = 640;
                    using var small = new Bitmap(full, new Size(tw, Math.Max(1, h * tw / w)));
                    using var ms = new MemoryStream();
                    var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    using var p = new EncoderParameters(1);
                    p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
                    small.Save(ms, codec, p);
                    result = ms.ToArray();
                }
                catch { } // e.g. secure desktop momentarily unavailable
                finally { Desk.Detach(); }
            }) { IsBackground = true };
            t.Start();
            t.Join(3000);
            _cache = (Environment.TickCount64, result);
            return result;
        }
    }

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
}
