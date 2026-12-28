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
    static (WebSocket Ws, Action<string> Kick, Task Done)? _viewer;
    static readonly TimeSpan ViewerSilence = TimeSpan.FromSeconds(15);
    // a second screen is in the way once nobody looks at it. The viewer itself gives a link up after 6 s of silence
    static readonly TimeSpan ScreenSilence = TimeSpan.FromSeconds(8);

    /// Desktop helper (SYSTEM in the console session) or dev process: stream, preview, volume.
    public static void MapDesktop(WebApplication app)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("remote");
        var events = app.Services.GetRequiredService<Events>();
        app.Map("/ws/d/stream", ctx => Stream(ctx, log, events));
        app.MapPost("/api/d/remote/kick", (string? by) => { Kick(by); return Results.Ok(); });
        app.Services.GetRequiredService<Hub>().OnKick(Kick);
        app.MapGet("/api/d/preview", () => Preview.Jpeg() is { } jpg ? Results.Bytes(jpg, "image/jpeg") : Results.NoContent());
        app.MapGet("/api/d/volume", () => Volume.Get() is { } v ? Results.Ok(v) : Results.NotFound(new { error = "No audio device" }));
        app.MapGet("/api/d/display/extra", () => new { installed = VirtualScreen.Installed });
        app.MapGet("/api/d/display", () => Display.Get());
        app.MapPost("/api/d/display", (Display.Mode m) => Display.Set(m) is { } error ? Results.BadRequest(new { error }) : Results.Ok());
        app.MapPost("/api/d/display/confirm", () => Display.Confirm() is { } error ? Results.BadRequest(new { error }) : Results.Ok());
        app.MapPost("/api/d/display/revert", () => { Display.Revert(); return Results.Ok(); });
        // one shortcut for the app in front ("Adesso" pad): same input path as the remote desktop, which already gives full keyboard control
        app.MapPost("/api/d/keys", (KeysReq r) =>
        {
            if (r.Codes is not { Length: > 0 and <= 4 } codes || !codes.All(Keys.Map.ContainsKey)) return Results.BadRequest(new { error = "Invalid keys" });
            using var input = new Input(); // Dispose lets the input thread finish the queued keys
            foreach (var c in codes) input.Key(c, true);
            foreach (var c in codes.Reverse()) input.Key(c, false);
            return Results.Ok();
        });
        app.MapPost("/api/d/volume", (VolumeReq r) => Volume.Set(r.Level, r.Muted) is { } v ? Results.Ok(v) : Results.NotFound(new { error = "No audio device" }));
    }

    /// Closes the stream for good (the viewer does not reconnect by itself). by: "pause", otherwise from the PC's tray.
    public static void Kick(string? by)
    {
        lock (Gate) _viewer?.Kick(by == "pause" ? "{\"t\":\"kicked\",\"by\":\"pause\"}" : "{\"t\":\"kicked\",\"by\":\"pc\"}");
    }

    /// Service (LocalSystem): Ctrl+Alt+Del must come from a service (policy SoftwareSASGeneration, set by the installer).
    public static void MapSystem(WebApplication app)
    {
        var events = app.Services.GetRequiredService<Events>();
        app.MapPost("/api/remote/sas", () =>
        {
            try { SendSAS(false); events.Add("info", "remote", "Sent Ctrl+Alt+Del"); return Results.Ok(); }
            catch (Exception e) { return Results.BadRequest(new { error = "Ctrl+Alt+Del not available: " + e.Message }); }
        });
    }

    static async Task Stream(HttpContext ctx, ILogger log, Events events)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var client = Pcc.Auth.AuthApi.ClientFor(ctx);
        var queued = 0;
        Streamer? streamer = null;
        // two lanes: video waits behind everything else, so a pong, the pointer or audio never queue behind a big frame.
        // Bounded video queue acts as a latest-frame backpressure guard: if the WS stalls, stale frames are dropped and a fresh keyframe is requested.
        var outbox = Channel.CreateBounded<(byte[] Data, bool Text)>(
            new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            dropped => { if (!dropped.Text) Interlocked.Decrement(ref queued); });
        var video = Channel.CreateBounded<(byte[] Data, bool Text)>(
            new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            _ => { Interlocked.Decrement(ref queued); Volatile.Read(ref streamer)?.KeyFrame(); });
        var left = false; // the viewer left on purpose or was sent away from the PC: it is not about to reconnect
        // the last message goes through the outbox: a WebSocket allows one send at a time, a direct send could be lost
        void Kick(string message) { left = message.Contains("\"by\""); outbox.Writer.TryWrite((Encoding.UTF8.GetBytes(message), true)); outbox.Writer.TryComplete(); video.Writer.TryComplete(); try { cts.CancelAfter(1000); } catch (ObjectDisposedException) { } }
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        for (Task? waited = null; ;)
        {
            lock (Gate)
            {
                // one viewer at a time: the newest takes over (e.g. phone after laptop). A third one may have got in during the wait: its turn to end
                if (_viewer is not { } v || v.Done == waited) { _viewer = (ws, Kick, done.Task); break; }
                v.Kick("{\"t\":\"kicked\"}");
                waited = v.Done;
            }
            await Task.WhenAny(waited, Task.Delay(4000, cts.Token));
        }
        events.Add("info", "remote", $"Remote desktop opened by {client}");
        Link? link = null, rtc = null; // rtc: the link while its peer is connected, outbound traffic then goes there
        CancellationTokenSource? typing = null;
        byte[]? lastPos = null; // pointer position sent on the lossy channel since the last heartbeat
        void SendBin(byte[] b)
        {
            if (Volatile.Read(ref rtc) is { } l && Route(b, false) is { } chan)
            {
                if (b[0] == Msg.CursorPos) Volatile.Write(ref lastPos, b);
                l.Send(chan, b, false);
                return;
            }
            // slow network: video is already limited by acks; audio and pointer updates are dropped rather than queued
            if (b[0] != Msg.Video && b[0] != Msg.CursorShape && Volatile.Read(ref queued) > 32) return;
            Interlocked.Increment(ref queued);
            (b[0] == Msg.Video ? video : outbox).Writer.TryWrite((b, false));
        }
        void SendJson(object o)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(o, Hub.Json);
            if (Volatile.Read(ref rtc) is { } l && Route(json, true) is { } chan) l.Send(chan, json, true);
            else outbox.Writer.TryWrite((json, true));
        }
        // ping and probe answers go back the way they came, so the viewer measures each transport on its own
        void Reply(byte? chan, byte[] json)
        {
            if (chan is { } c && link is { } l) l.Send(c, json, true);
            else outbox.Writer.TryWrite((json, true));
        }

        var sender = Task.Run(async () =>
        {
            try
            {
                // ends when the outbox is completed and drained (Kick, session end): frames still queued then are dropped
                // Reuse pending WaitToReadAsync tasks: SingleReader channels fault if a second waiter is created while one is pending.
                Task<bool>? outboxWait = null, videoWait = null;
                while (!outbox.Reader.Completion.IsCompleted)
                {
                    cts.Token.ThrowIfCancellationRequested(); // the waits below return at once once cancelled
                    if (outbox.Reader.TryRead(out var m) || video.Reader.TryRead(out m))
                    {
                        if (!m.Text) Interlocked.Decrement(ref queued);
                        await ws.SendAsync(m.Data, m.Text ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, cts.Token);
                    }
                    else
                    {
                        outboxWait ??= outbox.Reader.WaitToReadAsync(cts.Token).AsTask();
                        videoWait ??= video.Reader.WaitToReadAsync(cts.Token).AsTask();
                        var ready = await Task.WhenAny(outboxWait, videoWait);
                        if (ReferenceEquals(ready, outboxWait)) outboxWait = null;
                        if (ReferenceEquals(ready, videoWait)) videoWait = null;
                        if (ready.IsFaulted) await ready;
                    }
                }
                // only reached after Kick (otherwise cts is already cancelled). No cancel here: a cancelled receive aborts the socket,
                // and the reset would discard the "kicked" message still unread on the client. The receive loop sees its close reply.
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "replaced", cts.Token);
            }
            catch { cts.Cancel(); }
        });

        AudioTap? audio = null;
        var screenGate = new Lock(); // the streamer and the second screen: plugging it in takes a second or two, off the message loop
        var hasScreen = false; // the viewer is a second screen
        var lastCfg = 0;
        (int, int, string)? lastExtra = null; // guarded by screenGate
        using var input = new Input();
        using var control = new Pcc.Remote.Control.ControlEngine(pkt =>
        {
            if (Volatile.Read(ref rtc) is { } r) { r.Send(1, pkt, false); return; }
            SendBin(pkt);
        });
        SendJson(new { t = "caps", binaryInput = true, nativeTouch = control.NativeTouchAvailable, sas = control.SasAvailable });
        control.EmitCursorNow();
        using var clip = new ClipboardSync(s => SendJson(new { t = "clip", s }));
        var buf = new byte[1024 * 1024]; // room for clipboard text
        var handleGate = new Lock(); // messages arrive from the WebSocket loop and the link's reader thread
        long lastOffer = -2000;
        double lastMove = double.NegativeInfinity, lastPress = double.NegativeInfinity;
        // the viewer pings every second. Behind `tailscale serve` a vanished phone never closes the local connection, so
        // silence is the only sign: without this limit the session, and any key or button it held down, lived on for minutes
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        try
        {
            while (!cts.IsCancellationRequested)
            {
                idle.CancelAfter(Silence());
                var r = await ws.ReceiveAsync(buf.AsMemory(), idle.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                var len = r.Count;
                while (!r.EndOfMessage && len < buf.Length) { r = await ws.ReceiveAsync(buf.AsMemory(len), idle.Token); len += r.Count; }
                if (!r.EndOfMessage) continue;
                if (r.MessageType == WebSocketMessageType.Binary)
                {
                    control.HandlePacket(buf.AsSpan(0, len), unreliable: false);
                    continue;
                }
                if (r.MessageType != WebSocketMessageType.Text) continue;
                Dispatch(buf.AsMemory(0, len), null);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
        catch (Exception e) { log.LogWarning(e, "stream session"); }
        finally
        {
            cts.Cancel();
            typing?.Dispose(); // the caret watcher's token source, if a "typing" was left on
            Volatile.Write(ref rtc, null);
            lock (screenGate) // also waits for a Show() still running. First of all: whatever fails below, the second screen goes
            {
                if (hasScreen) { VirtualScreen.Release(left); hasScreen = false; }
                Volatile.Read(ref streamer)?.Dispose();
                Volatile.Write(ref streamer, null);
            }
            lock (handleGate) { audio?.Dispose(); audio = null; }
            link?.Dispose(); // after streamer/audio stop posting frames; its UDP port exists only during a session
            outbox.Writer.TryComplete();
            video.Writer.TryComplete();
            lock (Gate) if (_viewer?.Ws == ws) _viewer = null;
            await sender;
            done.TrySetResult();
        }

        TimeSpan Silence() => hasScreen ? ScreenSilence : ViewerSilence;

        // extra: size and side of the second screen the viewer wants to be, null to watch one of the PC's monitors. No cfg: only its trackpad and keyboard
        void Configure(StreamConfig? cfg, (int W, int H, string Side)? extra, int order)
        {
            lock (screenGate)
            {
                if (cts.IsCancellationRequested || order != Volatile.Read(ref lastCfg)) return; // a newer one is on its way
                var moved = extra != lastExtra;
                lastExtra = extra;
                if (cfg is not null && extra is { } e)
                    try
                    {
                        if (!hasScreen) { VirtualScreen.Acquire(); hasScreen = true; }
                        cfg = cfg with { Device = VirtualScreen.Show(e.W, e.H, e.Side) };
                    }
                    catch (Exception x) when (x is not OutOfMemoryException) 
                    {
                        log.LogWarning(x, "second screen");
                        SendJson(new { t = "extra-error", message = x.Message });
                        cfg = cfg with { Device = "" }; // the streamer tries again by itself: without a name it would show the PC's own monitor
                    }
                else if (hasScreen) { VirtualScreen.Release(true); hasScreen = false; }
                if (cts.IsCancellationRequested) return; // closed while Show() was plugging the virtual monitor
                var cur = Volatile.Read(ref streamer);
                if (cfg is null)
                {
                    cur?.Dispose();
                    Volatile.Write(ref streamer, null);
                    Desk.DpiAware(); // real pixels, as with the picture: the page takes the pointer's speed from them
                    SendJson(new { t = "info", w = 0, h = 0, srcW = Preview.GetSystemMetrics(0), srcH = Preview.GetSystemMetrics(1), desktop = "Default", encoder = "", hardware = false, fps = 0, kbps = 0, monitor = 0, monitors = 1, extra = false });
                }
                else if (cur is null) Volatile.Write(ref streamer, new Streamer(cfg, SendBin, SendJson, log));
                else cur.Configure(cfg, moved);
            }
        }

        void Dispatch(ReadOnlyMemory<byte> json, byte? chan)
        {
            try { lock (handleGate) Handle(json, chan); }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                log.LogDebug(e, "malformed viewer message ignored"); // one bad message must not end the session
            }
        }

        void OnText(byte chan, byte[] json)
        {
            if (chan > 1 || cts.IsCancellationRequested) return; // the viewer talks on ctl and move only
            try { idle.CancelAfter(Silence()); } catch (ObjectDisposedException) { return; }
            Dispatch(json, chan);
        }

        void OnBin(byte chan, byte[] data)
        {
            if (chan > 1 || cts.IsCancellationRequested) return;
            try { idle.CancelAfter(Silence()); } catch (ObjectDisposedException) { return; }
            control.HandlePacket(data, unreliable: chan == 1);
        }

        void OnState(string state)
        {
            var up = state == "connected";
            lock (handleGate)
            {
                if (up == (rtc is not null)) return; // "connected" repeats every second with fresh stats
                Volatile.Write(ref rtc, up ? link : null);
                // the viewer drops deltas until a keyframe after a switch, and a key-up lost in the switch would stay held
                Volatile.Read(ref streamer)?.KeyFrame();
                input.ReleaseAll();
                control.ReleaseAll();
                control.ResetSequences();
                control.EmitCursorNow();
            }
            log.LogInformation("remote transport: {transport}", up ? "webrtc" : "websocket");
        }

        async Task Answer(Link? l, string sdp, string why)
        {
            try
            {
                if (l is null) throw new InvalidOperationException(why);
                SendJson(new { t = "rtc-answer", sdp = await l.Offer(sdp, cts.Token) });
            }
            catch (Exception e) { if (!cts.IsCancellationRequested) SendJson(new { t = "rtc-error", message = e.Message }); }
        }

        void Handle(ReadOnlyMemory<byte> json, byte? chan)
        {
            if (cts.IsCancellationRequested) return;
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            double D(string k) => m.TryGetProperty(k, out var v) ? v.GetDouble() : 0;
            bool Late(ref double last) => m.TryGetProperty("n", out var n) && Stale(n.GetDouble(), ref last);
            // the pointer may have travelled on the lossy move channel; a move older than this one must not pull it away from the press
            void MoveFirst() { if (m.TryGetProperty("x", out _) && !Late(ref lastMove)) input.Move(D("x"), D("y")); }
            // a press overtaken by a later one (it was on the WebSocket when the input moved to WebRTC) may come after its own release: it would stay held
            bool LatePress() => Late(ref lastPress) && m.GetProperty("d").GetBoolean();
            switch (m.GetProperty("t").GetString())
            {
                case "ack": streamer?.Ack(D("ts"), D("loss")); break;
                // heartbeat: a still screen sends nothing, so the viewer could not tell a dead link from a quiet one
                case "ping":
                    Reply(chan, JsonSerializer.SerializeToUtf8Bytes(new { t = "pong", ts = D("ts") }, Hub.Json));
                    // the pointer's last position may have been lost, and nothing else would correct it: again, on the reliable channel
                    if (chan is not null && Interlocked.Exchange(ref lastPos, null) is { } p) link?.Send(0, p, false);
                    break;
                case "probe": if (json.Length <= 4096) Reply(chan, json.ToArray()); break;
                case "m":
                    if (Late(ref lastMove)) break;
                    input.Move(D("x"), D("y"));
                    Streamer.NotifyInput();
                    break;
                case "md":
                    if (Late(ref lastMove)) break;
                    input.MoveDelta((int)Math.Round(D("dx")), (int)Math.Round(D("dy")));
                    Streamer.NotifyInput();
                    break;
                case "b": if (LatePress()) break; MoveFirst(); input.Button((int)D("b"), m.GetProperty("d").GetBoolean()); Streamer.NotifyInput(); break;
                case "w": MoveFirst(); input.Wheel((int)D("dy"), (int)D("dx")); Streamer.NotifyInput(); break;
                case "rtc-offer" when chan is null:
                    if (Environment.TickCount64 - lastOffer < 2000) { SendJson(new { t = "rtc-error", message = "WebRTC offer sent too soon after the last one" }); break; }
                    lastOffer = Environment.TickCount64;
                    // off this thread: its reader may be waiting for handleGate, held here, to report the end
                    if (link is { Closed: true } dead) { link = null; _ = Task.Run(dead.Dispose); }
                    var why = "pcc-link not installed";
                    try { link ??= Link.Start(log, OnText, OnState); if (link is not null) { link.Bin = OnBin; link.VideoKeyframeRequested = () => streamer?.VideoDrop(); } }
                    catch (Exception e) { log.LogWarning(e, "pcc-link not started"); why = "pcc-link not started: " + e.Message; } // the viewer's report is where this is read: a helper has no log
                    _ = Answer(link, m.GetProperty("sdp").GetString() ?? "", why);
                    break;
                // the viewer gave up on WebRTC: back to the WebSocket now, not when the sidecar notices the silence seconds later
                case "rtc-close" when chan is null: link?.Close(); break;
                case "k": if (LatePress()) break; input.Key(m.GetProperty("c").GetString() ?? "", m.GetProperty("d").GetBoolean()); Streamer.NotifyInput(); break;
                case "txt": input.Text(m.GetProperty("s").GetString() ?? ""); Streamer.NotifyInput(); break;
                case "key": streamer?.KeyFrame(); break;
                case "bye": left = true; break; // the socket closes right after
                // the view follows what is being written only while the page asks: with the phone's keyboard up
                case "typing":
                    typing?.Cancel();
                    typing?.Dispose(); // its WaitHandle and token registration, otherwise leaked on every toggle for the session's life
                    typing = null;
                    if (!m.GetProperty("on").GetBoolean()) break;
                    typing = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    Caret.Watch(at =>
                    {
                        var (sx, sy, sw, sh) = Streamer.Screen;
                        if (at is { } r && sw > 0 && sh > 0 && new Rectangle(sx, sy, sw, sh).Contains(r.Location))
                            SendJson(new { t = "caret", x = (r.X - sx) / (double)sw, y = (r.Y + r.Height / 2.0 - sy) / sh, h = r.Height / (double)sh });
                        else SendJson(new { t = "caret" }); // not known, or on another monitor
                    }, typing.Token);
                    break;
                case "clip": clip.Set(m.GetProperty("s").GetString() ?? ""); break;
                case "cfg":
                    var cfg = new StreamConfig(
                        Math.Clamp((int)D("maxW"), 320, 7680), Math.Clamp((int)D("maxH"), 240, 4320),
                        Math.Clamp((int)D("fps"), 5, 60), Math.Clamp((int)D("kbps"), 300, 50000),
                        !(m.TryGetProperty("hw", out var hw) && hw.ValueKind == JsonValueKind.False), // hw:false forces the software encoder (diagnostics)
                        Math.Clamp((int)D("monitor"), 0, 15));
                    (int, int, string)? extra = m.TryGetProperty("extra", out var ex) && ex.ValueKind == JsonValueKind.Object
                        ? (ex.GetProperty("w").GetInt32(), ex.GetProperty("h").GetInt32(), ex.TryGetProperty("side", out var sd) ? sd.GetString() ?? "" : "right") : null;
                    if (extra is var (ew, eh, side) && (!ExtraSizes.Contains((Math.Max(ew, eh), Math.Min(ew, eh))) || !Display.Sides.Contains(side))) throw new FormatException("extra");
                    var order = Interlocked.Increment(ref lastCfg);
                    if (m.TryGetProperty("video", out var see) && see.ValueKind == JsonValueKind.False) _ = Task.Run(() => Configure(null, null, order));
                    else if (extra is null && !hasScreen) Configure(cfg, null, order);
                    else _ = Task.Run(() => Configure(cfg, extra, order));
                    var wantAudio = m.TryGetProperty("audio", out var a) && a.GetBoolean();
                    var opus = m.TryGetProperty("opus", out var op) && op.GetBoolean(); // the browser has an Opus decoder
                    if (wantAudio && audio is null)
                        try { audio = new AudioTap(SendBin, opus); }
                        catch (Exception e) { SendJson(new { t = "error", message = "Audio unavailable: " + e.Message }); }
                    else if (!wantAudio && audio is not null) { audio.Dispose(); audio = null; }
                    break;
            }
        }
    }

    /// Sizes the virtual display driver offers as they are.
    static readonly (int, int)[] ExtraSizes = [(1280, 720), (1600, 900), (1920, 1080), (2560, 1440)];

    /// Data channel for an outbound message while WebRTC is up, or null to keep it on the WebSocket (LINK-SPEC.md).
    internal static byte? Route(byte[] msg, bool text)
    {
        if (text)
        {
            // our JSON always starts with "t": SendJson serializes anonymous objects that declare it first
            var s = msg.AsSpan();
            return s.StartsWith("{\"t\":\"clip\""u8) || s.StartsWith("{\"t\":\"rtc-"u8) || s.StartsWith("{\"t\":\"kicked\""u8) ? null : (byte)0;
        }
        if (msg[0] == Msg.CursorShape && msg.Length > 64 * 1024) return null; // a 256x256 pointer exceeds the 256 KiB a browser accepts in one message
        return msg[0] switch { Msg.Video => 2, Msg.CursorShape => 0, Msg.CursorPos => 1, Msg.Audio or Msg.Opus => 3, _ => null };
    }

    /// Pointer moves on the unordered move channel: an older one arriving late must not pull the pointer back.
    internal static bool Stale(double n, ref double last)
    {
        if (!double.IsFinite(n) || n <= last) return true;
        last = n;
        return false;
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
                    int w = GetSystemMetrics(0), h = GetSystemMetrics(1); // always the primary: the streamed one may be a second screen that is gone
                    if (w <= 0 || h <= 0) return;
                    using var full = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(full)) g.CopyFromScreen(0, 0, 0, 0, new Size(w, h));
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

    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
}
