// Spike: which sensors does LibreHardwareMonitor expose on this PC, with and without admin/PawnIO?
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

bool admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
Console.WriteLine($"Admin: {admin}  PawnIO installed: {PawnIo.IsInstalled}  version: {PawnIo.Version}");

var computer = new Computer
{
    IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true, IsMotherboardEnabled = true,
    IsStorageEnabled = true, IsNetworkEnabled = true, IsControllerEnabled = true,
};
computer.Open();
foreach (var hw in computer.Hardware) hw.Update();
Thread.Sleep(1000); // some sensors need two reads to produce a value

void Dump(IHardware hw, string indent)
{
    hw.Update();
    Console.WriteLine($"{indent}[{hw.HardwareType}] {hw.Name}");
    foreach (var s in hw.Sensors)
        Console.WriteLine($"{indent}  {s.SensorType,-12} {s.Name,-32} {(s.Value?.ToString("0.##") ?? "null")}");
    foreach (var sub in hw.SubHardware) Dump(sub, indent + "    ");
}
foreach (var hw in computer.Hardware) Dump(hw, "");
computer.Close();
