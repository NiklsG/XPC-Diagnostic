enum Status { Пропущено = -3, НеПоддерживается, Разрешение, Недоступно, Норма, Внимание, Серьёзно }
record Finding(string Id, string Title, Status Level, string Value, string Description, string Causes, string Advice)
{
    public bool Completed => Level >= Status.Норма;
    public string State => Level switch
    {
        Status.Норма => "Проверка пройдена", Status.Внимание => "Предупреждение", Status.Серьёзно => "Критическая проблема",
        Status.Пропущено => "Проверка пропущена", Status.НеПоддерживается => "Не поддерживается",
        Status.Разрешение => "Требуется разрешение пользователя", _ => "Проверка недоступна"
    };
}
static class Rules
{
    public static List<Finding> Analyze(List<Block> data)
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
                    "HEALTH" => "Windows Storage не вернул состояние всех дисков",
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
        var smart = Get("SMART"); var flags = Get("Накопители")?.MaxN("Критические флаги");
        var count = smart?.Count(r => r.S("Прогноз отказа") == "Да");
        double? alerts = flags != null || smart?.Any(r => r.S("Прогноз отказа") != NA) == true ? (count ?? 0) + (Get("Накопители")?.Count(r => r.N("Критические флаги") > 0) ?? 0) : null;
        Check("SMART", "Предупреждения SMART", alerts, alerts > 0, "Только устройства с ответом SMART или NVMe", "Деградация носителя", "Проверить копии и сверить флаги с утилитой производителя", true);
        var disks = Get("Накопители"); var bad = disks?.Count(r => r.S("Здоровье") is "Плохо" or "Внимание");
        Check("HEALTH", "Предупреждения дисков", bad > 0 || disks?.Count > 0 && disks.All(r => r.S("Здоровье") != NA) ? bad : null, bad > 0, "Статус Windows Storage", "Состояние носителя", "Проверить SMART и резервную копию", disks?.Any(r => r.S("Здоровье") == "Плохо") == true);
        var files = Get("Подкачка")?.Count;
        Check("PAGE", "Активных файлов подкачки", files, files == 0, "По Win32_PageFileUsage", "Настройка виртуальной памяти", "Сверить с лимитом выделения памяти");
        foreach (var type in new[] { "WHEA", "BSOD", "Видеодрайвер", "Сбой игры", "Дисковая подсистема" })
        {
            var events = Get(type == "Сбой игры" ? "Application" : "System")?.Where(r => r.S("Описание") == type).ToList();
            var n = events?.Sum(r => r.N("Количество"));
            if (events != null && type == "Сбой игры" && Get(Insights.Timeline) is { } timeline) n = timeline.Count(r => r.S("Событие") == "Сбой игры");
            if (type == "BSOD" && Get("BSOD")?.Count > 0) n = Get("BSOD").Count(r => r.S("Описание") == "BSOD" || r.S("BugCheck") != NA);
            var records = type == "BSOD" && Get("BSOD")?.Count > 0 ? Get("BSOD") : events;
            if (type == "Сбой игры" && events != null && Get(Insights.Timeline) is { } games) records = games.Where(x => x.S("Событие") == type).ToList();
            if(Get(Insights.Timeline) is { } reviewed && (events!=null || n>0))
            {
                records=reviewed.Where(x=>x.S("Событие")==type).ToList();
                n=records.Count;
            }
            var recentRows = records?.Where(r => r.S("Период") == "Недавний инцидент" && r.S("Актуальность")!=Incidents.Past).ToList() ?? [];
            var recent = recentRows.Count;
            bool repeat = recent > 1 && (Get(Insights.Timeline)==null || recentRows.Any(x=>x.S("Актуальность")==Incidents.Possible)) && (type == "BSOD" || recentRows.GroupBy(r => (r.S("Источник"),r.S("Код"),r.S("Устройство события"),r.S("Приложение"))).Any(g => g.Count() > 1));
            Check("LOG-" + type, "Журнал • " + type, n, repeat, n > 0 ? $"За весь период: {n}. Недавних записей: {recent}. " + (repeat ? "Повторяющиеся инциденты. " : "") + "Текущая неисправность журналом не подтверждена." : "События за выбранный период", events?.FirstOrDefault()?.S("Возможные причины") ?? "См. журнал", events?.FirstOrDefault()?.S("Проверить") ?? "Сопоставить время с симптомами", false);
        }
        var devices = Get("Устройства")?.Where(Analysis.Problem).ToList();
        Check("PNP", "Другие ошибки устройств", devices?.Count(x => x.S("Код") != "28"), devices?.Any(x => x.S("Код") != "28") == true, "Общее число устройств с ошибками. Код 28 учитывается отдельно", "Устройство отключено или ошибка запуска", "Проверить код в диспетчере устройств");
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
