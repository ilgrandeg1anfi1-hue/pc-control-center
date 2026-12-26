using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Pcc.Monitoring;

/// Windows-only basics that work on any PC: CPU, RAM, disks and GPU via PDH, network via .NET.
public sealed class Sampler(Func<Dictionary<int, string>>? diskModels = null, Func<List<(string Name, long Vram)>>? adapters = null, Func<long>? clockTicks = null)
{
    readonly PdhCategory _cpu = new("Processor Information"), _disk = new("PhysicalDisk"),
        _gpuEngine = new("GPU Engine"), _gpuMem = new("GPU Adapter Memory");
    readonly Dictionary<string, (long rx, long tx, long t)> _net = [];
    readonly Func<Dictionary<int, string>> _loadDisks = diskModels ?? DiskModels;
    readonly Func<List<(string Name, long Vram, string? Luid)>> _loadAdapters = adapters is not null
        ? () => adapters().Select(a => (a.Name, a.Vram, (string?)null)).ToList()
        : Adapters;
    readonly Func<long> _ticks = clockTicks ?? Stopwatch.GetTimestamp;
    List<(NetworkInterface Nic, string Kind)> _nics = [];
    long _nicsAt = long.MinValue / 2;
    Dictionary<int, string> _diskModels = [];
    long _diskModelsAt = long.MinValue / 2;
    List<(string Name, long Vram, string? Luid)> _adapters = [];
    long _adaptersAt = long.MinValue / 2;

    HashSet<int> _drives = []; // what Windows counted when the names were read
    HashSet<string> _luids = new(StringComparer.OrdinalIgnoreCase);

    // At early Windows boot, Winmgmt (WMI) or GPU drivers may not be ready yet: retry every 30 s until populated.
    // Again when Windows counts others: a drive plugged in, a graphics driver restarted or updated (its LUID changes).
    internal Dictionary<int, string> EnsureDiskModels(HashSet<int>? drives = null)
    {
        if ((_diskModels.Count == 0 || drives is not null && !_drives.SetEquals(drives)) && _ticks() - _diskModelsAt > 30 * Stopwatch.Frequency)
        {
            _diskModelsAt = _ticks();
            _diskModels = _loadDisks();
            _drives = drives ?? [];
        }
        return _diskModels;
    }

    internal List<(string Name, long Vram)> EnsureAdapters(IEnumerable<string>? luids = null) =>
        EnsureAdaptersWithLuid(luids).Select(a => (a.Name, a.Vram)).ToList();

    internal List<(string Name, long Vram, string? Luid)> EnsureAdaptersWithLuid(IEnumerable<string>? luids = null)
    {
        if ((_adapters.Count == 0 || luids is not null && !_luids.SetEquals(luids)) && _ticks() - _adaptersAt > 30 * Stopwatch.Frequency)
        {
            _adaptersAt = _ticks();
            _adapters = _loadAdapters();
            _luids = new(luids ?? [], StringComparer.OrdinalIgnoreCase);
        }
        return _adapters;
    }

    public static string CpuName { get; } = Registry("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0", "ProcessorNameString") ?? "CPU";

    public double CpuLoad()
    {
        _cpu.Read();
        // "% Processor Utility" is what Task Manager shows; capped because it can exceed 100 with turbo
        return Math.Clamp(_cpu.Value("% Processor Utility", "_Total") ?? _cpu.Value("% Processor Time", "_Total") ?? 0, 0, 100);
    }

