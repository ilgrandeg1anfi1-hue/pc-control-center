using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Channels;
using Concentus;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Pcc.Core;
using Pcc.Remote;

namespace Pcc.Devices;

/// The phone as the PC's microphone, speaker and webcam, on one WebSocket in the user helper. One phone at a time: a new one takes over.
/// Phone → PC: binary = the microphone, 16-bit mono PCM or ADPCM; text = {t:mic,on,rate,adpcm} | {t:speaker,on,opus} | {t:cam,on,sdp} | {t:ping}.
/// The camera's pictures come over WebRTC: each {t:cam,on:true,sdp} is an offer, answered with {t:cam-answer,sdp}.
/// PC → phone: binary = the PC's audio (Msg.Audio / Msg.Opus); text = {t:state,…} every second, {t:kicked,by}, {t:error,on,message}.
public static class Phone
{
    static readonly Lock Gate = new();
    static (Action<string> Kick, Task Done)? _active; // the phone connected now
    static readonly TimeSpan Silence = TimeSpan.FromSeconds(15); // the phone talks every 2 s

    public static void Map(WebApplication app)
    {
        var events = app.Services.GetRequiredService<Events>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("phone");
        app.Map("/ws/u/phone", ctx => Stream(ctx, events, log));
        app.MapGet("/api/u/phone", (VirtualCamera cam) => new { mic = MicSink.Available(), cam = new { name = VirtualCamera.Name, problem = cam.Ensure() } });
        // from the PC: the phones with the app open offer to start their camera (they ask the person, nothing starts by itself)
        app.MapPost("/api/u/phone/ask-camera", (Hub hub) => { hub.Broadcast("ask-camera", new { }); return Results.Ok(); });
        app.MapPost("/api/u/phone/kick", (string? by) => { Kick(by); return Results.Ok(); });
        app.Services.GetRequiredService<Hub>().OnKick(Kick);
    }

    public static void Kick(string? by) { lock (Gate) _active?.Kick(by == "pause" ? "pause" : "pc"); }

