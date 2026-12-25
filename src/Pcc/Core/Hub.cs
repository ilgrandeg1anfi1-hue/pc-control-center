using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace Pcc.Core;

/// Telemetry/event WebSocket fan-out. Each client has a small bounded queue: a slow client loses the oldest messages
/// instead of building up latency or memory.
public sealed class Hub
{
    sealed class Client(WebSocket ws, string session, bool remote)
    {
        public readonly WebSocket Ws = ws;
        public readonly string Session = session;
        public readonly bool Remote = remote;
        public readonly Channel<byte[]> Queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        public readonly CancellationTokenSource Cts = new();
        public volatile bool PolicyClosed;
        public long Heard; // TickCount64 of its last message
    }

    const int MaxIncomingBytes = 64 * 1024;
    readonly ConcurrentDictionary<Guid, Client> _clients = new();
    readonly ConcurrentBag<Action<string>> _kickHandlers = [];
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// Registers a streaming module's kick callback so pause/disconnect decouples Server from feature types.
    public void OnKick(Action<string> handler) => _kickHandlers.Add(handler);

    /// Kicks all registered streaming modules (remote desktop, webcam, phone, future modules).
    public void KickStreams(string by)
    {
        foreach (var h in _kickHandlers)
            try { h(by); } catch { }
    }

    public bool HasClients => !_clients.IsEmpty;
    /// A page open in front of somebody on another device (a hidden page hangs up by itself).
    public bool HasRemoteClients => _clients.Values.Any(c => c.Remote);
    /// A page of this session has answered to an event sent at `since` (TickCount64): somebody has it in front. Being connected does not prove it,
    /// a phone that dropped off the network stays in the list until its ping fails.
    public async Task<bool> Answered(string session, long since)
    {
        for (var i = 0; i < 20 && _clients.Values.Any(c => c.Session == session); i++, await Task.Delay(250))
            if (_clients.Values.Any(c => c.Session == session && Volatile.Read(ref c.Heard) >= since)) return true;
        return false;
    }
    public int ClientCount => _clients.Count;
    public event Action? ClientConnected;

    public async Task Run(WebSocket ws, string session, Func<string, Task>? onMessage, CancellationToken ct, bool remote = false)
    {
        var id = Guid.NewGuid();
        var client = new Client(ws, session, remote);
        _clients[id] = client;
        ClientConnected?.Invoke();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, client.Cts.Token);
        var sendTask = SendLoop(client, linked.Token);
        var buf = new byte[16 * 1024];
        using var ms = new MemoryStream();
        var skip = false;
        try
        {
            while (ws.State == WebSocketState.Open && !linked.IsCancellationRequested)
            {
                var r = await ws.ReceiveAsync(buf, linked.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                if (r.MessageType != WebSocketMessageType.Text) continue;
                if (ms.Length + r.Count > MaxIncomingBytes) { ms.SetLength(0); skip = !r.EndOfMessage; continue; }
                if (skip) { skip = !r.EndOfMessage; continue; }
                ms.Write(buf, 0, r.Count);
                if (!r.EndOfMessage) continue;
                var text = System.Text.Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                ms.SetLength(0);
                Volatile.Write(ref client.Heard, Environment.TickCount64);
                if (onMessage != null) await onMessage(text);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
        finally
        {
            _clients.TryRemove(id, out _);
            client.Queue.Writer.TryComplete();
            await sendTask;
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                var status = client.PolicyClosed ? WebSocketCloseStatus.PolicyViolation : WebSocketCloseStatus.NormalClosure;
                var desc = client.PolicyClosed ? "session" : null;
                using var bye = new CancellationTokenSource(TimeSpan.FromSeconds(2)); // a client that vanished never answers
                try { await ws.CloseAsync(status, desc, bye.Token); } catch { }
            }
            client.Cts.Dispose();
        }
    }

    public void Broadcast(string type, object data)
    {
        if (_clients.IsEmpty) return;
        BroadcastRaw(JsonSerializer.SerializeToUtf8Bytes(new { type, data }, Json));
    }

    public void BroadcastRaw(byte[] json)
    {
        foreach (var c in _clients.Values) c.Queue.Writer.TryWrite(json);
    }

    static async Task SendLoop(Client c, CancellationToken ct)
    {
        try
        {
            await foreach (var bytes in c.Queue.Reader.ReadAllAsync(ct))
            {
                using var sendTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                sendTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                await c.Ws.SendAsync(bytes, WebSocketMessageType.Text, true, sendTimeout.Token);
            }
        }
        catch { try { c.Cts.Cancel(); } catch (ObjectDisposedException) { } }
    }

    /// Closes sockets whose session is no longer valid (logout, expiry, pause).
    /// Signals the client's queue & CTS instead of calling CloseOutputAsync concurrently with SendLoop.
    public void CloseWhere(Func<string, bool> shouldClose)
    {
        foreach (var (id, c) in _clients)
            if (shouldClose(c.Session) && _clients.TryRemove(id, out _))
            {
                c.PolicyClosed = true;
                c.Queue.Writer.TryComplete();
                try { c.Cts.Cancel(); } catch (ObjectDisposedException) { }
            }
    }
}
