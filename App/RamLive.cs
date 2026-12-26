using System.Runtime.InteropServices;
using System.IO.MemoryMappedFiles;
static class RamLive
{
    [StructLayout(LayoutKind.Sequential)]
    struct Perf
    {
        public uint Size;
        public nuint Commit, Limit, Peak, Total, Available, Cache, Kernel, Paged, NonPaged, Page;
        public uint Handles, Processes, Threads;
    }
    [StructLayout(LayoutKind.Sequential)] struct PageInfo { public uint Size, Reserved; public nuint Total, Used, Peak; }
    delegate bool PageCallback(nint ctx, ref PageInfo info, nint name);
    [DllImport("psapi.dll")] static extern bool GetPerformanceInfo(out Perf p, uint size);
    [DllImport("psapi.dll", EntryPoint = "EnumPageFilesW")] static extern bool EnumPageFiles(PageCallback cb, nint ctx);
    [DllImport("kernel32")] static extern bool GetPhysicallyInstalledSystemMemory(out ulong kib);
    public static double? Installed() => GetPhysicallyInstalledSystemMemory(out var k) && k > 0 ? k / 1048576d : null;
    public static void Read(Row row)
    {
        if (GetPerformanceInfo(out var p, (uint)Marshal.SizeOf<Perf>()) && p.Page > 0)
        {
            row.Put("Кэш ГиБ", p.Cache * (double)p.Page / 1073741824);
            row.Put("Выделено ГиБ", p.Commit * (double)p.Page / 1073741824);
            row.Put("Лимит ГиБ", p.Limit * (double)p.Page / 1073741824);
            row.Put("Резерв commit МиБ", ((double)p.Limit - p.Commit) * p.Page / 1048576);
            double pages = 0;
            if (EnumPageFiles((nint ctx, ref PageInfo i, nint name) => { pages += i.Used; return true; }, 0)) row.Put("Подкачка МиБ", pages * p.Page / 1048576);
            else row["Статус подкачки"] = "Ошибка считывания";
        }
        else row["Статус commit"] = "Ошибка считывания";
        try
        {
            using var map = MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read);
            using var v = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            ReadMap(v, row);
        }
        catch (FileNotFoundException) { row["Статус HWiNFO"] = NA; }
        catch (UnauthorizedAccessException) { row["Статус HWiNFO"] = "Нет доступа"; }
        catch { row["Статус HWiNFO"] = "Ошибка считывания"; }
    }
    public static void ReadMap(MemoryMappedViewAccessor v, Row row)
    {
        if (v.Capacity < 44 || v.ReadUInt32(0) is not (0x48576953 or 0x53695748) || v.ReadInt32(4) != 2) throw new InvalidDataException();
        long stamp = v.ReadInt64(12);
        if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (double)stamp) > 15) { row["Статус HWiNFO"] = "Недостоверное значение • устарело"; return; }
        long so = v.ReadUInt32(20), ss = v.ReadUInt32(24), sn = v.ReadUInt32(28), ro = v.ReadUInt32(32), rs = v.ReadUInt32(36), rn = v.ReadUInt32(40);
        if (ss < 136 || rs < 316 || sn > 4096 || rn > 8192 || so + sn * ss > v.Capacity || ro + rn * rs > v.Capacity) throw new InvalidDataException();
        string Text(long pos, int count = 128) { var b = new byte[count]; v.ReadArray(pos, b, 0, count); return Encoding.Latin1.GetString(b).Split('\0')[0].Trim(); }
        Row tmp = new();
        for (int i = 0; i < rn; i++)
        {
            long pos = ro + i * rs, id = v.ReadUInt32(pos + 4);
            if (id >= sn) continue;
            string group = Text(so + id * ss + 8), label = Text(pos + 12), unit = Text(pos + 268, 16);
            if (Regex.IsMatch(group, "GPU|Video|Graphics", RegexOptions.IgnoreCase)) continue;
            double n = v.ReadDouble(pos + 284);
            if (!double.IsFinite(n)) continue;
            if (group.Contains("Memory Timings") && Regex.Match(label, @"\((t[A-Z][A-Za-z0-9_]{1,14})\)") is { Success: true } match) label = match.Groups[1].Value;
            if (label is "DRAM" or "DRAM Voltage" or "DRAM VDD" && unit == "V" && n is >= 0.6 and <= 2.2 && !Regex.IsMatch(group, "(?i)Nuvoton|ITE IT|Super I/O"))
            {
                tmp.Put("DRAM В", n); tmp["Источник • DRAM В"] = "HWiNFO"; tmp["Замер • DRAM В"] = DateTimeOffset.FromUnixTimeSeconds(stamp).ToLocalTime().ToString("O");
            }
            string key = label switch
            {
                "Memory Clock" or "Memory Clock (MCLK)" or "MCLK" when unit == "MHz" => "MCLK МГц",
                "Memory Controller Clock" when unit == "MHz" => "Контроллер МГц",
                "Memory Controller Clock (UCLK)" or "UCLK" when unit == "MHz" => "UCLK МГц",
                "Infinity Fabric Clock (FCLK)" or "FCLK" when unit == "MHz" => "FCLK МГц",
                "DRAM" or "DRAM Voltage" or "DRAM VDD" or "DIMM VDD" or "VDD (SWA)" when unit == "V" && n is >= 0.6 and <= 2.2 && Regex.IsMatch(group, "(?i)DIMM|DDR|SPD|memory|PMIC|DRAM") => "DRAM В",
                "CPU VDDIO / MC" or "VDDIO" when unit == "V" => "VDDIO В",
                "CPU SoC Voltage (SVI2 TFN)" or "CPU VDDCR_SOC Voltage (SVI3 TFN)" when unit == "V" => "SoC В",
                "VCCSA" or "VCCIO" or "VDDQ TX" when unit == "V" => label + " В",
                _ when Regex.IsMatch(group, @"(?i)\b(DIMM|DDR[345]|SPD)\b") && Regex.IsMatch(label, @"^(?:DIMM |SPD Hub |Module |DRAM )?Temperature(?: \d+)?$") && unit.EndsWith("C") => $"DIMM (HWiNFO {id}/{i}) °C",
                _ when label.Contains("ECC") && label.Contains("Error") && Regex.IsMatch(group, "DRAM|Memory|DIMM") => $"ECC ({id}/{i}) ошибок",
                _ when group.Contains("Memory Timings") && unit is "" or "T" or "clocks" && Regex.IsMatch(label, @"^t[A-Z][A-Za-z0-9_]{1,14}$") => label + " тактов",
                _ => null
            };
            if (key == "DRAM В" && Regex.IsMatch(group, "(?i)DIMM|PMIC|SPD")) key = $"DIMM (HWiNFO {id}) VDD В";
            if (key == null) continue;
            if (key.EndsWith(" В") ? n <= 0 || n > 3 : key.EndsWith("°C") ? n < -50 || n > 150 : key.EndsWith("ошибок") ? n < 0 : n <= 0 || n > 1e7) { tmp["Статус • " + key] = "Недостоверное значение"; continue; }
            tmp.Put(key, n); tmp["Источник • " + key] = "HWiNFO"; tmp["Замер • " + key] = DateTimeOffset.FromUnixTimeSeconds(stamp).ToLocalTime().ToString("O");
        }
        if (stamp != v.ReadInt64(12)) return;
        foreach (var p in tmp) row[p.Key] = p.Value;
        row["Статус HWiNFO"] = tmp.Count > 0 ? "Данные получены" : NA;
    }
    public static void Channel(Row r, string name, string type, double? n, string id)
    {
        if (n == null) return;
        if (type == "Voltage" && Regex.IsMatch(name, @"(?i)^(DRAM|DRAM Voltage|DDR VDD|DIMM Voltage)$") && n is > 0 and < 3) r.Put("DRAM В", n);
        if (type == "Temperature" && Regex.Match(id, @"/memory/dimm/(\d+)/") is { Success: true } m && n is > -50 and < 150) r.Put("DIMM #" + m.Groups[1].Value + " °C", n);
    }
}
