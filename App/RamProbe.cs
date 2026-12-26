using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;

// Only the installed, verified CPUID build. No driver downloads or direct register writes.
static class RamProbe
{
    const string Hash = "B0D40B5EB26F053BCAB2A10C86ACD18862E8C3ED1FB715280AE15B1B5C2B652C";
    static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CPUID", "CPU-Z", "cpuz.exe");
    public static bool Installed => File.Exists(Exe);
    public static async Task<RamProbeResult> Capture()
    {
        if (!Installed) return new() { State = "Нет данных • CPU-Z не установлен" };
        if (!Analysis.Admin) return new() { State = "Нет доступа • требуются права администратора" };
        return await Task.Run(Run).WaitAsync(TimeSpan.FromSeconds(28));
    }
    static RamProbeResult Run()
    {
        var folder = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "XPC-" + Guid.NewGuid().ToString("N")));
        RamProbeResult result = new();
        try
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            foreach (var role in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(role, null), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            folder.Create(acl);
            var app = Path.Combine(folder.FullName, "cpuz.exe");
            File.Copy(Exe, app);
            using var stream = File.OpenRead(app);
            if (Convert.ToHexString(SHA256.HashData(stream)) != Hash) return new() { State = "Нет данных • версия CPU-Z вне списка проверенных" };
            using var p = Process.Start(new ProcessStartInfo(app, "-txt=memory") { WorkingDirectory = folder.FullName, UseShellExecute = false, CreateNoWindow = true });
            if (!p.WaitForExit(24000)) { p.Kill(); p.WaitForExit(1000); return new() { State = "Ошибка считывания • тайм-аут CPU-Z" }; }
            var file = new FileInfo(Path.Combine(folder.FullName, "memory.txt"));
            if (p.ExitCode != 0 || !file.Exists || file.Length > 32 * 1024 * 1024) return new() { State = "Ошибка считывания • отчёт CPU-Z" };
            result = Parse(File.ReadLines(file.FullName));
        }
        catch (UnauthorizedAccessException) { result.State = "Нет доступа"; }
        catch (Exception e) { result.State = "Ошибка считывания • " + Audit.Error(e); }
        finally
        {
            foreach (var name in new[] { "memory.txt", "cpuz.ini", "cpuz.exe" }) try { File.Delete(Path.Combine(folder.FullName, name)); } catch { result.State += " • не удалён " + name; }
            try { folder.Delete(); } catch { }
        }
        return result;
    }
    public static RamProbeResult Parse(IEnumerable<string> lines)
    {
        RamProbeResult z = new();
        string section = "", dimm = "", profile = "", revision = "", nominal = "", kind = "", target = "", cl = "";
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Memory Frequency"] = "MCLK",
            ["Memory Controller Frequency"] = "Контроллер",
            ["CAS# latency (CL)"] = "tCL",
            ["RAS# to CAS# delay (tRCD)"] = "tRCD",
            ["RAS# Precharge (tRP)"] = "tRP",
            ["Cycle Time (tRAS)"] = "tRAS",
            ["Bank Cycle Time (tRC)"] = "tRC",
            ["Row Refresh Cycle Time (tRFC)"] = "tRFC",
            ["Command Rate (CR)"] = "Command Rate",
            ["Channels"] = "Каналы",
            ["Memory Type"] = "Тип",
            ["Gear Mode"] = "Gear",
            ["Memory Gear Mode"] = "Gear",
            ["DRAM Gear Mode"] = "Gear",
            ["Memory Channels"] = "Каналы",
            ["Memory Controller Clock"] = "Контроллер",
            ["Memory Clock"] = "MCLK",
            ["CAS Latency"] = "tCL",
            ["Command Rate"] = "Command Rate",
            ["DRAM Frequency"] = "MCLK",
            ["Gear Down Mode"] = "Gear Down Mode",
            ["Power Down Mode"] = "Power Down Mode"
        };
        foreach (var raw in lines)
        {
            if (raw.Length > 512) continue;
            var line = raw.Trim();
            if (line == "Chipset" || line == "Memory SPD") { section = line; continue; }
            if (line is "Hardware Monitors" or "PCI Devices" or "DMI") break;
            var pair = line.Split('\t', 2, StringSplitOptions.TrimEntries);
            if (pair.Length < 2) continue;
            var (key, value) = (pair[0], pair[1]);
            if (section == "Chipset")
            {
                string field = labels.GetValueOrDefault(key);
                if (field == null) field = Regex.Match(key, @"(?:^|\()(t[A-Z][a-zA-Z0-9_]{1,16}|UCLK|MCLK|FCLK)(?:\)|$)").Groups[1].Value;
                var val = value.Split(" (")[0].Replace(" MHz", "").Replace(" clocks", "").Replace(" cycles", "").Trim();
                if (field == "Gear" && val is "1" or "2" or "4") val = "Gear " + val;
                if (field == "Gear" && val is not ("Gear 1" or "Gear 2" or "Gear 4")) continue;
                if (field == "Каналы" && val.EndsWith(" Channel")) val = val[..^8];
                if (field == "tRCD_RD") field = "tRCDRD"; if (field == "tRCD_WR") field = "tRCDWR";
                if (field == "Каналы" && Regex.IsMatch(val, @"^\d+\s*x\s*\d+-bit$")) val = Regex.Replace(val, @"\s*x\s*", " x ");
                if (field != "" && Regex.IsMatch(val, @"^(?:\d{1,6}(?:\.\d+)?T?|DDR[345]|\d+ x \d+-bit|Single|Dual|Quad|Enabled|Disabled|Gear [124])$"))
                {
                    if (double.TryParse(val, CultureInfo.InvariantCulture, out double numeric) && numeric <= 0) z.Invalid.Add(field);
                    else z.Current[field] = val;
                }
                continue;
            }
            if (section != "Memory SPD") continue;
            if (key == "DIMM #" && int.TryParse(value, out int n) && n is > 0 and <= 128)
            {
                dimm = "DIMM #" + n; profile = revision = nominal = target = cl = ""; continue;
            }
            if (dimm == "") continue;
            if (key is "DRAM Manuf." or "DRAM Manufacturer" or "SDRAM Manufacturer") key = "SDRAM Manufacturer (ID)";
            if (key is "SDRAM Manufacturer (ID)" or "DRAM Manufacturer (ID)" or "Part number" or "Max bandwidth" or "Module format" or "Memory type" or "Module Manufacturer(ID)")
            {
                var v = Clean(value.Split(" (")[0]);
                z.Modules[dimm + " • " + key] = v;
                if (key == "Memory type") kind = v;
            }
            if (key == "Nominal Voltage") nominal = Regex.Match(value, @"^\d\.\d+").Value;
            if (key is "XMP" or "EXPO" && value.StartsWith("yes")) z.Revisions[dimm + key] = Regex.Match(value, @"\d+\.\d+").Value;
            if (key is "XMP profile" or "EXPO profile") { profile = Clean(value); revision = z.Revisions.GetValueOrDefault(dimm + key.Split()[0], ""); target = cl = ""; }
            if (key == "Min Cycle time") target = Regex.Match(value, @"\(([\d.]+) MHz\)").Groups[1].Value;
            if (key == "Max CL") cl = Regex.Match(value, @"^[\d.]+").Value;
            var m = Regex.Match(line, @"^(JEDEC|XMP|EXPO) #(\d+)\s+([\d.]+)-(\d+)-(\d+)-(\d+)(?:-(\d+))?(?:-([\dT]+|n\.a))?\s+@\s+([\d.]+) MHz(?: \(([\d.]+) Volts?\))?$");
            if (m.Success && z.Profiles.Count < 1024)
            {
                var g = m.Groups;
                Row p = new() { ["Модуль"] = dimm, ["Профиль"] = g[1].Value == "JEDEC" ? "JEDEC" : (g[1].Value + " " + revision + " " + profile).Trim(), ["Строка"] = g[2].Value, ["МГц"] = g[9].Value, ["В"] = g[10].Success ? g[10].Value : g[1].Value == "JEDEC" && nominal != "" ? nominal : null, ["tCL"] = g[3].Value, ["tRCD"] = g[4].Value, ["tRP"] = g[5].Value, ["tRAS"] = g[6].Value, ["tRC"] = g[7].Success ? g[7].Value : null, ["CR"] = g[8].Success && g[8].Value != "n.a" ? g[8].Value : null };
                if (g[1].Value != "JEDEC" && target != "" && cl != "")
                {
                    p["Цель МГц"] = target; p["Цель CL"] = cl;
                    p["Режим"] = p.N("МГц") == p.N("Цель МГц") && p.N("tCL") == p.N("Цель CL") ? "Паспортный" : "Дополнительный";
                }
                z.Profiles.Add(p);
            }
            if (key == "00" && Regex.IsMatch(value, @"^(?:[A-F0-9]{2} ){15}[A-F0-9]{2}$"))
            {
                var bytes = value.Split(' ');
                int rankIndex = bytes[2] switch { "0C" => 12, "0B" => 7, _ => -1 };
                if (rankIndex >= 0 && bytes[rankIndex] != "FF")
                {
                    int ranks = ((Convert.ToByte(bytes[rankIndex], 16) >> 3) & 7) + 1;
                    if (ranks is 1 or 2 or 4 or 8) z.Modules[dimm + " • Rank SPD"] = ranks.ToString();
                }
            }
        }
        z.State = z.Current.Count + z.Profiles.Count > 0 ? "Данные получены" : "Нет данных";
        return z;
    }
}
sealed class RamProbeResult
{
    public string State = NA;
    public HashSet<string> Invalid = new();
    public Dictionary<string, string> Revisions = new();
    public Row Current = new(), Modules = new();
    public List<Row> Profiles = [];
    public DateTime Time = DateTime.Now;
}
