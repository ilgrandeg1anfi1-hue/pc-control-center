namespace Pcc.Core;

public sealed record EventItem(long Id, long Ts, string Level, string Kind, string Message, bool Read);

/// Internal notifications: stored in the DB and pushed live over the hub.
/// In a helper process (relay=true) they are only sent to the service, which stores them.
public sealed class Events(Db db, Hub hub, bool relay = false)
{
    public void Add(string level, string kind, string message)
    {
        if (relay) { hub.Broadcast("__event", new { level, kind, message }); return; }
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // returning id: max(id) could be another thread's event inserted meanwhile
        var id = (long)db.Scalar("insert into events(ts,level,kind,message) values($t,$l,$k,$m) returning id", ("$t", ts), ("$l", level), ("$k", kind), ("$m", message))!;
        hub.Broadcast("event", new EventItem(id, ts, level, kind, message, false));
        db.Exec("delete from events where id <= $id - 1000", ("$id", id)); // keep the last 1000
    }

    public List<EventItem> List(int limit = 200) =>
        db.Query("select id,ts,level,kind,message,read from events order by id desc limit $n",
            r => new EventItem(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt64(5) != 0),
            ("$n", limit));

    public void MarkAllRead() => db.Exec("update events set read=1 where read=0");

    public void Clear() => db.Exec("delete from events");
}
