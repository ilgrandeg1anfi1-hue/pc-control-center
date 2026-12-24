using Pcc.Auth;
using Pcc.Core;

namespace Pcc.Devices;

/// A call between a device and the PC (service): microphone, camera and speaker both ways. The two pages talk over WebRTC by themselves,
/// with the browser's echo cancellation; here only the ring, the two SDPs and who is still there. One call at a time, always answered by hand.
/// Broadcast as "call": {t:ring,id,pc,sdp} | {t:answer,id,sdp} | {t:end,id}; pc = it comes from the PC's own window.
public sealed class Calls(Func<long>? clock = null)
{
    public const int RingMs = 60_000, SilenceMs = 45_000; // the pages in a call report every 15 s
    const int MaxSdp = 64 * 1024;

    public sealed record Call(string Id, bool FromPc, string Sdp);
    public sealed record Req(string? Id, string? Sdp);

    readonly Lock _gate = new();
    Call? _call;
    string? _answer; // its SDP: a caller whose page was hidden or reconnecting missed the broadcast
    bool _answered => _answer is not null;
    long _pcSeen, _deviceSeen; // unanswered: when it began to ring

    long Now => clock?.Invoke() ?? Environment.TickCount64;

    // under _gate: a call nobody ended (a page closed, a phone without network) ends by itself
    Call? Current()
    {
        if (_call is not null && Now - Math.Min(_pcSeen, _deviceSeen) >= (_answered ? SilenceMs : RingMs)) _call = null;
        return _call;
    }

    /// Ringing or in progress: the PC is in use (Updates, Away).
    public bool Active { get { lock (_gate) return Current() is not null; } }
    public Call? Ringing { get { lock (_gate) return Current() is { } c && !_answered ? c : null; } }

    public (string Id, string Sdp)? Answered { get { lock (_gate) return Current() is { } c && _answer is { } sdp ? (c.Id, sdp) : null; } }

    /// False when busy. A new ring takes the place of one nobody answered.
    public bool Ring(string id, bool fromPc, string sdp)
    {
        lock (_gate)
        {
            if (Current() is not null && _answered) return false;
            _call = new(id, fromPc, sdp);
            _answer = null;
            _pcSeen = _deviceSeen = Now;
            return true;
        }
    }

    /// Only the other side answers, and only the first one.
    public bool Answer(string id, bool fromPc, string sdp)
    {
        lock (_gate)
        {
            if (Current() is not { } c || c.Id != id || _answered || c.FromPc == fromPc) return false;
            _answer = sdp;
            _pcSeen = _deviceSeen = Now;
            return true;
        }
    }

    public bool Alive(string id, bool fromPc)
    {
        lock (_gate)
        {
            if (Current()?.Id != id || !_answered) return false;
            if (fromPc) _pcSeen = Now; else _deviceSeen = Now;
            return true;
        }
    }

    public bool End(string id)
    {
        lock (_gate)
        {
            if (Current()?.Id != id) return false;
            _call = null;
            return true;
        }
    }

    public static void Map(WebApplication app)
    {
        var calls = app.Services.GetRequiredService<Calls>();
        var hub = app.Services.GetRequiredService<Hub>();
        var events = app.Services.GetRequiredService<Events>();
        var helpers = app.Services.GetService<Helpers>(); // null in dev and portable: only the open pages ring
        static bool Valid(Req r) => Guid.TryParse(r.Id, out _) && r.Sdp is { Length: > 0 and <= MaxSdp };
        static bool Pc(HttpContext ctx) => System.Net.IPAddress.TryParse(AuthApi.ClientIp(ctx), out var ip) && System.Net.IPAddress.IsLoopback(ip);
        IResult Over() => Results.NotFound(new { error = "The call has ended" });

        app.MapGet("/api/call", () => new
        {
            call = calls.Ringing is { } c ? new { id = c.Id, pc = c.FromPc, sdp = c.Sdp } : null,
            answer = calls.Answered is { } a ? new { id = a.Id, sdp = a.Sdp } : null,
        });
        app.MapPost("/api/call/ring", (Req r, HttpContext ctx) =>
        {
            if (!Valid(r)) return Results.BadRequest(new { error = "Invalid call" });
            var pc = Pc(ctx);
            if (!calls.Ring(r.Id!, pc, r.Sdp!)) return Results.Conflict(new { error = "Another call is in progress" });
            hub.Broadcast("call", new { t = "ring", id = r.Id, pc, sdp = r.Sdp });
            if (!pc) _ = helpers?.Ring(AuthApi.ClientIp(ctx));
            return Results.Ok();
        });
        app.MapPost("/api/call/answer", (Req r, HttpContext ctx) =>
        {
            if (!Valid(r)) return Results.BadRequest(new { error = "Invalid call" });
            if (!calls.Answer(r.Id!, Pc(ctx), r.Sdp!)) return Over();
            hub.Broadcast("call", new { t = "answer", id = r.Id, sdp = r.Sdp });
            _ = helpers?.Ring(null);
            events.Add("info", "phone", "Call started between the PC and a device");
            return Results.Ok();
        });
        app.MapPost("/api/call/alive", (Req r, HttpContext ctx) => r.Id is { } id && calls.Alive(id, Pc(ctx)) ? Results.Ok() : Over());
        app.MapPost("/api/call/end", (Req r) =>
        {
            if (r.Id is not { } id || !calls.End(id)) return Results.Ok(); // already over
            hub.Broadcast("call", new { t = "end", id });
            _ = helpers?.Ring(null);
            return Results.Ok();
        });
    }
}