    static async Task Stream(HttpContext ctx, Events events, ILogger log)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var client = Pcc.Auth.AuthApi.ClientFor(ctx);
        var outbox = Channel.CreateBounded<(byte[] Data, bool Text)>(new BoundedChannelOptions(50) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }); // 1 s of audio: a slow network loses sound instead of piling up delay
        void Json(object o) => outbox.Writer.TryWrite((JsonSerializer.SerializeToUtf8Bytes(o, Hub.Json), true));
        Action<string> kick = by => { Json(new { t = "kicked", by }); outbox.Writer.TryComplete(); try { cts.CancelAfter(1000); } catch (ObjectDisposedException) { } };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? prevDone;
        lock (Gate) { prevDone = _active?.Done; _active?.Kick("other"); }
        if (prevDone is not null)
        {
            try { await Task.WhenAny(prevDone, Task.Delay(3000, cts.Token)); }
            catch (OperationCanceledException) { done.TrySetResult(); return; }
        }
        lock (Gate) { _active?.Kick("other"); _active = (kick, done.Task); }
        long lastCamOffer = -2000;

        MicSink? mic = null;
        AudioTap? speaker = null;
        PhoneCamera? cam = null;
        var stateGate = new Lock();
        var vcam = ctx.RequestServices.GetRequiredService<VirtualCamera>();
        long micBytes = 0, speakerPackets = 0;
        var sender = Task.Run(async () =>
        {
            try
            {
                await foreach (var (data, text) in outbox.Reader.ReadAllAsync(cts.Token))
                    await ws.SendAsync(data, text ? WebSocketMessageType.Text : WebSocketMessageType.Binary, true, cts.Token);
                await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cts.Token); // after a kick
            }
            catch { cts.Cancel(); }
        });
        // what really flows, so the phone never shows as working a stream that is not
        var reporter = Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    object? micState = null, speakerState = null, camState = null;
                    lock (stateGate)
                    {
                        if (mic is { } m)
                            try { micState = new { m.Input, bytes = Interlocked.Exchange(ref micBytes, 0), ms = m.LatencyMs }; }
                            catch (ObjectDisposedException) { }
                        if (speaker is not null) speakerState = new { packets = Interlocked.Exchange(ref speakerPackets, 0) };
                        if (cam?.Report() is { } v) camState = new { frames = v.Frames, kbps = v.Kbit, size = v.Size, inUse = vcam.Viewers > 0 };
                    }
                    Json(new { t = "state", mic = micState, speaker = speakerState, cam = camState });
                }
            }
            catch (OperationCanceledException) { }
        });

        var buf = new byte[64 * 1024];
        try
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            while (true)
            {
                idle.CancelAfter(Silence);
                var r = await ws.ReceiveAsync(buf.AsMemory(), idle.Token);
                var len = r.Count;
                while (!r.EndOfMessage && len < buf.Length) { r = await ws.ReceiveAsync(buf.AsMemory(len), idle.Token); len += r.Count; }
                if (r.MessageType == WebSocketMessageType.Close || !r.EndOfMessage) break;
                if (r.MessageType == WebSocketMessageType.Binary)
                {
                    if (mic is null) continue;
                    mic.Add(buf.AsSpan(0, len));
                    Interlocked.Add(ref micBytes, len);
                }
                else
                {
                    try { Command(buf.AsMemory(0, len)); }
                    catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { log.LogDebug(e, "malformed phone message ignored"); }
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
        finally
        {
            lock (Gate) if (_active?.Kick == kick) _active = null;
            cts.Cancel();
            outbox.Writer.TryComplete();
            await Task.WhenAll(sender, reporter);
            lock (stateGate)
            {
                mic?.Dispose(); mic = null;
                speaker?.Dispose(); speaker = null;
                cam?.Dispose(); cam = null;
            }
            done.TrySetResult();
        }

        void Command(ReadOnlyMemory<byte> json)
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            var type = m.GetProperty("t").GetString();
            if (type is not ("mic" or "speaker" or "cam")) return; // ping: only to be heard
            var on = m.GetProperty("on").GetBoolean();
            try
            {
                if (type == "mic")
                {
                    MicSink? old;
                    lock (stateGate) { old = mic; mic = null; }
                    old?.Dispose();
                    if (!on) return;
                    bool Is(string codec) => m.TryGetProperty(codec, out var v) && v.ValueKind == JsonValueKind.True;
                    var created = new MicSink(m.GetProperty("rate").GetInt32(), Is("adpcm") ? MicCodec.Adpcm : Is("opus") ? MicCodec.Opus : MicCodec.Pcm);
                    lock (stateGate) mic = created;
                    events.Add("info", "phone", $"Phone microphone in use by {client}");
                }
                else if (type == "cam")
                {
                    if (!on)
                    {
                        PhoneCamera? old;
                        lock (stateGate) { old = cam; cam = null; }
                        old?.Dispose();
                        return;
                    }
                    PhoneCamera cur;
                    if (cam is null)
                    {
                        if (vcam.Ensure() is { } problem) throw new InvalidOperationException(problem);
                        cur = new PhoneCamera(vcam, log);
                        lock (stateGate) cam = cur;
                        events.Add("info", "webcam", $"Phone camera used as webcam by {client}");
                    }
                    else cur = cam;
                    var nowMs = Environment.TickCount64;
                    if (nowMs - lastCamOffer < 2000) throw new InvalidOperationException("Please wait a moment before reconnecting the camera");
                    lastCamOffer = nowMs;
                    _ = Answer(cur.Offer(m.GetProperty("sdp").GetString() ?? "", cts.Token));
                }
                else
                {
                    AudioTap? old;
                    lock (stateGate) { old = speaker; speaker = null; }
                    old?.Dispose();
                    if (!on) return;
                    var created = new AudioTap(p => { Interlocked.Increment(ref speakerPackets); outbox.Writer.TryWrite((p, false)); }, m.GetProperty("opus").GetBoolean());
                    lock (stateGate) speaker = created;
                    events.Add("info", "phone", $"PC audio played on {client}");
                }
            }
            catch (Exception e) when (e is not (KeyNotFoundException or FormatException))
            {
                log.LogWarning(e, "phone {type}", type);
                Json(new { t = "error", on = type, message = e.Message });
            }
        }

        async Task Answer(Task<string> answer)
        {
            try { Json(new { t = "cam-answer", sdp = await answer }); }
            catch (OperationCanceledException) { } // a newer offer, or the phone is gone
            catch (Exception e) { log.LogWarning(e, "phone camera"); Json(new { t = "error", on = "cam", message = "Video connection failed: " + e.Message }); }
        }
    }
}

/// What the phone sends. Opus: pages of 0.9.0 still open after an update.
public enum MicCodec { Pcm, Adpcm, Opus }

/// Sound played into a virtual audio cable: what goes in its "CABLE Input" output comes out of its "CABLE Output" microphone,
/// which Discord and the others use like any microphone. Needs VB-CABLE installed (signed driver).
public sealed class MicSink : IDisposable
{
    readonly MicBuffer _buffer;
    readonly WasapiPlayer _out;
    readonly MMDevice _device;
    readonly IOpusDecoder? _opus;
    readonly bool _adpcm;
    readonly short[] _pcm = new short[5760]; // the longest packet: 120 ms at 48 kHz

    public string Input { get; }
    public int LatencyMs => (int)_buffer.Provider.BufferedDuration.TotalMilliseconds + _out.LatencyMilliseconds;

