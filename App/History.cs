using System.Diagnostics.Eventing.Reader;
static class History
{
    public static readonly Dictionary<uint,string> Codes = BugChecks.Names;
    public static List<Row> Dumps(int days)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump");
        List<Row> rows = [];
        foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*.dmp").Where(f => days == 0 || f.LastWriteTime >= DateTime.Now.AddDays(-days)).OrderByDescending(f => f.LastWriteTime).Take(100))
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
    public const int Limit = 10000;
    public const string All = "Вся доступная история Windows";
    public const string Coverage = "Доступность журналов";
    public const string Limits = "На журнал просматривается до 500 000 записей, разбирается до 10 000 последних профильных событий. До 100 дампов. Сбои игр определяются по списку имён.";
    public static Block Read(string log, int days, Row coverage, CancellationToken token, IProgress<(int,string)> progress)
    {
        List<Row> rows = [];
        coverage["Журнал"] = log;
        coverage["Период"] = days == 0 ? All : days + " дн.";
        coverage["Ограничения"] = Limits;
        int skipped = 0, count = 0, scanned=0;
        DateTime? first=null,last=null;
        bool truncated=false;
        string error = null;
        try
        {
            var types=Providers(log);
            var ids=types.ToDictionary(k=>k.Key,k=>k.Value.ids.Split(',',StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet(),StringComparer.OrdinalIgnoreCase);
            var query=days==0?"*":$"*[System[TimeCreated[timediff(@SystemTime) <= {days*86400000L}]]]";
            using var reader=new EventLogReader(new EventLogQuery(log,PathType.LogName,query){ReverseDirection=true}) { BatchSize=256 };
            while(true)
            {
                token.ThrowIfCancellationRequested();
                using var ev=reader.ReadEvent();
                if(ev==null)break;
                if(scanned==500000){truncated=true;break;}
                if(++scanned%2048==0)progress.Report((83,$"{log} • просмотрено {scanned} записей, отобрано {count}"));
                try
                {
                    if(ev.TimeCreated is DateTime time)
                    {
                        if(first==null || time<first)first=time;
                        if(last==null || time>last)last=time;
                    }
                    var name=ev.ProviderName;
                    if(name==null || !types.TryGetValue(name,out var spec))continue;
                    var codes=ids[name];
                    if(codes.Count!=0 ? !codes.Contains(ev.Id) : spec.title!="Тест памяти" && ev.Level is not (1 or 2 or 3))continue;
                    if(count==Limit){truncated=true;continue;}
                    count++;
                    var r=Analysis.Parse(ev.ToXml(),log,name,ev.Id,spec.title,ev.TimeCreated,ev.Level);
                    r["Запись"]=Val(ev.RecordId);
                    r.TryAdd("Возможные причины",spec.cause); r.TryAdd("Проверить",spec.action);
                    rows.Add(r);
                }
                catch(Exception ex) when(ex is not OperationCanceledException and not OutOfMemoryException){skipped++;}
            }
        }
        catch(Exception ex) when(ex is not OperationCanceledException and not OutOfMemoryException){error=Audit.Error(ex);}
        coverage.Put("Просмотрено записей журнала",scanned);
        coverage.Put("Обработано", count); coverage.Put("Повреждено или пропущено", skipped);
        if(truncated)coverage["Ограничения"]="Достигнут предел • анализ неполный. "+Limits;
        coverage["Старейшая запись в периоде"]=first?.ToString("s")??NA;
        coverage["Последняя запись в периоде"]=last?.ToString("s")??NA;
        coverage["Длительность"]=(last-first)?.ToString(@"d\.hh\:mm\:ss")??NA;
        coverage["Очистка или перезапись"]="Нет подтверждения";
        coverage["Доступность"]=error==null && skipped==0 && !truncated?"Доступен":error!=null && scanned==0?"Недоступен • "+error:"Частично • "+(error??(skipped>0?"пропущены записи":"достигнут предел"));
        return new(log, rows, count == 0 ? error : null) { Provenance = new() { ["Раздел"]=log, ["Результат"]=coverage.S("Доступность"), ["Использован источник"]="Windows Event Log • "+log, ["Недоступные источники или пустые ответы"]=error ?? "—" } };
    }
    static Dictionary<string,(string ids,string title,string cause,string action)> Providers(string log)
    {
        string[] names = log == "Application" ? ["Application Error", "Application Hang", "Windows Error Reporting"] :
        ["Microsoft-Windows-Eventlog","Microsoft-Windows-Kernel-General", "Microsoft-Windows-Kernel-Power", "Microsoft-Windows-WER-SystemErrorReporting", "BugCheck", "Microsoft-Windows-WHEA-Logger", "EventLog", "Display", "nvlddmkm", "amdkmdag", "disk", "storahci", "stornvme", "Ntfs", "Microsoft-Windows-Ntfs", "Microsoft-Windows-MemoryDiagnostics-Results"];
        return names.ToDictionary(name=>name, name=>name switch
        {
            "Microsoft-Windows-Eventlog" => ("104","Очистка журнала","Служебное событие","Уточнить имя журнала"),
            "Microsoft-Windows-Kernel-General" => ("12", "Загрузка системы", "", ""),
            "Microsoft-Windows-Kernel-Power" or "EventLog" => (name == "EventLog" ? "6008" : "41", "Некорректное выключение", "Зависание, сброс или потеря питания. Не доказывает неисправность БП", "Сопоставить время с BSOD и нагрузкой"),
            "BugCheck" or "Microsoft-Windows-WER-SystemErrorReporting" => ("1001", "BSOD", "Сбой ядра", "Проверить код и дамп локально"),
            "Microsoft-Windows-WHEA-Logger" => ("", "WHEA", "Аппаратное событие, возможны исправленные ошибки", "Уточнить тип и банк ошибки в журнале"),
            "Application Error" => ("1000", "Сбой приложения", "Ошибка программы или библиотеки", "Проверить файлы и модуль сбоя"),
            "Application Hang" => ("1002", "Зависание", "Нагрузка или блокировка ввода-вывода", "Проверить ресурсы во время зависания"),
            "Windows Error Reporting" => ("1001", "Отчёт Windows", "Регистрация сбоя, возможен повтор другого события", "Сопоставить с Application Error"),
            "Display" or "nvlddmkm" or "amdkmdag" => (name == "Display" ? "4101" : "", "Видеодрайвер", "Таймаут или сбой графической подсистемы", "Сравнить версии драйвера и температуры"),
            "Microsoft-Windows-MemoryDiagnostics-Results" => ("", "Тест памяти", "Результат проверки, сам по себе не означает ошибку", "Открыть результат в Windows"),
            _ => (name == "disk" ? "7,51,153" : "", "Дисковая подсистема", "Повтор операции, контроллер или файловая система", "Проверить SMART, кабели и резервную копию")
        },StringComparer.OrdinalIgnoreCase);
    }
}
