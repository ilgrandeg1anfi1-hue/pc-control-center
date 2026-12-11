using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Pcc.Core;
using Pcc.Remote;

namespace Pcc.Devices;

/// The phone as the PC's microphone and speaker, on one WebSocket in the user helper. One phone at a time: a new one takes over.
/// Phone → PC: binary = 16-bit mono PCM of the microphone; text = {t:mic,on,rate} | {t:speaker,on,opus} | {t:ping}.
/// PC → phone: binary = the PC's audio (Msg.Audio / Msg.Opus); text = {t:state,…} every second, {t:kicked,by}, {t:error,on,message}.
public static class Phone
{
    static readonly Lock Gate = new();
    static Action<string>? _kick; // the phone connected now
    static readonly TimeSpan Silence = TimeSpan.FromSeconds(15); // the phone talks every 2 s

    public static void Map(WebApplication app)
    {
        var events = app.Services.GetRequiredService<Events>();
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("phone");
        app.Map("/ws/u/phone", ctx => Stream(ctx, events, log));
        app.MapGet("/api/u/phone", () => new { mic = MicSink.Available() });
        app.MapPost("/api/u/phone/kick", (string? by) => { Kick(by); return Results.Ok(); });
    }

    public static void Kick(string? by) { lock (Gate) _kick?.Invoke(by == "pause" ? "pause" : "pc"); }

    static async Task Stream(HttpContext ctx, Events events, ILogger log)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        var client = ctx.Request.Headers["X-PCC-Client"].FirstOrDefault() ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
        var outbox = Channel.CreateBounded<(byte[] Data, bool Text)>(new BoundedChannelOptions(50) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }); // 1 s of audio: a slow network loses sound instead of piling up delay
        void Json(object o) => outbox.Writer.TryWrite((JsonSerializer.SerializeToUtf8Bytes(o, Hub.Json), true));
        Action<string> kick = by => { Json(new { t = "kicked", by }); outbox.Writer.TryComplete(); try { cts.CancelAfter(1000); } catch (ObjectDisposedException) { } };
        lock (Gate) { _kick?.Invoke("other"); _kick = kick; }

        MicSink? mic = null;
        AudioTap? speaker = null;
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
                    Json(new { t = "state", mic = mic is { } m ? new { m.Input, bytes = Interlocked.Exchange(ref micBytes, 0), ms = m.LatencyMs } : null, speaker = speaker is null ? null : new { packets = Interlocked.Exchange(ref speakerPackets, 0) } });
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
                    mic.Add(buf.AsSpan(0, len & ~1)); // whole samples
                    Interlocked.Add(ref micBytes, len);
                }
                else Command(buf.AsMemory(0, len));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException) { }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { log.LogDebug(e, "phone"); }
        finally
        {
            lock (Gate) if (_kick == kick) _kick = null;
            cts.Cancel();
            mic?.Dispose();
            speaker?.Dispose();
            outbox.Writer.TryComplete();
            await Task.WhenAll(sender, reporter);
        }

        void Command(ReadOnlyMemory<byte> json)
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            var type = m.GetProperty("t").GetString();
            if (type is not ("mic" or "speaker")) return; // ping: only to be heard
            var on = m.GetProperty("on").GetBoolean();
            try
            {
                if (type == "mic")
                {
                    mic?.Dispose(); mic = null;
                    if (!on) return;
                    mic = new MicSink(m.GetProperty("rate").GetInt32());
                    events.Add("info", "phone", $"Microfono del telefono attivo da {client}");
                }
                else
                {
                    speaker?.Dispose(); speaker = null;
                    if (!on) return;
                    speaker = new AudioTap(p => { Interlocked.Increment(ref speakerPackets); outbox.Writer.TryWrite((p, false)); }, m.GetProperty("opus").GetBoolean());
                    events.Add("info", "phone", $"Audio del PC ascoltato da {client}");
                }
            }
            catch (Exception e) when (e is not (KeyNotFoundException or FormatException))
            {
                log.LogWarning(e, "phone {type}", type);
                Json(new { t = "error", on = type, message = e.Message });
            }
        }
    }
}

/// Sound played into a virtual audio cable: what goes in its "CABLE Input" output comes out of its "CABLE Output" microphone,
/// which Discord and the others use like any microphone. Needs VB-CABLE installed (signed driver).
public sealed class MicSink : IDisposable
{
    readonly MicBuffer _buffer;
    readonly WasapiPlayer _out;
    readonly MMDevice _device;

    public string Input { get; }
    public int LatencyMs => (int)_buffer.Provider.BufferedDuration.TotalMilliseconds + _out.LatencyMilliseconds;

    public MicSink(int rate)
    {
        _device = Cable() ?? throw new InvalidOperationException("Il microfono virtuale (VB-CABLE) non è installato sul PC");
        Input = InputName(_device);
        _buffer = new MicBuffer(rate);
        _out = new WasapiPlayerBuilder().WithDevice(_device).WithSharedMode().WithEventSync().WithLatency(20).Build();
        _out.Init(_buffer.Provider);
        _out.Play();
    }

    public void Add(ReadOnlySpan<byte> pcm) => _buffer.Add(pcm);

    /// The microphone to choose in the other programs, or null when the cable is not installed.
    public static string? Available() { using var d = Cable(); return d is null ? null : InputName(d); }

    static string InputName(MMDevice cable) => cable.FriendlyName.Replace("CABLE Input", "CABLE Output");

    static MMDevice? Cable()
    {
        using var en = new MMDeviceEnumerator();
        MMDevice? found = null;
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            if (found is null && d.FriendlyName.StartsWith("CABLE Input", StringComparison.OrdinalIgnoreCase)) found = d;
            else d.Dispose();
        return found;
    }

    public void Dispose()
    {
        _out.Dispose();
        _device.Dispose();
    }
}

/// Evens out the network: starts 40 ms behind, and drops what would put the voice more than 200 ms late.
public sealed class MicBuffer
{
    const int StartMs = 40, MaxMs = 200;
    readonly byte[] _lead;

    public BufferedWaveProvider Provider { get; }

    public MicBuffer(int rate)
    {
        if (rate is < 8000 or > 48000) throw new InvalidOperationException("Frequenza del microfono non valida");
        Provider = new BufferedWaveProvider(new WaveFormat(rate, 16, 1), TimeSpan.FromSeconds(2)) { ReadFully = true, DiscardOnBufferOverflow = true };
        _lead = new byte[rate * StartMs / 1000 * 2];
    }

    public void Add(ReadOnlySpan<byte> pcm)
    {
        if (Provider.BufferedDuration.TotalMilliseconds > MaxMs) Provider.ClearBuffer();
        if (Provider.BufferedBytes == 0) Provider.AddSamples(_lead); // also after a gap
        Provider.AddSamples(pcm);
    }
}
