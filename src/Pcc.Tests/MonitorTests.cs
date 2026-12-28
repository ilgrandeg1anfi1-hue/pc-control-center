using System.Buffers.Binary;
using System.Text;
using Pcc.Core;
using Pcc.Monitoring;

public class MonitorTests
{
    static byte[] HwInfoBuffer(DateTimeOffset poll, uint signature = 0x53695748)
    {
        const int sSize = 264, rSize = 316, sOff = 44;
        var sensors = new[] { ("CPU [#0]: Intel Core i7: DTS", "CPU [#0]: Intel Core i7: DTS"), ("GPU [#0]: NVIDIA", "") };
        var readings = new[] { (1, 0, "CPU Package", "Package CPU", "°C", 55.0), (5, 1, "GPU Power", "", "W", 120.5) };
        var rOff = sOff + sensors.Length * sSize;
        var buf = new byte[rOff + readings.Length * rSize];
        void U32(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(o), v);
        void Str(int o, string s) => Encoding.Latin1.GetBytes(s).CopyTo(buf, o);
        U32(0, signature);
        BinaryPrimitives.WriteInt64LittleEndian(buf.AsSpan(12), poll.ToUnixTimeSeconds());
        U32(20, sOff); U32(24, sSize); U32(28, (uint)sensors.Length);
        U32(32, (uint)rOff); U32(36, rSize); U32(40, (uint)readings.Length);
        for (var i = 0; i < sensors.Length; i++) { Str(sOff + i * sSize + 8, sensors[i].Item1); Str(sOff + i * sSize + 8 + 128, sensors[i].Item2); }
        for (var i = 0; i < readings.Length; i++)
        {
            var (type, idx, label, shown, unit, value) = readings[i];
            var o = rOff + i * rSize;
            U32(o, (uint)type); U32(o + 4, (uint)idx);
            Str(o + 12, label); Str(o + 12 + 128, shown); Str(o + 12 + 256, unit);
            BinaryPrimitives.WriteDoubleLittleEndian(buf.AsSpan(o + 12 + 256 + 16), value);
        }
        return buf;
    }

    [Fact]
    public void HwInfo_parse_reads_names_values_and_detects_expiry()
    {
        var now = DateTimeOffset.UtcNow;
        var (state, list) = HwInfo.Parse(HwInfoBuffer(now), now);
        Assert.Equal("ok", state);
        Assert.Equal(2, list.Count);
        Assert.Equal(new Reading("CPU [#0]: Intel Core i7: DTS", "CPU Package", "temp", 55, "°C", "CPU [#0]: Intel Core i7: DTS", "Package CPU"), list[0]);
        Assert.Equal(("GPU [#0]: NVIDIA", "GPU Power", "power", 120.5, (string?)null), (list[1].Group, list[1].Label, list[1].Type, list[1].Value, list[1].ShownLabel));

        Assert.Equal("expired", HwInfo.Parse(HwInfoBuffer(now, 0x44414544), now).State); // 'DEAD'
        Assert.Equal("expired", HwInfo.Parse(HwInfoBuffer(now.AddMinutes(-5)), now).State); // HWiNFO stopped polling
        Assert.Equal("absent", HwInfo.Parse(new byte[10], now).State);
    }

    [Fact]
    public void HwInfo_reads_only_the_bytes_the_header_points_at()
    {
        var now = DateTimeOffset.UtcNow;
        var full = HwInfoBuffer(now);
        var padded = new byte[full.Length + 100_000]; // the real mapping is far bigger than its data
        full.CopyTo(padded, 0);
        var need = HwInfo.DataLength(padded[..44]);
        Assert.Equal(full.Length, need);
        Assert.Equal(HwInfo.Parse(full, now).Readings, HwInfo.Parse(padded[..(int)need], now).Readings);
        Assert.Equal(0, HwInfo.DataLength(HwInfoBuffer(now, 0x44414544)[..44])); // 'DEAD': nothing more to read
        Assert.Equal(0, HwInfo.DataLength(new byte[10]));
    }

    [Fact]
    public void Map_picks_headline_values_by_original_label()
    {
        var r = new List<Reading>
        {
            new("CPU [#0]: Intel Core i7: DTS", "CPU Package", "temp", 61, "°C"),
            new("CPU [#0]: Intel Core i7", "Core 0 Clock", "clock", 4000, "MHz"),
            new("CPU [#0]: Intel Core i7", "Core 1 Clock", "clock", 5000, "MHz"),
            new("CPU [#0]: Intel Core i7: Enhanced", "CPU Package Power", "power", 40, "W"),
            new("GPU [#0]: NVIDIA RTX", "GPU Temperature", "temp", 50, "°C"),
            new("GPU [#0]: NVIDIA RTX", "GPU Power", "power", 100, "W"),
            new("S.M.A.R.T.: Samsung SSD [C:]", "Drive Temperature", "temp", 35, "°C"),
            new("Board", "CPU", "fan", 900, "RPM"),
        };
        var cpu = Map.Cpu(r, "i7", 16, 10);
        Assert.Equal((61.0, 4500.0, 40.0), (cpu.Temp, cpu.Clock, cpu.Power));
        var gpus = Map.Gpus(r, [new GpuInfo("RTX", 30, null, null, 1, 6, null, null, null)]);
        Assert.Equal(("RTX", 30.0, 50.0, 100.0), (gpus[0].Name, gpus[0].Load, gpus[0].Temp, gpus[0].Power));
        var disks = Map.Disks(r, [new DiskInfo("Samsung SSD", "C:", 0, 0, 0, null, null)]);
        Assert.Equal(35.0, disks[0].Temp);
        Assert.Single(Map.Fans(r));
    }

