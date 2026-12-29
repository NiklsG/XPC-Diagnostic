static class RamReport
{
    internal static string SingleChannel(int count) => "Одноканальный режим. " + (count switch
    {
        1 => "Установлен один модуль. Для двух каналов нужен совместимый второй модуль или комплект из двух модулей.",
        > 1 => "Проверьте расположение модулей по руководству материнской платы.",
        _ => "Количество модулей неизвестно. Уточните конфигурацию памяти."
    });
    public const string Prefix = "ОЗУ • ", General = "Общая информация", Modules = "Установленные модули", Timings = "Текущие тайминги", Profiles = "Профили JEDEC/XMP/EXPO", Controller = "Контроллер памяти", Monitor = "Мониторинг", Alerts = "Диагностические предупреждения";
    static readonly string[] Times = "tCL tRCD tRCDRD tRCDWR tRP tRAS CR tRC tRFC tRFC2 tRFC4 tREFI tRRD_S tRRD_L tFAW tWR tWTR_S tWTR_L tRTP tCWL".Split();
    const string Ready = "Данные получены";
    static Row Field(string k, string value, string unit, string source, string time, string state = null)
    {
        if (value is "" or NA) value = null;
        var quality = Quality.StatusOf(state ?? (value == null ? NA : Ready));
        if (value != null && Regex.IsMatch(source, "пересчёт|отношение|разность|округлено")) quality = Quality.Calculated;
        return new() { ["Качество"] = quality, ["Параметр"] = k, ["Значение"] = value, ["Единица"] = unit, ["Источник"] = source, ["Время"] = time, ["Статус"] = state ?? (value == null ? NA : Ready) };
    }
    public static List<Row> Live(Row r)
    {
        List<Row> list = [];
        foreach (var k in new[] { "RAM ГБ", "Доступно ГиБ", "RAM %", "Выделено ГиБ", "Лимит ГиБ", "Резерв commit МиБ", "Подкачка МиБ", "DRAM В" }.Concat(r.Keys.Where(x => x.StartsWith("DIMM ") || x.StartsWith("ECC (") || r.S("Источник • " + x) == "HWiNFO")).Distinct())
        {
            string from = k switch { "RAM ГБ" or "RAM %" or "Доступно ГиБ" => "GlobalMemoryStatusEx", "Подкачка МиБ" => "EnumPageFiles", "Выделено ГиБ" or "Лимит ГиБ" or "Резерв commit МиБ" => "GetPerformanceInfo", _ => r.S("Источник • " + k) };
            string label = k switch { "RAM ГБ" => "Используется", "RAM %" => "Загрузка", "Резерв commit МиБ" => "До лимита выделения", _ => k[..k.LastIndexOf(' ')] };
            if (k == "DRAM В" && from == NA) from = "HWiNFO / LibreHardwareMonitor";
            var status = r.GetValueOrDefault("Статус • " + k) ?? (from == "GetPerformanceInfo" ? r.GetValueOrDefault("Статус commit") : from == "EnumPageFiles" ? r.GetValueOrDefault("Статус подкачки") : null);
            list.Add(Field(label, r.GetValueOrDefault(k), k == "RAM ГБ" ? "ГиБ" : k.Split().Last(), from, r.GetValueOrDefault("Замер • " + k) ?? r.S("Время"), status));
        }
        return list;
    }
    public static string Match(Row cur, Row p)
    {
        if (cur.N("MCLK") is not double clock || p.N("МГц") is not double freq || freq <= 0 || clock <= 0) return NA;
        if (Math.Abs(clock - freq) > freq * .01) return "Отличается частота";
        foreach (string t in new[] { "tCL", "tRCD", "tRP", "tRAS", "tRC" })
        {
            if (t == "tRC" && p.N(t) == null) continue;
            if (cur.N(t) == null || p.N(t) == null) return NA;
            if (cur.N(t) != p.N(t)) return "Отличается " + t;
        }
        if (p.S("CR") != NA && cur.S("Command Rate") != NA && p.S("CR") != cur.S("Command Rate")) return "Отличается CR";
        return "Совпадают частота и основные тайминги";
    }
    public static void Build(List<Block> data, RamProbeResult z)
    {
        List<Row> Get(string title) => data.Find(b => b.Title == title)?.Rows ?? [];
        var modules = Get("Память").Where(r => r.ContainsKey("Слот")).ToList();
        var frames = Get("Датчики"); var live = frames.LastOrDefault() ?? new();
        var stamp = z.Time.ToString("O"); var now = DateTime.Now.ToString("O");
        var cur = z.Current;
        Row compared = new(); foreach (var p in cur) compared[p.Key] = p.Value;
        if (live.N("MCLK МГц") > 0 && cur.N("MCLK") == null)
        {
            compared.Clear(); compared["MCLK"] = live.S("MCLK МГц");
            foreach (var timing in Times) if (live.N(timing + " тактов") > 0) compared[timing] = live.S(timing + " тактов");
        }
        var modSource = modules.FirstOrDefault()?.GetValueOrDefault("Источник") ?? "Win32_PhysicalMemory";
        var arraySource = Get("Слоты").FirstOrDefault()?.GetValueOrDefault("Источник") ?? "Win32_PhysicalMemoryArray";
        List<Row> Group(string name) { List<Row> rows = []; data.Add(new(Prefix + name, rows)); return rows; }
        var overview = Group(General); var details = Group(Modules); var times = Group(Timings); var profiles = Group(Profiles); var control = Group(Controller); var metrics = Group(Monitor); var alerts = Group(Alerts);
        void Note(string level, string text, string from) => alerts.Add(Field(level, text, "—", from, now));
        var total = RamLive.Installed();
        var slots = Get("Слоты").Where(x => x.N("Всего слотов") > 0).ToArray();
        double? count = slots.Length > 0 ? slots.Sum(x => x.N("Всего слотов")) : null;
        overview.Add(Field("Установлено", Val(total), "ГиБ", "GetPhysicallyInstalledSystemMemory", now));
        overview.Add(Field("Модулей / занято", modules.Count > 0 ? Val(modules.Count) : null, "шт.", modSource, now));
        foreach (var array in slots) overview.Add(Field("Коррекция ошибок", array.S("Код коррекции") switch { "3" => "Нет", "4" => "Чётность", "5" => "Single-bit ECC", "6" => "Multi-bit ECC", "7" => "CRC", _ => null }, "—", arraySource, now));
        overview.Add(Field("Слотов", Val(count), "шт.", arraySource, now));
        overview.Add(Field("Свободно", modules.Count > 0 && count >= modules.Count ? Val(count - modules.Count) : null, "шт.", "SMBIOS • разность", now));
        var visible = live.N("Всего RAM ГБ");
        overview.Add(Field("Вне доступной ОС памяти", total >= visible ? Val(Math.Round((total.Value - visible.Value), 2)) : null, "ГиБ", "Установлено − видимо Windows, округлено", now));
        overview.Add(Field("CPU-Z", z.State, "—", "CPUID", stamp, z.State));
        overview.Add(Field("HWiNFO", live.GetValueOrDefault("Статус HWiNFO"), "—", "Shared Memory v2", live.S("Время"), live.S("Статус HWiNFO")));
        if (modules.Count == 0) details.Add(Field("Модули", null, "—", "WMI / SMBIOS", now, data.Find(b => b.Title == "Память")?.Error ?? NA));
        foreach (var r in modules)
        {
            foreach (var k in new[] { "Производитель", "Артикул", "Тип", "ГиБ", "Ранг", "SMBIOS MT/s", "Настроено MT/s", "мВ", "Ширина данных", "Полная ширина", "Банк" })
            {
                string unit = k switch { "ГиБ" => "ГиБ", "мВ" => "мВ", _ when k.EndsWith("MT/s") => "MT/s", _ when k.Contains("ширина", StringComparison.OrdinalIgnoreCase) => "бит", _ => "—" };
                var v = r.GetValueOrDefault(k);
                if (k == "Ранг") v = v switch { "1" => "Single Rank", "2" => "Dual Rank", "0" => null, _ => v };
                details.Add(Field(r.S("Слот") + " • " + (k == "SMBIOS MT/s" ? "Номинал по SMBIOS" : k == "Настроено MT/s" ? "Настроено по SMBIOS" : k == "мВ" ? "Настроено" : k == "Артикул" ? "Part Number" : k), v, unit, r.GetValueOrDefault("Источник") ?? "Win32_PhysicalMemory / SMBIOS", data.Find(b => b.Title == "Память").CollectedAt.ToString("O")));
            }
            details.Add(Field(r.S("Слот") + " • Серийный номер", null, "—", "SMBIOS", now, r.Serial == null ? NA : "Только в приложении"));
        }
        foreach (var mod in modules)
        {
            var locator = mod.S("Слот");
            var channel = Regex.Match(locator, @"(?i)Channel[ _-]*([A-Z0-9]+)[ _-]+DIMM[ _-]*(\d+)");
            if (channel.Success) details.Add(Field("Физическое расположение • " + locator, "Канал " + channel.Groups[1].Value + " • DIMM " + channel.Groups[2].Value, "—", "SMBIOS • обозначение прошивки", now));
            var part = mod.S("Артикул");
            if (part == NA || modules.Count(x => x.S("Артикул") == part) != 1) continue;
            var matching = z.Modules.Where(x => x.Key.EndsWith(" • Part number") && x.Value == part).ToArray();
            if (matching.Length != 1) continue;
            var dimm = matching[0].Key.Split(" • ")[0];
            details.Add(Field(locator + " • сопоставление", dimm, "—", "Совпадение уникального Part Number", stamp, Quality.Estimated));
            if (z.Modules.N(dimm + " • Rank SPD") is double ranks && mod.N("Ранг") > 0 && mod.N("Ранг") != ranks) Note("Сведения", "Ранг SPD и SMBIOS расходится для " + locator, "SPD / SMBIOS");
        }
        foreach (var p in z.Modules)
        {
            var label = p.Key.Replace("SDRAM Manufacturer (ID)", "Производитель чипов").Replace("DRAM Manufacturer (ID)", "Производитель чипов").Replace("Max bandwidth", "Максимальная скорость").Replace("Module format", "Формат").Replace("Module Manufacturer(ID)", "Производитель").Replace("Memory type", "Тип");
            details.Add(Field(label, p.Value, "—", "CPU-Z • SPD", stamp));
        }
        foreach (var t in Times.Select(x => x == "CR" ? "Command Rate" : x).Concat(cur.Keys.Where(k => k.StartsWith("t"))).Distinct())
        {
            var key = t + " тактов";
            bool sensor = live.N(key) > 0;
            times.Add(Field(t, sensor ? live.S(key) : cur.GetValueOrDefault(t), t == "Command Rate" ? "—" : "такты", sensor ? "HWiNFO" : "CPU-Z • Chipset", sensor ? live.S("Замер • " + key) : stamp, !sensor && z.Invalid.Contains(t) ? "Недостоверное значение" : !sensor && !cur.ContainsKey(t) && z.State != Ready ? z.State : null));
        }
        foreach (var t in live.Keys.Where(k => k.EndsWith(" тактов") && !k.Contains(" • ") && !times.Any(r => r.S("Параметр") + " тактов" == k))) times.Add(Field(t[..^7], live.S(t), "такты", "HWiNFO", live.S("Замер • " + t)));
        foreach (var p in z.Profiles)
        {
            p["Сравнение"] = Match(compared, p);
            p["Рабочий источник"] = cur.N("MCLK") != null ? "CPU-Z" : compared.N("MCLK") != null ? "HWiNFO" : NA;
            p.TryAdd("Режим", null);
            if (p.N("В") is double volts && live.N("DRAM В") is double actual) p["Сравнение напряжения"] = Math.Abs(volts - actual) > .03 ? "Разница более 0,03 В" : "Разница до 0,03 В";
            if (p.N("В") == null) p["Статус напряжения"] = NA;
            p["Источник"] = "CPU-Z • SPD"; p["Время"] = stamp; p["Статус"] = Ready; p["Единицы"] = "Частота в МГц, напряжение в В, тайминги в тактах";
            profiles.Add(p);
        }
        if (profiles.Count == 0) profiles.Add(Field("SPD", null, "—", "CPU-Z", stamp, z.State == Ready ? NA : z.State));
        bool amd = Get("Процессор").Any(r => r.S("Модель").Contains("AMD", StringComparison.OrdinalIgnoreCase));
        bool intel = Get("Процессор").Any(r => r.S("Модель").Contains("Intel", StringComparison.OrdinalIgnoreCase));
        foreach (var key in new[] { "Каналы", "MCLK", "Контроллер", "Gear", "UCLK", "FCLK", "Gear Down Mode", "Power Down Mode", "SoC", "VDDIO", "VCCSA", "VCCIO", "VDDQ TX" })
        {
            string unit = key switch { "MCLK" or "Контроллер" or "FCLK" or "UCLK" => "МГц", "SoC" or "VDDIO" or "VCCSA" or "VCCIO" or "VDDQ TX" => "В", _ => "—" };
            var channel = key + " " + unit;
            var hw = live.N(channel) > 0;
            var value = hw ? live.S(channel) : cur.GetValueOrDefault(key);
            bool unsupported = amd && key is "Gear" or "VCCSA" or "VCCIO" || intel && key is "FCLK" or "UCLK" or "Gear Down Mode" or "SoC";
            control.Add(Field(key, value, unit, hw ? "HWiNFO" : "CPU-Z • Chipset", hw ? live.S("Замер • " + channel) : stamp, value == null && z.Invalid.Contains(key) ? "Недостоверное значение" : value == null && unsupported ? "Не поддерживается оборудованием" : null));
        }
        var ddr = cur.S("Тип") != NA ? cur.S("Тип") : modules.FirstOrDefault()?.S("Тип");
        var measured = cur.N("MCLK") ?? live.N("MCLK МГц");
        if (measured is > 0 and var mhz && ddr is "DDR3" or "DDR4" or "DDR5")
        {
            var rate = mhz * 2;
            control.Add(Field("Эффективная скорость DDR по замеру MCLK", Val(rate), "MT/s", (cur.N("MCLK") != null ? "CPU-Z" : "HWiNFO") + " • пересчёт измеренной MCLK × 2", cur.N("MCLK") != null ? stamp : live.S("Замер • MCLK МГц")));
            if (modules.Any(m => m.N("SMBIOS MT/s") is double n && n > 0 && Math.Abs(rate - n) > n * .01)) Note("Сведения", "Скорость отличается от SMBIOS более чем на 1 %. Скорость могла быть намеренно снижена для стабильности.", "MCLK / SMBIOS");
        }
        if (intel && cur.S("Gear") == NA && live.N("MCLK МГц") > 0 && live.N("Контроллер МГц") > 0) control.Add(Field("MCLK / контроллер", Val(Math.Round((live.N("MCLK МГц") / live.N("Контроллер МГц")).Value, 3)), "отношение", "HWiNFO • отношение измерений", live.S("Время")));
        if (intel && cur.N("MCLK") > 0 && cur.N("Контроллер") > 0)
        {
            var ratio = (cur.N("MCLK") / cur.N("Контроллер")).Value;
            control.Add(Field("MCLK / контроллер", Val(Math.Round(ratio, 3)), "отношение", "CPU-Z • отношение измерений", stamp));
            if (cur.S("Gear") == NA && ddr is "DDR4" or "DDR5" && new[] { 1, 2, 4 }.FirstOrDefault(x => Math.Abs(x - ratio) < .01) is > 0 and var gear)
                Note("Сведения", $"Измеренное отношение частот {gear}:1 соответствует Gear {gear}. Регистр режима не прочитан.", "CPU-Z • MCLK / контроллер");
        }
        if (amd && live.N("MCLK МГц") > 0 && live.N("UCLK МГц") > 0) control.Add(Field("MCLK / UCLK", Val(Math.Round((live.N("MCLK МГц") / live.N("UCLK МГц")).Value, 3)), "отношение", "HWiNFO • отношение измерений", live.S("Время")));
        metrics.AddRange(Live(live));
        if (!metrics.Any(r => r.S("Параметр").StartsWith("ECC "))) metrics.Add(Field("ECC", null, "ошибок", "HWiNFO", live.S("Время"), slots.Length > 0 && slots.All(x => x.S("Код коррекции") == "3") ? "Не поддерживается оборудованием" : NA));
        if (!metrics.Any(r => r.S("Параметр").StartsWith("DIMM "))) metrics.Add(Field("Температуры модулей", null, "°C", "HWiNFO / LibreHardwareMonitor", live.S("Время")));
        if (cur.N("MCLK") == null && measured == null) control.Add(Field("Эффективная скорость DDR по замеру MCLK", null, "MT/s", "CPU-Z / HWiNFO", now));
        if (Regex.IsMatch(cur.S("Каналы"), @"^(Single( Channel)?|1\s*x\s*64-bit)$", RegexOptions.IgnoreCase))
            Note(modules.Count > 1 ? "Предупреждение" : "Сведения", SingleChannel(modules.Count), "CPU-Z");
        foreach (var key in new[] { "Артикул", "Производитель", "ГиБ", "Ранг", "Тип", "SMBIOS MT/s" })
            if (modules.Select(x => x.S(key)).Where(x => x != NA).Distinct().Count() > 1) Note("Сведения", "Различия модулей • " + key, "SMBIOS");
        foreach (var group in z.Profiles.GroupBy(x => (x.S("Модуль"), x.S("Профиль"))))
        {
            var targets = group.Where(p => p.S("Режим") != "Дополнительный").ToArray(); if (targets.Length == 0) continue;
            var match = targets.Any(r => r.S("Сравнение").StartsWith("Совпадают"));
            if (match || targets.All(r => r.S("Сравнение").StartsWith("Отличается"))) Note("Сведения", group.Key.Item1 + " • " + group.Key.Item2 + (match ? " • совпадают частота и основные тайминги" : " • параметры отличаются") + ". Выбор в BIOS и ручная настройка не установлены.", "CPU-Z / SPD");
        }
        if (Insights.Pressure(frames).N("Подряд при ≥90 % и <1 ГиБ") >= 7) Note("Предупреждение", "Доступно менее 1 ГиБ при высокой нагрузке семь отсчётов подряд.", "GlobalMemoryStatusEx");
        else if (frames.MaxN("RAM %") >= 90) Note("Сведения", "Пик загрузки ОЗУ ≥ 90 %. Устойчивый дефицит не подтверждён", "GlobalMemoryStatusEx");
        if (frames.Any(r => r.N("Лимит ГиБ") > 0 && r.N("Выделено ГиБ") >= .95 * r.N("Лимит ГиБ"))) Note("Предупреждение", "Выделено не менее 95 % системного лимита памяти.", "GetPerformanceInfo");
        if (frames.Any(r => r.Keys.Any(k => k.StartsWith("ECC (") && r.N(k) > 0))) Note("Ошибка", "Ненулевой счётчик ECC. Время возникновения уточните по журналу.", "HWiNFO");
        foreach (var r in Get("System").Where(r => r.ContainsKey("WHEA RAM")).Take(20)) Note("Сведения", r.S("Дата") + " • " + r.S("WHEA RAM") + " • запись журнала, требуется проверка текущего состояния", "WHEA-Logger");
        foreach (var code in Get("Инциденты").Concat(Get("BSOD")).Select(r => r.S("BugCheck")).Distinct().Where(x => x is "0x0000001A" or "0x00000050" or "0x0000004E" or "0x0000012B" or "0x0000002E")) Note("Сведения", code + " • инцидент за выбранный период, возможна связь с памятью. Проверьте также драйверы и дамп.", "BugCheck");
        if (alerts.Count == 0) Note("Сведения", "По полученным данным предупреждений нет. Проверка не заменяет тест стабильности.", "XPC");
    }
}
