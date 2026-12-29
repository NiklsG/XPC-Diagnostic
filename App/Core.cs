global using System.IO;
global using System.Globalization;
global using System.Text;
global using System.Text.RegularExpressions;
global using static Core;
using System.Management;
using System.Reflection;
using Microsoft.Win32;

class Row : Dictionary<string, string>
{
    [System.Text.Json.Serialization.JsonIgnore] public string Serial;
    public Row() : base(StringComparer.OrdinalIgnoreCase) { }
    public string S(string key) => TryGetValue(key, out var v) ? v ?? NA : NA;
    public double? N(string key) => double.TryParse(S(key), CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : null;
    public void Put(string k, double? n) => this[k] = n?.ToString("0.##", CultureInfo.InvariantCulture) ?? NA;
}
record Block(string Title, List<Row> Rows, string Error = null)
{
    public DateTime CollectedAt { get; init; } = DateTime.Now;
    public double ElapsedMs { get; set; }
    public string Source => Provenance?.S("Использован источник") ?? Title switch
    {
        "Датчики" => "Источники и метки времени указаны в отсчётах",
        "Реестр устройств" or "Драйверы" => "Win32_PnPEntity / Win32_PnPSignedDriver",
        Applications.Details => "PerfProc / Process",
        Insights.Timeline => "Журналы Windows и подтверждённые дампы",
        History.Coverage => "Windows Event Log",
        Configurations.Changes or "Конфигурации" => "Сохранённые локальные снимки XPC",
        "Вентиляторы" => "LibreHardwareMonitorLib",
        _ when Title.StartsWith("ОЗУ • ") => "См. поля источника",
        _ => "XPC • объединение данных"
    };
    public string QualityStatus => Error != null ? Quality.StatusOf(Error) : Rows.Count == 0 ? NA : Title is Insights.Advice or Insights.Timeline or "Текущая диагностика" ? Quality.Estimated : Provenance == null ? Quality.Calculated : Quality.Valid;
    [System.Text.Json.Serialization.JsonIgnore] public Row Provenance { get; set; }
}
record Job(string Title, Func<List<Row>> Read);
record Report(string Order, string Comment, string Mode, int Days, DateTime Time, List<Block> Data, List<Finding> Checks)
{
    public string AppVersion => Core.Version;
    public string Author => Core.Author;
    public string SchemaVersion => "1.2.3";
    public string ReportMode { get; init; } = "Расширенный";
    public string Summary => Export.Summary(this);
    public object SensorQuality => new { HardwareDiagnostics.SensorCount, HardwareDiagnostics.AvailableCount, HardwareDiagnostics.ReceivedCount, HardwareDiagnostics.UnsupportedCount, HardwareDiagnostics.ReliableCount, HardwareDiagnostics.SuspiciousCount, HardwareDiagnostics.MissingCount };
    public bool DirectPolling { get; init; } = Hardware.Enabled;
    public Snapshot HardwareDiagnostics { get; init; } = Hardware.State;
    public Guid ReportId { get; init; } = Guid.NewGuid();
    public double DurationSeconds { get; init; }
    public bool Administrator { get; init; } = Analysis.Admin;
    public List<Row> Incidents => Data.Find(x => x.Title == "Инциденты")?.Rows ?? [];
    public Row[] FallbackSources => SourcesUsed.Where(r => r.S("Результат") == "Резервный источник").ToArray();
    public List<Row> SourcesUsed => Data.Find(x => x.Title == Sources.Title)?.Rows ?? [];
    public Dictionary<string, string> Unavailable { get; init; } = new();
}
static class Core
{
    public const string NA = "Нет данных", Storage = @"root\Microsoft\Windows\Storage";
    static readonly Assembly ProductAssembly = typeof(Core).Assembly;
    public static readonly string Version = ProductAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion.Split('+')[0];
    public static readonly string Author = ProductAssembly.GetCustomAttribute<AssemblyCompanyAttribute>().Company;
    public static readonly string Copyright = ProductAssembly.GetCustomAttribute<AssemblyCopyrightAttribute>().Copyright;
    public static string Clean(string s)
    {
        foreach (var name in new[] { Environment.UserName, Environment.MachineName }.Where(x => x.Length > 0))
            s = Regex.Replace(s, @"(?<![\p{L}\d])" + Regex.Escape(name) + @"(?![\p{L}\d])", "[скрыто]", RegexOptions.IgnoreCase);
        return Regex.Replace(s, @"(?i)(?:[a-z]:\\|\\\\|https?://|%userprofile%)[^\r\n]*|[\w.+-]+@[\w.-]+|(?:\d{1,3}\.){3}\d{1,3}|(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}|(?:[a-f0-9]{0,4}:){3,}[a-f0-9:]*|[a-f0-9]*::[a-f0-9]+|(?:[A-Z0-9]{5}-){4}[A-Z0-9]{5}|(?:password|пароль|token|bearer)\s*[:= ]\s*\S+", "[скрыто]");
    }
    public static string Val(object o) => o switch
    {
        null => NA,
        bool b => b ? "Да" : "Нет",
        Array a => string.Join(", ", a.Cast<object>().Select(Val)),
        string s when Regex.IsMatch(s, @"^\d{14}\.\d{6}[+-]\d{3}$") => ManagementDateTimeConverter.ToDateTime(s).ToString("yyyy-MM-dd HH:mm:ss"),
        string s => string.IsNullOrWhiteSpace(s) ? NA : Clean(s.Trim()),
        _ => Convert.ToString(o, CultureInfo.InvariantCulture)
    };
    public static List<Row> Q(string cls, string fields, string ns = @"root\cimv2", string where = "")
    {
        if (Sources.Current.Value is { } trace) trace.Name = ns + @"\" + cls;
        var map = fields.Split('|').Select(x => x.Split('=')).ToArray();
        using var search = new ManagementObjectSearcher(ns, "SELECT " + string.Join(",", map.Select(x => x[0])) + " FROM " + cls + (where == "" ? "" : " WHERE " + where), new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(6), Rewindable = false });
        using var results = search.Get();
        var list = new List<Row>();
        foreach (ManagementObject obj in results) using (obj)
        {
            Row r = new();
            foreach (var f in map)
            {
                try
                {
                    var v = obj[f[0]];
                    r[f[^1]] = cls.StartsWith("WmiMonitor") && v is ushort[] bytes ? Val(new string(bytes.Where(x => x > 0).Select(x => (char)x).ToArray())) :
                     f[0] is "DriverVersion" or "Version" or "SMBIOSBIOSVersion" or "SpecVersion" ? v?.ToString() ?? NA : Val(v);
                }
                catch { r[f[^1]] = NA; }
            }
            list.Add(r);
        }
        return list;
    }
    public static string Reg(string key, string name) { try { return Val(Registry.GetValue("HKEY_" + key, name, null)); } catch { return NA; } }
    public static async Task<Block> Run(Job j, int seconds = 12)
    {
        return await Sources.Collect(j, seconds, Sources.Alternatives(j.Title));
    }
    public static double? MaxN(this IEnumerable<Row> rows, string k) => rows.Select(r => r.N(k)).Max();
    public static void Scale(this Row r, string key, string title, double divisor)
    {
        r.Put(title, r.N(key) / divisor); r.Remove(key);
    }
}





