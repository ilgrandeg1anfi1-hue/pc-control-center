using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace Pcc.Monitoring;

/// One sensor value, whatever the source. Group/Label are the original (English) names used for matching;
/// Shown* are what the user sees in HWiNFO (localized or renamed).
public sealed record Reading(string Group, string Label, string Type, double Value, string Unit, string? ShownGroup = null, string? ShownLabel = null);

/// HWiNFO "Shared Memory Support" reader (Global\HWiNFO_SENS_SM2, layout v2).
/// Free HWiNFO turns sharing off after 12 h (license limit): then State is "expired" and other sources take over.
public static class HwInfo
{
    static readonly string[] Types = ["none", "temp", "volt", "fan", "current", "power", "clock", "usage", "other"];
    static readonly Lock _bufLock = new();
    static byte[] _head = new byte[44];
    static byte[] _buf = [];

    public static (string State, List<Reading> Readings) Read()
    {
        MemoryMappedFile map;
        try { map = MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read); }
        catch (FileNotFoundException) { return ("absent", []); }
        catch (UnauthorizedAccessException) { return ("absent", []); }
        using (map)
        using (var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
        {
            // the mapping is ~26 MB but the data a few hundred KB: copy only what the header points at and reuse the buffer
            lock (_bufLock)
            {
                var headLen = (int)Math.Min(44, view.Capacity);
                view.ReadArray(0, _head, 0, headLen);
                if (headLen < 44) return ("absent", []);
                var need = DataLength(_head);
                var len = (int)Math.Min(Math.Max(need, headLen), view.Capacity);
                if (_buf.Length < len) _buf = new byte[len];
                view.ReadArray(0, _buf, 0, len);
                return Parse(_buf.AsSpan(0, len), DateTimeOffset.UtcNow);
            }
        }
    }

    /// Bytes from the start of the mapping to the end of the sensor and reading arrays (0 if the header is not valid).
    internal static long DataLength(byte[] head)
    {
        if (head.Length < 44 || BinaryPrimitives.ReadUInt32LittleEndian(head) != 0x53695748) return 0;
        long U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(o));
        return Math.Max(U32(20) + U32(24) * U32(28), U32(32) + U32(36) * U32(40));
    }

    internal static (string State, List<Reading> Readings) Parse(byte[] buf, DateTimeOffset now) => Parse(buf.AsSpan(), now);

    internal static (string State, List<Reading> Readings) Parse(ReadOnlySpan<byte> buf, DateTimeOffset now)
    {
        if (buf.Length < 44) return ("absent", []);
        uint U32(int o, ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
        if (U32(0, buf) != 0x53695748) return ("expired", []); // 'DEAD' once sharing stopped
        var pollSec = BinaryPrimitives.ReadInt64LittleEndian(buf[12..]);
        if (pollSec < -62135596800L || pollSec > 253402300799L) return ("expired", []);
        var poll = DateTimeOffset.FromUnixTimeSeconds(pollSec);
        if (now - poll > TimeSpan.FromSeconds(30)) return ("expired", []);

        long sOff = U32(20, buf), sSize = U32(24, buf), sNum = U32(28, buf);
        long rOff = U32(32, buf), rSize = U32(36, buf), rNum = U32(40, buf);
        if (sNum > 10_000 || rNum > 100_000 || sSize < 264 || rSize < 292
            || sOff > buf.Length || rOff > buf.Length)
            return ("expired", []);
        static string Str(ReadOnlySpan<byte> b, long o, int len)
        {
            if (o < 0 || o + len > b.Length) return "";
            var s = b.Slice((int)o, len);
            var z = s.IndexOf((byte)0);
            return Encoding.Latin1.GetString(z < 0 ? s : s[..z]).Trim();
        }
        // each name exists twice: original (English, stable) and user/localized (what HWiNFO shows)
        var maxSensors = (int)Math.Min(sNum, (buf.Length - sOff) / sSize);
        var groups = new string[maxSensors];
        var shownGroups = new string[maxSensors];
        for (var i = 0; i < maxSensors; i++)
        {
            var baseOff = sOff + i * sSize;
            groups[i] = Str(buf, baseOff + 8, 128);
            shownGroups[i] = Str(buf, baseOff + 8 + 128, 128);
        }
        var maxReadings = (int)Math.Min(rNum, (buf.Length - rOff) / rSize);
        var list = new List<Reading>(maxReadings);
        for (var i = 0; i < maxReadings; i++)
        {
            var o = rOff + i * rSize;
            if (o + 12 + 256 + 16 + 8 > buf.Length) break;
            var oi = (int)o;
            var type = (int)Math.Min(U32(oi, buf), 8u);
            var idx = U32(oi + 4, buf);
            var label = Str(buf, o + 12, 128);
            var shown = Str(buf, o + 12 + 128, 128);
            var unit = Str(buf, o + 12 + 256, 16); // ANSI: "°" is 0xB0, the same code point in Latin-1
            var value = BinaryPrimitives.ReadDoubleLittleEndian(buf[(oi + 12 + 256 + 16)..]);
            if (!double.IsFinite(value)) continue; // NaN/Infinity would crash System.Text.Json on broadcast
            var ok = idx < (uint)groups.Length;
            list.Add(new Reading(ok ? groups[idx] : "?", label, Types[type], value, unit,
                ok && shownGroups[idx].Length > 0 ? shownGroups[idx] : null, shown.Length > 0 ? shown : null));
        }
        return ("ok", list);
    }
}

