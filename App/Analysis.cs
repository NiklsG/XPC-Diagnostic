using System.Xml.Linq;
using System.Security.Principal;
static class Analysis
{
    public static bool Admin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    public static bool Problem(Row r) => r.S("Есть") != "Нет" && r.N("Код") is > 0 and not 22 and not 45 && (r.S("Устройство") != NA || r.S("Hardware ID") != NA);
    public static Row Parse(string xml, string log, string provider, int id, string title, DateTime? time, byte? level)
    {
        var doc = XDocument.Parse(xml);
        var fields = doc.Descendants().Where(x => x.Name.LocalName == "Data").ToArray();
        bool legacyWer = provider=="Windows Error Reporting" && fields.Length>=10 && fields.All(x=>x.Attribute("Name")==null);
        string Field(string key, int index = -1)
        {
            if(legacyWer && key=="EventName") index=2;
            if(legacyWer && key.StartsWith('P') && int.TryParse(key.AsSpan(1),out var part)) index=4+part;
            return fields.FirstOrDefault(x => string.Equals(x.Attribute("Name")?.Value, key, StringComparison.OrdinalIgnoreCase))?.Value ?? (index >= 0 ? fields.ElementAtOrDefault(index)?.Value : null) ?? "";
        }
        string FileOnly(string s)
        {
            var f = s.Split('\\', '/').Last().Trim();
            return Regex.IsMatch(f, @"^[\p{L}\d _().+-]{1,120}\.(exe|dll|sys|ocx|ax|com)$", RegexOptions.IgnoreCase) ? Clean(f) : NA;
        }
        string Hex(string x) => Regex.IsMatch(x, @"^(0x)?[a-fA-F0-9]{1,16}$") ? x : NA;
        var r = new Row
        {
            ["Журнал"] = log,
            ["Источник"] = provider,
            ["Код"] = id.ToString(),
            ["Описание"] = title,
            ["Дата"] = time?.ToString("yyyy-MM-dd HH:mm:ss") ?? NA,
            ["Количество"] = "1",
            ["Статус"] = level switch { 1 => "Критично", 2 => "Ошибка", 3 => "Внимание", _ => "Сведения" },
            ["Категория"] = title switch { "Видеодрайвер" => "Драйверы", "Дисковая подсистема" => "Накопители", "BSOD" => "Синие экраны", "Некорректное выключение" => "Выключения", "Зависание" => "Зависания", _ => log == "Application" ? "Приложения" : "Оборудование" }
        };
        if (id == 104 && provider.Equals("Microsoft-Windows-Eventlog",StringComparison.OrdinalIgnoreCase))
        {
            var channel=doc.Descendants().FirstOrDefault(e=>e.Name.LocalName=="Channel" && e.Parent?.Name.LocalName=="LogFileCleared")?.Value ?? Field("Channel");
            if(channel is "System" or "Application") r["Очищен"]=channel;
        }
        if (provider == "Microsoft-Windows-WHEA-Logger" && id is 46 or 47)
        {
            var bits = Field("ValidBits");
            var valid = bits.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? ulong.TryParse(bits[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var mask) : ulong.TryParse(bits, out mask);
            r["WHEA RAM"] = (valid && (mask & 0x4000) != 0 ? Field("ErrorType") : "") switch { "2" => "Однобитовая ошибка ECC", "3" => "Многобитовая ошибка ECC", _ => id == 47 ? "Исправленная ошибка памяти" : "Аппаратная ошибка памяти" };
        }
        if (log == "Application")
        {
            bool wer = provider == "Windows Error Reporting", hang = id == 1002;
            if (wer && Field("EventName").Equals("BlueScreen",StringComparison.OrdinalIgnoreCase))
            {
                r["Описание"]="WER BlueScreen";
                for(int i=1;i<=5;i++)
                {
                    var value=Hex(Field("P"+i));
                    if(value!=NA && ulong.TryParse(value.Replace("0x",""),NumberStyles.HexNumber,null,out var number))
                        r[i==1?"BugCheck":"Параметр "+(i-1)]="0x"+number.ToString(i==1?"X8":"X");
                }
                Decode(r); return r;
            }
            bool crash = !wer || Field("EventName").StartsWith("APPCRASH", StringComparison.OrdinalIgnoreCase);
            if (wer && Field("EventName").Equals("LiveKernelEvent", StringComparison.OrdinalIgnoreCase))
            {
                r["Описание"] = "LiveKernelEvent"; r["Код ядра"] = Hex(Field("P1")); r["Возможные причины"] = "Сбой подсистемы ядра • код требует проверки"; r["Проверить"] = "Сопоставить время с журналом драйверов"; return r;
            }
            var exe = FileOnly(wer ? Field("P1") : Field("AppName", 0));
            r["Файл"] = exe; r["Приложение"] = exe == NA ? NA : Path.GetFileNameWithoutExtension(exe);
            var version = wer ? Field("P2") : Field("AppVersion", 1);
            r["Версия"] = Regex.IsMatch(version, @"^\d+(\.\d+){1,4}$") ? version : NA;
            r["Модуль"] = hang || !crash ? NA : FileOnly(wer ? Field("P4") : Field("ModuleName", 3));
            r["Исключение"] = hang || !crash ? NA : Hex(wer ? Field("P7") : Field("ExceptionCode", 6));
            if ((id == 1000 || wer && crash) && Regex.IsMatch(exe, @"^(helldivers2|eldenring|r5apex|Overwatch|Minecraft\.Windows|Cyberpunk2077|GTA5_Enhanced|EscapeFromTarkov|TslGame|cs2|dota2|GTA5|Cyberpunk2077|FortniteClient-Win64-Shipping|VALORANT-Win64-Shipping|r5apex|eldenring)\.exe$", RegexOptions.IgnoreCase)) r["Описание"] = "Сбой игры";
        }
        if (title == "Дисковая подсистема")
        {
            var m = Regex.Match(string.Join(" ", fields.Select(x => x.Value)), @"(?i)\\Device\\Harddisk(\d+)(?:\\DR\d+|\b)|\\Device\\HarddiskVolume\d+|(?<!\w)[A-Z]:(?=\\|\s|$)");
            r["Устройство события"] = m.Success ? m.Value : NA;
            if (m.Groups[1].Success) r["Номер диска в событии"] = m.Groups[1].Value;
            if (int.TryParse(Field("DiskNumber"), out int disk) && disk >= 0) r["Номер диска в событии"] = Val(disk);
            r["Привязка"] = "Диск не подтверждён • ранее подключённое устройство могло быть отключено";
        }
        if (id == 6008)
        {
            var stamp = Regex.Replace(Field("param2", 1) + " " + Field("param1", 0), @"\p{Cf}", "");
            if (DateTime.TryParse(stamp, out var off) && off <= time) r["Отключение"] = off.ToString("yyyy-MM-dd HH:mm:ss");
        }
        if (id == 41 && provider=="Microsoft-Windows-Kernel-Power" && uint.TryParse(Field("BugcheckCode"), out var code) && code != 0)
        {
            r["BugCheck"] = "0x" + code.ToString("X8");
            for (int i = 1; i <= 4; i++) r["Параметр " + i] = Hex(Field("BugcheckParameter" + i));
        }
        if (title == "BSOD")
        {
            var matches = Regex.Matches(Field("param1", 0), @"0x[0-9a-fA-F]{1,16}");
            for (int i = 0; i < Math.Min(5,matches.Count); i++) r[i == 0 ? "BugCheck" : "Параметр " + i] = "0x" + matches[i].Value[2..].ToUpperInvariant().PadLeft(i == 0 ? 8 : 1, '0');
        }
        if (r.ContainsKey("BugCheck")) Decode(r);
        return r;
    }
    static ulong Num(string s) => ulong.TryParse(s.Replace("0x", ""), NumberStyles.HexNumber, null, out var n) ? n : ulong.MaxValue;
    public static void Decode(Row r)
    {
        var code = Num(r.S("BugCheck")); var p = Num(r.S("Параметр 1"));
        BugChecks.Describe(r,code,p);
    }
    static DateTime Date(Row r) => DateTime.TryParse(r.S("Дата"), out var d) ? d : DateTime.MinValue;
    public static List<Row> Correlate(List<Row> events)
    {
        List<Row> result = [];
        var dates=events.Distinct().ToDictionary(x=>x,Date);
        DateTime Stamp(Row r)=>dates[r];
        var boots = events.Where(x => x.S("Описание") == "Загрузка системы").Select(Date).Order().ToArray();
        DateTime Boot(Row x)
        {
            var i=Array.BinarySearch(boots,Stamp(x));
            if(i<0) i=~i-1;
            return i<0?DateTime.MinValue:boots[i];
        }
        bool Near(Row x, Row y)
        {
            if (Date(x) == DateTime.MinValue || Date(y) == DateTime.MinValue || Boot(x) != Boot(y)) return false;
            var delta = Math.Abs((Date(x) - Date(y)).TotalSeconds);
            var boot = Boot(x);
            if (DateTime.TryParse(y.S("Отключение"), out var off) && boot != DateTime.MinValue && (off > boot.AddSeconds(5) || off < boots.LastOrDefault(t => t < boot))) return false;
            if (boot==DateTime.MinValue && !y.ContainsKey("Отключение")) return false;
            if (boot!=DateTime.MinValue && (Date(x)-boot).TotalMinutes>5 && !y.ContainsKey("Отключение")) return false;
            return delta <= (boot != DateTime.MinValue && (Date(x) - boot).TotalMinutes <= 5 ? 90 : 15);
        }
        var candidates = events.Where(r => r.S("Код") is "41" or "6008" && r.S("Описание") is "Некорректное выключение" or "" or "Нет данных" || r.S("Описание") == "BSOD").OrderBy(x => x.S("Код") == "6008").ThenBy(Date).ToList();
        bool Match(Row a, Row b) => a != b && Boot(a) == Boot(b) && Date(a) != DateTime.MinValue && Math.Abs((Date(a) - Date(b)).TotalSeconds) <= 120 &&
          (a.S("Код") == "41" && b.S("Описание") == "BSOD" || b.S("Код") == "41" && a.S("Описание") == "BSOD") &&
          new[] { "BugCheck", "Параметр 1", "Параметр 2", "Параметр 3", "Параметр 4" }.All(k => a.S(k) != NA && b.S(k) != NA && Num(a.S(k)) == Num(b.S(k)));
        var checks = candidates.Where(x=>x.ContainsKey("BugCheck")).ToLookup(x=>(Boot(x),Num(x.S("BugCheck"))));
        var powerByBoot=candidates.Where(x=>x.S("Код")=="41").ToLookup(Boot);
        var offByBoot=candidates.Where(x=>x.S("Код")=="6008").ToLookup(Boot);
        foreach (var a in candidates)
        {
            if (a.ContainsKey("Инцидент")) continue;
            var group = new List<Row> { a };
            var peers = a.ContainsKey("BugCheck") ? checks[(Boot(a),Num(a.S("BugCheck")))].Where(b => Match(a, b)).Take(2).ToList() : [];
            if (peers.Count == 1 && checks[(Boot(a),Num(a.S("BugCheck")))].Count(b => Match(b, peers[0])) == 1)
            {
                group.Add(peers[0]);
            }
            var power = group.FirstOrDefault(x => x.S("Код") == "41");
            if (power != null)
            {
                var close = offByBoot[Boot(power)].Where(x => Near(power, x)).Take(2).ToList();
                if (close.Count == 1 && !close[0].ContainsKey("Инцидент") && powerByBoot[Boot(power)].Where(x=>Near(x,close[0])).Take(2).Count() == 1) group.Add(close[0]);
            }
            string key = Incidents.Identity(power ?? a);
            foreach (var row in group) row["Инцидент"] = key;
            result.Add(new() { ["Инцидент"] = key, ["Дата"] = a.S("Дата"), ["Загрузка"] = Boot(a) == DateTime.MinValue ? NA : Boot(a).ToString("s"), ["Отключение"] = group.FirstOrDefault(x => x.ContainsKey("Отключение"))?.S("Отключение") ?? NA, ["Связь"] = group.Count == 1 ? "Отдельное событие" : group.Any(x => x.S("Код") == "6008") ? "Вероятная • типы событий и границы загрузки" : "Код и параметры совпадают", ["События"] = string.Join(" + ", group.Select(r => r.S("Источник") + " " + r.S("Код"))), ["BugCheck"] = a.S("BugCheck") });
        }
        return result.OrderBy(Date).ToList();
    }
    public static void Prepare(List<Block> data, Dictionary<string, string> map)
    {
        List<Row> Get(string k) => data.Find(x => x.Title == k)?.Rows ?? [];
        Devices.Split(data);
        Get("Устройства").RemoveAll(r => !Problem(r));
        var sys = Get("System"); foreach (var events in new[] { sys, Get("Application") })
        {
            HashSet<string> ids = new();
            events.RemoveAll(x => x.S("Запись") != NA && !ids.Add(x.S("Журнал") + "#" + x.S("Запись")));
        }
        var incidents = Correlate(sys);
        data.Add(new("Инциденты", incidents));
        data.Add(new("Загрузки Windows",sys.Where(x=>x.S("Описание")=="Загрузка системы").ToList()));
        sys.RemoveAll(x => x.S("Описание") == "Загрузка системы");
        var dumpBlock = data.Find(x => x.Title == "BSOD");
        var files = dumpBlock?.Rows.ToArray() ?? [];
        if (dumpBlock?.Error != null) data.Add(new("Доступ к дампам", [], dumpBlock.Error));
        var confirmed = new List<Row>();
        var index=incidents.GroupBy(x=>x.S("Инцидент")).ToDictionary(g=>g.Key,g=>g.First());
        foreach (var g in sys.Where(x => x.ContainsKey("BugCheck") || x.S("Описание") == "BSOD").GroupBy(x => x.S("Инцидент")))
        {
            var item = new Row(); foreach (var pair in g.OrderByDescending(x => x.ContainsKey("BugCheck")).First()) item[pair.Key] = pair.Value;
            item["Дамп"] = "Не подтверждён"; item["Связанные события"] = index.GetValueOrDefault(g.Key)?.S("События") ?? NA;
            confirmed.Add(item);
        }
        foreach (var d in files)
        {
            d["Дата"] = d.S("Изменён");
            bool readable = Num(d.S("BugCheck")) is > 0 and <= uint.MaxValue;
            var near = confirmed.Where(x => Date(x) != DateTime.MinValue && Math.Abs((Date(x) - Date(d)).TotalMinutes) <= 10).ToArray();
            var matches = near.Where(x => !readable || new[] { "BugCheck", "Параметр 1", "Параметр 2", "Параметр 3", "Параметр 4" }.All(k => x.S(k) == NA || d.S(k) == NA || Num(x.S(k)) == Num(d.S(k)))).ToArray();
            if (matches.Length == 1)
            {
                var x = matches[0];
                bool exact = readable && new[] { "BugCheck", "Параметр 1", "Параметр 2", "Параметр 3", "Параметр 4" }.All(k => x.S(k) != NA && d.S(k) != NA && Num(x.S(k)) == Num(d.S(k)));
                x["Уверенность"] = exact ? "Высокая • код и параметры" : "Вероятная • время файла";
                x["Дамп"] = readable ? "Заголовок прочитан" : "Файл есть, заголовок недоступен";
                foreach (var pair in d) if (pair.Key != "Дата" && pair.Value != NA && x.S(pair.Key) == NA) x[pair.Key] = pair.Value;
            }
            else if (readable && matches.Length == 0) { d["Дамп"] = "Заголовок прочитан"; confirmed.Add(d); }
            else data.Add(new("Непривязанный дамп", [d]));
        }
        if (dumpBlock != null) data[data.IndexOf(dumpBlock)] = dumpBlock with { Rows = confirmed, Error = confirmed.Count == 0 ? dumpBlock.Error : null };
        else if (confirmed.Count > 0) data.Add(new("BSOD", confirmed));
        var tpm = data.Find(x => x.Title == "TPM");
        if (tpm != null && tpm.Rows.Count == 0) tpm.Rows.Add(new() { ["Статус"] = TpmStatus(tpm.Error) });
        var disks = Get("Накопители");
        if (!data.Any(x => x.Title == "Накопители") && (Get("NVMe SMART").Count + Get("Ресурс дисков").Count > 0))
            data.Add(new("Накопители", disks));
        var groups = sys.Concat(Get("Application")).GroupBy(x => string.Join("|", new[] { "Источник", "Код", "Файл", "Версия", "Модуль", "Исключение", "Устройство события", "BugCheck", "Статус" }.Select(x.S)));
        foreach (var g in groups) foreach (var row in g) row.Put("Повторений за период", g.Count());

        foreach (var src in Get("Ресурс дисков").Concat(Get("NVMe SMART")))
        {
            if (src.N("Диск") == null) { if (src.Count > 0) disks.Add(src); continue; }
            var d = disks.Find(x => x.S("Диск") == src.S("Диск"));
            if (d == null) { d = new(); disks.Add(d); }
            foreach (var p in src) if (p.Value != NA) d[p.Key] = p.Value;
        }
        foreach (var d in disks)
        {
            d["Источник оценки"] = (d.S("Здоровье") != NA, d.N("Критические флаги") >= 0) switch
            {
                (true, true) => "Windows Storage + NVMe SMART",
                (true, false) => "Windows Storage",
                (false, true) => "NVMe SMART • DeviceIoControl",
                _ => "Нет индивидуальных данных о состоянии"
            };
            var link = Get("Подключения дисков").FirstOrDefault(x => x.S("Диск") == d.S("Диск") && x.N("Диск") != null);
            if (link != null && (d.S("Модель") == NA || d.S("Модель").Trim().Equals(link.S("Модель Windows").Trim(), StringComparison.OrdinalIgnoreCase))) foreach (var p in link) d.TryAdd(p.Key, p.Value);
            var volumes = Get("Тома").Where(x => map.GetValueOrDefault(x.S("Том")) == d.S("Диск")).ToList();
            if (volumes.Count > 0)
            {
                d["Тома"] = string.Join(", ", volumes.Select(v => v.S("Том")));
                d.Put("Свободно на томах ГиБ", volumes.Sum(x => x.N("Свободно ГиБ")));
                d.Put("Занято на томах ГиБ", volumes.Sum(x => x.N("ГиБ") - x.N("Свободно ГиБ")));
            }
            var related = sys.Where(x => DateTime.TryParse(Get("Windows").FirstOrDefault()?.S("Загрузка") ?? "", out var boot) && Date(x) >= boot && x.S("Категория") == "Накопители" && (d.N("Диск") != null && (x.S("Номер диска в событии") == d.S("Диск") || map.GetValueOrDefault(x.S("Устройство события")) == d.S("Диск")) || volumes.Any(v => v.S("Том") != NA && v.S("Том").Equals(x.S("Устройство события"), StringComparison.OrdinalIgnoreCase))));
            foreach (var entry in related) entry["Привязка"] = "Кандидат • диск " + d.S("Диск") + " • " + d.S("Модель") + " • совпадение в текущей загрузке, замена устройства возможна";
            d["Совпадения по номеру или букве (требуют проверки)"] = related.Any() ? string.Join(", ", related.Select(x => x.S("Код") + " " + x.S("Дата"))) : "Нет совпадений";
            d["Остаточный ресурс"] = "Износ не прогнозирует время до отказа";
            if (d.N("Износ %") is >= 0 and <= 100) d.Put("До номинального ресурса %", 100 - d.N("Износ %"));
        }
        int diskIndex = data.FindIndex(x => x.Title == "Накопители" && x.Error != null);
        if (diskIndex >= 0 && disks.Any(d => d.N("Критические флаги") >= 0))
        {
            foreach (var d in disks) d["Ограничение Windows Storage"] = data[diskIndex].Error;
            data[diskIndex] = data[diskIndex] with { Error = null };
        }
        data.RemoveAll(x => x.Title is "Ресурс дисков" or "NVMe SMART");
        if (disks.Any(d => d.N("Критические флаги") != null) && Get("SMART").Count == 0) data.RemoveAll(x => x.Title == "SMART");
        foreach (var cpu in Get("Процессор"))
        {
            bool intel = Regex.IsMatch(cpu.S("Модель"), @"\b14600KF\b", RegexOptions.IgnoreCase);
            cpu["База P-ядер МГц"] = intel ? "3500" : NA; cpu["Turbo МГц (Intel ARK)"] = intel ? "5300" : NA;
            cpu.Put("Пик ядер за замер МГц", Get("Датчики").MaxN("CPU МГц"));
        }
        foreach (var r in data.SelectMany(b => b.Rows)) Translate(r);
    }
    internal static string TpmStatus(string error) => error == null ? "TPM не обнаружен поставщиком Windows" : Regex.IsMatch(error, "AccessDenied|доступ|80041003|80070005", RegexOptions.IgnoreCase) ? "Нет доступа к TPM" : "Состояние TPM неизвестно • " + error;
    public static void Translate(Row r)
    {
        foreach (var (key, v) in r.ToArray())
        {
            string label = key switch
            {
                "Связь IPv4" or "Связь IPv6" => v switch { "0" => "Отключено", "1" => "Нет трафика", "2" => "Локальная подсеть", "3" => "Локальная сеть", "4" => "Интернет", _ => NA },
                "Службы (2 целостность памяти)" => v == NA ? NA : v.Split(", ").Contains("2") ? "Целостность памяти включена" : "Целостность памяти не запущена",
                "Secure Boot" or "Игровой режим" => v switch { "1" => "Включено", "0" => "Выключено", _ => NA },
                "Статус (1 активирована)" => v switch { "1" => "Активировано", NA => NA, _ => "Не активировано" },
                "VBS (2 работает)" => v switch { "2" => "Включено", "1" => "Включено, не запущено", "0" => "Выключено", _ => NA },
                "Связь (1 подключено)" => v switch { "1" => "Подключено", "2" => "Отключено", _ => NA },
                "Состояние (2 подключено)" => v switch { "2" => "Подключено", "0" or "7" => "Отключено", "5" => "Аппаратное отключение", _ => NA },
                "Категория (0 общедоступная, 1 частная, 2 домен)" => v switch { "0" => "Общедоступная", "1" => "Частная", "2" => "Домен", _ => NA },
                "Среда (9 Wi-Fi, 14 Ethernet)" => v switch { "9" or "1" => "Wi-Fi", "14" => "Ethernet", _ => NA },
                "Выход (5 HDMI, 10 DP, 11 eDP)" => v switch { "5" => "HDMI", "10" => "DisplayPort", "11" => "eDP", _ => NA },
                _ => null
            };
            if (label != null) { r.Remove(key); r[key.Split(" (")[0]] = label; r["RAW " + key] = v; }
        }
    }
}
