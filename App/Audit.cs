using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
record Channel(string HardwareType, string SensorType, string SensorIdentifier, string Name, double? Value, string Source, string Reason)
{
    public bool Available => Value is double v && double.IsFinite(v);
    public bool RawRedacted { get; init; }
    public bool Received => Available || RawRedacted || RawValue is double raw && double.IsFinite(raw);
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public double? RawValue { get; init; } = Value;
    public string QualityStatus { get; init; } = Value.HasValue ? Quality.Valid : NA;
    public string Model { get; init; }
    public string Role { get; init; }
    public DateTime Measured { get; init; } = DateTime.Now;
}
record Snapshot(string Library, string Initialization, string Driver, string Resources, string[] Devices, Channel[] Sensors, string[] Errors, DateTime Updated)
{
    public DriverCheck PawnIO { get; init; }
    public Dictionary<string, string> ModuleStatus { get; init; } = new();
    public int SensorCount => Sensors.Length;
    public int AvailableCount => Sensors.Count(x => x.Available);
    public int ReliableCount => Sensors.Count(x => x.Available && x.QualityStatus == Quality.Valid);
    public int ReceivedCount => Sensors.Count(x => x.Received);
    public int SuspiciousCount => ReceivedCount - ReliableCount;
    public int UnsupportedCount => Sensors.Count(x => !x.Received && x.QualityStatus == Quality.Unsupported);
    public int MissingCount => SensorCount - ReceivedCount - UnsupportedCount;
    public string CountsText() => $"Всего датчиков {SensorCount} • с показаниями {ReceivedCount} (достоверные {ReliableCount}, сомнительные {SuspiciousCount}) • без показаний {MissingCount} • не поддерживаются {UnsupportedCount}";
    public string Text() => string.Join(Environment.NewLine, new[]{
  "XPC Diagnostic "+Core.Version+"   "+Updated.ToString("s"),
  "LibreHardwareMonitorLib "+Library+" • "+Initialization,"PawnIO • "+Driver,"Ресурсы • "+Resources,
  "Устройство • "+PawnIO?.Version+" • "+PawnIO?.Interface+" • Win32 "+PawnIO?.OpenError,
  string.Join(", ",ModuleStatus.Select(p=>p.Key+" • "+p.Value)),
  CountsText(),
  "Ошибки • "+(Errors.Length==0?"нет зарегистрированных":string.Join("; ",Errors)),
  "Оборудование",string.Join("\n",Devices),"HardwareType | SensorType | SensorIdentifier | Название | Значение | Источник | Причина"
 }.Concat(Sensors.Select(s => $"{s.HardwareType} | {s.SensorType} | {s.SensorIdentifier} | {s.Name} | {s.RawValue?.ToString("G6") ?? "null"} | {s.Source} | {s.QualityStatus} • {s.Role} {s.Reason}")));
}
static class Audit
{
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint OpenSCManager(string host, string db, uint rights);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint OpenService(nint scm, string name, uint rights);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool QueryServiceStatus(nint service, [Out] uint[] status);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(nint handle);
    public static string Driver()
    {
        string Error() => Marshal.GetLastWin32Error() switch { 1060 => "служба не найдена", 5 => "нет доступа к статусу", var e => "ошибка SCM " + e };
        var manager = OpenSCManager(null, null, 1); if (manager == 0) return Error();
        try
        {
            var service = OpenService(manager, "PawnIO", 4); if (service == 0) return Error();
            try
            {
                uint[] status = new uint[7]; if (!QueryServiceStatus(service, status)) return Error();
                return status[1] switch { 1 => "остановлен (код Windows " + status[3] + ")", 4 => "запущен", _ => "состояние SCM " + status[1] };
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }
    static readonly System.Reflection.Assembly asm = typeof(Computer).Assembly;
    public static readonly string[] Modules = asm.GetManifestResourceNames().Where(n => n.Contains(".PawnIo.") && asm.GetManifestResourceStream(n) is { Length: > 0 }).Select(n => n.Split('.')[3]).ToArray();
    public static bool Complete => new[] { "IntelMSR", "LpcIO", "IsaBridgeEC" }.All(Modules.Contains);
    public static Snapshot Make(string state, string[] devices, Channel[] sensors, string[] errors) => new(asm.GetName().Version.ToString(), state, Driver(), string.Join(", ", Modules), devices, sensors, errors, DateTime.Now);
    public static string Error(Exception e) => e.GetType().Name + " 0x" + e.HResult.ToString("X8");
}
sealed class PowerValidation
{
    int zeros;
    public bool Warning => zeros >= 5;
    public double? Check(double? watts)
    {
        zeros = watts == 0 ? zeros + 1 : 0;
        return watts > 0 ? watts : null;
    }
}