/// LibreHardwareMonitor: without the PawnIO driver it still reads NVIDIA/AMD GPUs and (as SYSTEM) drive temperatures.
public sealed class Lhm : IDisposable
{
    readonly Lock _gate = new();
    Computer? _pc;
    int _tick;

    public List<Reading> Read()
    {
        lock (_gate)
        {
            _pc ??= Open();
            var pollStorage = _tick++ % 15 == 0; // S.M.A.R.T. every 15 s instead of hammering drives at 1 Hz
            var list = new List<Reading>();
            foreach (var hw in _pc.Hardware) Collect(hw, list, pollStorage);
            return list;
        }
    }

    static Computer Open()
    {
        var pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsStorageEnabled = true, IsMotherboardEnabled = true, IsMemoryEnabled = false };
        pc.Open();
        return pc;
    }

    static void Collect(IHardware hw, List<Reading> list, bool pollStorage)
    {
        if (hw.HardwareType != HardwareType.Storage || pollStorage) hw.Update();
        var group = hw.HardwareType switch
        {
            HardwareType.Cpu => "CPU: " + hw.Name,
            HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "GPU: " + hw.Name,
            HardwareType.Storage => "Drive: " + hw.Name,
            _ => hw.Name,
        };
        foreach (var s in hw.Sensors)
        {
            if (s.Value is not { } v || !float.IsFinite(v)) continue;
            var (type, unit) = s.SensorType switch
            {
                SensorType.Temperature => ("temp", "°C"),
                SensorType.Load => ("usage", "%"),
                SensorType.Clock => ("clock", "MHz"),
                SensorType.Power => ("power", "W"),
                SensorType.Fan => ("fan", "RPM"),
                SensorType.Voltage => ("volt", "V"),
                SensorType.SmallData => ("other", "MB"),
                SensorType.Data => ("other", "GB"),
                SensorType.Throughput => ("other", "B/s"),
                SensorType.Level => ("usage", "%"),
                _ => ("other", ""),
            };
            list.Add(new Reading(group, s.Name, type, v, unit));
        }
        foreach (var sub in hw.SubHardware) Collect(sub, list, pollStorage);
    }

    public void Close()
    {
        lock (_gate)
        {
            if (_pc is null) return;
            _pc.Close();
            _pc = null;
            _tick = 0;
        }
    }

    public void Dispose() => Close();
}
