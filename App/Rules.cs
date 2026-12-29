enum Status { История = -5, Информация = -4, Пропущено = -3, НеПоддерживается, Разрешение, Недоступно, Норма, Внимание, Серьёзно }
record Finding(string Id, string Title, Status Level, string Value, string Description, string Causes, string Advice)
{
    public bool Completed => Level >= Status.Норма || Level is Status.История or Status.Информация;
    public string State => Level switch
    {
        Status.История => "Исторические события", Status.Информация => "Информация",
        Status.Норма => "Норма", Status.Внимание => "Предупреждение", Status.Серьёзно => "Критическая проблема",
        Status.Пропущено => "Проверка пропущена", Status.НеПоддерживается => "Не поддерживается",
        Status.Разрешение => "Требуется разрешение пользователя", _ => "Проверка недоступна"
    };
}
static class Rules
{
    public static List<Finding> Analyze(List<Block> data, int days = 0)
    {
        List<Finding> result = [];
        List<Row> Get(string key) => data.Find(b => b.Title == key && b.Error == null)?.Rows;
        void Check(string id, string name, double? value, bool flag, string description, string cause, string advice, bool severe = false)
        {
            Status absent = Status.Недоступно;
            if (value == null)
            {
                string block = id switch {
                    "NET" => "Проверка сети", "PAGE" => "Подкачка", "DIMM" or "MIX" => "Память", "SPACE" => "Тома",
                    "HEALTH" => "Накопители", "PNP" or "DRV" => "Устройства", "PROC" => "RAM • топ 10", "RAM" => "Windows",
                    "LOG-Сбой игры" => "Application", _ when id.StartsWith("LOG-") => "System",
                    _ when id.StartsWith("TEMP-") => "Датчики", _ => id };
                var source = data.Find(b => b.Title == block);
                var net = source?.Rows.FirstOrDefault();
                string reason = source?.Error ?? id switch {
                    "NET" when net?.S("Статус") == "Проверка отключена" => "Нет согласия на активную проверку сети",
                    "NET" => net?.S("Маршрут") == "Нет маршрута IPv4" ? "Нет маршрута IPv4" : net?.S("Статус") ?? "Нет результата ICMP",
                    "SMART" => "Нет ответа SMART или критических флагов NVMe",
                    "HEALTH" => "Нет данных о состоянии из Windows Storage, SMART или NVMe",
                    "SPACE" => "Не определено свободное место системного тома",
                    "MIX" => "Нет артикула одного или нескольких модулей",
                    "DIMM" => "SMBIOS не вернул список слотов",
                    "PROC" => "Нет данных о размере ОЗУ или рабочих наборах процессов",
                    _ when id.StartsWith("TEMP-") => Get("Нет показаний")?.Find(x => x.S("Датчик") == name)?.S("Причина") ?? "Недостаточно замеров для оценки устойчивой температуры",
                    _ => "Источник не вернул необходимые данные • " + block };
                absent = id == "NET" && net?.S("Статус") == "Проверка отключена" ? Status.Пропущено :
                    Quality.StatusOf(reason) switch { Quality.Denied => Status.Разрешение, Quality.Unsupported => Status.НеПоддерживается, _ => Status.Недоступно };
                description = reason;
            }
            result.Add(new(id, name, value == null ? absent : !flag ? Status.Норма : severe ? Status.Серьёзно : Status.Внимание, Val(value), description, cause, advice));
        }
        var sensors = Get("Датчики") ?? [];
        foreach (var device in new[] { "CPU", "GPU", "Диск" })
        {
            var key = device + " °C"; var peak = sensors.MaxN(key);
            var model = Get(device == "CPU" ? "Процессор" : "Видеокарта")?.FirstOrDefault()?.S("Модель") ?? NA;
            int limit = device switch { "CPU" => model.Contains("7800X3D") ? 89 : model.Contains("Ryzen") ? 95 : 98, "GPU" => 85, _ => 70 };
            int run = 0, longest = 0;
            foreach (var row in sensors)
            {
                var threshold = limit - (device != "Диск" && row.N(device + " %") < 25 ? 10 : 0);
                run = row.N(key) >= threshold ? run + 1 : 0; longest = Math.Max(run, longest);
            }
            Check("TEMP-" + device, key, sensors.Count(r => r.N(key) > 0) >= 5 && (longest >= 5 || peak < limit) ? peak : null, longest >= 5,
             $"Пик за замер. Ориентир {limit} °C, при малой нагрузке ЦП/ГП на 10 °C ниже. Подряд выше порога: {longest}",
             "Нагрузка, вентиляция или кривая вентиляторов", "Сверить предел конкретной модели и повторить длительный замер под нагрузкой");
        }
        var ram = Get("Память")?.Where(r => r.ContainsKey("Слот")).ToList(); var used = Get("Датчики")?.MaxN("RAM %") ?? Get("Windows")?.MaxN("Занято %");
        Check("RAM", "Занято RAM, %", used, used >= 90 && (sensors.Count(x => x.N("RAM %") != null) < 2 || Insights.Pressure(sensors).N("Подряд при ≥90 % и <1 ГиБ") >= 7), "Порог 90 %", "Нагрузка приложений или системы", "Сравнить рабочие наборы процессов", used >= 97 && Insights.Pressure(sensors).N("Подряд при ≥90 % и <1 ГиБ") >= 7 && Insights.Pressure(sensors).N("Пик commit %") >= 95);
        var total = Get("Windows")?.MaxN("Всего ГиБ"); var top = Get("RAM • топ 10")?.MaxN("МиБ");
        Check("PROC", "Крупный процесс, МиБ", total > 0 ? top : null, top > total * 512, "Один процесс занимает более половины RAM", "Игра или фоновая задача", "Проверить назначение процесса и динамику памяти");
        Check("DIMM", "Модулей RAM", ram?.Count > 0 ? ram.Count : null, false, "Число модулей не определяет режим каналов", "Конфигурация сборки", "Сверить с заказом и схемой слотов");
        var variants = ram?.Where(r => r.S("Артикул") != NA).Select(r => r.S("Артикул")).Distinct().Count();
        Check("MIX", "Разных артикулов", ram?.Count > 0 && ram.All(r => r.S("Артикул") != NA) ? variants : null, variants > 1, "Разные модули могут быть совместимы", "Расширение памяти", "Проверить стабильность и спецификации комплектов");
        var space = Get("Тома")?.Find(r => r.S("Системный") == "Да")?.N("Свободно %");
        Check("SPACE", "Свободно на системном томе, %", space, space < 10, "Порог 10 %", "Рост данных", "Оценить занятое место", space < 3);
        var smart = Get("SMART")?.Where(x => x.S("Прогноз отказа") is "Да" or "Нет").ToList() ?? [];
        var disks = Get("Накопители") ?? [];
        var nvme = disks.Where(r => r.N("Критические флаги") >= 0).ToList();
        var storage = disks.Where(r => r.S("Здоровье") is "Плохо" or "Внимание" or "Норма").ToList();
        List<string> sources = [];
        if (smart.Count > 0) sources.Add($"MSStorageDriver_FailurePredictStatus ({smart.Count} ответов без привязки к диску)");
        if (nvme.Count > 0) sources.Add($"NVMe SMART ({nvme.Count})");
        double? alerts = sources.Count == 0 ? null : smart.Count(r => r.S("Прогноз отказа") == "Да") + nvme.Count(r => r.N("Критические флаги") > 0);
        Check("SMART", "Предупреждения SMART", alerts, alerts > 0, string.Join(" • ", sources), "Деградация носителя", "Проверить копии и сверить флаги с утилитой производителя", true);
        var bad = storage.Count(r => r.S("Здоровье") != "Норма");
        int gaps = disks.Except(storage).Except(nvme).Count();
        if (storage.Count > 0) sources.Add($"Windows Storage ({storage.Count})");
        Check("HEALTH", "Состояние накопителей", sources.Count > 0 ? bad : null, bad > 0,
            string.Join(" • ", sources) + (storage.Count == 0 ? "" : ". Замечания Windows Storage: " + Val(bad)) +
            $". Без индивидуальной оценки: {gaps}. Флаги и прогноз отказа учтены в SMART.",
            "Состояние носителя", "Проверить SMART и резервную копию", storage.Any(r => r.S("Здоровье") == "Плохо"));
        if (bad == 0 && sources.Count > 0 && (gaps > 0 || storage.Count == 0))
            result[^1] = result[^1] with { Level = Status.Информация, Value = "См. SMART" };
        var files = Get("Подкачка")?.Count;
        Check("PAGE", "Активных файлов подкачки", files, files == 0, "По Win32_PageFileUsage", "Настройка виртуальной памяти", "Сверить с лимитом выделения памяти");
        foreach (var type in new[] { "WHEA", "BSOD", "Видеодрайвер", "Сбой игры", "Дисковая подсистема", "Некорректное выключение" })
        {
            var events = Get(type == "Сбой игры" ? "Application" : "System")?.Where(r => r.S("Описание") == type).ToList();
            var n = events?.Sum(r => r.N("Количество") ?? 1);
            if (events != null && type == "Сбой игры" && Get(Insights.Timeline) is { } timeline) n = timeline.Count(r => r.S("Событие") == "Сбой игры");
            if (type == "BSOD" && Get("BSOD")?.Count > 0) n = Get("BSOD").Count(r => r.S("Описание") == "BSOD" || r.S("BugCheck") != NA);
            var records = type == "BSOD" && Get("BSOD")?.Count > 0 ? Get("BSOD") : events;
            if (type == "Сбой игры" && events != null && Get(Insights.Timeline) is { } games) records = games.Where(x => x.S("Событие") == type).ToList();
            if(Get(Insights.Timeline) is { } reviewed && (events!=null || n>0))
            {
                records=reviewed.Where(x=>x.S("Событие")==type || type=="Некорректное выключение" && x.S(type)=="Да").ToList();
                n=records.Count;
            }
            var recentRows = records?.Where(r => r.S("Период") == "Недавний инцидент" && r.S("Актуальность")!=Incidents.Past).ToList() ?? [];
            var recent = recentRows.Count;
            bool repeat = recent > 1 && (Get(Insights.Timeline) != null
                ? recentRows.Where(x=>x.S("Актуальность")==Incidents.Possible && x.S("Событие")==type).GroupBy(Incidents.Signature).Any(g=>g.Count()>1)
                : recentRows.GroupBy(r => (r.S("Источник"),r.S("Код"),r.S("Устройство события"),r.S("Приложение"))).Any(g => g.Count() > 1));
            var latest = records?.Select(r => DateTime.TryParse(r.S("Дата"), out var t) ? (DateTime?)t : null).Max();
            string period = days > 0 ? $"Последние {days} дн." : "Вся доступная история";
            Check("LOG-" + type, "Журнал • " + type, n, repeat, $"{period} • инцидентов: {n}. " + (n > 0 ? $"Последнее событие: {latest?.ToString("g") ?? NA}. Недавних: {recent}. " + (repeat ? "Повторяющиеся инциденты. " : "") + "Текущая неисправность журналом не подтверждена." : "Событий не обнаружено."), events?.FirstOrDefault()?.S("Возможные причины") ?? "См. журнал", events?.FirstOrDefault()?.S("Проверить") ?? "Сопоставить время с симптомами", false);
            if (n > 0 && !repeat) result[^1] = result[^1] with { Level = Status.История };
        }
        var devices = Get("Устройства")?.Where(Analysis.Problem).ToList();
        Check("PNP", "Другие ошибки устройств", devices?.Count(x => x.S("Код") != "28"), devices?.Any(x => x.S("Код") != "28") == true, "Общее число устройств с ошибками. Код 28 учитывается отдельно", "Ошибка запуска или работы устройства", "Проверить код в диспетчере устройств");
        var missing = devices?.Count(r => r.S("Код") == "28");
        Check("DRV", "Нет драйвера", missing, missing > 0, "Код 28", "Драйвер не установлен", "Сверить Hardware ID с сайтом производителя");
        var loss = Get("Проверка сети")?.MaxN("Потери %");
        Check("NET", "Потери ICMP, %", loss, loss > 0, "Короткая серия запросов", "Фильтрация ICMP или нестабильная связь", "Повторить по кабелю и сравнить со шлюзом");
        foreach (var a in Get(RamReport.Prefix + RamReport.Alerts) ?? [])
        {
            if (a.S("Параметр") == "Сведения" || a.S("Источник") is "GlobalMemoryStatusEx" or "WHEA-Logger" or "BugCheck") continue;
            result.Add(new("MEM-" + result.Count, "Оперативная память", a.S("Параметр") == "Ошибка" ? Status.Серьёзно : Status.Внимание, a.S("Значение"), a.S("Источник"), "Проверьте конфигурацию и нагрузку", "Откройте раздел «Оперативная память»"));
        }
        return result.OrderByDescending(x => x.Level).ToList();
    }
}
