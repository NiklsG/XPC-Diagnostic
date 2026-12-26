using LibreHardwareMonitor.Hardware;
static class Hardware
{
    static Computer pc;
    static DriverCheck check;
    static string intel;
    public static async Task Begin()
    {
        if (Enabled && pc != null) return;
        Enabled = true;
        try { await Task.Run(Read).WaitAsync(TimeSpan.FromSeconds(12)); }
        catch (TimeoutException) { Reason = "Истекло время инициализации"; State = State with { Initialization = Reason }; }
    }
    static Snapshot WithDriver(Snapshot snapshot)
    {
        var modules = new Dictionary<string, string>();
        if (intel != null) modules["IntelMSR"] = intel;
        modules["LpcIO"] = snapshot.Devices.Any(d => d.StartsWith("SuperIO")) ? "Обнаружен контроллер Super I/O" : "Доступ не подтверждён";
        return snapshot with { PawnIO = check, ModuleStatus = modules };
    }
    public static volatile Snapshot State = Audit.Make("Не запущена", [], [], []);
    static readonly System.Collections.Concurrent.BlockingCollection<Action> work = new();
    static Hardware()
    {
        new Thread(() => { foreach (var task in work.GetConsumingEnumerable()) task(); }) { IsBackground = true, Name = "XPC sensors" }.Start();
    }
    static T OnWorker<T>(Func<T> fn)
    {
        var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Add(() => { try { t.SetResult(fn()); } catch (Exception ex) { t.SetException(ex); } });
        return t.Task.GetAwaiter().GetResult();
    }
    internal static bool IsCore(string name) => Regex.IsMatch(name, @"(?i)core\s*#?\s*\d") && !Regex.IsMatch(name, "(?i)distance|tjmax|average|max|effective|offset");
    public static string PowerReason = "";
    static readonly object gate = new();
    public static volatile bool Enabled;
    public static string Reason = "Прямой опрос выключен";
    public static void Close() { Enabled = false; OnWorker(() => { try { pc?.Close(); } finally { pc = null; Reason = "Прямой опрос выключен"; State = Audit.Make("Закрыта", [], [], []); } return true; }); }
    public static Row Read() => Enabled ? OnWorker(ReadInternal) : new();
    static Row ReadInternal()
    {
        lock (gate)
        {
            Row r = new();
            if (!Enabled) return r;
            List<Channel> all = []; List<string> devices = [], errors = [];
            if (pc == null) State = State with { Initialization = "Инициализация" };
            try
            {
                if (pc == null)
                {
                    check = Pawn.Check(true); intel = null;
                    var c = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
                    try { c.Open(); pc = c; } catch { try { c.Close(); } catch { } throw; }
                }
                List<double> temps = [], clocks = [];
                int gpu = 0;
                var board = string.Join(" / ", pc.Hardware.Where(x => x.HardwareType is HardwareType.Motherboard or HardwareType.Cpu).Select(x => Clean(x.Name)));
                var measured = DateTime.Now;
                void Visit(IHardware h)
                {
                    var type = h.HardwareType.ToString(); devices.Add(type + " • " + Clean(h.Name));
                    string error = "";
                    try { h.Update(); } catch (Exception ex) { error = Audit.Error(ex); errors.Add(type + " Update • " + error); }
                    bool cpu = h.HardwareType == HardwareType.Cpu, graphics = h.HardwareType.ToString().StartsWith("Gpu");
                    if (cpu && h.Identifier.ToString().Contains("intelcpu")) intel = Pawn.Intel(h);
                    string prefix = graphics && gpu++ > 0 ? "Адаптер " + gpu + " • " : "";
                    foreach (var s in h.Sensors)
                    {
                        float? raw = null;
                        string failure = error;
                        try { raw = s.Value; }
                        catch (Exception ex)
                        {
                            failure = (ex is NotSupportedException ? "Датчик не поддерживается" : "Ошибка чтения") + " • " + Audit.Error(ex);
                            errors.Add(type + " Sensor.Value • " + failure);
                        }
                        double? reading = error == "" && raw.HasValue && float.IsFinite(raw.Value) ? raw.Value : null;
                        bool package = cpu && s.SensorType == SensorType.Power && (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || s.Identifier.ToString().EndsWith("/power/0") && h.Identifier.ToString().Contains("intelcpu"));
                        var why = failure != "" ? failure : raw == null ? "Датчик возвращает null" : reading == null ? "Значение не является конечным числом" : package && reading <= 0 ? "Некорректная мощность CPU" : "";
                        if (cpu && intel == "Модуль недоступен" && s.SensorType is SensorType.Power or SensorType.Clock or SensorType.Temperature)
                            why = (why == "" ? "" : why + " • ") + "IntelMSR недоступен";
                        var channel = Quality.Evaluate(new Channel(type, s.SensorType.ToString(), Clean(s.Identifier.ToString()), Clean(s.Name), why == "" ? reading : null, "LibreHardwareMonitorLib", why) { RawValue = raw.HasValue && float.IsFinite(raw.Value) ? raw.Value : null }, Clean(h.Name), board, measured);
                        all.Add(channel);
                        if (channel.Role != null && channel.QualityStatus is Quality.Valid or Quality.Estimated && reading != null) r.Put("RPM • " + channel.SensorIdentifier, reading);
                        if (package && reading == 0) r["Нулевой ответ CPU"] = "Да";
                        if (channel.Value == null) continue;
                        RamLive.Channel(r, s.Name, s.SensorType.ToString(), reading, s.Identifier.ToString());
                        if (reading is not double v) continue;
                        if (package && v <= 0) { if (v == 0) r["Нулевой ответ CPU"] = "Да"; continue; }
                        if (why != "") continue;
                        var name = Clean(s.Name); var n = name.ToLowerInvariant();
                        string key = null;
                        switch (s.SensorType)
                        {
                            case SensorType.Temperature:
                                if (cpu)
                                {
                                    if (n.Contains("package") || n.Contains("tctl") || n.Contains("tdie")) key = "CPU °C";
                                    else if (IsCore(n)) { temps.Add(v); key = name + " °C"; }
                                }
                                else if (graphics) key = n.Contains("hot spot") || n.Contains("hotspot") ? "Hot Spot °C" : n.Contains("memory") ? "GPU память °C" : n.Contains("core") ? "GPU °C" : null;
                                else key = "Плата • " + name + " °C";
                                break;
                            case SensorType.Clock when cpu && (IsCore(n) || h.Identifier.ToString().Contains("intelcpu") && s.Index > 0 && !n.Contains("effective") && !n.Contains("bus") && !n.Contains("ring")): clocks.Add(v); key = name + " МГц"; break;
                            case SensorType.Power when package: key = "CPU Вт"; break;
                            case SensorType.Power when graphics && (n.Contains("package") || n.Contains("board") || n == "gpu power"): key = "GPU Вт"; break;
                            case SensorType.Fan: key = channel.Role switch { "GPU FAN" => "GPU об/мин", "CPU FAN" => "CPU об/мин", "SYS FAN" or "CHA FAN" => "Система об/мин", _ => channel.Role + " об/мин" }; break;
                            case SensorType.Clock when graphics: key = n.Contains("effective") ? "GPU эффективная МГц" : n.Contains("memory") ? "Память МГц" : n.Contains("core") ? "GPU МГц" : null; break;
                            case SensorType.Voltage when graphics && n.Contains("core"): key = "GPU В"; break;
                            case SensorType.Control when graphics && n.Contains("fan"): key = "GPU вентилятор %"; break;
                            case SensorType.Load when graphics && n == "gpu core": key = "GPU %"; break;
                        }
                        if (key != null) r.Put(prefix + key, v);
                    }
                    foreach (var child in h.SubHardware) SafeVisit(child);
                }
                void SafeVisit(IHardware h) { try { Visit(h); } catch (Exception ex) { errors.Add(h.HardwareType + " • " + Audit.Error(ex)); } }
                foreach (var h in pc.Hardware) SafeVisit(h);
                if (temps.Count > 0) { r.Put("Ядра среднее °C", temps.Average()); r.Put("Ядра максимум °C", temps.Max()); }
                if (clocks.Count > 0) r.Put("CPU МГц", clocks.Max());
                if (all.Count > 0) r["Источник LHM"] = "LibreHardwareMonitorLib";
                if (check?.OpenError is > 0) errors.Add("PawnIO • " + check.Interface + " • Win32 " + check.OpenError);
                if (intel == "Модуль недоступен") errors.Add("IntelMSR.IsLoaded = false");
                State = WithDriver(Audit.Make("Open выполнен", devices.ToArray(), all.ToArray(), errors.ToArray()));
                Reason = "Нет доступного показания. PawnIO • " + State.Driver;
            }
            catch (Exception e) { errors.Add(Audit.Error(e)); Reason = "Ошибка опроса • " + Audit.Error(e); State = WithDriver(Audit.Make(Reason, devices.ToArray(), all.ToArray(), errors.ToArray())); }
            return r;
        }
    }
    public static string Missing(string key)
    {
        if (key == "CPU Вт" && PowerReason != "") return PowerReason + (State.ModuleStatus.GetValueOrDefault("IntelMSR") == "Модуль недоступен" ? " • IntelMSR недоступен" : "");
        if (key is "Доступно ГиБ" or "RAM ГБ") return "GlobalMemoryStatusEx • нет замера";
        if (key is "Выделено ГиБ" or "Лимит ГиБ") return "GetPerformanceInfo • нет замера";
        if (key == "Подкачка МиБ") return "EnumPageFiles • нет замера";
        if (key == "DRAM В") return "Нет показания напряжения DRAM в HWiNFO или LibreHardwareMonitor";
        if (key == "Диск °C") return "Storage и NVMe не вернули температуру";
        if (key == "VRAM МиБ") return "Нет замера NVML, GPUAdapterMemory или WMI";
        if (key is "CPU %" or "RAM %") return "Нет завершённого замера Windows API";
        if (!Enabled) return "Нет показания из доступных источников. Прямой опрос выключен";
        var snapshot = State;
        if (snapshot.Initialization != "Open выполнен") return snapshot.Initialization + " • " + Reason;
        if ((key.StartsWith("CPU") || key.StartsWith("Ядра")) && snapshot.PawnIO?.OpenError is > 0) return snapshot.PawnIO.Interface;
        if (key != "CPU об/мин" && (key.StartsWith("CPU") || key.StartsWith("Ядра")) && snapshot.ModuleStatus.GetValueOrDefault("IntelMSR") == "Модуль недоступен") return "Модуль IntelMSR недоступен • PawnIO " + snapshot.Driver;
        if (key == "CPU об/мин")
        {
            var fans = snapshot.Sensors.Where(s => s.SensorType == "Fan" && !s.HardwareType.StartsWith("Gpu")).ToArray();
            if (fans.Length == 0) return "Плата не предоставила канал вентилятора • PawnIO " + snapshot.Driver;
            if (!fans.Any(f => f.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase))) return "Вентиляторы обнаружены, разъём CPU не идентифицирован";
        }
        if (key.StartsWith("CPU") || key.StartsWith("Ядра"))
        {
            if (!snapshot.Devices.Any(d => d.StartsWith("Cpu "))) return "Процессор не перечислен библиотекой";
            var kind = key.EndsWith("Вт") ? "Power" : key.EndsWith("МГц") ? "Clock" : key.EndsWith("мин") ? "Fan" : "Temperature";
            var channels = snapshot.Sensors.Where(s => s.HardwareType == "Cpu" && s.SensorType == kind).ToArray();
            return (channels.Length == 0 ? "Нет канала " + kind : channels.All(s => s.Value == null) ? "Канал без значения" : "Нет подходящего свежего показания") + " • PawnIO " + snapshot.Driver;
        }
        return "Причина не установлена. Нет свежего показания. Подробности в отладке датчиков";
    }
}
