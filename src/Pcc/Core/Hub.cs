using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace Pcc.Core;

/// Telemetry/event WebSocket fan-out. Each client has a small bounded queue: a slow client loses the oldest messages
/// instead of building up latency or memory.
public sealed class Hub
{
    sealed class Client(WebSocket ws, string session)
    {
        public readonly WebSocket Ws = ws;
        public readonly string Session = session;
        public readonly Channel<byte[]> Queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(128) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    }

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

    public async Task Run(WebSocket ws, string session, Func<string, Task>? onMessage, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var client = new Client(ws, session);
        _clients[id] = client;
        _ = SendLoop(client);
        var buf = new byte[16 * 1024];
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var r = await ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) break;
                if (r.EndOfMessage && r.MessageType == WebSocketMessageType.Text && onMessage != null)
                    await onMessage(System.Text.Encoding.UTF8.GetString(buf, 0, r.Count));
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { }
        finally
        {
            _clients.TryRemove(id, out _);
            client.Queue.Writer.TryComplete();
            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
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

    static async Task SendLoop(Client c)
    {
        try
        {
            await foreach (var bytes in c.Queue.Reader.ReadAllAsync())
                await c.Ws.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch { }
    }

    /// Closes sockets whose session is no longer valid (logout, expiry, pause).
    public void CloseWhere(Func<string, bool> shouldClose)
    {
        foreach (var (id, c) in _clients)
            if (shouldClose(c.Session) && _clients.TryRemove(id, out _) && c.Queue.Writer.TryComplete())
                _ = c.Ws.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "session", CancellationToken.None).ContinueWith(_ => { });
    }
}
