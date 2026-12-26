using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using System.Reflection;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

var asm = typeof(Computer).Assembly;
var log = new List<string>();
void Print(string line) { log.Add(line); Console.WriteLine(line); }
Print($"Admin={new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)} LHM={asm.GetName().Version} CLR={Environment.Version}");
using var resource = asm.GetManifestResourceStream("LibreHardwareMonitor.Resources.PawnIo.IntelMSR.bin");
Print($"IntelMSR.bin bytes={resource?.Length} registry version={PawnIo.Version?.ToString() ?? "unknown"}");
using (var h = OpenDevice(@"\\?\GLOBALROOT\Device\PawnIO", 3, 3, 0, 3, 0, 0))
{
    int error = Marshal.GetLastWin32Error();
    Print("PawnIO open Win32=" + (h.IsInvalid ? error : 0));
    if (!h.IsInvalid && resource != null)
    {
        using var buffer = new MemoryStream(); resource.CopyTo(buffer);
        var bytes = buffer.ToArray();
        bool ok = Load(h, (41394u << 16) | (0x821u << 2), bytes, (uint)bytes.Length, 0, 0, out _, 0);
        error = Marshal.GetLastWin32Error();
        Print("IntelMSR signed resource load Win32=" + (ok ? 0 : error));
    }
}
var pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
void Visit(IHardware h, int tick)
{
    h.Update();
    const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
    var module = h.GetType().GetField("_pawnModule", flags)?.GetValue(h);
    if (tick == 0 && module != null) Print($"IntelMSR.IsLoaded={(module.GetType().GetField("_pawnIO", flags)?.GetValue(module) as PawnIo)?.IsLoaded}");
    foreach (var s in h.Sensors) Print($"{tick} {h.HardwareType} {s.Identifier} {s.SensorType} {s.Name} = {s.Value?.ToString("G6") ?? "null"}");
    foreach (var sub in h.SubHardware) Visit(sub, tick);
}
try
{
    pc.Open();
    for (int i = 0; i < 3; i++) { foreach (var h in pc.Hardware) Visit(h, i); Thread.Sleep(1000); }
}
catch (Exception e) { Print(e.GetType().Name + " " + e.HResult.ToString("X8")); Environment.ExitCode = 1; }
finally { pc.Close(); }
if (args.Contains("--log")) File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "probe.txt"), log);
[DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
static extern SafeFileHandle OpenDevice(string path, uint access, uint share, nint sa, uint mode, uint attrs, nint template);
[DllImport("kernel32", EntryPoint = "DeviceIoControl", SetLastError = true)]
static extern bool Load(SafeFileHandle h, uint control, byte[] input, uint length, nint output, uint size, out uint returned, nint async);
