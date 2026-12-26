static class Scan
{
    public static readonly string[] Modes = ["Быстрая диагностика", "Полная диагностика", "Вылетают игры", "Синий экран", "Проблемы с интернетом", "Низкая производительность", "Перегрев компьютера"];
    static readonly string[][] priority = [[], [], ["Application", "Видеокарта", "Драйверы"], ["BSOD", "System", "Память"], ["Сеть", "Wi-Fi", "IP • настройки", "Проверка сети"], ["RAM • топ 10", "ЦП • топ 10", "Питание"], ["Ресурс дисков", "Процессор", "Видеокарта"]];
    public static async Task<Report> Start(int mode, int days, bool online, string order, string description, IProgress<(int, string)> progress, bool startup = true, bool processes = true, HardwareMonitoringService monitoring = null, bool automatic = false)
    {
        var release = automatic && !Hardware.Enabled;
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            progress.Report((1, "Определение комплектующих"));
            RamProbeResult ramProbe = new();
            var jobs = Inventory.Jobs(mode == 0);
            if (!startup) jobs.RemoveAll(j => j.Title == "Автозагрузка");
            jobs.Add(new("System", () => History.Events("System", days)));
            jobs.Add(new("Application", () => History.Events("Application", days)));
            jobs.Add(new("BSOD", () => History.Dumps(days)));
            if (online) jobs.Add(new("Проверка сети", Network.Probe));
            jobs = jobs.OrderByDescending(j => priority[mode].Contains(j.Title)).ToList();
            int length = mode switch { 0 => 7, 6 => 30, 5 or 2 => 20, _ => 12 };
            using var owned = monitoring == null ? new HardwareMonitoringService() : null;
            Block[] data = new Block[jobs.Count];
            int Group(string title) => title switch
            {
                "Плата" or "BIOS" or "Слоты" or "Мониторы" or "Экраны" => 0,
                "Процессор" or "ЦП • топ 10" => 2,
                "Видеокарта" or "Видеопамять DXGI" or "Телеметрия GPU" or "Счётчик видеопамяти" or "Датчики LibreHardwareMonitor" => 3,
                "Память" or "RAM • топ 10" => 4,
                "Накопители" or "Тома" or "SMART" or "Разделы" or "NVMe SMART" or "Ресурс дисков" => 5,
                "Драйверы" or "Устройства" => 7,
                "System" or "Application" or "BSOD" => 8,
                _ => 6
            };
            string[] stages = ["Определение комплектующих", "Инициализация аппаратных датчиков", "Проверка процессора", "Проверка видеокарты", "Проверка оперативной памяти", "Проверка накопителей", "Анализ Windows", "Проверка драйверов", "Анализ системных ошибок"];
            Task<List<Row>> timer = null;
            for (int step = 0; step < stages.Length; step++)
            {
                progress.Report((step * 10 + 1, stages[step]));
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                if (step == 1)
                {
                    if (automatic && !Hardware.Enabled) try { ramProbe = await RamProbe.Capture(); } catch (Exception ex) { ramProbe.State = "Ошибка считывания • " + Audit.Error(ex); }
                    else if (Hardware.Enabled) ramProbe.State = "Нет доступа • активен ручной опрос";
                    if (automatic) await Hardware.Begin();
                    timer = (monitoring ?? owned).Capture(length);
                }
                await Parallel.ForEachAsync(Enumerable.Range(0, jobs.Count).Where(i => Group(jobs[i].Title) == step), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (i, ct) =>
                {
                    data[i] = await Run(jobs[i], jobs[i].Title is "System" or "Application" ? 25 : 12);
                });
                if (elapsed.ElapsedMilliseconds < 250) await Task.Delay(Math.Max(1, 250 - (int)elapsed.ElapsedMilliseconds));
            }
            var list = data.ToList();
            if (!online) list.Add(new("Проверка сети", [Network.Disabled()]));
            var sources = data.Select(b => b.Provenance).OrderByDescending(r => r.S("Недоступные источники или пустые ответы") != "—").ToList();
            list.Insert(0, new(Sources.Title, sources));
            try { var samples = await timer; list.Insert(0, new("Датчики", samples) { ElapsedMs = clock.ElapsedMilliseconds }); } catch { list.Add(new("Датчики", [], NA)); }
            if (!processes) foreach (var row in list.Where(b => b.Title.Contains("топ 10")).SelectMany(b => b.Rows)) row.Remove("Процесс");
            Dictionary<string, string> map = new();
            try { map = await Task.Run(Native.Volumes).WaitAsync(TimeSpan.FromSeconds(3)); } catch { }
            await Task.Run(() => Analysis.Prepare(list, map));
            var taken = list.Find(b => b.Title == "Датчики")?.Rows ?? [];
            if (taken.Any(x => x.S("Мощность CPU").StartsWith("Предупреждение"))) list.Add(new("Предупреждение датчика", [new() { ["CPU Вт"] = "Получены недостоверные нулевые значения. Мощность неизвестна." }]));
            var missing = Sensors.Keys.Where(k => !taken.Any(r => r.N(k) != null)).ToDictionary(k => k, Hardware.Missing);
            sources.Add(new Row { ["Раздел"] = "Прямой опрос", ["Результат"] = !Hardware.Enabled ? "Выключен" : taken.Any(x => x.ContainsKey("Источник LHM")) ? "Основной источник" : "Недоступно", ["Использован источник"] = Hardware.Enabled ? "LibreHardwareMonitorLib 0.9.6" : NA, ["Недоступные источники или пустые ответы"] = Hardware.Enabled && taken.Any(x => x.ContainsKey("Источник LHM")) ? "—" : Hardware.Reason });
            list.Add(new("Нет показаний", missing.Select(p => new Row { ["Датчик"] = p.Key, ["Причина"] = p.Value }).ToList()));
            foreach (var b in list.Where(b => b.Title is "Счётчик видеопамяти" or "Телеметрия GPU" or "Датчики LibreHardwareMonitor"))
                foreach (var row in b.Rows) { row["Время"] = b.CollectedAt.ToString("HH:mm:ss"); row.TryAdd("Источник", b.Provenance.S("Использован источник")); }
            list.Add(new("Ограничения", [new Row { ["Не определяются"] = "Выбор профиля в BIOS, троттлинг. Паспортные частоты только для i5-14600KF. HDR — только через Advanced Color Info 2", ["Датчики"] = "NVML — первая NVIDIA. Дополнительные показания зависят от LibreHardwareMonitorLib или WMI. По дискам указан максимум.", ["Журналы"] = "До 2000 событий на источник и 100 локальных дампов. Сбои игр определяются по ограниченному списку имён." }]));
            try { RamReport.Build(list, ramProbe); } catch (Exception ex) { list.Add(new("ОЗУ • Ошибка считывания", [], Audit.Error(ex))); }
            var snap = Hardware.State;
            if (snap.PawnIO is { } driver) list.Add(new("Аппаратный мониторинг", [new(){
            ["Библиотека"]=snap.Library,["Инициализация"]=snap.Initialization,["Версия PawnIO"]=driver.Version,
            ["Служба"]=driver.Service,["Интерфейс"]=driver.Interface,["Код Windows"]=Val(driver.OpenError),
            ["Модули"]=string.Join(", ",snap.ModuleStatus.Select(p=>p.Key+" • "+p.Value)),
            ["Каналов с данными"]=$"{snap.AvailableCount} из {snap.SensorCount}",
            ["Ошибки"]=string.Join(" • ",snap.Errors)}]));
            progress.Report((95, "Формирование отчёта"));
            return new(Clean(order), Clean(description), Modes[mode], days, DateTime.Now, list, await Task.Run(() => Rules.Analyze(list))) { DurationSeconds = clock.Elapsed.TotalSeconds, Unavailable = missing, HardwareDiagnostics = snap };
        }
        finally
        {
            if (release) try { await Task.Run(Hardware.Close).WaitAsync(TimeSpan.FromSeconds(5)); } catch { Hardware.Enabled = false; }
        }
    }
}
