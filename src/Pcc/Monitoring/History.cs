using Pcc.Core;

namespace Pcc.Monitoring;

/// Tiered history: 1 s samples for 1 h in RAM, 10 s averages for 24 h and 1 min averages for 30 days in SQLite.
public sealed class History(Db db)
{
    const int RamSeconds = 3600;
    static readonly (int Tier, int Seconds, TimeSpan Keep)[] Tiers = [(1, 10, TimeSpan.FromHours(24)), (2, 60, TimeSpan.FromDays(30))];

    readonly record struct Sample(long Ts, double V);

    sealed class RingBuffer(int capacity)
    {
        readonly Sample[] _buf = new Sample[capacity];
        int _head;
        int _count;

        public void Push(long ts, double v)
        {
            if (_count < _buf.Length)
            {
                _buf[(_head + _count) % _buf.Length] = new Sample(ts, v);
                _count++;
            }
            else
            {
                _buf[_head] = new Sample(ts, v);
                _head = (_head + 1) % _buf.Length;
            }
            var cutoff = ts - RamSeconds;
            while (_count > 0 && _buf[_head].Ts <= cutoff)
            {
                _head = (_head + 1) % _buf.Length;
                _count--;
            }
        }

        public List<double[]> QueryAfter(long afterTs)
        {
            var res = new List<double[]>(_count);
            for (var i = 0; i < _count; i++)
            {
                var s = _buf[(_head + i) % _buf.Length];
                if (s.Ts > afterTs) res.Add([s.Ts, s.V]);
            }
            return res;
        }
    }

    readonly Lock _lock = new();
    readonly Dictionary<string, RingBuffer> _ram = [];
    readonly Dictionary<string, (double Sum, int N)>[] _acc = [.. Enumerable.Range(0, Tiers.Length).Select(_ => new Dictionary<string, (double Sum, int N)>())];
    readonly long[] _bucket = new long[Tiers.Length];
    long _lastCleanup;
    long _lastCheckpoint;

    public void Add(Snapshot s) => Add(s.Ts / 1000, Map.Flat(s));

    internal void Add(long ts, Dictionary<string, double> values)
    {
        List<(int Tier, long Bucket, List<(string Key, double Value)> Rows)>? toFlush = null;
        lock (_lock)
        {
            foreach (var (k, v) in values)
            {
                if (!_ram.TryGetValue(k, out var ring)) _ram[k] = ring = new RingBuffer(RamSeconds);
                ring.Push(ts, v);
            }
            for (var i = 0; i < Tiers.Length; i++)
            {
                var (tier, secs, _) = Tiers[i];
                var bucket = ts / secs * secs;
                if (_bucket[i] != 0 && bucket != _bucket[i])
                {
                    var rows = TakeFlush(i);
                    if (rows.Count > 0) (toFlush ??= []).Add((tier, _bucket[i], rows));
                }
                _bucket[i] = bucket;
                var acc = _acc[i];
                foreach (var (k, v) in values)
                {
                    acc.TryGetValue(k, out var a);
                    acc[k] = (a.Sum + v, a.N + 1);
                }
            }
        }
        if (toFlush is not null)
            foreach (var (tier, bucket, rows) in toFlush) FlushToDb(tier, bucket, rows);
        if (ts - _lastCleanup > 3600 || ts < _lastCleanup)
        {
            _lastCleanup = ts;
            foreach (var (tier, _, keep) in Tiers)
                db.Exec("delete from metrics where tier=$t and ts<$c", ("$t", tier), ("$c", ts - (long)keep.TotalSeconds));
        }
        if (ts - _lastCheckpoint >= 300 || ts < _lastCheckpoint)
        {
            _lastCheckpoint = ts;
            db.CheckpointIfNeeded();
        }
    }

    List<(string Key, double Value)> TakeFlush(int tierIndex)
    {
        var acc = _acc[tierIndex];
        if (acc.Count == 0) return [];
        var rows = new List<(string, double)>(acc.Count);
        foreach (var (k, v) in acc)
            if (v.N > 0) rows.Add((k, v.Sum / v.N));
        acc.Clear();
        return rows;
    }

    void FlushToDb(int tier, long bucket, List<(string Key, double Value)> rows)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        foreach (var (key, val) in rows)
            Db.Exec(c, "insert into metrics(ts,tier,key,value) values($ts,$t,$k,$v)", ("$ts", bucket), ("$t", tier), ("$k", key), ("$v", val));
        tx.Commit();
    }

    /// Points [unix seconds, value] for a key over "1h", "6h", "24h", "7d" or "30d".
    public List<double[]> Query(string key, string range, long? now = null)
    {
        var to = now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var (secs, tier, step) = range switch
        {
            "6h" => (6 * 3600, 1, 1),
            "24h" => (24 * 3600, 1, 1),
            "7d" => (7 * 86400, 2, 1),
            "30d" => (30 * 86400, 2, 600), // one a minute would be 43,000 points, over 1 MB for a phone
            _ => (3600, 0, 1),
        };
        if (tier == 0)
            lock (_lock)
                return _ram.TryGetValue(key, out var ring) ? ring.QueryAfter(to - secs) : [];
        return db.Query("select ts/$s*$s,avg(value) from metrics where tier=$t and key=$k and ts>$f group by ts/$s order by 1",
            r => new[] { (double)r.GetInt64(0), r.GetDouble(1) }, ("$t", tier), ("$k", key), ("$f", to - secs), ("$s", step));
    }

    public IEnumerable<string> Keys { get { lock (_lock) return _ram.Keys.ToList(); } }
}
