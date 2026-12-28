using System.Text.Json;
using System.Text.RegularExpressions;
using Pcc.Core;

namespace Pcc.Monitoring;

public sealed record CpuInfo(string Name, int Threads, double Load, double? Temp, double? Clock, double? Power);
public sealed record RamInfo(long Total, long Used);
public sealed record GpuInfo(string Name, double? Load, double? Temp, double? HotSpot, long? MemUsed, long? MemTotal, double? Clock, double? Power, double? Fan);
public sealed record DiskInfo(string Name, string Letters, double Read, double Write, double Active, double? Temp, double? Life);
public sealed record VolumeInfo(string Letter, string Label, long Total, long Free);
public sealed record NetInfo(string Name, string Description, string Kind, double Rx, double Tx, long Speed);
public sealed record FanInfo(string Name, double Rpm);
public sealed record SensorStatus(string Source, string State, string? Note);
public sealed record Snapshot(long Ts, long Uptime, CpuInfo Cpu, RamInfo Ram, List<GpuInfo> Gpus, List<DiskInfo> Disks,
    List<VolumeInfo> Volumes, List<NetInfo> Net, List<FanInfo> Fans, SensorStatus Sensors);

public sealed record Thresholds(double CpuTemp = 90, double GpuTemp = 85, double Ram = 92, double DiskFree = 8);

/// 1 Hz sampling loop in the service: builds the snapshot, pushes it to clients, keeps history, raises alerts.
public sealed class Monitor(Db db, Hub hub, Events events, Mode mode, ILogger<Monitor> log) : BackgroundService
{
    readonly Sampler _sampler = new();
    readonly Lhm _lhm = new();
    readonly History _history = new(db);
    readonly Alerts _alerts = new(events, db: db);
    readonly SemaphoreSlim _wake = new(0, 1);
    public Snapshot? Last { get; private set; }
    public List<Reading> Readings { get; private set; } = [];
    public History History => _history;
    int _volumeTick;
    List<VolumeInfo> _volumes = [];
    string _lastState = "";
    DateTime _idleSinceUtc;
    bool _lhmSuspended;
    bool _forceFullSnapshot;
    Snapshot? _lastBroadcast;
    int _deltaTicks;
    volatile string? _sourceCache;
    volatile Thresholds? _limitsCache;
    /// A routine waits for a temperature: the sensors stay on with no page open too.
    public bool SensorsWanted { get => Volatile.Read(ref _sensorsWanted); set => Volatile.Write(ref _sensorsWanted, value); }
    bool _sensorsWanted;

    internal static readonly TimeSpan LhmIdleGrace = TimeSpan.FromSeconds(15);
    internal static TimeSpan PollDelay(bool hasClients, bool paused) => paused || hasClients ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(5);

    /// "auto" (HWiNFO when shared, else LHM), "hwinfo", "lhm", "basic".
    public string Source => _sourceCache ??= db.Get("sensor_source") ?? "auto";

    public Thresholds Limits => _limitsCache ??= LoadLimits();

