using System.Text.Json;

static class StableChecks
{
    internal static void Run(Action<bool,string> check, Report report, Channel rejected)
    {
        check(Library.All.All(a=>Library.Search(a.Hex).Any(b=>b.code==a.code) && Library.Search(a.code.ToString()).Any(b=>b.code==a.code) && Library.Search(a.name).Any(b=>b.code==a.code)), "catalog lookup");
        var hw = report.HardwareDiagnostics;
        var unsupported = Quality.Evaluate(hw.Sensors[1] with { Reason = "Датчик не поддерживается • NotSupportedException" }, "CPU", "", DateTime.Now);
        var fan = Quality.Evaluate(hw.Sensors[0] with { Source = "NVML" }, "GPU", "", DateTime.Now);
        check(fan.Role == "GPU FAN" && fan.Value == 0, "fan stop");
        check(Quality.Fan("SYS2 FAN", false) == "SYS FAN" && Quality.Fan("Fan #1", false) == "Неопознанный канал", "fan placement");
        hw = hw with { Sensors = [fan, hw.Sensors[1], rejected, unsupported] };
        foreach (bool expert in new[] {true,false})
        {
            var r = Export.ForExport(report with { HardwareDiagnostics = hw }, expert);
            var parsed = JsonDocument.Parse(Export.Serialize(r)).RootElement.GetProperty("HardwareDiagnostics").Deserialize<Snapshot>();
            check(parsed is { SensorCount:4, AvailableCount:1, ReceivedCount:2, ReliableCount:1, SuspiciousCount:1, MissingCount:1, UnsupportedCount:1 }
                && !parsed.Sensors[2].Available && Export.Html(r).Contains(hw.CountsText()), "quality roundtrip");
        }
        check(RamReport.SingleChannel(1).Contains("второй") && !RamReport.SingleChannel(1).Contains("расположение") && RamReport.SingleChannel(2).Contains("расположение"), "DIMM guidance");
        Row vpn = new(){["Код"]="22",["Устройство"]="VPN"};
        Row unknown = new(){["Код"]="28",["Hardware ID"]="PCI\\VEN_1234"};
        Devices.Describe(vpn); Devices.Describe(unknown);
        check(!Analysis.Problem(vpn) && vpn.S("Виртуальное")=="Да" && Analysis.Problem(unknown) && unknown.S("Назначение").Contains("неизвестно"), "device impact");
        List<Block> blocks = [new("Накопители",[],"Invalid Class"),new("NVMe SMART",[new(){["Диск"]="0",["Критические флаги"]="0"}])];
        Analysis.Prepare(blocks,new());
        check(Rules.Analyze(blocks).Single(x=>x.Id=="HEALTH") is {Level:Status.Информация} f && f.Description.Contains("NVMe SMART"), "storage fallback");
        foreach (var type in new[]{"BSOD","Дисковая подсистема","Некорректное выключение","Видеодрайвер"})
        {
            Row row = new(){["Дата"]="2024-01-02",["Событие"]=type};
            var history = Rules.Analyze([new("System",[]),new(Insights.Timeline,[row])],30).Single(x=>x.Id=="LOG-"+type);
            check(history.Level==Status.История && history.Completed && history.Description.Contains("30 дн.") && history.Description.Contains("2024"), "historical "+type);
        }
    }
}
