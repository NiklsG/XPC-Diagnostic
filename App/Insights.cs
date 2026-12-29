static class Insights
{
    public const string Timeline = "Хронология", Advice = "Рекомендации", Memory = "Нагрузка на память";
    public static Row Pressure(List<Row> samples)
    {
        int low = 0, longest = 0; double? peak = samples.MaxN("RAM %");
        foreach (var x in samples) { low = x.N("RAM %") >= 90 && x.N("Доступно ГиБ") is >= 0 and < 1 ? low + 1 : 0; longest = Math.Max(longest, low); }
        var commit = samples.Where(x => x.N("Лимит ГиБ") > 0 && x.N("Выделено ГиБ") >= 0).Select(x => 100 * x.N("Выделено ГиБ") / x.N("Лимит ГиБ")).Max();
        var r = new Row { ["Оценка"] = peak == null ? NA : longest >= 7 ? "Устойчивый дефицит за интервал" : peak >= 90 ? "Высокая загрузка без подтверждения устойчивого дефицита" : "Дефицит за интервал не выявлен", ["Источник"] = "GlobalMemoryStatusEx / GetPerformanceInfo / EnumPageFiles", ["Время"] = samples.LastOrDefault()?.S("Время") ?? NA };
        r.Put("Пик ОЗУ %", peak); r.Put("Подряд при ≥90 % и <1 ГиБ", longest); r.Put("Доступно минимум ГиБ", samples.Select(x => x.N("Доступно ГиБ")).Min());
        r.Put("Пик commit %", commit); r.Put("Кэш ГиБ", samples.LastOrDefault()?.N("Кэш ГиБ")); r.Put("Подкачка МиБ", samples.MaxN("Подкачка МиБ"));
        if (samples.Count >= 2) r.Put("Изменение commit ГиБ", samples.Last().N("Выделено ГиБ") - samples.First().N("Выделено ГиБ"));
        return r;
    }
    public static List<Row> Events(IEnumerable<Row> source) => Incidents.Group(source,[],[]);
    public static List<Row> Recommend(List<Finding> checks, Row pressure, List<Row> alerts)
    {
        List<Row> rows = [];
        void Add(string priority, string title, string facts, string why, string impact, string action, string confidence) => rows.Add(new() { ["Приоритет"] = priority, ["Обнаружено"] = title, ["Основание"] = facts, ["Почему важно"] = why, ["Последствия"] = impact, ["Действия"] = action, ["Уверенность"] = confidence });
        foreach (var f in checks.Where(f => f.Level >= Status.Внимание))
        {
            if (f.Id is "PROC" or "PAGE" or "LOG-WHEA" || f.Id.StartsWith("MEM-")) continue;
            if (f.Id == "RAM")
            {
                if (pressure.N("Подряд при ≥90 % и <1 ГиБ") >= 7)
                {
                    var severe = pressure.N("Пик commit %") >= 95;
                    Add(severe ? "Критическая проблема" : "Требуется внимание", "Устойчиво мало свободной памяти", pressure.S("Подряд при ≥90 % и <1 ГиБ") + " замеров подряд, минимум " + pressure.S("Доступно минимум ГиБ") + " ГиБ", "Мало места для новых данных", "Задержки и отказы выделения памяти", "Проверьте рейтинг приложений. Повторите замер при обычной работе. При повторении дефицита после закрытия лишних программ рассмотрите расширение ОЗУ.", "Высокая для интервала, причина не установлена");
                }
                else Add("Информационное сообщение", "Пик загрузки памяти", f.Value + " %", "Одиночный пик не доказывает нехватку", "Возможна временная задержка", "Повторите измерение в рабочем сценарии.", "Ограниченная");
                continue;
            }
            string impact = f.Id switch { "SPACE" => "Может не хватить места для обновлений", "HEALTH" or "SMART" => "Риск потери данных", "DRV" or "PNP" => "Часть функций устройства недоступна", "NET" => "Перерывы связи", _ when f.Id.StartsWith("TEMP") => "Возможно снижение частот", _ => "Возможны повторные сбои" };
            Add(f.Level == Status.Серьёзно ? "Критическая проблема" : "Требуется внимание", f.Title, f.Value + " • " + f.Description, f.Causes, impact, f.Advice, "Состояние зафиксировано, причина требует проверки");
        }
        foreach (var f in checks.Where(f => f.Level == Status.История))
            Add("Исторические события", f.Title, f.Description, "Записи журнала", "Текущий сбой не подтверждён", "При повторении: " + f.Advice, "По журналу");
        foreach (var a in alerts.Where(x => x.S("Источник") is "CPU-Z" or "GetPerformanceInfo" or "HWiNFO" && (x.S("Параметр") != "Сведения" || x.S("Значение").StartsWith("Одноканальный"))))
        {
            var single = a.S("Источник") == "CPU-Z";
            Add(single ? "Рекомендуемая оптимизация" : "Требуется внимание", single ? "Одноканальный режим" : a.S("Значение"), a.S("Источник"), single ? "Ограничена пропускная способность" : "Проверьте запас памяти и журнал", "Возможны задержки или ошибки", single ? a.S("Значение") : "Сопоставьте с нагрузкой и повторите проверку памяти.", "По данным источника");
        }
        if (pressure.N("Пик ОЗУ %") >= 90 && pressure.N("Подряд при ≥90 % и <1 ГиБ")<7 && checks.Any(c => c.Id == "RAM" && c.Level == Status.Норма)) Add("Информационное сообщение", "Высокий пик ОЗУ", pressure.S("Пик ОЗУ %") + " %", "Нет устойчивого дефицита за интервал", "Возможна временная нагрузка", "Проверьте доступную память во время работы.", "Ограниченная");
        return rows.OrderBy(x => Array.IndexOf(new[] { "Критическая проблема", "Требуется внимание", "Рекомендуемая оптимизация", "Информационное сообщение", "Исторические события" }, x.S("Приоритет"))).ToList();
    }
    public static List<Finding> Build(List<Block> data, Snapshot snap,string folder=null,CancellationToken token=default,int days=0)
    {
        List<Row> Get(string key) => data.Find(b => b.Title == key)?.Rows ?? [];
        var samples = Get("Датчики"); var pressure = Pressure(samples);
        var app = Get(Applications.Title).FirstOrDefault();
        if (app != null) pressure["Лидер Private WS"] = app.S("Приложение") + " • " + app.S("Private WS МиБ") + " МиБ";
        foreach (var p in Get("Страницы памяти").FirstOrDefault() ?? new Row()) pressure[p.Key] = p.Value;
        data.Add(new(Memory, [pressure]));
        data.Add(new("Вентиляторы", Quality.Fans(samples, snap)));
        EventReview.Apply(data, DateTime.Now);
        var timeline=Incidents.Group(Get("System").Concat(Get("Application")),Get("BSOD"),Get("Инциденты"));
        data.Add(new(Timeline,timeline));
        Incidents.Enrich(data,timeline,DateTime.Now,folder,token);
        var gpu = Get("Реестр устройств").Where(r => r.ContainsKey("Источник PCIe")).Select(d =>
        {
            Row row = new() { ["Адаптер"] = d.S("Устройство"), ["Режим"] = "Скорость PCIe может снижаться в простое" };
            foreach (var p in d.Where(p => p.Key.Contains("PCIe"))) row[p.Key] = p.Value; return row;
        }).ToList();
        foreach (var channel in snap.Sensors.Where(c => c.HardwareType.StartsWith("Gpu") && c.SensorType is "Temperature" or "Voltage" or "Clock" or "Power" or "Fan" or "Control"))
        {
            gpu.Add(new() { ["Адаптер"] = channel.Model, ["Канал"] = channel.Name, ["Тип"] = channel.SensorType, ["Значение"] = Val(channel.Value), ["Статус"] = channel.QualityStatus, ["Источник"] = channel.Source, ["Время"] = channel.Measured.ToString("s") });
        }
        data.Add(new("Датчики GPU", gpu));
        var checks = Rules.Analyze(data, days);
        data.Add(new("Текущая диагностика",checks.Where(f=>f.Level>=Status.Внимание && !f.Id.StartsWith("LOG-")).Select(f=>new Row {
            ["Показатель"]=f.Title,["Значение"]=f.Value,["Актуальность"]=f.Id is "PNP" or "DRV" || f.Level==Status.Серьёзно && f.Id is "HEALTH" or "SMART" ? Incidents.Active:"Предупреждение",
            ["Основание"]=f.Description,["Уверенность"]="Высокая для измерения • причина требует проверки",["Действия"]=f.Advice }).ToList()));
        var tips = Recommend(checks, pressure, Get(RamReport.Prefix + RamReport.Alerts));
        if (Get(RamReport.Prefix + RamReport.Profiles).Any(r => Regex.IsMatch(r.S("Профиль"), "^(XMP|EXPO)") && r.S("Режим") == "Паспортный" && r.S("Сравнение").StartsWith("Отличается")))
            tips.Add(new() { ["Приоритет"] = "Информационное сообщение", ["Обнаружено"] = "Рабочие параметры отличаются от доступного профиля", ["Основание"] = "Сравнение со SPD", ["Почему важно"] = "Частота могла быть снижена намеренно", ["Последствия"] = "Возможен компромисс между скоростью и стабильностью", ["Действия"] = "Сверьте требования сборки. Если система стабильна, менять настройки необязательно.", ["Уверенность"] = "Выбор профиля BIOS неизвестен" });
        data.Add(new(Advice, tips));
        foreach (var d in Get("Накопители").Where(r => r.N("Ошибки носителя") > 0)) tips.Insert(0, new() { ["Приоритет"] = "Требуется внимание", ["Обнаружено"] = "Ошибки носителя • диск " + d.S("Диск"), ["Основание"] = "NVMe • " + d.S("Ошибки носителя"), ["Почему важно"] = "Счётчик ошибок целостности ненулевой", ["Последствия"] = "Возможна потеря данных", ["Действия"] = "Проверьте резервную копию и динамику SMART", ["Уверенность"] = "Высокая для счётчика" });
        return checks;
    }
}
