using Pcc.Core;

namespace Pcc.Monitoring;

/// Tiered history: 1 s samples for 1 h in RAM, 10 s averages for 24 h and 1 min averages for 30 days in SQLite.
public sealed class History(Db db)
{
    const int RamSeconds = 3600;
    static readonly (int Tier, int Seconds, TimeSpan Keep)[] Tiers = [(1, 10, TimeSpan.FromHours(24)), (2, 60, TimeSpan.FromDays(30))];

    readonly Lock _lock = new();
    readonly Dictionary<string, Queue<(long Ts, double V)>> _ram = [];
    readonly Dictionary<(int Tier, string Key), (double Sum, int N)> _acc = [];
    readonly long[] _bucket = new long[Tiers.Length];
    long _lastCleanup;

    public void Add(Snapshot s) => Add(s.Ts / 1000, Map.Flat(s));

    internal void Add(long ts, Dictionary<string, double> values)
    {
        lock (_lock)
        {
            foreach (var (k, v) in values)
            {
                if (!_ram.TryGetValue(k, out var q)) _ram[k] = q = new Queue<(long, double)>();
                q.Enqueue((ts, v));
                while (q.Count > 0 && q.Peek().Ts <= ts - RamSeconds) q.Dequeue();
            }
            for (var i = 0; i < Tiers.Length; i++)
            {
                var (tier, secs, _) = Tiers[i];
                var bucket = ts / secs * secs;
                if (_bucket[i] != 0 && bucket != _bucket[i]) Flush(tier, _bucket[i]);
                _bucket[i] = bucket;
                foreach (var (k, v) in values)
                {
                    var a = _acc.GetValueOrDefault((tier, k));
                    _acc[(tier, k)] = (a.Sum + v, a.N + 1);
                }
            }
        }
        if (ts - _lastCleanup > 3600)
        {
            _lastCleanup = ts;
            foreach (var (tier, _, keep) in Tiers)
                db.Exec("delete from metrics where tier=$t and ts<$c", ("$t", tier), ("$c", ts - (long)keep.TotalSeconds));
        }
    }

    void Flush(int tier, long bucket)
    {
        var rows = _acc.Where(a => a.Key.Tier == tier && a.Value.N > 0).ToList();
        if (rows.Count == 0) return;
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        foreach (var ((_, key), (sum, n)) in rows)
            Db.Exec(c, "insert into metrics(ts,tier,key,value) values($ts,$t,$k,$v)", ("$ts", bucket), ("$t", tier), ("$k", key), ("$v", sum / n));
        tx.Commit();
        foreach (var r in rows) _acc.Remove(r.Key);
    }

    /// Points [unix seconds, value] for a key over "1h", "6h", "24h", "7d" or "30d".
    public List<double[]> Query(string key, string range, long? now = null)
    {
        var to = now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var (secs, tier) = range switch
        {
            "6h" => (6 * 3600, 1),
            "24h" => (24 * 3600, 1),
            "7d" => (7 * 86400, 2),
            "30d" => (30 * 86400, 2),
            _ => (3600, 0),
        };
        if (tier == 0)
            lock (_lock)
                return _ram.TryGetValue(key, out var q) ? q.Where(p => p.Ts > to - secs).Select(p => new[] { p.Ts, p.V }).ToList() : [];
        return db.Query("select ts,value from metrics where tier=$t and key=$k and ts>$f order by ts",
            r => new[] { (double)r.GetInt64(0), r.GetDouble(1) }, ("$t", tier), ("$k", key), ("$f", to - secs));
    }

    public IEnumerable<string> Keys { get { lock (_lock) return _ram.Keys.ToList(); } }
}
