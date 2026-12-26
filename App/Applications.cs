using System.Diagnostics;
static class Applications
{
    public const string Title = "Приложения", Details = "Процессы приложений";
    static readonly string[] Fields = ["Private WS МиБ", "Private Bytes МиБ", "ЦП %", "Ввод МиБ/с", "Вывод МиБ/с", "VRAM МиБ"];
    public static List<Row> Fallback()
    {
        List<Row> children = [];
        foreach (var p in Process.GetProcesses()) using (p) try
            {
                if (p.Id == 0) continue;
                Row row = new() { ["Процесс"] = Clean(p.ProcessName), ["PID"] = Val(p.Id) };
                row.Put("WS МиБ", p.WorkingSet64 / 1048576d); row.Put("Private Bytes МиБ", p.PrivateMemorySize64 / 1048576d);
                children.Add(row);
            }
            catch { }
        return Group(children);
    }
    public static List<Row> Collect()
    {
        var rows = Q("Win32_PerfFormattedData_PerfProc_Process", "Name=Процесс|IDProcess=PID|CreatingProcessID=Parent|WorkingSet|WorkingSetPrivate|PrivateBytes|PercentProcessorTime|IOReadBytesPersec|IOWriteBytesPersec", where: "IDProcess>0 AND Name<>'_Total'");
        var gpu = new Dictionary<int, List<Row>>(); var mem = new Dictionary<int, List<Row>>();
        static Dictionary<int, List<Row>> ByPid(string kind, string field) => Q("Win32_PerfFormattedData_GPUPerformanceCounters_" + kind, "Name|" + field).Where(x => Regex.IsMatch(x.S("Name"), @"^pid_\d+_")).GroupBy(x => int.Parse(x.S("Name").Split('_')[1])).ToDictionary(g => g.Key, g => g.ToList());
        try { gpu = ByPid("GPUEngine", "UtilizationPercentage"); } catch { }
        try { mem = ByPid("GPUProcessMemory", "DedicatedUsage"); } catch { }
        Dictionary<string, string> products = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> paths = new(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            var pid = (int)(r.N("PID") ?? 0);
            r["Процесс"] = Regex.Replace(r.S("Процесс"), @"#\d+$", "");
            try
            {
                using var p = Process.GetProcessById(pid); var path = p.MainModule?.FileName;
                if (!string.IsNullOrEmpty(path))
                {
                    if (!products.TryGetValue(path, out var product))
                    {
                        var info = FileVersionInfo.GetVersionInfo(path);
                        product = string.IsNullOrEmpty(info.ProductName) || string.IsNullOrEmpty(info.CompanyName) || path.StartsWith(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase) ? path : Path.Combine(Path.GetDirectoryName(path), info.CompanyName + "|" + info.ProductName);
                        products[path] = product;
                    }
                    paths.TryAdd(product, paths.Count + 1); r["Файл"] = Val(paths[product]); r["Процесс"] = Clean(Path.GetFileNameWithoutExtension(path));
                }
            }
            catch { }
            r.Scale("WorkingSet", "WS МиБ", 1048576); r.Scale("WorkingSetPrivate", "Private WS МиБ", 1048576); r.Scale("PrivateBytes", "Private Bytes МиБ", 1048576);
            r.Scale("PercentProcessorTime", "ЦП %", Environment.ProcessorCount);
            r.Scale("IOReadBytesPersec", "Ввод МиБ/с", 1048576); r.Scale("IOWriteBytesPersec", "Вывод МиБ/с", 1048576);
            if (mem.TryGetValue(pid, out var m) && m.All(x => x.N("DedicatedUsage") >= 0)) r.Put("VRAM МиБ", m.Sum(x => x.N("DedicatedUsage")) / 1048576);
            if (gpu.TryGetValue(pid, out var engines)) foreach (var en in engines.Where(e => e.N("UtilizationPercentage") is >= 0 and <= 100))
            {
                var id = Regex.Match(en.S("Name"), @"luid_[a-fA-F0-9x_]+phys_\d+_eng_\d+").Value;
                if (id != "") r.Put("Engine " + id, en.N("UtilizationPercentage"));
            }
        }

        return Group(rows);
    }
    public static List<Row> Group(List<Row> rows)
    {
        var byId = rows.GroupBy(x => x.S("PID")).ToDictionary(g => g.Key, g => g.First());
        string Root(Row r)
        {
            var key = r.S("Файл") != NA ? "file" + r.S("Файл") : r.S("Процесс").ToUpperInvariant();
            if (Regex.IsMatch(r.S("Процесс"), "(?i)^(svchost|rundll32|dllhost|conhost|python|node|javaw?)$")) return "pid" + r.S("PID");
            if (byId.TryGetValue(r.S("Parent"), out var parent) && parent.S("Процесс").Equals(r.S("Процесс"), StringComparison.OrdinalIgnoreCase) && r.S("Файл") == NA && parent.S("Файл") != NA) return "file" + parent.S("Файл");
            return key;
        }
        List<Row> result = []; int i = 0;
        foreach (var group in rows.GroupBy(Root))
        {
            string id = (++i).ToString();
            var items = group.ToList();
            Row a = new() { ["Приложение"] = (items.FirstOrDefault(x => !items.Any(y => y.S("PID") == x.S("Parent"))) ?? items[0]).S("Процесс"), ["Группа"] = id, ["Процессов"] = Val(items.Count), ["Основание"] = group.Key.StartsWith("file") ? "Файл или продукт в одном каталоге" : "Имя или PID", ["Качество"] = group.Key.StartsWith("file") ? Quality.Calculated : Quality.Estimated };
            foreach (var k in Fields) if (items.All(x => x.N(k) != null)) a.Put(k, items.Sum(x => x.N(k)));
            var busy = items.SelectMany(x => x.Where(p => p.Key.StartsWith("Engine "))).GroupBy(p => p.Key).Select(g => g.Sum(p => double.Parse(p.Value, CultureInfo.InvariantCulture))).ToList();
            if (busy.Count > 0 && busy.Max() <= 100) a.Put("GPU %", busy.Max());
            foreach (var x in items) { x["Группа"] = id; x.Remove("Файл"); x.Remove("Parent"); var keys = x.Keys.Where(k => k.StartsWith("Engine ")).ToArray(); if (keys.Length > 0) x.Put("GPU %", keys.Max(x.N)); foreach (var k in keys) x.Remove(k); }
            result.Add(a);
        }
        return result.OrderByDescending(x => x.N("Private WS МиБ")).ThenByDescending(x => x.N("Private Bytes МиБ")).Concat(rows).ToList();
    }
    public static void Split(List<Block> data)
    {
        var block = data.Find(x => x.Title == Title); if (block == null) return;
        var children = block.Rows.Where(x => x.ContainsKey("PID")).ToList();
        block.Rows.RemoveAll(x => x.ContainsKey("PID"));
        data.Add(new(Details, children));
        foreach (var pair in new[] { ("RAM • топ 10", "Private WS МиБ"), ("ЦП • топ 10", "ЦП %") })
        {
            if (data.Any(b => b.Title == pair.Item1)) continue;
            data.Add(new(pair.Item1, children.OrderByDescending(x => x.N(pair.Item2)).Take(10).Select(x => new Row { ["Процесс"] = x.S("Процесс"), ["МиБ"] = x.S("Private WS МиБ"), ["ЦП %"] = x.S("ЦП %") }).ToList(), block.Error));
        }
    }
}