    /// rate: of the PCM or ADPCM samples; Opus is always decoded at 48 kHz.
    public MicSink(int rate, MicCodec codec = MicCodec.Pcm)
    {
        _device = Cable() ?? throw new InvalidOperationException("The virtual microphone (VB-CABLE) is not installed on the PC");
        try
        {
            Input = InputName(_device);
            _adpcm = codec == MicCodec.Adpcm;
            if (codec == MicCodec.Opus) _opus = OpusCodecFactory.CreateDecoder(rate = 48000, 1);
            _buffer = new MicBuffer(rate);
            _out = new WasapiPlayerBuilder().WithDevice(_device).WithSharedMode().WithEventSync().WithLatency(20).Build();
            _out.Init(_buffer.Provider);
            _out.Play();
        }
        catch { _out?.Dispose(); _device.Dispose(); throw; }
    }

    public void Add(ReadOnlySpan<byte> data)
    {
        int n;
        if (_adpcm)
        {
            if ((n = Adpcm.Decode(data, _pcm)) > 0) _buffer.Add(MemoryMarshal.AsBytes(_pcm.AsSpan(0, n)));
            return;
        }
        if (_opus is null) { _buffer.Add(data[..(data.Length & ~1)]); return; } // whole samples
        try { n = _opus.Decode(data, _pcm, _pcm.Length, false); }
        catch (OpusException) { return; } // not a packet: skipped
        if (n > 0) _buffer.Add(MemoryMarshal.AsBytes(_pcm.AsSpan(0, n)));
    }

    /// The microphone to choose in the other programs, or null when the cable is not installed.
    public static string? Available() { using var d = Cable(); return d is null ? null : InputName(d); }

    static string InputName(MMDevice cable) => cable.FriendlyName.Replace("CABLE Input", "CABLE Output");

    static MMDevice? Cable()
    {
        using var en = new MMDeviceEnumerator();
        MMDevice? found = null;
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            var match = false;
            if (found is null) try { match = d.FriendlyName.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase); } catch (COMException) { }
            if (match) found = d;
            else d.Dispose();
        }
        return found;
    }

    public void Dispose()
    {
        _out.Dispose();
        _device.Dispose();
    }
}

/// One packet of the phone's microphone, as written by web/public/mic-capture.js: int16 first sample, uint8 step, 0, then 4 bits a sample (IMA).
public static class Adpcm
{
    static ReadOnlySpan<short> Steps => [7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767];
    static ReadOnlySpan<sbyte> Next => [-1, -1, -1, -1, 2, 4, 6, 8];

    /// Samples written to pcm; 0 when it is not a packet.
    public static int Decode(ReadOnlySpan<byte> packet, Span<short> pcm)
    {
        var n = (packet.Length - 4) * 2;
        if (n <= 0 || n > pcm.Length || packet[2] >= Steps.Length) return 0;
        int last = BitConverter.ToInt16(packet), step = packet[2];
        for (var i = 0; i < n; i++)
        {
            int code = packet[4 + i / 2] >> (i & 1) * 4 & 15, s = Steps[step], d = s >> 3;
            if ((code & 4) != 0) d += s;
            if ((code & 2) != 0) d += s >> 1;
            if ((code & 1) != 0) d += s >> 2;
            pcm[i] = (short)(last = Math.Clamp(last + ((code & 8) != 0 ? -d : d), short.MinValue, short.MaxValue));
            step = Math.Clamp(step + Next[code & 7], 0, Steps.Length - 1);
        }
        return n;
    }
}

/// Evens out the network: starts 40 ms behind, more on a network that proves unsteady, and drops what would put the voice too late.
public sealed class MicBuffer
{
    const int StartMs = 40, StepMs = 20, MostMs = 120, SpareMs = 160;
    readonly byte[] _lead;
    readonly int _bytesPerMs;
    int _leadMs = StartMs;
    long _last = -1000;

    public BufferedWaveProvider Provider { get; }

    public MicBuffer(int rate)
    {
        if (rate is < 8000 or > 48000) throw new InvalidOperationException("Invalid microphone sample rate");
        Provider = new BufferedWaveProvider(new WaveFormat(rate, 16, 1), TimeSpan.FromSeconds(2)) { ReadFully = true, DiscardOnBufferOverflow = true };
        _bytesPerMs = rate / 1000 * 2;
        _lead = new byte[_bytesPerMs * MostMs];
    }

    public void Add(ReadOnlySpan<byte> pcm) => Add(pcm, Environment.TickCount64);

    internal void Add(ReadOnlySpan<byte> pcm, long now)
    {
        // too late (a stall, then everything at once): the oldest goes, which after a stall is mostly the silence put in below, not the voice
        if (Provider.BufferedDuration.TotalMilliseconds is var ms && ms > _leadMs + SpareMs) Provider.Read(new byte[(int)(ms - _leadMs) * _bytesPerMs].AsSpan());
        // empty while sound was coming: it arrives unevenly. After a longer silence (muted, reconnected) it is only a new start
        else if (Provider.BufferedBytes == 0 && now - _last < 500) _leadMs = Math.Min(MostMs, _leadMs + StepMs);
        _last = now;
        if (Provider.BufferedBytes == 0) Provider.AddSamples(_lead.AsSpan(0, _leadMs * _bytesPerMs));
        Provider.AddSamples(pcm);
    }
}
