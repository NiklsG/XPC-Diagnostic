using System.Diagnostics.Eventing.Reader;
static class History
{
    public static readonly Dictionary<uint, string> Codes = new()
    {
        [0x1a] = "MEMORY_MANAGEMENT",
        [0x4e] = "PFN_LIST_CORRUPT",
        [0xa] = "IRQL_NOT_LESS_OR_EQUAL",
        [0x50] = "PAGE_FAULT_IN_NONPAGED_AREA",
        [0x124] = "WHEA_UNCORRECTABLE_ERROR",
        [0x116] = "VIDEO_TDR_FAILURE",
        [0x3b] = "SYSTEM_SERVICE_EXCEPTION",
        [0xef] = "CRITICAL_PROCESS_DIED",
        [0x133] = "DPC_WATCHDOG_VIOLATION",
        [0x1e] = "KMODE_EXCEPTION_NOT_HANDLED",
        [0x101] = "CLOCK_WATCHDOG_TIMEOUT"
    };
    public static List<Row> Dumps(int days)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
        List<Row> rows = [];
        foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*.dmp").Where(f => f.LastWriteTime >= DateTime.Now.AddDays(-days)).OrderByDescending(f => f.LastWriteTime).Take(100))
        {
            Row r = new() { ["Изменён"] = file.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"), ["BugCheck"] = NA };
            try
            {
                using var stream = file.OpenRead(); using var reader = new BinaryReader(stream);
                var magic = Encoding.ASCII.GetString(reader.ReadBytes(8));
                if (magic is "PAGEDU64" or "PAGEDUMP")
                {
                    bool wide = magic == "PAGEDU64"; stream.Position = wide ? 56 : 40;
                    var code = reader.ReadUInt32();
                    r["BugCheck"] = "0x" + code.ToString("X8"); r["Название"] = Codes.GetValueOrDefault(code, NA);
                    if (wide) stream.Position = 64;
                    for (int i = 1; i <= 4; i++) r["Параметр " + i] = "0x" + (wide ? reader.ReadUInt64() : reader.ReadUInt32()).ToString("X");
                }
            }
            catch (Exception ex) { r["Доступ"] = Audit.Error(ex); r["BugCheck"] = NA; }
            if (r.S("BugCheck") != NA) Analysis.Decode(r); rows.Add(r);
        }
        return rows;
    }
    public static List<Row> Events(string log, int days)
    {
        string[] names = log == "Application" ? ["Application Error", "Application Hang", "Windows Error Reporting"] :
        ["Microsoft-Windows-Kernel-General", "Microsoft-Windows-Kernel-Power", "Microsoft-Windows-WER-SystemErrorReporting", "BugCheck", "Microsoft-Windows-WHEA-Logger", "EventLog", "Display", "nvlddmkm", "amdkmdag", "disk", "storahci", "stornvme", "Ntfs", "Microsoft-Windows-Ntfs", "Microsoft-Windows-MemoryDiagnostics-Results"];
        Dictionary<string, Row> rows = new();
        foreach (var name in names)
        {
            var (ids, title, cause, action) = name switch
            {
                "Microsoft-Windows-Kernel-General" => ("12", "Загрузка системы", "", ""),
                "Microsoft-Windows-Kernel-Power" or "EventLog" => (name == "EventLog" ? "6008" : "41", "Некорректное выключение", "Зависание, сброс или потеря питания. Не доказывает неисправность БП", "Сопоставить время с BSOD и нагрузкой"),
                "BugCheck" or "Microsoft-Windows-WER-SystemErrorReporting" => ("1001", "BSOD", "Сбой ядра, драйвера или оборудования", "Проверить код и дамп локально"),
                "Microsoft-Windows-WHEA-Logger" => ("", "WHEA", "Аппаратное событие, возможны исправленные ошибки", "Уточнить тип и банк ошибки в журнале"),
                "Application Error" => ("1000", "Сбой приложения", "Ошибка программы или библиотеки", "Проверить файлы и модуль сбоя"),
                "Application Hang" => ("1002", "Зависание", "Нагрузка или блокировка ввода-вывода", "Проверить ресурсы во время зависания"),
                "Windows Error Reporting" => ("1001", "Отчёт Windows", "Регистрация сбоя, возможен повтор другого события", "Сопоставить с Application Error"),
                "Display" or "nvlddmkm" or "amdkmdag" => (name == "Display" ? "4101" : "", "Видеодрайвер", "Таймаут или сбой графической подсистемы", "Сравнить версии драйвера и температуры"),
                "Microsoft-Windows-MemoryDiagnostics-Results" => ("", "Тест памяти", "Результат проверки, сам по себе не означает ошибку", "Открыть результат в Windows"),
                _ => (name == "disk" ? "7,51,153" : "", "Дисковая подсистема", "Повтор операции, контроллер или файловая система", "Проверить SMART, кабели и резервную копию")
            };
            var filter = ids != "" ? " and (" + string.Join(" or ", ids.Split(',').Select(x => "EventID=" + x)) + ")" : title == "Тест памяти" ? "" : " and (Level=1 or Level=2 or Level=3)";
            var query = new EventLogQuery(log, PathType.LogName, $"*[System[Provider[@Name='{name}']{filter} and TimeCreated[timediff(@SystemTime) <= {days * 86400000L}]]]") { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            for (int i = 0; i < 2000; i++)
            {
                using var ev = reader.ReadEvent(); if (ev == null) break;
                try
                {
                    var r = Analysis.Parse(ev.ToXml(), log, name, ev.Id, title, ev.TimeCreated, ev.Level);
                    r.TryAdd("Возможные причины", cause); r.TryAdd("Проверить", action);
                    rows[name + "#" + ev.RecordId + "#" + i] = r;
                }
                catch (System.Xml.XmlException) { continue; }
            }
        }
        return rows.Values.ToList();
    }
}
