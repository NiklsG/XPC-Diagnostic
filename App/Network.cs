using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
static class Network
{
    static IEnumerable<NetworkInterface> Active() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback);
    public static List<Row> Settings() => Active().Select(n =>
    {
        var p = n.GetIPProperties();
        return new Row { ["Модель"] = Clean(n.Description), ["Тип"] = n.NetworkInterfaceType.ToString(), ["Мбит/с"] = (n.Speed / 1000000).ToString(), ["DHCP"] = n.Supports(NetworkInterfaceComponent.IPv4) ? Val(p.GetIPv4Properties().IsDhcpEnabled) : NA, ["DNS настроен"] = Val(p.DnsAddresses.Count > 0) };
    }).ToList();
    [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint address, out uint index);
    public static Row Disabled() => new() { ["Статус"] = "Проверка отключена", ["Шлюз"] = "Проверка не выполнялась", ["DNS"] = "Проверка не выполнялась", ["Отправлено"] = null, ["Получено"] = null, ["Потери %"] = null, ["Среднее мс"] = null };
    public static void Metrics(Row r, int sent, List<long> times, int errors)
    {
        r.Put("Отправлено", sent); r.Put("Получено", times.Count); r.Put("Ошибок измерения", errors);
        r["Статус"] = errors > 0 ? "Ошибка измерения" : sent == 0 ? "Проверка не выполнялась" : times.Count == 0 ? "Нет ответов ICMP" : "Успешное измерение";
        r["Потери %"] = null; r["Среднее мс"] = null;
        if (sent > 0) r.Put("Потери %", 100.0 * (sent - times.Count) / sent);
        if (times.Count > 0)
        {
            if (times.All(t => t == 0)) r["Задержка"] = "Менее 1 мс по таймеру ICMP";
            else r.Put("Среднее мс", times.Average());
        }
    }
    public static List<Row> Probe()
    {
        var r = Disabled(); r["Статус"] = "Проверка не выполнялась";
        var target = IPAddress.Parse("1.1.1.1");
        using var ping = new Ping();
        try
        {
            if (GetBestInterface(BitConverter.ToUInt32(target.GetAddressBytes()), out var index) != 0)
            {
                r["Маршрут"] = "Нет маршрута IPv4"; return [r];
            }
            var adapter = Active().FirstOrDefault(n => n.Supports(NetworkInterfaceComponent.IPv4) && n.GetIPProperties().GetIPv4Properties()?.Index == index);
            r["Маршрут"] = adapter == null ? NA : Clean(adapter.Description) + " • " + adapter.NetworkInterfaceType;
            var gw = adapter?.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            if (gw == null) r["Шлюз"] = "Проверка не выполнялась • для маршрута не найден шлюз IPv4";
            else
            {
                var reply = ping.Send(gw, 850);
                r["Шлюз"] = reply.Status == IPStatus.Success ? "Успешное измерение" : "Шлюз недоступен по ICMP • " + reply.Status;
            }
        }
        catch (Exception e) { r["Шлюз"] = "Ошибка измерения • " + e.GetType().Name; }
        List<long> times = []; int sent = 0, errors = 0;
        for (int i = 0; i < 6; i++) try
            {
                var reply = ping.Send(target, 800); sent++;
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
                Thread.Sleep(100);
            }
            catch { errors++; }
        Metrics(r, sent, times, errors);
        try { r["DNS"] = Dns.GetHostAddressesAsync("example.com").WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult().Length > 0 ? "Успешное измерение" : "Нет ответа"; }
        catch (Exception e) { r["DNS"] = "Ошибка измерения • " + e.GetType().Name; }
        return [r];
    }
    [DllImport("wlanapi")] static extern int WlanOpenHandle(int version, nint reserved, out int v, out nint h);
    [DllImport("wlanapi")] static extern int WlanEnumInterfaces(nint h, nint reserved, out nint data);
    [DllImport("wlanapi")] static extern int WlanQueryInterface(nint h, ref Guid id, int op, nint reserved, out int size, out nint data, out int type);
    [DllImport("wlanapi")] static extern void WlanFreeMemory(nint p);
    [DllImport("wlanapi")] static extern int WlanCloseHandle(nint h, nint reserved);
    public static List<Row> Wifi()
    {
        List<Row> rows = [];
        if (WlanOpenHandle(2, 0, out _, out var h) != 0) return rows;
        try
        {
            if (WlanEnumInterfaces(h, 0, out var ptr) != 0) return rows;
            try
            {
                for (int i = 0; i < Marshal.ReadInt32(ptr); i++)
                {
                    var p = ptr + 8 + i * 532;
                    var id = Marshal.PtrToStructure<Guid>(p);
                    Row r = new() { ["Адаптер"] = Clean(Marshal.PtrToStringUni(p + 16)), ["Подключён"] = Val(Marshal.ReadInt32(p, 528) == 1) };
                    if (WlanQueryInterface(h, ref id, 7, 0, out var size, out var info, out _) == 0)
                    {
                        try
                        {
                            if (size >= 580)
                            {
                                var signal = Marshal.ReadInt32(info, 576);
                                if (signal is >= 0 and <= 100) r.Put("Сигнал %", signal);
                                r["Диапазон по PHY"] = Marshal.ReadInt32(info, 568) switch { 4 or 6 => "2,4 ГГц", 5 or 8 => "5 ГГц", _ => NA };
                            }
                        }
                        finally { WlanFreeMemory(info); }
                    }
                    if (WlanQueryInterface(h, ref id, 8, 0, out _, out var ch, out _) == 0)
                    {
                        try { r.Put("Канал", Marshal.ReadInt32(ch)); } finally { WlanFreeMemory(ch); }
                    }
                    rows.Add(r);
                }
            }
            finally { WlanFreeMemory(ptr); }
        }
        finally { WlanCloseHandle(h, 0); }
        return rows;
    }
}
