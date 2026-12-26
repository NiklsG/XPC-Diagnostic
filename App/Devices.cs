static class Devices
{
    public static List<Row> Read()
    {
        var rows = Q("Win32_PnPEntity", "DeviceID=Join|Name=Устройство|Manufacturer=Производитель|ConfigManagerErrorCode=Код|HardwareID=Hardware ID|PNPClass=Класс|Present=Есть|Service=Служба");
        Dictionary<string, Row> drivers = new(StringComparer.OrdinalIgnoreCase);
        try { foreach (var d in Q("Win32_PnPSignedDriver", "DeviceID=Join|DriverVersion=Версия|DriverDate=Дата|Manufacturer=Производитель")) if (d.S("Join") != NA) drivers.TryAdd(d.S("Join"), d); } catch { }
        foreach (var r in rows)
        {
            var key = r.S("Join"); r.Remove("Join"); if (r.S("Класс").Equals("Display", StringComparison.OrdinalIgnoreCase) && key != NA) Links.Read(key, r); if (drivers.TryGetValue(key, out var d))
            {
                r["Версия"] = d.S("Версия"); r["Дата драйвера"] = d.S("Дата"); if (r.S("Производитель") == NA) r["Производитель"] = d.S("Производитель");
            }
            r["Hardware ID"] = r.S("Hardware ID").Split(", ")[0];
            r["Виртуальное"] = Val(Regex.IsMatch(r.S("Устройство") + " " + r.S("Служба"), "(?i)virtual|vpn|wintun|wireguard|hyper-v|vmware|vbox|tap-windows"));
            r["Состояние"] = Classify(r);
        }
        return rows;
    }
    public static string Classify(Row r) => r.S("Есть") == "Нет" || r.N("Код") == 45 ? "Нет в системе" : r.N("Код") switch
    {
        22 => "Отключено • причина неизвестна",
        28 => "Отсутствует драйвер",
        10 or 31 or 43 => "Ошибка запуска или работы",
        0 when r.S("Виртуальное") == "Да" => "Виртуальное устройство",
        0 when r.S("Устройство") == NA => "Неопознанное устройство",
        0 => "Исправно",
        null => NA,
        _ => "Ошибка устройства"
    };
    public static List<Row> PawnStatus()
    {
        Row r = new() { ["Служба"] = Audit.Driver() };
        try
        {
            var dir = Path.Combine(Environment.SystemDirectory, "DriverStore", "FileRepository");
            r["Driver Store"] = Directory.EnumerateDirectories(dir, "pawnio.inf_*").Any(p => File.Exists(Path.Combine(p, "pawnio.inf"))) ? "Пакет найден" : "Пакет не найден";
        }
        catch (Exception ex) { r["Driver Store"] = Audit.Error(ex); }
        try
        {
            var pnp = Q("Win32_PnPEntity", "Present|ConfigManagerErrorCode", where: "Service='PawnIO'");
            r["PnP"] = pnp.Count == 0 ? "Регистрация не найдена" : string.Join(", ", pnp.Select(x => x.S("Present") + " • код " + x.S("ConfigManagerErrorCode")));
        }
        catch (Exception ex) { r["PnP"] = Audit.Error(ex); }
        return [r];
    }
    public static void Split(List<Block> data)
    {
        var all = data.Find(x => x.Title == "Устройства"); if (all == null) return;
        var devices = all.Rows.ToList();
        data.Add(new("Реестр устройств", devices, all.Error));
        if (!data.Any(b => b.Title == "Драйверы")) data.Add(new("Драйверы", devices.Where(r => r.S("Версия") != NA).ToList(), all.Error));
    }
}
