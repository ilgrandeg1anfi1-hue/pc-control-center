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

    public static (string State, List<Reading> Readings) Read()
    {
        MemoryMappedFile map;
        try { map = MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read); }
        catch (FileNotFoundException) { return ("absent", []); }
        catch (UnauthorizedAccessException) { return ("absent", []); }
        using (map)
        using (var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
        {
            // the mapping is ~26 MB but the data a few hundred KB: copy only what the header points at (a full copy was 26 MB of garbage per second)
            var buf = new byte[Math.Min(44, view.Capacity)];
            view.ReadArray(0, buf, 0, buf.Length);
            if (DataLength(buf) is var need && need > buf.Length)
            {
                buf = new byte[Math.Min(need, view.Capacity)];
                view.ReadArray(0, buf, 0, buf.Length);
            }
            return Parse(buf, DateTimeOffset.UtcNow);
        }
    }

    /// Bytes from the start of the mapping to the end of the sensor and reading arrays (0 if the header is not valid).
    internal static long DataLength(byte[] head)
    {
        if (head.Length < 44 || BinaryPrimitives.ReadUInt32LittleEndian(head) != 0x53695748) return 0;
        long U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(o));
        return Math.Max(U32(20) + U32(24) * U32(28), U32(32) + U32(36) * U32(40));
    }

    internal static (string State, List<Reading> Readings) Parse(byte[] buf, DateTimeOffset now)
    {
        if (buf.Length < 44) return ("absent", []);
        uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(o));
        if (U32(0) != 0x53695748) return ("expired", []); // 'DEAD' once sharing stopped
        var poll = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64LittleEndian(buf.AsSpan(12)));
        if (now - poll > TimeSpan.FromSeconds(30)) return ("expired", []);

        int sOff = (int)U32(20), sSize = (int)U32(24), sNum = (int)U32(28);
        int rOff = (int)U32(32), rSize = (int)U32(36), rNum = (int)U32(40);
        string Str(int o, int len)
        {
            if (o + len > buf.Length) return "";
            var s = buf.AsSpan(o, len);
            var z = s.IndexOf((byte)0);
            return Encoding.Latin1.GetString(z < 0 ? s : s[..z]).Trim();
        }
        // each name exists twice: original (English, stable) and user/localized (what HWiNFO shows)
        var groups = Enumerable.Range(0, sNum).Select(i => Str(sOff + i * sSize + 8, 128)).ToArray();
        var shownGroups = Enumerable.Range(0, sNum).Select(i => Str(sOff + i * sSize + 8 + 128, 128)).ToArray();
        var list = new List<Reading>(rNum);
        for (var i = 0; i < rNum; i++)
        {
            var o = rOff + i * rSize;
            if (o + 12 + 256 + 16 + 8 > buf.Length) break;
            var type = (int)Math.Min(U32(o), 8u);
            var idx = (int)U32(o + 4);
            var label = Str(o + 12, 128);
            var shown = Str(o + 12 + 128, 128);
            var unit = Str(o + 12 + 256, 16); // ANSI: "°" is 0xB0, the same code point in Latin-1
            var value = BinaryPrimitives.ReadDoubleLittleEndian(buf.AsSpan(o + 12 + 256 + 16));
            var ok = idx < groups.Length;
            list.Add(new Reading(ok ? groups[idx] : "?", label, Types[type], value, unit,
                ok && shownGroups[idx].Length > 0 ? shownGroups[idx] : null, shown.Length > 0 ? shown : null));
        }
        return ("ok", list);
    }
}

/// LibreHardwareMonitor: without the PawnIO driver it still reads NVIDIA/AMD GPUs and (as SYSTEM) drive temperatures.
public sealed class Lhm : IDisposable
{
    Computer? _pc;

    public List<Reading> Read()
    {
        _pc ??= Open();
        var list = new List<Reading>();
        foreach (var hw in _pc.Hardware) Collect(hw, list);
        return list;
    }

    static Computer Open()
    {
        var pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsStorageEnabled = true, IsMotherboardEnabled = true, IsMemoryEnabled = false };
        pc.Open();
        return pc;
    }

    static void Collect(IHardware hw, List<Reading> list)
    {
        hw.Update();
        var group = hw.HardwareType switch
        {
            HardwareType.Cpu => "CPU: " + hw.Name,
            HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => "GPU: " + hw.Name,
            HardwareType.Storage => "Drive: " + hw.Name,
            _ => hw.Name,
        };
        foreach (var s in hw.Sensors)
        {
            if (s.Value is not { } v || float.IsNaN(v)) continue;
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
        foreach (var sub in hw.SubHardware) Collect(sub, list);
    }

    public void Dispose() => _pc?.Close();
}
