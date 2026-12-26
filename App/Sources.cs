using System.Management;
using System.Net.NetworkInformation;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Each attempt has its own context. A late WMI answer cannot rewrite another result.
record Source(string Name, Func<List<Row>> Read);
static class Sources
{
    public const string Title = "Состояние компонентов Windows";
    public static readonly AsyncLocal<Trace> Current = new();
    public class Trace { public volatile string Name; }

    public static async Task<Block> Collect(Job job, int seconds, params Source[] alternatives)
    {
        var clock = Stopwatch.StartNew();
        var attempts = new List<string>();
        var providers = new[] { new Source(NameOf(job.Title), job.Read) }.Concat(alternatives).ToArray();
        foreach (var provider in providers)
        {
            var trace = new Trace { Name = provider.Name };
            try
            {
                var rows = await Task.Run(() =>
                {
                    Current.Value = trace;
                    return provider.Read();
                }).WaitAsync(TimeSpan.FromSeconds(seconds / (double)providers.Length));
                bool valid = rows.Any(r => r.Values.Any(v => !string.IsNullOrWhiteSpace(v) && v != NA));
                if (!valid && providers.Length > 1)
                {
                    attempts.Add(trace.Name + " — нет пригодных данных");
                    continue;
                }
                return Finish(new(job.Title, rows), valid ? trace.Name : "Нет записей • " + trace.Name);
            }
            catch (Exception e)
            {
                var reason = e switch
                {
                    TimeoutException => "тайм-аут",
                    ManagementException m => $"{m.ErrorCode} (0x{(int)m.ErrorCode:X8})",
                    COMException c => $"HRESULT 0x{c.ErrorCode:X8}",
                    UnauthorizedAccessException => "отказано в доступе",
                    DirectoryNotFoundException => "каталог не найден",
                    _ => e.GetType().Name
                };
                attempts.Add(trace.Name + " — " + reason);
            }
        }
        return Finish(new(job.Title, [], string.Join(" • ", attempts)), NA);

        Block Finish(Block b, string selected)
        {
            b.ElapsedMs = clock.ElapsedMilliseconds;
            b.Provenance = new Row
            {
                ["Раздел"] = job.Title,
                ["Недоступные источники или пустые ответы"] = attempts.Count == 0 ? "—" : string.Join(" → ", attempts),
                ["Использован источник"] = selected,
                ["Результат"] = b.Error != null ? "Недоступно" : (b.Rows.Count == 0 || selected.StartsWith("Нет записей")) ? "Нет записей" : attempts.Count > 0 ? "Резервный источник" : "Основной источник"
            };
            return b;
        }
    }

    static string NameOf(string title) => title switch
    {
        "Видеопамять DXGI" => "DXGI",
        "Телеметрия GPU" => "NVML",
        "NVMe SMART" => "IOCTL_STORAGE_QUERY_PROPERTY",
        "Экраны" => "QueryDisplayConfig",
        "Питание" => "PowerGetActiveScheme",
        "IP • настройки" => "NetworkInterface",
        "Wi-Fi" => "WLAN API",
        "Частоты Wi-Fi" => @"root\wmi\MSNdis_80211_Configuration",
        "System" or "Application" => "Event Log • " + title,
        "BSOD" => "Minidump",
        "Проверка сети" => "ICMP и DNS",
        _ => title
    };

