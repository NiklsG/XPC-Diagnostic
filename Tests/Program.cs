if (args.Contains("--bench")) { Dashboard.MeasurePerformance(); return; }
if (args.Contains("--portable")) { Portable.Check(); return; }
if (args.Contains("--walk")) { Dashboard.LiveChecks(true); return; }
if (args.Contains("--live")) { Dashboard.LiveChecks(); return; }
int n = 0;
void Assert(bool ok, string name) { if (!ok) throw new Exception(name); n++; }
if (args.Contains("--github")) { Console.WriteLine((await Releases.Latest(true))?.Tag ?? "No newer version"); return; }
await Dashboard.ModelChecks(Assert,args.Contains("--sections"));
await PreviewChecks.Run(Assert);
await HistoryChecks.Run(Assert);
if(args.Contains("--history"))
{
    var temp=Directory.CreateTempSubdirectory("XPC-Scan-");
    for(int i=0;i<2;i++)
    {
        var scan=await Scan.Start(0,0,false,"","",new Progress<(int,string)>(),false,false,historyFolder:temp.FullName);
        foreach(var r in scan.Data.Single(x=>x.Title==History.Coverage).Rows) {Console.WriteLine(string.Join(" | ",r.Values));Assert(r.S("Доступность")=="Доступен","Windows logs");}
        Console.WriteLine(string.Join(" | ",scan.Data.Single(x=>x.Title==Incidents.Stats).Rows[0].Select(p=>p.Key+"="+p.Value)));
        foreach(var bsod in scan.Data.Single(x=>x.Title=="BSOD").Rows) Console.WriteLine(bsod.S("BugCheck")+" "+bsod.S("Название")+" "+bsod.S("Связанные события"));
        Console.WriteLine("BSOD "+scan.Data.Single(x=>x.Title=="BSOD").Rows.Count+" • changes "+scan.Data.Single(x=>x.Title==Configurations.Changes).Rows.Count);
        Export.Save(scan,temp.FullName,true,true,false);
        Assert(Configurations.Import(Path.Combine(temp.FullName,Export.Name(scan)+".json")).Key==Configurations.Capture(scan.Data,scan.Time).Key,"portable report");
        Assert(Export.Html(scan).Contains(Incidents.Stats),"history HTML");
        foreach(var ext in new[]{".json",".html"})File.Delete(Path.Combine(temp.FullName,Export.Name(scan)+ext));
    }
    File.Delete(Path.Combine(temp.FullName,"configurations.json"));temp.Delete();
}
if (args.Contains("--ram-check"))
{
    var ramReading = args.Contains("--installed") ? await RamProbe.Capture() : RamProbe.Parse(File.ReadLines(args.Last()));
    List<Block> blocks = [];
    foreach (var job in Inventory.Jobs(true).Where(j => j.Title is "Память" or "Слоты" or "Процессор")) blocks.Add(await Run(job));
    blocks.Add(new("Датчики", [await Sensors.Sample()]));
    RamReport.Build(blocks, ramReading);
    var nativeRam = RamFirmware.Read(false);
    var nativeSlots = RamFirmware.Read(true);
    Console.WriteLine($"SMBIOS 17: {nativeRam.Count} modules, {nativeRam.Sum(r => r.N("ГиБ"))} GiB, ranks {nativeRam.FirstOrDefault()?.S("Ранг")}, slots {nativeSlots.Sum(r => r.N("Всего слотов"))}");
    Console.WriteLine("Rated rows " + ramReading.Profiles.Count(r => r.S("Режим") == "Паспортный"));
    var log = new List<string> { ramReading.State, "profiles " + ramReading.Profiles.Count };
    foreach (var b in blocks.Where(b => b.Title.StartsWith(RamReport.Prefix) && b.Title != RamReport.Prefix + RamReport.Profiles))
        foreach (var r in b.Rows) log.Add(r.S("Параметр") + " = " + r.S("Значение") + " • " + r.S("Статус"));
    Console.WriteLine(string.Join("\n", log));
    if (args.Contains("--installed")) File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "ram-check.txt"), log);
    Assert(ramReading.Profiles.Count > 0 && ramReading.Current.N("tCL") > 0, "CPU-Z");
    return;
}
foreach (var (kind, cpu, profile, count) in new[] { ("DDR3", "Intel", "JEDEC", 1), ("DDR4", "Intel", "XMP", 2), ("DDR5", "AMD", "EXPO", 4), ("DDR5", "Intel", "XMP", 2) })
{
    var z = RamProbe.Parse(["Chipset", "Memory Type\t" + kind, "Channels\tDual", "Memory Frequency\t1600 MHz", "CAS# latency (CL)\t16.0", "RAS# to CAS# delay (tRCD)\t18", "RAS# Precharge (tRP)\t18", "Cycle Time (tRAS)\t36", "Bank Cycle Time (tRC)\t74", "Memory SPD", "DIMM #\t1", profile + " #1\t16.0-18-18-36-74-n.a @ 1600 MHz (1.350 Volts)"]);
    var p = z.Profiles.Single();
    Assert(RamReport.Match(z.Current, p).StartsWith("Совпадают") && p.N("В") == 1.35, "profile " + kind);
    z.Current["MCLK"] = "1200";
    Assert(RamReport.Match(z.Current, p).StartsWith("Отличается"), "different");
    z.Current.Remove("MCLK");
    Assert(RamReport.Match(z.Current, p) == NA, "missing MCLK");
    List<Block> sample = [new("Память", Enumerable.Range(0, count).Select(i => new Row { Serial = "PRIVATE_TEST", ["Тип"] = kind, ["Слот"] = "A" + i }).ToList()), new("Процессор", [new() { ["Модель"] = cpu }]), new("Слоты", [new() { ["Всего слотов"] = "4" }]), new("Датчики", [new() { ["Лимит ГиБ"] = "10", ["Выделено ГиБ"] = "9.8" }])];
    RamReport.Build(sample, z);
    Assert(sample.Single(b => b.Title.EndsWith(RamReport.General)).Rows.Single(r => r.S("Параметр") == "Свободно").N("Значение") == 4 - count, "slots");
    Assert(!System.Text.Json.JsonSerializer.Serialize(sample).Contains("PRIVATE_TEST") && Rules.Analyze(sample).Any(x => x.Title == "Оперативная память"), "privacy and commit");
}
using (var map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null, 2048))
using (var view = map.CreateViewAccessor())
{
    view.Write(0, 0x53695748); view.Write(4, 2); view.Write(12, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    view.Write(20, 48); view.Write(24, 264); view.Write(28, 1); view.Write(32, 312); view.Write(36, 316); view.Write(40, 1);
    void WriteText(int pos, string s) { var bytes = Encoding.Latin1.GetBytes(s); view.WriteArray(pos, bytes, 0, bytes.Length); }
    WriteText(56, "CPU Memory Timings"); WriteText(324, "tRFC2"); view.Write(596, 312d);
    Row row = new(); RamLive.ReadMap(view, row); Assert(row.N("tRFC2 тактов") == 312, "hwinfo timing");
    view.Write(12, 1L); row.Clear(); RamLive.ReadMap(view, row); Assert(row.N("tRFC2 тактов") == null, "reject stale");
}
var whea = Analysis.Parse("<Event><EventData><Data Name='ValidBits'>0x4000</Data><Data Name='ErrorType'>2</Data></EventData></Event>", "System", "Microsoft-Windows-WHEA-Logger", 47, "WHEA", DateTime.Now, 3);
Assert(whea.S("WHEA RAM").Contains("ECC"), "ECC event");
Channel TestChannel(string name, string type, double? value) => Quality.Evaluate(new("SuperIO", type, "/io/0", name, value, "LHM", ""), "NCT6798", "Intel B760", DateTime.Now);
foreach (var v in new[] { -2d, 9d }) Assert(TestChannel("Temperature #2", "Temperature", v).QualityStatus == Quality.Invalid, "floating temperature");
var high = TestChannel("Vcore", "Voltage", 2.608);
Assert(high.RawValue == 2.608 && high.Value == null && !high.Available && high.Received, "vcore");
Assert(TestChannel("Fan #2", "Fan", 400).Role == "Неопознанный канал" && TestChannel("CPU_OPT", "Fan", 0).Value == 0, "fan mapping");
Assert(Quality.Fan("CHA_FAN2", false) == "CHA FAN" && Quality.Fan("CPU FAN", false) == "CPU FAN" && Quality.Fan("AIO_PUMP", false) == "AIO PUMP", "headers");
var groupsTest = Applications.Group([new() { ["PID"] = "1", ["Процесс"] = "app", ["Файл"] = "1", ["Private WS МиБ"] = "10" }, new() { ["PID"] = "2", ["Процесс"] = "app", ["Parent"] = "1", ["Private WS МиБ"] = "20" }, new() { ["PID"] = "3", ["Процесс"] = "app", ["Файл"] = "2", ["Private WS МиБ"] = "8" }]);
Assert(groupsTest[0].N("Private WS МиБ") == 30 && groupsTest[0].N("Процессов") == 2 && groupsTest[1].N("Private WS МиБ") == 8, "group by path");
Row fault = new() { ["Дата"] = "2026-01-01 10:00:00", ["Запись"] = "101", ["Приложение"] = "game", ["Исключение"] = "c0000005", ["Источник"] = "Application Error" };
Assert(Insights.Events([fault, fault, new() { ["Дата"] = "2026-01-01 10:00:03", ["Запись"] = "102", ["Приложение"] = "game", ["Исключение"] = "c0000005", ["Источник"] = "Windows Error Reporting" }]).Count == 1, "WER correlation");
var lowRam = new Row { ["RAM %"] = "98", ["Доступно ГиБ"] = "0.2", ["Лимит ГиБ"] = "16", ["Выделено ГиБ"] = "15.7" };
var pressure = Insights.Pressure(Enumerable.Repeat(lowRam, 8).ToList());
Assert(Insights.Pressure([lowRam]).S("Оценка") != pressure.S("Оценка") && Insights.Pressure([]).S("Оценка") == NA, "memory trend");
Assert(Insights.Recommend([], pressure, []).Count == 0 && Insights.Recommend([new("RAM", "RAM", Status.Внимание, "98", "", "", "")], pressure, [])[0].S("Приоритет") == "Критическая проблема", "evidence");
Assert(!Analysis.Problem(new() { ["Устройство"] = "VPN", ["Код"] = "22" }) && Devices.Classify(new() { ["Код"] = "45" }) == "Нет в системе", "disabled or absent");
Assert(Network.Kind(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet, "WireGuard VPN").Contains("VPN"), "VPN");
Row jitter = new(); Network.Metrics(jitter, 3, [4, 9, 5], 0); Assert(jitter.N("Jitter мс") == 4.5, "jitter");
var diskEvents = new List<Block> { new("Накопители", [new() { ["Диск"] = "0", ["Модель"] = "SSD" }]), new("Windows", [new() { ["Загрузка"] = "2026-02-01 10:00:00" }]), new("System", [new() { ["Дата"] = "2026-01-01 10:00:00", ["Категория"] = "Накопители", ["Номер диска в событии"] = "0", ["Код"] = "7" }, new() { ["Дата"] = "2026-02-01 11:00:00", ["Категория"] = "Накопители", ["Номер диска в событии"] = "0", ["Код"] = "153" }]) };
Analysis.Prepare(diskEvents, new());
Assert(!diskEvents[2].Rows[0].ContainsKey("Привязка") && diskEvents[2].Rows[1].S("Привязка").StartsWith("Кандидат"), "old disk number");
Assert(Network.Kind(System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211, "Adapter") == "Wi-Fi" && Network.Kind(System.Net.NetworkInformation.NetworkInterfaceType.Tunnel, "Adapter") == "Системный туннель", "physical and tunnel");
foreach (string vendor in new[] { "GpuNvidia", "GpuAmd", "GpuIntel" }) Assert(Quality.Evaluate(new(vendor, "Temperature", "/gpu/temp", "Core", 220, "LHM", ""), vendor, "", DateTime.Now).Value == null, "GPU range " + vendor);
var zen = RamProbe.Parse(["Chipset", "Memory Type\tDDR5", "Memory Clock\t3000 MHz", "Memory Controller Clock\t3000 MHz", "tRCD_RD\t36 cycles", "tRDRDSCL\t4 clocks", "Memory SPD", "DIMM #\t1", "XMP\tyes, rev. 3.0", "EXPO\tyes, rev. 1.0", "XMP profile\tXMP-6000", "XMP #1\t30.0-36-36-76-112-n.a @ 3000 MHz (1.350 Volts)", "EXPO profile\tEXPO-6000", "EXPO #1\t30.0-36-36-76-112-n.a @ 3000 MHz (1.350 Volts)"]);
Assert(zen.Profiles.Count == 2 && zen.Profiles[0].S("Профиль").Contains("3.0") && zen.Profiles[1].S("Профиль").Contains("1.0") && zen.Current.N("tRDRDSCL") == 4 && zen.Current.N("tRCDRD") == 36, "XMP/EXPO revisions and timings");
var empty = Rules.Analyze([]);
Assert(empty.All(f => f.Level == Status.Недоступно), "missing");
Assert(empty.Select(x => x.Id).Distinct().Count() == empty.Count, "IDs");
List<Block> data = [
 new("Процессор",[new(){["Модель"]="Демонстрационный CPU"}]),
 new("Память",[new(){["Слот"]="A2",["ГиБ"]="16",["Артикул"]="DEMO"}]),
 new("Windows",[new(){["Занято %"]="94",["Всего ГиБ"]="16"}]),
 new("Тома",[new(){["Системный"]="Да",["Свободно %"]="2"}]),
 new("Устройства",[new(){["Устройство"]="PCI",["Код"]="28"}]),
 new("Подкачка",[]),
 new("SMART",[new(){["Прогноз отказа"]="Нет"}]),
 new("System",[new(){["Описание"]="BSOD",["Количество"]="2"}]),
 new("Датчики",Enumerable.Range(0,6).Select(i=>new Row{["CPU °C"]=i==0?"99":"60",["CPU %"]="70"}).ToList())];
Status Level(string id) => Rules.Analyze(data).Single(f => f.Id == id).Level;
foreach (string key in new[] { "RAM", "DRV", "PAGE" }) Assert(Level(key) == Status.Внимание, key);
Assert(Level("SPACE") == Status.Серьёзно, "space");
Assert(Level("LOG-BSOD") == Status.История, "undated historical BSOD is not current");
Assert(Level("SMART") == Status.Норма, "smart");
Assert(Level("TEMP-CPU") != Status.Внимание, "spike");
foreach (var sample in data[^1].Rows) sample["CPU °C"] = "100";
Assert(Level("TEMP-CPU") == Status.Внимание, "heat");
Assert(Clean(@"C:\Users\test\user.txt") == "[скрыто]", "path");
Assert(!Clean("10.0.0.1 00:01:02:03:04:05 2001:db8::1").Contains(':'), "addresses");
var calls = new List<string>();
List<Row> Good(string name) { calls.Add(name); return [new() { ["Адаптер"] = name }]; }
var first = await Sources.Collect(new("Сеть", () => Good("MSFT")), 3, new Source("Win32", () => Good("Win32")));
Assert(calls.SequenceEqual(["MSFT"]), "stop on first success");
calls.Clear();
var second = await Sources.Collect(new("Сеть", () => throw new System.Runtime.InteropServices.COMException("", unchecked((int)0x80041010))), 3, new("Win32_NetworkAdapter", () => Good("Win32")), new("NetworkInterface", () => Good("NET")));
Assert(calls.SequenceEqual(["Win32"]) && second.Provenance.Values.Any(v => v.Contains("80041010")), "invalid class");
calls.Clear();
var third = await Sources.Collect(new("Сеть", () => []), 3, new("Win32_NetworkAdapter", () => throw new UnauthorizedAccessException()), new("NetworkInterface", () => Good("NET")));
Assert(calls.SequenceEqual(["NET"]) && third.Provenance["Использован источник"] == "NetworkInterface", "third");
var failed = await Sources.Collect(new("Сеть", () => throw new TimeoutException()), 3, new Source("Win32", () => []));
Assert(failed.Error != null && failed.Rows.Count == 0, "all unavailable");
var late = await Sources.Collect(new("Сеть", () => { Thread.Sleep(900); return []; }), 1, new Source("Win32", () => Good("Win32")));
Assert(late.Rows.Count == 1 && late.Provenance.Values.Any(x => x.Contains("тайм-аут")), "timeout");
Assert(Rules.Analyze([new("Память", [new() { ["Всего ГиБ"] = "32" }])]).Single(x => x.Id == "DIMM").Level == Status.Недоступно, "no false single DIMM");
second.Provenance["Недоступные источники или пустые ответы"] = "MSFT_NetAdapter — InvalidClass (0x80041010)";
data.Insert(0, new(Sources.Title, [second.Provenance]));
Assert(!Hardware.Enabled && Hardware.Read().Count == 0, "no implicit hardware access");
var gpuFallback = await Sources.Collect(new("Телеметрия GPU", () => throw new DllNotFoundException()), 3, new Source("Windows", () => [new() { ["GPU %"] = "2" }]));
Assert(gpuFallback.Rows.Single().N("GPU %") == 2, "missing NVML");
Assert(Level("DIMM") == Status.Норма, "single module informational");
var pnp = Enumerable.Range(1, 4).Select(i => new Row { ["Код"] = "28", ["Устройство"] = "PCI" + i }).ToList();
pnp.Add(new() { ["Код"] = "0", ["Устройство"] = NA, ["Hardware ID"] = NA });
pnp.Add(new() { ["Код"] = "28" });
var deviceRules = Rules.Analyze([new("Устройства", pnp)]);
Assert(deviceRules.Single(x => x.Id == "PNP").Value == "0" && deviceRules.Single(x => x.Id == "DRV").Value == "4", "four PnP errors");
var fixedData = new List<Block>{
 new("Процессор",[new(){["Модель"]="Intel Core i5-14600KF",["WMI MaxClockSpeed МГц"]="3500"}]),
 new("Накопители",[new(){["Диск"]="0"},new(){["Диск"]="1"}]),
 new("NVMe SMART",[new(){["Диск"]="1",["Критические флаги"]="0",["Часы"]="1200"}]),
 new("Ресурс дисков",[new(){["Диск"]="1",["Часы"]="1200"}]),
 new("Видеокарта",[new(){["Модель"]="AMD"},new(){["Модель"]="Intel"}]),
 new("BSOD",[]),new("Application",[]),new("System",[])};
Analysis.Prepare(fixedData, new());
Assert(fixedData[0].Rows[0]["Turbo МГц (Intel ARK)"] == "5300", "turbo");
Assert(fixedData[1].Rows.Count == 2 && !fixedData[1].Rows[0].ContainsKey("Часы") && fixedData[1].Rows[1]["Часы"] == "1200", "disk merge");
Assert(Rules.Analyze(fixedData).Single(x => x.Id == "SMART").Level == Status.Норма, "nvme");
Assert(fixedData[2].Rows.Count == 2 && fixedData[3].Rows.Count == 0, "multiple adapters, no dumps");
Assert(Rules.Analyze(fixedData).Single(x => x.Id == "NET").Level == Status.Недоступно, "no probe");
Assert(Rules.Analyze(fixedData).Single(x => x.Id == "TEMP-GPU").Level == Status.Недоступно, "missing gpu sensors");
var app = Analysis.Parse(@"<Event><EventData><Data Name='AppName'>C:\Users\private\game.exe</Data><Data Name='AppVersion'>1.2</Data><Data Name='ModuleName'>game.dll</Data><Data Name='ExceptionCode'>c0000005</Data></EventData></Event>", "Application", "Application Error", 1000, "Сбой приложения", DateTime.Now, 2);
Assert(app["Файл"] == "game.exe" && !string.Join(" ", app.Values).Contains("private") && app["Исключение"] == "c0000005", "event privacy");
var disk = Analysis.Parse(@"<Event><Data>\Device\Harddisk1\DR2</Data></Event>", "System", "disk", 51, "Дисковая подсистема", DateTime.Now, 3);
Assert(disk["Номер диска в событии"] == "1", "disk id");
Row Crash(string id, string description, string p) => new() { ["Код"] = id, ["Дата"] = "2026-01-01 10:00:00", ["Описание"] = description, ["BugCheck"] = "0x1A", ["Параметр 1"] = p, ["Параметр 2"] = "0x0", ["Параметр 3"] = "0x0", ["Параметр 4"] = "0x0" };
var bs = Crash("1001", "BSOD", "0x403"); Analysis.Decode(bs);
Assert(bs["Расшифровка"].Contains("PFN"), "subtype");
Assert(Analysis.Correlate([bs, Crash("41", "", "0x403")]).Count == 1, "same crash");
Assert(Analysis.Correlate([Crash("1001", "BSOD", "0x403"), Crash("41", "", "0x404")]).Count == 2, "conflict");
data.Add(new("Application", [app])); data.Add(new("BSOD", [bs])); data.Add(new("Накопители", fixedData[1].Rows));
var powerFromSource = new Row { ["Нулевой ответ CPU"] = "Да" };
Sensors.Validate(powerFromSource, new PowerValidation());
Assert(powerFromSource["CPU Вт"] == null && powerFromSource.ContainsKey("Мощность CPU"), "invalid package is null");
int iteration = 0;
var vm = new LiveViewModel();
var changing = new Row();
using (var monitor = new HardwareMonitoringService(() =>
{
    var i = Interlocked.Increment(ref iteration);
    if (i == 2) throw new IOException();
    changing.Put("CPU %", i); return Task.FromResult(changing);
}, 40))
{
    int notices = 0;
    vm.PropertyChanged += (_, ev) => { if (ev.PropertyName == "Reading") notices++; };
    monitor.Updated += r => vm.Apply(r, Environment.TickCount64);
    var frames = await monitor.Capture(4);
    var before = frames[0].N("CPU %");
    monitor.Start();
    await Task.Delay(160);
    Assert(frames.Count == 4 && frames.Select(r => r.N("CPU %")).Distinct().Count() == 4, "unique frames with error recovery");
    Assert(vm.Reading.N("CPU %") > before && frames[0].N("CPU %") == before && notices > 4 && monitor.Starts == 1, "view updates without touching snapshots");
}
vm.Apply(changing, 10); Assert(vm.Stale(5011) && !vm.Stale(5010), "age threshold"); vm.Apply(changing, 5011); Assert(!vm.Stale(5012), "unchanged but fresh");
Assert(Dashboard.Driver(new() { ["Модель"] = "NVIDIA GeForce", ["Драйвер"] = "32.0.16.2101" }) == "621.01", "driver translation");
Assert(Dashboard.Driver(new() { ["Модель"] = "Intel", ["Драйвер"] = "32.0.16.2101" }) == "32.0.16.2101", "no false conversion");
var probe = Network.Disabled(); Assert(probe.N("Потери %") == null && probe.N("Отправлено") == null, "disabled probe");
Network.Metrics(probe, 0, [], 2); Assert(probe.N("Среднее мс") == null && probe.N("Потери %") == null, "error no zero");
Network.Metrics(probe, 2, [0, 0], 0); Assert(probe.N("Потери %") == 0 && probe.N("Среднее мс") == null && probe.N("Получено") == 2, "submillisecond");
Network.Metrics(probe, 4, [10, 20], 0); Assert(probe.N("Потери %") == 50 && probe.N("Среднее мс") == 15, "packet metrics");
Assert(Audit.Complete, "Embedded IntelMSR, LPC and ISA modules");
Assert(Hardware.IsCore("P-Core #1") && Hardware.IsCore("E-Core 3") && !Hardware.IsCore("CPU Core #1 Distance to TjMax"), "core temperatures");
PowerValidation power = new();
Row reading = new();
for (int i = 0; i < 5; i++)
{
    reading = new() { ["CPU Вт"] = "0", ["GPU %"] = "0", ["GPU об/мин"] = "0" };
    Sensors.Validate(reading, power);
    Assert(reading["CPU Вт"] == null && reading.N("GPU %") == 0 && reading.N("GPU об/мин") == 0, "selective zero");
}
Assert(power.Warning && power.Check(25) == 25 && !power.Warning, "persistent zero and recovery");
Assert(Analysis.TpmStatus(null) != Analysis.TpmStatus("AccessDenied"), "TPM");
foreach (bool readable in new[] { false, true })
{
    var d = readable ? Crash("1001", "BSOD", "0x403") : new Row { ["BugCheck"] = NA, ["Доступ"] = "UnauthorizedAccessException" };
    d["Изменён"] = "2026-01-01 09:59:55";
    List<Block> blocks = [new("BSOD", [d]), new("System", [Crash("1001", "BSOD", "0x403")])];
    Analysis.Prepare(blocks, new());
    Assert(blocks[0].Rows.Count == 1 && blocks[0].Rows.Single().S("Уверенность").StartsWith(readable ? "Высокая" : "Вероятная"), "dump confidence");
    Assert(Rules.Analyze(blocks).Single(x => x.Id == "LOG-BSOD").Value == "1", "only one crash");
}
List<Block> orphan = [new("BSOD", [new() { ["BugCheck"] = NA }]), new("System", [])];
Analysis.Prepare(orphan, new()); Assert(orphan[0].Rows.Count == 0, "unreadable alone");
Row Event(string code, string ts) => new() { ["Код"] = code, ["Дата"] = "2026-01-01 " + ts, ["Описание"] = code == "12" ? "Загрузка системы" : "Некорректное выключение" };
Assert(Analysis.Correlate([Event("12","10:00:00"),Event("6008", "10:00:02"), Event("41", "10:00:05")]).Count == 1, "same restart");
Assert(Analysis.Correlate([Event("6008", "10:00:02"), Event("12", "10:00:04"), Event("41", "10:00:05")]).Count == 2, "different boots");
Assert(Analysis.Correlate([Event("6008", "10:00:02"), Event("41", "10:00:04"), Event("41", "10:00:05")]).Count == 3, "ambiguous boots");
Report demo = new("199", "Демонстрационные данные. Игра закрывается под нагрузкой.", "Пример • вылетают игры", 30, new DateTime(2026, 12, 25, 10, 30, 0), data, Rules.Analyze(data));
Assert(!Export.Html(demo with { Comment = "<script>alert(1)</script>" }).Contains("<script>"), "xss");
Assert((await Run(new("oops", () => throw new Exception()))).Error != null, "isolation");
var diagnostic = Audit.Make("Open выполнен", [], [new("GpuNvidia", "Fan", "/gpu/fan/0", "Fan", 0, "LHM", ""), new("Cpu", "Temperature", "/cpu/temp/0", "CPU", null, "LHM", "Датчик возвращает null")], ["IntelMSR.IsLoaded = false"]) with { PawnIO = new("2.2.0", "запущен", "Устройство не найдено", 2, "Не требовался"), ModuleStatus = new() { ["IntelMSR"] = "Модуль недоступен" } };
Assert(diagnostic.SensorCount == 2 && diagnostic.AvailableCount == 1 && diagnostic.MissingCount == 1, "0 RPM vs null");
Assert(diagnostic.Text().Contains("Win32 2") && diagnostic.Text().Contains("IntelMSR.IsLoaded = false"), "SCM running without interface");
var captured = demo with { HardwareDiagnostics = diagnostic, DirectPolling = true };
var suspicious = captured with { HardwareDiagnostics = diagnostic with { Sensors = [high] } };
StableChecks.Run(Assert, captured, high);
var compact = Export.ForExport(suspicious, false);
Assert(compact.HardwareDiagnostics.AvailableCount == 0 && compact.HardwareDiagnostics.SuspiciousCount == 1 && !System.Text.Json.JsonSerializer.Serialize(compact).Contains("2.608") && Export.ForExport(suspicious, true).HardwareDiagnostics.Sensors[0].RawValue == 2.608, "two reports");
foreach (var sample in new[] { compact, captured })
{
    using var document = System.Text.Json.JsonDocument.Parse(Export.Serialize(sample));
    var fields = document.RootElement;
    Assert(fields.GetProperty("Author").GetString() == "Tsukuyomi" && fields.GetProperty("AppVersion").GetString() == Core.Version, "JSON author and version");
    var markup = Export.Html(sample);
    Assert(markup.Contains("© 2026 Tsukuyomi — XPC Diagnostic") && markup.Contains("Diagnostic · " + Core.Version + "</h2>"), "HTML credit and version");
}
var saved = System.Text.Json.JsonSerializer.SerializeToElement(captured);
Assert(saved.GetProperty("HardwareDiagnostics").GetProperty("PawnIO").GetProperty("OpenError").GetInt32() == 2 && saved.GetProperty("DirectPolling").GetBoolean() && saved.TryGetProperty("FallbackSources", out _), "hardware JSON");
Console.WriteLine($"Passed {n}");
if (args.Contains("--demo")) File.WriteAllText("Example.html", Export.Html(demo));
if (args.Contains("--direct-opt-in"))
{
    Hardware.Enabled = true;
    try
    {
        for (int i = 0; i < 6; i++)
        {
            var readingNow = await Task.Run(Hardware.Read).WaitAsync(TimeSpan.FromSeconds(15));
            var state = Hardware.State;
            Console.WriteLine($"{state.Initialization} • {state.Driver} • devices {state.Devices.Length}, sensors {state.Sensors.Length}, errors {string.Join(",", state.Errors)}");
            Console.WriteLine(string.Join(" ", new[] { "CPU °C", "CPU МГц", "CPU Вт", "CPU об/мин", "GPU память °C" }.Select(k => k + "=" + (readingNow.N(k) switch { null => "null", 0 => "zero", _ => "present" }))));
            await Task.Delay(1000);
        }
    }
    finally { await Task.Run(Hardware.Close).WaitAsync(TimeSpan.FromSeconds(4)); }
}
if (args.Contains("--auto"))
{
    var stages = new List<string>();
    if (args.Contains("--continuous")) await Hardware.Begin();
    var r = await Scan.Start(0, 7, false, "", "", new Stages(stages), false, true, null, true);
    if (args.Contains("--continuous")) { Assert(Hardware.Enabled, "continued after RAM scan"); Hardware.Close(); }
    var hw = r.HardwareDiagnostics;
    var frames = r.Data.Single(b => b.Title == "Датчики").Rows;
    var evidence = new List<string>{
    $"Admin={r.Administrator}; automatic={r.DirectPolling}; released={!Hardware.Enabled}; stages={stages.Distinct().Count()}",
    $"PawnIO {hw.PawnIO}; modules="+string.Join(",",hw.ModuleStatus),
    $"Sensor count={hw.SensorCount}; available={hw.AvailableCount}; errors="+string.Join(", ",hw.Errors)};
    foreach (var k in Sensors.Keys) evidence.Add($"{k}: {frames.MaxN(k)?.ToString("F2") ?? "null"}");
    evidence.Add($"Reliable={hw.ReliableCount}, suspect={hw.SuspiciousCount}, missing={hw.MissingCount}");
    evidence.AddRange(hw.Sensors.Where(c => c.SensorType == "Fan" || c.QualityStatus != Quality.Valid).Select(c => $"{c.SensorIdentifier} {c.Model} {c.Name} {c.RawValue} {c.Role} {c.QualityStatus} {c.Reason}"));
    evidence.AddRange(r.Data.Where(b => b.Title is Applications.Title or Applications.Details or "Вентиляторы" or "Реестр устройств" or "Сетевые интерфейсы" or Insights.Timeline or Insights.Advice or "PawnIO").Select(b => $"{b.Title} {b.Rows.Count} {b.Error}"));
    evidence.AddRange(r.Data.Where(b => b.Title == "ОЗУ • Текущие тайминги").SelectMany(b => b.Rows).Where(x => x.N("Значение") != null).Select(x => x.S("Параметр") + " " + x.S("Значение")));
    foreach (var b in r.Data.Where(b => b.Title is "Подключения дисков" or "Датчики GPU" or "Телеметрия GPU" or "Приложения" or "Сетевые интерфейсы" or "Накопители")) evidence.Add(b.Title + " count=" + b.Rows.Count + " keys=" + string.Join(",", b.Rows.SelectMany(x => x.Keys).Distinct()));
    foreach (var mode in new[] { false, true }) evidence.Add($"extended={mode} bytes=" + System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Export.ForExport(r, mode), new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Length);
    Console.WriteLine(string.Join("\n", evidence));
    if (args.Contains("--evidence")) File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "sensor-evidence.txt"), evidence);
    Assert(r.DirectPolling && !Hardware.Enabled && stages.Distinct().Count() == 10, "automation");
}
if (args.Contains("--smoke"))
{
    var result = await Scan.Start(1, 30, false, "", "", new Progress<(int, string)>(), false, false);
    Assert(result.Data.Count(b => b.Title.StartsWith(RamReport.Prefix)) == 7, "RAM sections");
    Assert(result.Data.Single(b => b.Title == RamReport.Prefix + RamReport.Monitor).Rows.Any(x => x.S("Параметр") == "Лимит" && x.N("Значение") > 0), "commit limit");
    Assert(Export.Html(result).Contains("ОЗУ • Общая информация"), "RAM HTML");
    Assert(!result.Data.Where(b => b.Title == "Память").SelectMany(b => b.Rows).Any(r => r.ContainsKey("SN")), "serial redaction");
    Assert(!result.Data.Any(b => b.Title == "Автозагрузка" || b.Rows.Any(r => r.ContainsKey("Процесс"))), "privacy");
    foreach (var row in result.Data.Single(b => b.Title == Sources.Title).Rows.Where(x => x["Результат"] == "Резервный источник" || x["Раздел"] == "Сеть")) Console.WriteLine(string.Join(" | ", row.Values));
    Console.WriteLine("BSOD count=" + result.Checks.Single(f => f.Id == "LOG-BSOD").Value + " admin=" + result.Administrator + " standalone dumps=" + result.Data.Count(b => b.Title == "Непривязанный дамп"));
    Console.WriteLine("PnP=" + result.Data.Find(b => b.Title == "Устройства").Rows.Count + " SMART=" + result.Checks.Single(f => f.Id == "SMART").Level);
    Assert(result.Data.Any(b => b.Title == "Процессор" && b.Rows.Count > 0), "cpu");
}
var dest = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
Export.Save(demo, dest, true, true, true);
using (var archive = System.IO.Compression.ZipFile.OpenRead(Directory.GetFiles(dest, "*.zip").Single()))
{
    Assert(archive.Entries.Count == 2, "zip");
    using var json = System.Text.Json.JsonDocument.Parse(archive.Entries.Single(e => e.Name.EndsWith(".json")).Open());
    Assert(json.RootElement.GetProperty("Order").GetString() == "199", "json");
    Assert(archive.Entries.Single(e => e.Name.EndsWith(".html")).Length > 2000, "html");
}
foreach (var ext in new[] { ".zip", ".json", ".html" }) File.Delete(Path.Combine(dest, Export.Name(demo) + ext));
Directory.Delete(dest);
Exception failure = null;
Thread ui = new(() =>
{
    try
    {
        Dashboard window = new();
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var show = typeof(Dashboard).GetMethod("ShowPage", flags);
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        var before = proc.TotalProcessorTime;
        var begin = GC.GetTotalMemory(true);
        var now = DateTime.Now;
        for (int i = 0; i < 86400; i++) window.Append(now.AddSeconds(i), Sensors.Keys.Select((k, j) => (double?)(i % 100)).ToArray());
        var retained = GC.GetTotalMemory(true) - begin;
        Console.WriteLine($"24h synthetic • retained {retained} bytes • CPU {(proc.TotalProcessorTime - before).TotalMilliseconds} ms");
        Assert(retained < 24000000, "bounded history");
        var simulated = demo with { Data = [.. demo.Data] };
        simulated.Data.Add(new(Applications.Title, [new() { ["Приложение"] = "app", ["Процессов"] = "1" }]));
        RamReport.Build(simulated.Data, RamProbe.Parse(["Chipset", "Memory Type\tDDR4", "Memory Frequency\t1600 MHz", "Memory SPD", "DIMM #\t1", "JEDEC #1\t16.0-18-18-36-74 @ 1600 MHz"]));
        foreach (bool expert in new[] { false, true })
            foreach (var snapshot in new Report[] { null, simulated })
            {
                typeof(Dashboard).GetField("expert", flags).SetValue(window, expert);
                typeof(Dashboard).GetField("report", flags).SetValue(window, snapshot);
                for (int i = 0; i < 33; i++)
                {
                    show.Invoke(window, [i]);
                    var root = (System.Windows.FrameworkElement)((System.Windows.Controls.Viewbox)window.Content).Child;
                    foreach (double factor in new[] { 1, 1.25, 1.5, 1.75, 2 })
                    {
                        int w = (int)(1920 / factor), h = (int)(1080 / factor);
                        if(args.Contains("--matrix") && expert && snapshot!=null)
                            foreach(var (width,height) in new[]{(1280,720),(1366,768),(1920,1080),(2560,1440),(3840,2160)})
                            {
                                root.Width=Math.Max(840,width/factor);root.Height=Math.Max(540,height/factor);
                                var size=new System.Windows.Size(root.Width,root.Height);
                                root.Measure(size);root.Arrange(new System.Windows.Rect(size));root.UpdateLayout();
                                for(int pass=0;pass<6&&!root.IsArrangeValid;pass++)
                                {
                                    root.Measure(size);root.Arrange(new System.Windows.Rect(size));root.UpdateLayout();
                                }
                                Assert(root.IsArrangeValid,$"arrange {i} {width} {factor}");
                            }
                        root.Width = w; root.Height = h;
                        root.Measure(new System.Windows.Size(w, h)); root.Arrange(new System.Windows.Rect(0, 0, w, h)); root.UpdateLayout();
                        if (args.Contains("--render") && expert && factor == 1.5 && snapshot != null)
                        {
                            window.PrepareScreenshot();root.UpdateLayout();
                            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                            bmp.Render(root);
                            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                            using var dest = File.Create("Tests/obj/layout" + i + ".png"); encoder.Save(dest);
                        }
                    }
                }
            }
        window.CheckArchive(simulated,Assert);
        window.Close();
    }
    catch (Exception e) { failure = e; }
});
ui.SetApartmentState(ApartmentState.STA); ui.Start(); ui.Join();
Assert(failure == null, "WPF: " + failure);
Console.WriteLine($"Passed {n}");
class Stages(List<string> steps) : IProgress<(int, string)>
{
    public void Report((int, string) item) => steps.Add(item.Item2);
}