    [Fact]
    public void History_keeps_seconds_in_ram_and_averages_into_tiers()
    {
        var dir = Directory.CreateTempSubdirectory();
        var h = new History(new Db(Path.Combine(dir.FullName, "h.db")));
        var t0 = 1_800_000_000L; // multiple of 60
        for (var i = 0; i < 125; i++) h.Add(t0 + i, new() { ["cpu.load"] = i % 10 });
        var now = t0 + 125;
        Assert.Equal(125, h.Query("cpu.load", "1h", now).Count);
        var tier1 = h.Query("cpu.load", "6h", now);
        Assert.Equal(12, tier1.Count); // 12 full 10 s buckets flushed, the 13th still open
        Assert.All(tier1, p => Assert.Equal(4.5, p[1]));
        var tier2 = h.Query("cpu.load", "7d", now);
        Assert.Equal(2, tier2.Count);
        Assert.Equal(t0 + 60, tier2[1][0]);
        Assert.Equal([t0, 4.5], Assert.Single(h.Query("cpu.load", "30d", now))); // ten minutes a point
    }

    [Fact]
    public void History_ring_buffer_wraps_at_3600_and_db_checkpoint_truncates_wal()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var dbPath = Path.Combine(dir.FullName, "ring.db");
            var db = new Db(dbPath);
            var h = new History(db);
            var t0 = 1_800_000_000L;
            for (var i = 0; i < 3700; i++) h.Add(t0 + i, new() { ["cpu.load"] = i });
            var pts = h.Query("cpu.load", "1h", t0 + 3699);
            Assert.Equal(3600, pts.Count);
            Assert.Equal(t0 + 100, pts[0][0]);
            Assert.Equal(t0 + 3699, pts[^1][0]);
            db.Checkpoint(truncate: true);
            var wal = dbPath + "-wal";
            Assert.True(!File.Exists(wal) || new FileInfo(wal).Length == 0);
        }
        finally { try { dir.Delete(true); } catch { } }
    }

    [Fact]
    public void BuildDeltaPayload_emits_only_changed_sections()
    {
        var sensors = new SensorStatus("lhm", "ok", null);
        var s1 = new Snapshot(1000, 10, new CpuInfo("CPU", 8, 10, 50, 4000, 30), new RamInfo(100, 50), [], [], [], [], [], sensors);
        var s2 = s1 with { Ts = 2000, Uptime = 11, Cpu = s1.Cpu with { Load = 25 } };
        var delta = Assert.IsType<Dictionary<string, object?>>(Pcc.Monitoring.Monitor.BuildDeltaPayload(s2, s1));
        Assert.Equal(true, delta["delta"]);
        Assert.True(delta.ContainsKey("cpu"));
        Assert.False(delta.ContainsKey("ram"));
        Assert.False(delta.ContainsKey("volumes"));
        Assert.False(delta.ContainsKey("sensors"));
    }

    [Fact]
    public void Alerts_fire_once_after_30s_and_rearm_below_hysteresis()
    {
        var dir = Directory.CreateTempSubdirectory();
        var db = new Db(Path.Combine(dir.FullName, "a.db"));
        var events = new Events(db, new Hub());
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var alerts = new Alerts(events, () => now);
        Snapshot Snap(double temp) => new(0, 0, new CpuInfo("c", 1, 0, temp, null, null), new RamInfo(100, 10), [], [], [], [], [], new SensorStatus("x", "ok", null));
        int Count() => events.List().Count(e => e.Message.Contains("CPU"));

        for (var i = 0; i <= 29; i++) { alerts.Check(Snap(95), new()); now = now.AddSeconds(1); }
        Assert.Equal(0, Count());
        alerts.Check(Snap(95), new());
        Assert.Equal(1, Count());
        for (var i = 0; i < 60; i++) { now = now.AddSeconds(1); alerts.Check(Snap(88), new()); } // still within hysteresis: no re-arm, no repeat
        Assert.Equal(1, Count());
        alerts.Check(Snap(70), new()); // re-armed
        for (var i = 0; i <= 31; i++) { now = now.AddSeconds(1); alerts.Check(Snap(95), new()); }
        Assert.Equal(2, Count());
    }

    [Fact]
    public void Alerts_need_30s_without_interruption()
    {
        var dir = Directory.CreateTempSubdirectory();
        var db = new Db(Path.Combine(dir.FullName, "a.db"));
        var events = new Events(db, new Hub());
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var alerts = new Alerts(events, () => now);
        Snapshot Snap(double temp) => new(0, 0, new CpuInfo("c", 1, 0, temp, null, null), new RamInfo(100, 10), [], [], [], [], [], new SensorStatus("x", "ok", null));
        int Count() => events.List().Count(e => e.Message.Contains("CPU"));

        alerts.Check(Snap(95), new()); // one spike, then just under the limit (inside the hysteresis band) for 40 s
        for (var i = 0; i < 40; i++) { now = now.AddSeconds(1); alerts.Check(Snap(88), new()); }
        now = now.AddSeconds(1); alerts.Check(Snap(95), new());
        Assert.Equal(0, Count());

        now = now.AddMinutes(10); alerts.Check(Snap(95), new()); // over the limit before and after a 10-minute gap in sampling (pause)
        Assert.Equal(0, Count());

        // with no page open the PC is read every 5 s plus the reading itself: that is not a gap
        for (var i = 0; i < 7; i++) { now += Pcc.Monitoring.Monitor.PollDelay(hasClients: false, paused: false) + TimeSpan.FromMilliseconds(300); alerts.Check(Snap(95), new()); }
        Assert.Equal(1, Count());
    }
}