    public (long Total, long Used) Ram()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        return ((long)m.ullTotalPhys, (long)(m.ullTotalPhys - m.ullAvailPhys));
    }

    public List<DiskInfo> Disks()
    {
        _disk.Read();
        // instance "0 C: D:" → disk index 0, letters
        static int Index(string inst) => int.TryParse(inst.Split(' ')[0], out var n) ? n : -1;
        var instances = _disk.Instances.Where(i => i != "_Total").Order().ToList();
        var models = EnsureDiskModels(instances.Select(Index).ToHashSet());
        var list = new List<DiskInfo>();
        foreach (var inst in instances)
        {
            var parts = inst.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var idx = Index(inst);
            list.Add(new DiskInfo(
                models.GetValueOrDefault(idx, "Disk " + parts[0]),
                string.Join(" ", parts.Skip(1)),
                _disk.Value("Disk Read Bytes/sec", inst) ?? 0,
                _disk.Value("Disk Write Bytes/sec", inst) ?? 0,
                Math.Clamp(100 - (_disk.Value("% Idle Time", inst) ?? 100), 0, 100),
                null, null));
        }
        return list;
    }

    public static List<VolumeInfo> Volumes()
    {
        var list = new List<VolumeInfo>();
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady)
                    list.Add(new VolumeInfo(d.Name[..2], d.VolumeLabel, d.TotalSize, d.TotalFreeSpace));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // drive removed or BitLocker-locked mid-poll
        return list;
    }

    public List<NetInfo> Network()
    {
        var now = Stopwatch.GetTimestamp();
        // enumerating adapters costs ~18 ms (40+ interfaces incl. filters), the counters ~0.1 ms: the list is refreshed every 10 s
        if (now - _nicsAt > 10 * Stopwatch.Frequency)
        {
            _nics = Nics();
            _nicsAt = now;
            var liveIds = _nics.Select(x => x.Nic.Id).ToHashSet();
            foreach (var stale in _net.Keys.Where(k => !liveIds.Contains(k)).ToList()) _net.Remove(stale);
        }
        var list = new List<NetInfo>();
        foreach (var (nic, kind) in _nics)
        {
            IPInterfaceStatistics st;
            try { st = nic.GetIPStatistics(); } catch (NetworkInformationException) { continue; } // adapter removed since the last refresh
            double rx = 0, tx = 0;
            if (_net.TryGetValue(nic.Id, out var prev))
            {
                var secs = (now - prev.t) / (double)Stopwatch.Frequency;
                if (secs > 0) { rx = Math.Max(0, (st.BytesReceived - prev.rx) / secs); tx = Math.Max(0, (st.BytesSent - prev.tx) / secs); }
            }
            _net[nic.Id] = (st.BytesReceived, st.BytesSent, now);
            list.Add(new NetInfo(nic.Name, nic.Description, kind, rx, tx, nic.Speed > 0 ? nic.Speed : 0));
        }
        return list;
    }

    static List<(NetworkInterface Nic, string Kind)> Nics()
    {
        var list = new List<(NetworkInterface, string)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            var d = nic.Description;
            var tailscale = d.Contains("Tailscale", StringComparison.OrdinalIgnoreCase) || nic.Name.Contains("Tailscale", StringComparison.OrdinalIgnoreCase);
            var kind = tailscale ? "tailscale" : nic.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT => "ethernet",
                NetworkInterfaceType.Wireless80211 => "wifi",
                _ => null,
            };
            if (kind is null) continue;
            // NDIS filter layers ("…-WFP … Filter-0000", "…-QoS Packet Scheduler-0000") repeat the adapter's counters
            bool hasIp;
            try { hasIp = nic.GetIPProperties().UnicastAddresses.Count > 0; }
            catch (NetworkInformationException) { continue; }
            if (d.Contains("Filter-", StringComparison.OrdinalIgnoreCase) || d.Contains("Scheduler-", StringComparison.OrdinalIgnoreCase)
                || !hasIp) continue;
            if (!tailscale && (d.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || d.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                || d.Contains("VPN", StringComparison.OrdinalIgnoreCase) || d.Contains("TAP-", StringComparison.OrdinalIgnoreCase) || d.Contains("WireGuard", StringComparison.OrdinalIgnoreCase)
                || d.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase))) continue;
            list.Add((nic, kind));
        }
        return list;
    }

    long _gpuEngineAt;
    Dictionary<string, double> _lastGpuLoad = [];

    /// GPU load as Task Manager computes it: per engine, sum over processes; the busiest engine wins.
    /// Throttles the heavy per-process PDH "GPU Engine" enumeration to avoid WDDM lock contention during gaming.
    public List<GpuInfo> Gpus(bool skipEnginePoll = false)
    {
        var now = Stopwatch.GetTimestamp();
        if (!skipEnginePoll && (now - _gpuEngineAt >= 3 * Stopwatch.Frequency || _gpuEngineAt == 0))
        {
            _gpuEngineAt = now;
            _gpuEngine.Read();
            var byLuid = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in _gpuEngine.Instances.GroupBy(i => (Luid: Field(i, "luid_"), Eng: Field(i, "eng_"))))
            {
                if (g.Key.Luid.Length == 0) continue;
                var sum = g.Sum(i => _gpuEngine.Value("Utilization Percentage", i) ?? 0);
                byLuid[g.Key.Luid] = Math.Max(byLuid.GetValueOrDefault(g.Key.Luid), sum);
            }
            _lastGpuLoad = byLuid;
        }
        else if (skipEnginePoll) (_lastGpuLoad, _gpuEngineAt) = ([], 0); // not the last figure seen: the history would draw it for hours
        _gpuMem.Read();
        // one instance per physical adapter ("…_phys_0", "…_phys_1" on linked GPUs): several can share a LUID
        var mem = _gpuMem.Instances
            .GroupBy(i => Field(i, "luid_"), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0)
            .ToDictionary(g => g.Key, g => g.Sum(i => (long)(_gpuMem.Value("Dedicated Usage", i) ?? 0)), StringComparer.OrdinalIgnoreCase);
        var adapters = EnsureAdaptersWithLuid(mem.Keys)
            .OrderByDescending(a => a.Luid is not null ? mem.GetValueOrDefault(a.Luid) : 0)
            .ThenByDescending(a => a.Vram)
            .ToList();
        var list = new List<GpuInfo>();
        var usedLuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remainingLuids = _lastGpuLoad.Keys.Union(mem.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(l => l.Length > 0).OrderByDescending(l => mem.GetValueOrDefault(l)).ToList();

        foreach (var ad in adapters)
        {
            string? luid = ad.Luid is not null && (mem.ContainsKey(ad.Luid) || _lastGpuLoad.ContainsKey(ad.Luid)) ? ad.Luid : null;
            if (luid is null && ad.Luid is null)
                luid = remainingLuids.FirstOrDefault(l => !usedLuids.Contains(l));
            if (luid is not null) usedLuids.Add(luid);
            double? load = luid is not null && _lastGpuLoad.TryGetValue(luid, out var lv) ? Math.Min(100, lv) : null;
            long? memUsed = luid is not null && mem.TryGetValue(luid, out var mv) ? mv : null;
            // Skip virtual/indirect display shadow adapters (e.g. Parsec VDD) that mirror the primary GPU's name with 0 activity.
            if (memUsed.GetValueOrDefault() == 0 && load.GetValueOrDefault() == 0
                && list.Any(x => x.Name.Equals(ad.Name, StringComparison.OrdinalIgnoreCase)))
                continue;
            list.Add(new GpuInfo(ad.Name, load, null, null, memUsed, ad.Vram, null, null, null));
        }
        return list;
    }

    // instances look like "pid_1234_luid_0x00000000_0x0000C3F5_phys_0_eng_0_engtype_3D"
    // compiled once: called for every GPU engine instance (one per process and engine) every second
    static readonly System.Text.RegularExpressions.Regex LuidRe = new(@"luid_0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+", System.Text.RegularExpressions.RegexOptions.Compiled),
        EngRe = new(@"eng_\d+", System.Text.RegularExpressions.RegexOptions.Compiled);
    static string Field(string instance, string key) => (key == "luid_" ? LuidRe : EngRe).Match(instance).Value;

    static Dictionary<int, string> DiskModels()
    {
        var d = new Dictionary<int, string>();
        try
        {
            using var s = new ManagementObjectSearcher("select Index, Model from Win32_DiskDrive");
            using var results = s.Get();
            foreach (var o in results) using (o) d[Convert.ToInt32(o["Index"])] = (o["Model"] as string ?? "").Trim();
        }
        catch { }
        return d;
    }

    /// Discrete/integrated adapters with exact DXGI LUID & dedicated VRAM (fallback to WMI/Registry if DXGI unavailable).
    static List<(string Name, long Vram, string? Luid)> Adapters()
    {
        var list = new List<(string Name, long Vram, string? Luid)>();
        try
        {
            var seenLuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>();
            for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
            {
                using (adapter)
                {
                    var d = adapter.Description1;
                    if ((d.Flags & Vortice.DXGI.AdapterFlags.Software) != 0) continue;
                    var name = (d.Description ?? "GPU").Trim();
                    if (name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) || name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)) continue;
                    var luid = $"luid_0x{d.Luid.HighPart:X8}_0x{d.Luid.LowPart:X8}";
                    if (!seenLuids.Add(luid)) continue;
                    var vram = (long)(ulong)d.DedicatedVideoMemory;
                    if (vram <= 0) vram = Vram(name);
                    list.Add((name, vram, luid));
                }
            }
        }
        catch { }
        if (list.Count == 0)
        {
            try
            {
                using var s = new ManagementObjectSearcher("select Name, PNPDeviceID from Win32_VideoController");
                using var results = s.Get();
                foreach (var o in results)
                    using (o)
                    {
                        var name = (o["Name"] as string ?? "GPU").Trim();
                        if (name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) || name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)) continue;
                        list.Add((name, Vram(name), null));
                    }
            }
            catch { }
        }
        return list.OrderByDescending(a => a.Vram).ToList();
    }

    // Win32_VideoController.AdapterRAM is 32-bit (caps at 4 GB): the display class key has the 64-bit value (QWORD or REG_BINARY).
    static long Vram(string name)
    {
        using var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
        if (cls is null) return 0;
        foreach (var sub in cls.GetSubKeyNames())
        {
            Microsoft.Win32.RegistryKey? k;
            try { k = cls.OpenSubKey(sub); }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { continue; } // e.g. Properties subkey in non-admin portable mode
            using (k)
            {
                if (k?.GetValue("DriverDesc") as string != name) continue;
                foreach (var keyName in new[] { "HardwareInformation.qwMemorySize", "HardwareInformation.MemorySize" })
                {
                    var v = k.GetValue(keyName);
                    if (v is long l and > 0) return l;
                    if (v is ulong ul and > 0) return (long)ul;
                    if (v is int i32 and > 0) return (uint)i32;
                    if (v is byte[] bytes)
                    {
                        if (bytes.Length >= 8) { var q = BitConverter.ToInt64(bytes, 0); if (q > 0) return q; }
                        else if (bytes.Length >= 4) { var d = BitConverter.ToUInt32(bytes, 0); if (d > 0) return d; }
                    }
                }
            }
        }
        return 0;
    }

    static string? Registry(string key, string value)
    {
        using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
        return k?.GetValue(value) as string is { } s ? s.Trim() : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}

/// Reads a whole PDH category at once and computes rates from the previous sample.
sealed class PdhCategory(string name)
{
    readonly PerformanceCounterCategory _cat = new(name);
    Dictionary<(string, string), CounterSample> _prev = [], _cur = [];

    public IEnumerable<string> Instances => _cur.Keys.Select(k => k.Item2).Distinct();

    public void Read()
    {
        _prev = _cur;
        _cur = [];
        try
        {
            foreach (InstanceDataCollection counter in _cat.ReadCategory().Values)
                foreach (InstanceData inst in counter.Values)
                    _cur[(counter.CounterName, inst.InstanceName)] = inst.Sample;
        }
        catch (InvalidOperationException) { } // category missing (e.g. no GPU counters on old drivers)
    }

    public double? Value(string counter, string instance)
    {
        if (!_cur.TryGetValue((counter, instance), out var cur)) return null;
        try
        {
            double v = _prev.TryGetValue((counter, instance), out var prev) ? CounterSample.Calculate(prev, cur) : CounterSample.Calculate(cur);
            return double.IsFinite(v) ? v : null; // System.Text.Json throws on NaN/Infinity
        }
        catch { return null; }
    }
}
