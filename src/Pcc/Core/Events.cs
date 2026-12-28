using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Pcc.Core;

/// Parts: the sentence with {0}, {1}… in place of its values, then the values. The page and the notifications translate the sentence with them.
/// Notify: only when it happens, for the pages open then: a device with the app in front of it shows it there instead of ringing.
public sealed record EventItem(long Id, long Ts, string Level, string Kind, string Message, bool Read, string[]? Parts = null, bool Notify = false);

/// The text of an event. An interpolated string becomes one by itself, and keeps its values apart from the sentence so that this can be translated.
[InterpolatedStringHandler]
public sealed class EventText
{
    readonly StringBuilder _text = new(), _sentence = new();
    readonly List<string> _values = [];

    public EventText(int literalLength, int formattedCount) { }
    public EventText(string text, string[]? parts = null)
    {
        _text.Append(text);
        _sentence.Append(parts?[0]);
        _values.AddRange(parts?[1..] ?? []);
    }
    public static implicit operator EventText(string text) => new(text);

    public void AppendLiteral(string s) { _text.Append(s); _sentence.Append(s); }
    public void AppendFormatted<T>(T value, string? format = null)
    {
        var s = value is IFormattable f ? f.ToString(format, CultureInfo.CurrentCulture) : value?.ToString() ?? "";
        _text.Append(s);
        _sentence.Append('{').Append(_values.Count).Append('}');
        _values.Add(s);
    }

    public override string ToString() => _text.ToString();
    public string[]? Parts => _values.Count == 0 ? null : [_sentence.ToString(), .. _values];
}

/// Internal notifications: stored in the DB and pushed live over the hub.
/// In a helper process (relay=true) they are only sent to the service, which stores them.
public sealed class Events(Db db, Hub hub, bool relay = false, Push? push = null)
{
    /// `notify`: also with the app closed, on the devices that asked for it. `except`: not on this device (its Tailscale node), which already knows.
    public void Add(string level, string kind, EventText text, bool notify = false, string? except = null)
    {
        var message = text.ToString();
        var parts = text.Parts;
        if (relay) { hub.Broadcast("__event", new { level, kind, message, parts, notify }); return; }
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var since = Environment.TickCount64; // a page can answer before the lines below are done
        try
        {
            // returning id: max(id) could be another thread's event inserted meanwhile
            var id = (long)db.Scalar("insert into events(ts,level,kind,message,parts) values($t,$l,$k,$m,$p) returning id",
                ("$t", ts), ("$l", level), ("$k", kind), ("$m", message), ("$p", parts is null ? null : JsonSerializer.Serialize(parts)))!;
            since = Environment.TickCount64;
            hub.Broadcast("event", new EventItem(id, ts, level, kind, message, false, parts, notify));
            db.Exec("delete from events where id <= $id - 1000", ("$id", id)); // keep the last 1000
        }
        catch (SqliteException) { } // disk full or locked: whoever tells something (the routines, the restart of a helper) goes on all the same, and the phone still rings
        if (notify) push?.Send(kind, parts ?? [message], since, except);
    }

    public List<EventItem> List(int limit = 200) =>
        db.Query("select id,ts,level,kind,message,read,parts from events order by id desc limit $n",
            r => new EventItem(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5) != 0, r.IsDBNull(6) ? null : JsonSerializer.Deserialize<string[]>(r.GetString(6))),
            ("$n", limit));

    public void MarkAllRead() => db.Exec("update events set read=1 where read=0");

    public void Clear() => db.Exec("delete from events");
}
