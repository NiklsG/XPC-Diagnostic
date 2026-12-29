using System.Runtime.InteropServices;
static class Sensors
{
    public static readonly string[] Keys = ["CPU °C", "GPU °C", "CPU %", "GPU %", "RAM %", "VRAM МиБ", "CPU Вт", "GPU Вт", "GPU вентилятор %", "Диск °C", "CPU об/мин", "Hot Spot °C", "CPU МГц", "Ядра среднее °C", "Ядра максимум °C", "GPU память °C", "GPU об/мин", "Система об/мин", "RAM ГБ", "Доступно ГиБ", "Выделено ГиБ", "Лимит ГиБ", "Подкачка МиБ", "DRAM В", "GPU МГц", "Память МГц", "GPU эффективная МГц", "GPU В"];
    [StructLayout(LayoutKind.Sequential)] struct Mem { public uint Size, Load; public ulong Total, Free, Page, Avail, Virtual, Remaining, Extended; }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Mem mem);
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    public static Row MemoryInfo()
    {
        Mem m = new() { Size = (uint)Marshal.SizeOf<Mem>() };
        Row r = new();
        if (GlobalMemoryStatusEx(ref m))
        {
            r.Put("Всего ГиБ", m.Total / 1073741824d);
            r.Put("Доступно ГиБ", m.Free / 1073741824d);
            r.Put("Занято %", m.Load);
        }
        return r;
    }
    static readonly PowerValidation power = new();
    internal static void Validate(Row r, PowerValidation validation)
    {
        var raw = r.N("CPU Вт") ?? (r.S("Нулевой ответ CPU") == "Да" ? 0d : (double?)null);
        if (validation.Check(raw) == null)
        {
            r["CPU Вт"] = null;
            if (raw == 0) r["Мощность CPU"] = validation.Warning ? "Предупреждение • пять и более нулевых измерений подряд" : "Нулевое показание недостоверно";
        }
    }
    static long previousIdle, previousTotal;
    static readonly SemaphoreSlim gate = new(1);
    static Task<List<Row>> direct, disks, gpu, external;
    static Row lastDirect = new(), lastDisk = new(), lastGpu = new(), lastExternal = new();
    static readonly Dictionary<Task<List<Row>>, DateTime> started = new();
    static void Update(ref Task<List<Row>> task, Func<List<Row>> read, ref Row cached, bool enabled = true)
    {
        cached = new();
        if (task?.IsCompleted == true)
        {
            bool fresh = DateTime.UtcNow - started[task] < TimeSpan.FromSeconds(3);
            started.Remove(task);
            cached = fresh && task.IsCompletedSuccessfully ? task.Result.FirstOrDefault() ?? new() : new();
            _ = task.Exception; task = null;
        }
        if (task == null && enabled)
        {
            task = Task.Run(() => { var rows = read(); if (rows.Count > 0) rows[0]["Время источника"] = DateTime.Now.ToString("HH:mm:ss.fff"); return rows; }); started.Add(task, DateTime.UtcNow);
        }

    }
    public static List<Row> External()
    {
        var sensors = Q("Sensor", "Identifier|SensorType|Name|Value", @"root\LibreHardwareMonitor");
        Row r = new();
        foreach (var s in sensors)
        {
            var id = s.S("Identifier"); string device = id.Contains("cpu") ? "CPU" : id.Contains("gpu") ? "GPU" : "";
            if (Quality.Evaluate(new(device switch { "CPU" => "Cpu", "GPU" => "Gpu", _ => "SuperIO" }, s.S("SensorType"), id, s.S("Name"), s.N("Value"), "WMI LibreHardwareMonitor", ""), "WMI", "", DateTime.Now).Value == null) continue;
            RamLive.Channel(r, s.S("Name"), s.S("SensorType"), s.N("Value"), id);
            if (device == "") continue;
            var name = s.S("Name");
            string key = s.S("SensorType") switch
            {
                "Temperature" when name.Contains("Hot Spot") => "Hot Spot °C",
                "Temperature" when name.Contains("Package") || name.Contains("Tctl") || name.Contains("GPU Core") => device + " °C",
                "Temperature" when name.StartsWith("CPU Core") => "Ядро • " + name,
                "Power" when name.Contains("Package") || name.Contains("Board") => device + " Вт",
                "Load" when name == "GPU Core" => "GPU %",
                "SmallData" when name == "GPU Memory Used" => "VRAM МиБ",
                "Clock" when device == "GPU" => name + " МГц",
                "Fan" when device == "GPU" || Quality.Fan(name, false) == "CPU FAN" => device + " об/мин",
                _ => null
            };
            if (key != null && s.N("Value") is double n) r.Put(key, Math.Max(n, r.N(key) ?? n));
        }
        if (r.N("CPU Вт") == 0) { r["CPU Вт"] = null; r["Нулевой ответ CPU"] = "Да"; }
        return r.Count == 0 ? [] : [r];
    }
    public static List<Row> Nvml()
    {
        Row r = new();
        return Nvidia.Read(r) && r.Count > 0 ? [r] : [];
    }
    public static List<Row> GpuUsage()
    {
        Row r = new();
        var engines = Q("Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine", "Name|UtilizationPercentage", where: "Name LIKE '%engtype_3D'");
        var groups = engines.Where(e => e.S("Name").Contains("luid")).GroupBy(e => e.S("Name").Split("luid")[1]);
        if (groups.Any() && engines.Any(e => e.N("UtilizationPercentage") != null)) r.Put("GPU %", Math.Min(100, groups.Max(g => g.Sum(e => e.N("UtilizationPercentage") ?? 0))));
        return r.Count == 0 ? [] : [r];
    }
    public static List<Row> GpuMemory()
    {
        var mem = Q("Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory", "DedicatedUsage");
        if (mem.MaxN("DedicatedUsage") == null) return [];
        Row r = new();
        r["Замер VRAM"] = DateTime.Now.ToString("HH:mm:ss"); r["Источник VRAM"] = "Windows GPUAdapterMemory • максимум"; r.Put("VRAM МиБ", mem.MaxN("DedicatedUsage") / 1048576);
        return [r];
    }
    static List<Row> Gpu()
    {
        Row r = new();
        try { if (Nvidia.Read(r) && r.Count > 0) return [r]; } catch { }
        try { r = GpuUsage().FirstOrDefault() ?? new(); } catch { }
        try { foreach (var entry in GpuMemory()[0]) r[entry.Key] = entry.Value; } catch { }
        return [r];
    }
    public static async Task<Row> Sample()
    {
        await gate.WaitAsync();
        try
        {
            Row r = new();
            Update(ref disks, () =>
            {
                double? temp = null;
                try { temp = Inventory.Reliability().MaxN("°C"); } catch { }
                if (temp is > 150) temp = null;
                var origin = temp > 0 ? "Storage" : "NVMe SMART"; if (temp is null or <= 0) temp = Native.Nvme().MaxN("°C");
                return [new Row { ["Диск °C"] = Val(temp), ["Источник диска"] = origin }];
            }, ref lastDisk);
            if (Hardware.Enabled || direct != null) Update(ref direct, () => [Hardware.Read()], ref lastDirect, Hardware.Enabled);
            Update(ref gpu, Gpu, ref lastGpu);
            Update(ref external, External, ref lastExternal);
            foreach (var (source, label) in new[] { (lastDisk, lastDisk.S("Источник диска")), (lastExternal, "WMI LibreHardwareMonitor"), (Hardware.Enabled ? lastDirect : new Row(), "LibreHardwareMonitorLib"), (lastGpu, lastGpu.ContainsKey("Источник VRAM") && lastGpu.S("Источник VRAM").Contains("Windows") ? "Windows GPU" : "NVML") })
            {
                foreach (var pair in source) if (pair.Value != NA && pair.Value != null)
                {
                    if (pair.Key == "CPU Вт" && source.N(pair.Key) <= 0 && r.N(pair.Key) > 0) continue;
                    r[pair.Key] = pair.Value;
                    if (!pair.Key.StartsWith("RPM • ") && source.N(pair.Key) != null) { r["Источник • " + pair.Key] = label; r["Замер • " + pair.Key] = source.S("Время источника"); }
                }
            }
            Mem m = new() { Size = (uint)Marshal.SizeOf<Mem>() };
            if (GlobalMemoryStatusEx(ref m) && m.Total > 0) { r.Put("Доступно ГиБ", m.Free / 1073741824d); r.Put("RAM %", 100.0 * (m.Total - m.Free) / m.Total); r.Put("RAM ГБ", (m.Total - m.Free) / 1073741824d); r.Put("Всего RAM ГБ", m.Total / 1073741824d); }
            try { RamLive.Read(r); } catch { r["Статус commit"] = "Ошибка считывания"; }

            foreach (var k in new[] { "RAM ГБ", "Доступно ГиБ", "Выделено ГиБ", "Лимит ГиБ", "Подкачка МиБ" }) if (r.N(k) != null) r["Источник • " + k] = k switch { "RAM ГБ" or "Доступно ГиБ" => "GlobalMemoryStatusEx", "Подкачка МиБ" => "EnumPageFiles", _ => "GetPerformanceInfo" };
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                long total = kernel + user;
                if (previousTotal > 0 && total > previousTotal) r.Put("CPU %", 100 - 100.0 * (idle - previousIdle) / (total - previousTotal));
                previousIdle = idle; previousTotal = total;
            }
            r["Время"] = DateTime.Now.ToString("HH:mm:ss");
            if (r.N("VRAM МиБ") != null) { r.TryAdd("Источник VRAM", "LibreHardwareMonitor WMI"); r.TryAdd("Замер VRAM", r["Время"]); }
            if (r.N("CPU %") != null) r["Источник • CPU %"] = "GetSystemTimes"; if (r.N("RAM %") != null) r["Источник • RAM %"] = "GlobalMemoryStatusEx";
            Validate(r, power); Hardware.PowerReason = r.GetValueOrDefault("Мощность CPU", "");
            foreach (var k in Keys) r.TryAdd(k, null);
            return r;
        }
        finally { gate.Release(); }
    }
}