    Thresholds LoadLimits()
    {
        if (db.Get("thresholds") is not { } j) return new();
        try { return JsonSerializer.Deserialize<Thresholds>(j, Hub.Json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    public void InvalidateSettings() { _sourceCache = null; _limitsCache = null; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        void OnClientConnected() { Volatile.Write(ref _forceFullSnapshot, true); try { _wake.Release(); } catch (SemaphoreFullException) { } }
        hub.ClientConnected += OnClientConnected;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // Release LHM native handles while paused; after a pause reset rate counters before reading.
                    if (mode.Paused) { _lhm.Close(); _lhmSuspended = true; }
                    if (await mode.WaitActive(ct)) { _sampler.CpuLoad(); _sampler.Disks(); _sampler.Network(); _sampler.Gpus(); await Task.Delay(300, ct); }
                    Tick();
                }
                catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning(e, "monitor tick"); }
                await _wake.WaitAsync(PollDelay(hub.HasClients, mode.Paused), ct);
            }
        }
        catch (OperationCanceledException) { }
        finally { hub.ClientConnected -= OnClientConnected; }
    }

    public override void Dispose() { _lhm.Dispose(); base.Dispose(); }

    void Tick()
    {
        var (readings, status) = ReadSensors();
        Readings = readings;
        if (_volumeTick++ % 10 == 0) _volumes = Sampler.Volumes();
        var (total, used) = _sampler.Ram();
        var cpuLoad = _sampler.CpuLoad();
        var hasSensorGpuLoad = readings.Any(r => (r.Group.StartsWith("GPU", StringComparison.OrdinalIgnoreCase) || r.Group.StartsWith("dGPU", StringComparison.OrdinalIgnoreCase)) && r.Type == "usage");
        var snap = new Snapshot(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Environment.TickCount64 / 1000,
            Map.Cpu(readings, Sampler.CpuName, Environment.ProcessorCount, cpuLoad),
            new RamInfo(total, used),
            Map.Gpus(readings, _sampler.Gpus(skipEnginePoll: !hub.HasClients || hasSensorGpuLoad)),
            Map.Disks(readings, _sampler.Disks()),
            _volumes,
            _sampler.Network(),
            Map.Fans(readings),
            status);
        Last = snap;
        if (hub.HasClients)
        {
            var sendFull = Volatile.Read(ref _forceFullSnapshot) || _lastBroadcast is null || ++_deltaTicks >= 30;
            if (sendFull)
            {
                Volatile.Write(ref _forceFullSnapshot, false);
                _deltaTicks = 0;
                hub.Broadcast("metrics", snap);
            }
            else
            {
                hub.Broadcast("metrics", BuildDeltaPayload(snap, _lastBroadcast));
            }
            _lastBroadcast = snap;
        }
        _history.Add(snap);
        _alerts.Check(snap, Limits);
    }

    internal static object BuildDeltaPayload(Snapshot snap, Snapshot? prev)
    {
        if (prev is null) return snap;
        var d = new Dictionary<string, object?>(11)
        {
            ["ts"] = snap.Ts,
            ["uptime"] = snap.Uptime,
            ["delta"] = true,
        };
        if (snap.Cpu != prev.Cpu) d["cpu"] = snap.Cpu;
        if (snap.Ram != prev.Ram) d["ram"] = snap.Ram;
        if (!snap.Gpus.SequenceEqual(prev.Gpus)) d["gpus"] = snap.Gpus;
        if (!snap.Disks.SequenceEqual(prev.Disks)) d["disks"] = snap.Disks;
        if (!snap.Volumes.SequenceEqual(prev.Volumes)) d["volumes"] = snap.Volumes;
        if (!snap.Net.SequenceEqual(prev.Net)) d["net"] = snap.Net;
        if (!snap.Fans.SequenceEqual(prev.Fans)) d["fans"] = snap.Fans;
        if (snap.Sensors != prev.Sensors) d["sensors"] = snap.Sensors;
        return d;
    }

    (List<Reading>, SensorStatus) ReadSensors()
    {
        var src = Source;
        if (src == "basic") { _lhm.Close(); _lhmSuspended = false; return ([], new SensorStatus("basic", "ok", null)); }
        if (!hub.HasClients && !SensorsWanted)
        {
            if (_idleSinceUtc == default) _idleSinceUtc = DateTime.UtcNow;
            else if (!_lhmSuspended && DateTime.UtcNow - _idleSinceUtc >= LhmIdleGrace)
            {
                _lhm.Close();
                _lhmSuspended = true;
            }
        }
        else
        {
            _idleSinceUtc = default;
            _lhmSuspended = false;
        }
        if (src is "auto" or "hwinfo")
        {
            var (state, list) = HwInfo.Read();
            if (state == "ok") { _lhm.Close(); Changed("hwinfo-ok", null); return (list, new SensorStatus("hwinfo", "ok", null)); }
            var note = state == "expired"
                ? "HWiNFO stopped sharing sensors (the free version does this after 12 hours). Restart HWiNFO or the PC to turn them back on."
                : "HWiNFO is not running or is not sharing sensors (Settings → Shared Memory Support).";
            Changed("hwinfo-" + state, note);
            if (src == "hwinfo") { _lhm.Close(); return ([], new SensorStatus("hwinfo", state, note)); }
            if (_lhmSuspended) return ([], new SensorStatus("lhm", "idle", note));
            try { return (_lhm.Read(), new SensorStatus("lhm", "ok", note)); }
            catch (Exception e) { log.LogDebug(e, "lhm"); return ([], new SensorStatus("basic", "ok", note)); }
        }
        if (_lhmSuspended) return ([], new SensorStatus("lhm", "idle", null));
        try { return (_lhm.Read(), new SensorStatus("lhm", "ok", null)); }
        catch (Exception e) { return ([], new SensorStatus("lhm", "error", e.Message)); }
    }

    void Changed(string state, string? note)
    {
        if (state == _lastState) return;
        var first = _lastState == "";
        _lastState = state;
        if (!first && note is not null) events.Add("warn", "monitor", note);
        else if (!first && state == "hwinfo-ok") events.Add("info", "monitor", "HWiNFO sensors available again");
    }
}

