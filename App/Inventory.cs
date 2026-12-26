using System.Runtime.InteropServices;
static class Inventory
{
    [DllImport("kernel32.dll")] static extern bool GetFirmwareType(out int type);
    static List<Row> Ram()
    {
        var rows = Q("Win32_PhysicalMemory", "DeviceLocator=Слот|Manufacturer=Производитель|PartNumber=Артикул|Capacity|SMBIOSMemoryType=Тип|ConfiguredClockSpeed=Настроено MT/s|Speed=SMBIOS MT/s|ConfiguredVoltage=мВ|BankLabel=Банк|DataWidth=Ширина данных|TotalWidth=Полная ширина|Attributes=Ранг|SerialNumber=SN");
        foreach (var r in rows)
        {
            if (r.Remove("SN", out var serial) && serial != NA && !Regex.IsMatch(serial, "(?i)^(0+|F+|unknown|none|default string)$")) r.Serial = serial;
            if (r.N("Ранг") is double attr) r["Ранг"] = ((int)attr & 15).ToString();
            foreach (var k in new[] { "SMBIOS MT/s", "Настроено MT/s", "Ширина данных", "Полная ширина", "Ранг" }) if (r.N(k) is 0 or 65535) r[k] = NA;
            r.Scale("Capacity", "ГиБ", 1073741824);
            r["Тип"] = r.S("Тип") switch { "24" => "DDR3", "26" => "DDR4", "34" => "DDR5", "30" => "LPDDR4", "35" => "LPDDR5", _ => NA };
            if (r.S("мВ") == "0") r["мВ"] = NA;
        }
        return rows;
    }
    static List<Row> OS()
    {
        var rows = Q("Win32_OperatingSystem", "Caption=Windows|Version=Версия|BuildNumber=Сборка|InstallDate=Установка|LastBootUpTime=Загрузка|TotalVisibleMemorySize|FreePhysicalMemory");
        foreach (var r in rows)
        {
            r.Put("Занято %", 100 - 100 * r.N("FreePhysicalMemory") / r.N("TotalVisibleMemorySize"));
            r.Put("Занято ГиБ", (r.N("TotalVisibleMemorySize") - r.N("FreePhysicalMemory")) / 1048576);
            r.Scale("FreePhysicalMemory", "Доступно ГиБ", 1048576); r.Scale("TotalVisibleMemorySize", "Всего ГиБ", 1048576);
            r["Время работы"] = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\.hh\:mm\:ss");
            r["Загрузка ОС"] = GetFirmwareType(out int t) ? t switch { 1 => "Legacy", 2 => "UEFI", _ => NA } : NA;
            const string sys = @"LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\";
            r["Secure Boot"] = Reg(sys + @"SecureBoot\State", "UEFISecureBootEnabled");
            r["HAGS (настройка)"] = Reg(sys + "GraphicsDrivers", "HwSchMode") switch { "2" => "Вкл", "1" => "Выкл", _ => NA };
            r["Игровой режим"] = Reg(@"CURRENT_USER\Software\Microsoft\GameBar", "AutoGameModeEnabled");
        }
        return rows;
    }
    static List<Row> Volumes()
    {
        var list = Q("Win32_LogicalDisk", "DeviceID=Том|FileSystem=ФС|Size|FreeSpace", where: "DriveType=3");
        foreach (var r in list)
        {
            r["Системный"] = Val(Environment.SystemDirectory.StartsWith(r.S("Том"), StringComparison.OrdinalIgnoreCase));
            r.Put("Свободно %", 100 * r.N("FreeSpace") / r.N("Size"));
            r.Scale("Size", "ГиБ", 1073741824); r.Scale("FreeSpace", "Свободно ГиБ", 1073741824);
        }
        return list;
    }
    static List<Row> Disks()
    {
        var list = Q("MSFT_PhysicalDisk", "DeviceId=Диск|Manufacturer=Производитель|Model=Модель|MediaType=Тип|BusType=Шина|HealthStatus=Здоровье|Size", Storage);
        foreach (var r in list)
        {
            r.Scale("Size", "ГиБ", 1073741824);
            r["Тип"] = r.S("Тип") switch { "3" => "HDD", "4" => "SSD", _ => NA };
            r["Шина"] = r.S("Шина") switch { "17" => "NVMe", "11" => "SATA", "7" => "USB", "8" => "RAID", _ => NA };
            r["Здоровье"] = r.S("Здоровье") switch { "0" => "Норма", "1" => "Внимание", "2" => "Плохо", _ => NA };
        }
        return list;
    }
    static List<Row> Processes(string field)
    {
        var rows = Q("Win32_PerfFormattedData_PerfProc_Process", "Name=Процесс|PercentProcessorTime|WorkingSetPrivate|IDProcess", where: "IDProcess>0 AND Name<>'_Total'");
        foreach (var r in rows) { r.Scale("WorkingSetPrivate", "МиБ", 1048576); r.Scale("PercentProcessorTime", "ЦП %", Environment.ProcessorCount); r.Remove("IDProcess"); }
        return rows.OrderByDescending(r => r.N(field)).Take(10).ToList();
    }
    static List<Row> Updates()
    {
        var list = Q("Win32_QuickFixEngineering", "HotFixID=KB|InstalledOn=Дата");
        return list.Where(r => (DateTime.TryParse(r.S("Дата"), CultureInfo.GetCultureInfo("en-US"), out var d) || DateTime.TryParse(r.S("Дата"), out d)) && d >= DateTime.Today.AddDays(-30)).ToList();
    }
    public static List<Job> Jobs(bool quick)
    {
        List<Job> jobs = [
         new("Процессор",()=>Q("Win32_Processor","Name=Модель|Manufacturer=Производитель|NumberOfCores=Ядра|NumberOfLogicalProcessors=Потоки|MaxClockSpeed=WMI MaxClockSpeed МГц|CurrentClockSpeed=Текущая МГц|LoadPercentage=Загрузка %|L2CacheSize=L2 КиБ|L3CacheSize=L3 КиБ|VirtualizationFirmwareEnabled=Виртуализация")),
   new("Видеокарта",()=>Q("Win32_VideoController","Name=Модель|AdapterCompatibility=Производитель|DriverVersion=Драйвер|DriverDate=Дата|CurrentHorizontalResolution=Ширина|CurrentVerticalResolution=Высота|CurrentRefreshRate=Гц")),
   new("Память",Ram),new("Плата",()=>Q("Win32_BaseBoard","Manufacturer=Производитель|Product=Модель|Version=Ревизия")),
   new("Windows",OS),new("Тома",Volumes),new("Накопители",Disks),
   new("Подкачка",()=>Q("Win32_PageFileUsage","AllocatedBaseSize=Размер МиБ|CurrentUsage=Занято МиБ|PeakUsage=Пик МиБ")),
   new("Устройства",()=>Q("Win32_PnPEntity","Name=Устройство|ConfigManagerErrorCode=Код|HardwareID=Hardware ID|PNPClass=Класс",where:"Present=True AND ConfigManagerErrorCode<>0")),
   new("SMART",()=>Q("MSStorageDriver_FailurePredictStatus","PredictFailure=Прогноз отказа|Reason=Причина",@"root\wmi")),
   new("Ресурс дисков",Reliability),
   new("Телеметрия GPU",Sensors.Nvml),new("Счётчик видеопамяти",Sensors.GpuMemory),new("Датчики LibreHardwareMonitor",Sensors.External),
   new("Видеопамять DXGI",Native.Graphics),new("NVMe SMART",Native.Nvme),new("Экраны",Native.Displays),
   new("Профили сети",()=>Q("MSFT_NetConnectionProfile","NetworkCategory=Категория (0 общедоступная, 1 частная, 2 домен)|IPv4Connectivity=Связь IPv4|IPv6Connectivity=Связь IPv6",@"root\StandardCimv2")),
   new("Сеть",()=>Q("MSFT_NetAdapter","InterfaceDescription=Адаптер|DriverVersion=Драйвер|MediaConnectState=Связь (1 подключено)|ReceiveLinkSpeed=Бит/с|NdisPhysicalMedium=Среда (9 Wi-Fi, 14 Ethernet)",@"root\StandardCimv2")),
   new("RAM • топ 10",()=>Processes("МиБ"))];
        jobs.Add(new("Слоты", () => Q("Win32_PhysicalMemoryArray", "MemoryDevices=Всего слотов|MemoryErrorCorrection=Код коррекции", where: "Use=3")));
        if (quick) return jobs;
        jobs.AddRange([

   new("BIOS",()=>Q("Win32_BIOS","SMBIOSBIOSVersion=Версия|ReleaseDate=Дата")),
   new("TPM",()=>Q("Win32_Tpm","SpecVersion=Версия|IsEnabled_InitialValue=Включён|IsActivated_InitialValue=Активен",@"root\cimv2\Security\MicrosoftTpm")),
   new("Разделы",()=>Q("Win32_DiskPartition","DiskIndex=Диск|Index=Раздел|Type=Тип|Size=Байт|BootPartition=Загрузочный")),
   new("Блок питания",()=>Q("Win32_PowerSupply","Name=Название|Model=Модель|TotalOutputPower=мВт")),
   new("Мониторы",()=>Q("WmiMonitorID","ManufacturerName=Производитель|UserFriendlyName=Модель",@"root\wmi","Active=True")),
   new("Подключения",()=>Q("WmiMonitorConnectionParams","VideoOutputTechnology=Выход (5 HDMI, 10 DP, 11 eDP)",@"root\wmi","Active=True")),
   new("Активация",()=>Q("SoftwareLicensingProduct","Name=Редакция|LicenseStatus=Статус (1 активирована)",where:"ApplicationID='55c92734-d682-4d71-983e-d6ec3f16059f' AND PartialProductKey IS NOT NULL")),
   new("Питание",Native.Power),
   new("Защитник",()=>Q("MSFT_MpComputerStatus","AntivirusEnabled=Антивирус|RealTimeProtectionEnabled=Защита в реальном времени",@"root\Microsoft\Windows\Defender")),
   new("VBS",()=>Q("Win32_DeviceGuard","VirtualizationBasedSecurityStatus=VBS (2 работает)|SecurityServicesRunning=Службы (2 целостность памяти)",@"root\Microsoft\Windows\DeviceGuard")),
   new("Обновления • 30 дней",Updates),
   new("Автозагрузка",()=>Q("Win32_StartupCommand","Name=Название")),
   new("ЦП • топ 10",()=>Processes("ЦП %")),
   new("Драйверы",()=>Q("Win32_PnPSignedDriver","DeviceName=Устройство|DeviceClass=Класс|Manufacturer=Производитель|DriverVersion=Версия|DriverDate=Дата",where:"DeviceClass='DISPLAY' OR DeviceClass='NET' OR DeviceClass='MEDIA' OR DeviceClass='Bluetooth' OR DeviceClass='SYSTEM'")),
   new("Частоты Wi-Fi",WifiBand),new("IP • настройки",Network.Settings),new("Wi-Fi",Network.Wifi)
        ]);
        return jobs;
    }
    static List<Row> WifiBand()
    {
        List<Row> result = [];
        using var query = new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName,Ndis80211Config FROM MSNdis_80211_Configuration WHERE Active=True");
        using var results = query.Get();
        foreach (System.Management.ManagementObject obj in results) using (obj)
        {
            if (obj["Ndis80211Config"] is not System.Management.ManagementBaseObject cfg) continue;
            var khz = Convert.ToUInt32(cfg["DSConfig"]);
            string band = khz switch { >= 2400000 and <= 2500000 => "2,4 ГГц", >= 4900000 and < 5925000 => "5 ГГц", >= 5925000 and <= 7125000 => "6 ГГц", _ => NA };
            result.Add(new() { ["Адаптер"] = Val(obj["InstanceName"]), ["Диапазон"] = band });
        }
        return result;
    }
    public static List<Row> Reliability() => Q("MSFT_StorageReliabilityCounter", "DeviceId=Диск|Temperature=°C|Wear=Износ %|PowerOnHours=Часы|StartStopCycleCount=Циклы запуска|ReadErrorsTotal=Ошибки чтения|WriteErrorsTotal=Ошибки записи", Storage);
}
