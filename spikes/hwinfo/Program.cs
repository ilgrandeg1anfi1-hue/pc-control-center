// Spike: read HWiNFO64 sensor values from its shared memory ("Shared Memory Support" must be on).
// Layout (packed): header, then sensor elements and reading elements at the offsets/strides the header gives.
using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Text;

const string MapName = @"Global\HWiNFO_SENS_SM2";
string[] types = ["none", "temp", "volt", "fan", "current", "power", "clock", "usage", "other"];

MemoryMappedFile map;
try { map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read); }
catch (FileNotFoundException) { Console.WriteLine("HWiNFO shared memory not found: is HWiNFO running with Shared Memory Support on?"); return 1; }

using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
var buf = new byte[view.Capacity];
view.ReadArray(0, buf, 0, buf.Length);
uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(o));
string Str(int o, int len) { var s = buf.AsSpan(o, len); int z = s.IndexOf((byte)0); return Encoding.Latin1.GetString(z < 0 ? s : s[..z]); }

uint sig = U32(0);
if (sig != 0x53695748) { Console.WriteLine($"Bad signature 0x{sig:X8} (0x44414544 'DEAD' = sharing stopped)"); return 2; }
Console.WriteLine($"HWiNFO SM v{U32(4)} rev{U32(8)}, poll {DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64LittleEndian(buf.AsSpan(12))).LocalDateTime}");

int sOff = (int)U32(20), sSize = (int)U32(24), sNum = (int)U32(28);
int rOff = (int)U32(32), rSize = (int)U32(36), rNum = (int)U32(40);
var sensors = Enumerable.Range(0, sNum).Select(i => Str(sOff + i * sSize + 8, 128)).ToArray();

for (int i = 0; i < rNum; i++)
{
    int o = rOff + i * rSize;
    uint type = U32(o), sensorIdx = U32(o + 4);
    string label = Str(o + 12, 128), unit = Str(o + 12 + 256, 16);
    double value = BinaryPrimitives.ReadDoubleLittleEndian(buf.AsSpan(o + 12 + 256 + 16));
    if (args.Length > 0 && !(label + sensors[sensorIdx]).Contains(args[0], StringComparison.OrdinalIgnoreCase)) continue;
    Console.WriteLine($"{types[Math.Min(type, 8u)],-7} {sensors[sensorIdx],-40} {label,-36} {value,10:0.##} {unit}");
}
return 0;