/// Picks the headline values out of the sensor list (HWiNFO or LHM naming).
public static class Map
{
    static double? Find(IEnumerable<Reading> r, string type, params string[] labels)
    {
        foreach (var l in labels)
            if (r.FirstOrDefault(x => x.Type == type && x.Label.Equals(l, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit.Value;
        return null;
    }

    static bool IsCpu(Reading r) => r.Group.StartsWith("CPU", StringComparison.OrdinalIgnoreCase);
    static bool IsGpu(Reading r) => r.Group.StartsWith("GPU", StringComparison.OrdinalIgnoreCase) || r.Group.StartsWith("dGPU", StringComparison.OrdinalIgnoreCase);
    static readonly Regex CoreClock = new(@"^Core \d+ Clock$|^CPU Core #\d+$", RegexOptions.IgnoreCase);

    public static CpuInfo Cpu(List<Reading> all, string name, int threads, double load)
    {
        var cpu = all.Where(IsCpu).ToList();
        var temp = Find(cpu, "temp", "CPU Package", "Core Max", "CPU (Tctl/Tdie)", "Core (Tctl/Tdie)", "Core Average");
        var power = Find(cpu, "power", "CPU Package Power", "Package", "CPU Package");
        var clocks = cpu.Where(r => r.Type == "clock" && CoreClock.IsMatch(r.Label)).Select(r => r.Value).ToList();
        // LHM without its driver reports 0 W / 0 MHz instead of nothing
        return new CpuInfo(name, threads, load, temp, clocks.Count > 0 && clocks.Average() > 0 ? clocks.Average() : null, power > 0 ? power : null);
    }

    public static List<GpuInfo> Gpus(List<Reading> all, List<GpuInfo> basic)
    {
        // one group per GPU: the sensor groups that carry a temperature (skips per-engine/D3D side groups)
        var groups = all.Where(IsGpu).GroupBy(r => r.Group).Where(g => g.Any(r => r.Type == "temp")).ToList();
        if (basic.Count == 0 && groups.Count == 0) return basic;
        static string NormGpu(string s) => Regex.Replace(Regex.Replace(s, @"^d?GPU( \[#\d+\])?:\s*", "", RegexOptions.IgnoreCase), @"[^a-z0-9]", "", RegexOptions.IgnoreCase);
        var usedGroups = new HashSet<int>();
        var result = new List<GpuInfo>();
        for (var i = 0; i < basic.Count; i++)
        {
            var b = basic[i];
            var bn = NormGpu(b.Name);
            var gi = groups.FindIndex(g =>
            {
                var gn = NormGpu(g.Key);
                return bn.Length > 3 && gn.Length > 3 && (gn.Contains(bn, StringComparison.OrdinalIgnoreCase) || bn.Contains(gn, StringComparison.OrdinalIgnoreCase));
            });
            if (gi < 0 || usedGroups.Contains(gi))
                gi = Enumerable.Range(0, groups.Count).FirstOrDefault(idx => !usedGroups.Contains(idx), -1);
            var g = gi >= 0 && usedGroups.Add(gi) ? groups[gi].ToList() : [];
            var memMb = Find(g, "other", "GPU Memory Allocated", "GPU Memory Used");
            var sensorLoad = Find(g, "usage", "GPU Core Load", "GPU Core", "GPU Utilization");
            var load = sensorLoad ?? b.Load;
            result.Add(new GpuInfo(
                b.Name,
                load,
                Find(g, "temp", "GPU Temperature", "GPU Core"),
                Find(g, "temp", "GPU Hot Spot Temperature", "GPU Hot Spot"),
                b.MemUsed ?? (memMb is { } mb ? (long)(mb * 1024 * 1024) : null),
                b.MemTotal is > 0 ? b.MemTotal : null,
                Find(g, "clock", "GPU Clock", "GPU Core"),
                Find(g, "power", "GPU Power", "GPU Package", "GPU Board Power"),
                Find(g, "fan", "GPU Fan1", "GPU Fan", "GPU Fan 1")));
        }
        for (var gi = 0; gi < groups.Count; gi++)
        {
            if (usedGroups.Contains(gi)) continue;
            var g = groups[gi].ToList();
            var memMb = Find(g, "other", "GPU Memory Allocated", "GPU Memory Used");
            result.Add(new GpuInfo(
                Regex.Replace(groups[gi].Key, @"^d?GPU( \[#\d+\])?:\s*", ""),
                Find(g, "usage", "GPU Core Load", "GPU Core", "GPU Utilization"),
                Find(g, "temp", "GPU Temperature", "GPU Core"),
                Find(g, "temp", "GPU Hot Spot Temperature", "GPU Hot Spot"),
                memMb is { } mb ? (long)(mb * 1024 * 1024) : null,
                null,
                Find(g, "clock", "GPU Clock", "GPU Core"),
                Find(g, "power", "GPU Power", "GPU Package", "GPU Board Power"),
                Find(g, "fan", "GPU Fan1", "GPU Fan", "GPU Fan 1")));
        }
        return result;
    }

    public static List<DiskInfo> Disks(List<Reading> all, List<DiskInfo> basic)
    {
        var smart = all.Where(r => r.Group.StartsWith("S.M.A.R.T.", StringComparison.OrdinalIgnoreCase) || r.Group.StartsWith("Drive:", StringComparison.OrdinalIgnoreCase)).ToList();
        return basic.Select(d =>
        {
            var first = d.Letters.Split(' ').FirstOrDefault() ?? "";
            var mine = smart.Where(r => (first.Length > 0 && r.Group.Contains($"[{first}]")) || (d.Name.Length > 3 && r.Group.Contains(d.Name, StringComparison.OrdinalIgnoreCase))).ToList();
            return d with { Temp = Find(mine, "temp", "Drive Temperature", "Temperature", "Composite Temperature"), Life = Find(mine, "usage", "Drive Remaining Life", "Remaining Life") };
        }).ToList();
    }

    public static List<FanInfo> Fans(List<Reading> all) =>
        all.Where(r => r.Type == "fan" && !IsGpu(r) && r.Value > 0).Select(r => new FanInfo(r.Label, r.Value)).ToList();

    /// Flat key → value view used by history and alerts.
    public static Dictionary<string, double> Flat(Snapshot s)
    {
        var d = new Dictionary<string, double> { ["cpu.load"] = s.Cpu.Load, ["ram.load"] = 100.0 * s.Ram.Used / Math.Max(1, s.Ram.Total) };
        if (s.Cpu.Temp is { } ct) d["cpu.temp"] = ct;
        if (s.Cpu.Power is { } cp) d["cpu.power"] = cp;
        if (s.Cpu.Clock is { } cc) d["cpu.clock"] = cc;
        for (var i = 0; i < s.Gpus.Count; i++)
        {
            var g = s.Gpus[i];
            if (g.Load is { } l) d[$"gpu{i}.load"] = l;
            if (g.Temp is { } t) d[$"gpu{i}.temp"] = t;
            if (g.Power is { } p) d[$"gpu{i}.power"] = p;
            if (g.MemUsed is { } m && g.MemTotal is > 0) d[$"gpu{i}.mem"] = 100.0 * m / g.MemTotal.Value;
        }
        d["disk.read"] = s.Disks.Sum(x => x.Read);
        d["disk.write"] = s.Disks.Sum(x => x.Write);
        var phys = s.Net.Where(n => n.Kind != "tailscale").ToList();
        d["net.rx"] = phys.Sum(n => n.Rx);
        d["net.tx"] = phys.Sum(n => n.Tx);
        return d;
    }
}

/// Notifies once when a value stays over its limit for 30 s; re-arms after it drops back (with hysteresis).
public sealed class Alerts(Events events, Func<DateTime>? clock = null, Db? db = null)
{
    readonly Dictionary<string, (DateTime since, DateTime last, bool fired, bool room)> _state = [];

    public void Check(Snapshot s, Thresholds t)
    {
        Eval("cpu.temp", s.Cpu.Temp, t.CpuTemp, 5, v => $"CPU temperature high: {v:0} °C (threshold {t.CpuTemp:0} °C)");
        for (var i = 0; i < s.Gpus.Count; i++)
            Eval($"gpu{i}.temp", s.Gpus[i].Temp, t.GpuTemp, 5, v => $"GPU temperature high: {v:0} °C (threshold {t.GpuTemp:0} °C)");
        Eval("ram", 100.0 * s.Ram.Used / Math.Max(1, s.Ram.Total), t.Ram, 4, v => $"Memory nearly full: {v:0}% in use");
        foreach (var vol in s.Volumes)
            Eval("disk." + vol.Letter, -(100.0 * vol.Free / Math.Max(1, vol.Total)), -t.DiskFree, 2,
                v => $"Disk nearly full on {vol.Letter}: {-v:0.#}% free");
    }

    void Eval(string key, double? value, double limit, double hysteresis, Func<double, EventText> message)
    {
        if (value is not { } v) return;
        var now = clock?.Invoke() ?? DateTime.UtcNow;
        _state.TryGetValue(key, out var st);
        if (v >= limit)
        {
            if (st.since == default || now < st.last || now - st.last > TimeSpan.FromSeconds(15)) st.since = now; // a gap in sampling (pause) or a clock put back restarts the count; well above PollDelay, or with no page open it would never end
            st.last = now;
            if (!st.fired && now - st.since >= TimeSpan.FromSeconds(30)) { events.Add("warn", "monitor", message(v), notify: News(key, now)); (st.fired, st.room) = (true, false); }
        }
        else if (!st.fired || v < limit - hysteresis)
        {
            var room = v < limit - hysteresis;
            st = (default, default, false, st.room || room && Said(key, null)); // Said once: also what was said before this start of the service; the 30 s must be uninterrupted; once fired, re-arm only below the hysteresis
        }
        _state[key] = st;
    }

    /// Worth ringing a phone. Memory comes and goes by itself. A disk stays full for months, and this starts over with the PC: again after a week, or if it had room meanwhile.
    bool News(string key, DateTime now)
    {
        if (!key.StartsWith("disk.")) return key != "ram";
        if (long.TryParse(db?.Get("said_" + key), out var said) && said <= now.Ticks && now.Ticks - said < TimeSpan.TicksPerDay * 7) return false;
        Said(key, now.Ticks.ToString());
        return true;
    }

    /// False when it cannot be written: a disk full to the last byte is told all the same, and so is the rest.
    bool Said(string key, string? when)
    {
        try { db?.Set("said_" + key, when); return true; }
        catch (Microsoft.Data.Sqlite.SqliteException) { return false; }
    }
}