static class Nvidia
{
    const string Lib = "nvml.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint dev);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetTemperature(nint d, int type, out uint t);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetUtilizationRates(nint d, out Util u);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetMemoryInfo(nint d, out Memory m);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetFanSpeed(nint d, out uint f);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetPowerUsage(nint d, out uint p);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetClockInfo(nint d, int type, out uint c);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetCurrPcieLinkWidth(nint d, out uint w);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetCurrPcieLinkGeneration(nint d, out uint g);
    [StructLayout(LayoutKind.Sequential)] struct Util { public uint gpu, mem; }
    [StructLayout(LayoutKind.Sequential)] struct Memory { public ulong total, free, used; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetMaxPcieLinkWidth(nint d, out uint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetMaxPcieLinkGeneration(nint d, out uint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetPowerManagementLimit(nint d, out uint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetTemperatureThreshold(nint d, int type, out uint value);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32), DllImport(Lib)] static extern int nvmlDeviceGetCurrentClocksThrottleReasons(nint d, out ulong value);
    static readonly Lazy<bool> ready = new(() => nvmlInit_v2() == 0);
    public static bool Read(Row r)
    {
        if (!ready.Value || nvmlDeviceGetHandleByIndex_v2(0, out var d) != 0) return false;
        if (nvmlDeviceGetTemperature(d, 0, out var t) == 0 && t is > 0 and <= 150) r.Put("GPU °C", t);
        if (nvmlDeviceGetUtilizationRates(d, out var u) == 0 && u.gpu <= 100) r.Put("GPU %", u.gpu);
        if (nvmlDeviceGetMemoryInfo(d, out var m) == 0) { r["Замер VRAM"] = DateTime.Now.ToString("HH:mm:ss"); r["Источник VRAM"] = "NVML • NVIDIA 0"; r.Put("Свободно VRAM МиБ", m.free / 1048576d); r.Put("VRAM МиБ", m.used / 1048576d); r.Put("Всего VRAM МиБ", m.total / 1048576d); }
        if (nvmlDeviceGetFanSpeed(d, out var f) == 0 && f <= 100) r.Put("GPU вентилятор %", f);
        if (nvmlDeviceGetPowerUsage(d, out var p) == 0 && p is > 0 and < 3000000) r.Put("GPU Вт", p / 1000d);
        if (nvmlDeviceGetClockInfo(d, 0, out var c) == 0) r.Put("GPU МГц", c);
        if (nvmlDeviceGetClockInfo(d, 2, out c) == 0) r.Put("Память МГц", c);
        if (nvmlDeviceGetCurrPcieLinkWidth(d, out var w) == 0) r.Put("PCIe x", w);
        if (nvmlDeviceGetCurrPcieLinkGeneration(d, out var g) == 0) r.Put("PCIe Gen", g);
        void Optional(Action f) { try { f(); } catch (EntryPointNotFoundException) { } }
        Optional(() => { if (nvmlDeviceGetMaxPcieLinkWidth(d, out var value) == 0) r.Put("PCIe максимум x", value); });
        Optional(() => { if (nvmlDeviceGetMaxPcieLinkGeneration(d, out var value) == 0) r.Put("PCIe максимум Gen", value); });
        Optional(() => { if (nvmlDeviceGetPowerManagementLimit(d, out var value) == 0) r.Put("Лимит GPU Вт", value / 1000d); });
        Optional(() => { if (nvmlDeviceGetTemperatureThreshold(d, 1, out var value) == 0 && value is > 0 and < 150) r.Put("Порог замедления °C", value); });
        Optional(() =>
        {
            if (nvmlDeviceGetCurrentClocksThrottleReasons(d, out var mask) == 0)
            {
                var flags = new[] { "Простой", "Настройка частоты", "Лимит мощности", "Аппаратное замедление", "Синхронизация", "Температура (ПО)", "Температура (аппаратно)", "Внешний сигнал питания", "Ограничение частоты дисплея" };
                r["Причины ограничения GPU"] = mask == 0 ? "Нет активных флагов" : string.Join(", ", flags.Where((_, i) => (mask & (1UL << i)) != 0)) + " (0x" + mask.ToString("X") + ")";
            }
        });
        return true;
    }
}
