static class Quality
{
    public const string Valid = "Подтверждённые данные", Estimated = "Предполагаемое значение", Invalid = "Недостоверное значение", Calculated = "Расчётное значение", Unsupported = "Не поддерживается", Denied = "Нет доступа", Error = "Ошибка считывания";
    public static string Fan(string name, bool gpu)
    {
        if (gpu) return "GPU FAN";
        var s = Regex.Replace(name.ToUpperInvariant(), "[^A-Z0-9]", "");
        return s switch
        {
            _ when Regex.IsMatch(s, @"^GPUFAN\d*$") => "GPU FAN",
            _ when Regex.IsMatch(s, @"^CPU(OPT|OPTIONAL)(FAN)?\d*$|^CPUFANOPT\d*$") => "CPU OPT",
            _ when Regex.IsMatch(s, @"^CPUFAN\d*$|^CPU\d+FAN$") => "CPU FAN",
            _ when Regex.IsMatch(s, @"^(SYSTEM|SYS)(FAN\d*|\d+FAN)$") => "SYS FAN",
            _ when Regex.IsMatch(s, @"^(CHASSIS|CHA)(FAN\d*|\d+FAN)$") => "CHA FAN",
            _ when Regex.IsMatch(s, @"^AIOPUMP\d*$") => "AIO PUMP",
            _ => "Неопознанный канал"
        };
    }
    public static string StatusOf(string text) => text switch
    {
        NA or "" or null => NA,
        _ when text.Contains("отказано в доступе") || text.Contains("0x80070005") || text.Contains("AccessDenied") || text.Contains("UnauthorizedAccess") || text.Contains("Нет доступа") || text.Contains("Недостаточно прав") => Denied,
        _ when text.Contains("NotSupported") || text.StartsWith("Не поддерживается") || text.Contains("не поддерживается") => Unsupported,
        _ when text.Contains("тайм-аут") || text.Contains("Ошибка") || text.Contains("Exception") => Error,
        _ when text.Contains("Недостовер") || text.Contains("Некоррект") => Invalid,
        _ when text.Contains("Расчёт") => Calculated,
        _ when text == "Данные получены" || text == Valid => Valid,
        _ => Estimated
    };
    public static Channel Evaluate(Channel c, string model, string board, DateTime time)
    {
        var n = c.Name.ToLowerInvariant(); var v = c.Value;
        bool io = c.HardwareType is "SuperIO" or "Motherboard" or "EmbeddedController";
        bool gpu = c.HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase);
        string role = c.SensorType == "Fan" ? Fan(n, gpu) : null;
        string why = c.Reason ?? "";
        string status = v == null ? c.RawValue != null ? Invalid : why.Contains("null") ? NA : StatusOf(why) : Valid;
        void Reject(string reason, bool uncertain = false) { status = uncertain ? Estimated : Invalid; why = reason; }
        if (v.HasValue && !double.IsFinite(v.Value)) Reject("Неконечное число");
        else if (v != null) switch (c.SensorType)
            {
                case "Voltage":
                    bool core = Regex.IsMatch(n, @"v\s*core|cpu core|core voltage|vddcr.cpu");
                    bool intel = board.Contains("Intel", StringComparison.OrdinalIgnoreCase);
                    if (v < 0 || v > 24 || core && (v <= 0 || v > (intel ? 1.85 : 2.0)) || gpu && v > 2.0 || n.Contains("dram") && v > 2.2) Reject("Физически неправдоподобное напряжение для указанной линии" + (io ? " • масштабирование не подтверждено" : ""));
                    else if (io) Reject("Неподтверждённое масштабирование • " + model + " • " + board, true);
                    break;
                case "Temperature":
                    if (n.Contains("distance") || n.Contains("tjmax")) break;
                    if (v < -40 || v > 150 || !io && !n.Contains("delta") && v < 0 || io && v < 10 && Regex.IsMatch(n, @"temp|aux|sensor|unknown")) Reject(io && v >= -40 && v < 10 ? "Возможно, датчик не подключён • низкая температура на неопознанном входе, требуется проверка" : "Физически неправдоподобная температура в обычных условиях");
                    else if (io && Regex.IsMatch(n, @"^(temperature|temp|aux|sensor|unknown|system #|#)")) Reject("Неопознанный канал • назначение входа не установлено", true);
                    break;
                case "Fan": if (v < 0 || v > 40000) Reject("Вне диапазона тахометра"); else if (role == "Неопознанный канал") Reject("Неопознанный канал • назначение разъёма неизвестно" + (v == 0 ? " • остановка и отсутствие подключения неразличимы" : ""), true); break;
                case "Load": case "Control": if (v < 0 || v > 100) Reject("Вне диапазона 0–100 %"); break;
                case "Clock": if (v < 0 || v > 50000) Reject("Вне диапазона частот"); break;
                case "Power": if (v < 0 || v > 3000) Reject("Вне диапазона мощности"); break;
            }
        if (v != null && status == Valid && (c.Source is not ("LibreHardwareMonitorLib" or "LHM" or "WMI LibreHardwareMonitor") && !(gpu && c.SensorType == "Fan" && c.Source == "NVML") ||
            !gpu && !io && c.HardwareType != "Cpu" || io && role == null && c.SensorType != "Temperature"))
            Reject("Нет документации для подтверждения канала или источника", true);
        if (v == null && why.Contains("null")) why += " • отсутствие подключения не доказано";
        if (v == null && status is not (Unsupported or Denied) && (why.Contains("Ошибка") || why.Contains("Exception"))) status = Error;
        if (why == "" && status == Valid) why = "Источник распознан, значение прошло проверку диапазона";
        return c with { RawValue = (c.RawValue ?? v) is double raw && double.IsFinite(raw) ? raw : null, Value = status == Valid ? v : null, QualityStatus = status, Reason = why, Model = model, Role = role, Measured = time };
    }
    public static List<Row> Fans(List<Row> frames, Snapshot snap)
    {
        List<Row> rows = [];
        foreach (var key in frames.SelectMany(r => r.Keys).Where(k => k.StartsWith("RPM • ")).Distinct())
        {
            var a = frames.Select(r => r.N(key)).OfType<double>().ToArray(); if (a.Length == 0) continue;
            var id = key[6..]; var c = snap.Sensors.FirstOrDefault(c => c.SensorIdentifier == id);
            Row r = new() { ["Назначение"] = c?.Role ?? "Неопознанный канал", ["Исходное имя"] = c?.Name ?? NA, ["Канал"] = id, ["Контроллер"] = c?.Model ?? NA, ["Источник"] = c?.Source ?? NA, ["Причина"] = c?.Reason ?? NA, ["Статус"] = c?.QualityStatus ?? NA, ["Время"] = frames.Last().S("Время") };
            r.Put("Сейчас RPM", frames.Last().N(key)); r.Put("Мин. RPM", a.Min()); r.Put("Макс. RPM", a.Max()); r.Put("Среднее RPM", a.Average()); r.Put("Замеры", a.Length); rows.Add(r);
        }
        return rows;
    }
}