    const string Bios = @"LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
    public static Source[] Alternatives(string title) => title switch
    {
        "Сеть" => [
            new("Win32_NetworkAdapter", () => Q("Win32_NetworkAdapter","Name=Адаптер|Manufacturer=Производитель|Speed=Бит/с|NetConnectionStatus=Состояние (2 подключено)",where:"PhysicalAdapter=True")),
            new("System.Net.NetworkInformation.NetworkInterface", Interfaces)],
        "Профили сети" => [new("NetworkInterface • только состояние связи", Interfaces)],
        "Накопители" => [new("Win32_DiskDrive", DiskDrives)],
        "Телеметрия GPU" => [new("Счётчики GPU", Sensors.GpuUsage)],
        "Ресурс дисков" => [new("NVMe SMART • DeviceIoControl", Native.Nvme)],
        "Тома" => [new("System.IO.DriveInfo", Drives)],
        "Видеокарта" => [new("DXGI", () => Native.Graphics().Select(r => { r["Модель"] = r.S("Адаптер"); return r; }).ToList())],
        "Мониторы" or "Подключения" => [new("QueryDisplayConfig", Native.Displays)],
        "Процессор" => [new("Реестр • CentralProcessor", () =>
        {
            const string key = @"LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0";
            return [new(){["Модель"]=Reg(key,"ProcessorNameString"),["Производитель"]=Reg(key,"VendorIdentifier"),["Потоки процесса"]=Environment.ProcessorCount.ToString()}];
        })],
        "Плата" => [new("Реестр • BIOS", () => [new() { ["Модель"] = Reg(Bios, "BaseBoardProduct"), ["Производитель"] = Reg(Bios, "BaseBoardManufacturer"), ["Ревизия"] = Reg(Bios, "BaseBoardVersion") }])],
        "BIOS" => [new("Реестр • BIOS", () => [new() { ["Версия"] = Reg(Bios, "BIOSVersion"), ["Дата"] = Reg(Bios, "BIOSReleaseDate") }])],
        "Слоты" => [new("SMBIOS 16", () => RamFirmware.Read(true))],
        "Память" => [new("SMBIOS 17", () => RamFirmware.Read(false)), new("GlobalMemoryStatusEx • без разбивки по модулям", () => [Sensors.MemoryInfo()])],
        "Windows" => [new("Environment.OSVersion + GlobalMemoryStatusEx", Windows)],
        "Питание" => [new("Win32_PowerPlan", () => Q("Win32_PowerPlan", "ElementName=Схема", @"root\cimv2\power", "IsActive=True"))],
        Applications.Title => [new("System.Diagnostics.Process • без Private WS", Applications.Fallback)],
        "RAM • топ 10" or "ЦП • топ 10" => [new("System.Diagnostics.Process", () => Processes(title.StartsWith("ЦП")))],
        "Драйверы" => [new("Win32_VideoController • только графика", () => Q("Win32_VideoController", "Name=Устройство|DriverVersion=Версия|DriverDate=Дата"))],
        _ => []
    };

    static List<Row> Interfaces()
    {
        List<Row> rows = [];
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var r = new Row { ["Адаптер"] = Clean(n.Description), ["Тип"] = n.NetworkInterfaceType.ToString(), ["Состояние"] = n.OperationalStatus.ToString() };
            try { if (n.Speed > 0) r.Put("Бит/с", n.Speed); } catch { r["Бит/с"] = NA; }
            rows.Add(r);
        }
        return rows;
    }
    static List<Row> DiskDrives()
    {
        var rows = Q("Win32_DiskDrive", "Index=Диск|Manufacturer=Производитель|Model=Модель|Size");
        foreach (var r in rows) r.Scale("Size", "ГиБ", 1073741824);
        return rows;
    }
    static List<Row> Drives()
    {
        List<Row> rows = [];
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            try
            {
                Row r = new() { ["Системный"] = Val(Environment.SystemDirectory.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)), ["Том"] = d.Name.TrimEnd('\\'), ["ФС"] = d.DriveFormat };
                r.Put("ГиБ", d.TotalSize / 1073741824d);
                r.Put("Свободно ГиБ", d.TotalFreeSpace / 1073741824d);
                if (d.TotalSize > 0) r.Put("Свободно %", 100.0 * d.TotalFreeSpace / d.TotalSize);
                rows.Add(r);
            }
            catch (IOException) { }
        }
        return rows;
    }
    static List<Row> Windows()
    {
        Row r = Sensors.MemoryInfo();
        r["Версия"] = Environment.OSVersion.Version.ToString();
        r["Время работы"] = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss");
        r["Редакция"] = Reg(@"LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID");
        return [r];
    }
    static List<Row> Processes(bool cpu)
    {
        List<Row> rows = [];
        var list = Process.GetProcesses();
        var times = new Dictionary<int, double>();
        var watch = Stopwatch.StartNew();
        if (cpu)
        {
            foreach (var p in list) try { times[p.Id] = p.TotalProcessorTime.TotalMilliseconds; } catch { }
            Thread.Sleep(500);
        }
        foreach (var p in list) using (p) try
            {
                if (p.Id == 0) continue;
                Row r = new() { ["Процесс"] = Clean(p.ProcessName) };
                if (cpu)
                {
                    if (!times.TryGetValue(p.Id, out var previous)) continue;
                    p.Refresh();
                    r.Put("ЦП %", 100 * (p.TotalProcessorTime.TotalMilliseconds - previous) / watch.Elapsed.TotalMilliseconds / Environment.ProcessorCount);
                }
                else r.Put("Рабочий набор МиБ", p.WorkingSet64 / 1048576d);
                rows.Add(r);
            }
            catch { }
        return rows.OrderByDescending(r => r.N(cpu ? "ЦП %" : "Рабочий набор МиБ")).Take(10).ToList();
    }
}
