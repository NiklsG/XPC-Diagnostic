using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
static unsafe class Native
{
    [DllImport("powrprof.dll")] static extern int PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] static extern int PowerReadFriendlyName(nint root, nint scheme, nint subgroup, nint setting, byte[] buffer, ref uint size);
    [DllImport("kernel32")] static extern nint LocalFree(nint p);
    public static List<Row> Power()
    {
        if (PowerGetActiveScheme(0, out var scheme) != 0) return [];
        try
        {
            byte[] buffer = new byte[2048]; uint size = (uint)buffer.Length;
            if (PowerReadFriendlyName(0, scheme, 0, 0, buffer, ref size) != 0) return [];
            return [new() { ["Схема"] = Clean(Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0')) }];
        }
        finally { LocalFree(scheme); }
    }
    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32")] static extern int QueryDisplayConfig(uint flags, ref uint count, byte* paths, ref uint modeCount, byte* modes, nint topology);
    [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(byte* packet);
    public static List<Row> Displays()
    {
        List<Row> list = [];
        if (GetDisplayConfigBufferSizes(2, out var n, out var m) != 0 || n > 128 || m > 1024) return [];
        fixed (byte* paths = new byte[n * 72], modes = new byte[m * 64], info = new byte[420])
        {
            if (QueryDisplayConfig(2, ref n, paths, ref m, modes, 0) != 0) return [];
            for (int i = 0; i < n; i++)
            {
                byte* p = paths + i * 72;
                Row row = new();
                uint index = *(uint*)(p + 12);
                if (index < m && *(uint*)(modes + index * 64) == 1)
                {
                    var source = (uint*)(modes + index * 64 + 16); row["Разрешение"] = $"{source[0]} × {source[1]}";
                }
                if (*(uint*)(p + 52) > 0) row.Put("Гц", *(uint*)(p + 48) / (double)*(uint*)(p + 52));
                row["Выход"] = (*(int*)(p + 36)) switch { 0 => "VGA", 4 => "DVI", 5 => "HDMI", 10 => "DisplayPort", 11 => "eDP", _ => NA };
                Buffer.MemoryCopy(p + 20, info + 8, 12, 12);
                *(int*)info = 2; *(int*)(info + 4) = 420;
                if (DisplayConfigGetDeviceInfo(info) == 0) row["Модель"] = Val(new string((char*)(info + 36), 0, 64).TrimEnd('\0'));
                *(int*)info = 15; *(int*)(info + 4) = 36;
                if (DisplayConfigGetDeviceInfo(info) == 0) row["HDR"] = Val(*(int*)(info + 32) == 2);
                else
                {
                    *(int*)info = 9; *(int*)(info + 4) = 32;
                    if (DisplayConfigGetDeviceInfo(info) == 0) row["Расширенный цвет"] = Val((info[20] & 2) != 0);
                    row["HDR"] = NA;
                }
                list.Add(row);
            }
        }
        return list;
    }
    [DllImport("dxgi")] static extern int CreateDXGIFactory1(ref Guid guid, out nint factory);
    public static List<Row> Graphics()
    {
        Guid id = new("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(ref id, out var factory) != 0) return [];
        List<Row> list = [];
        try
        {
            var next = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(nint**)factory)[12];
            for (uint i = 0; i < 32; i++)
            {
                nint adapter = 0; if (next(factory, i, &adapter) != 0) break;
                try
                {
                    var desc = (delegate* unmanaged[Stdcall]<nint, byte*, int>)(*(nint**)adapter)[10];
                    fixed (byte* data = new byte[320])
                    {
                        if (desc(adapter, data) != 0 || (data[304] & 2) != 0) continue;
                        var sub = *(uint*)(data + 264) & 65535;
                        Row row = new()
                        {
                            ["Адаптер"] = Clean(new string((char*)data, 0, 128).TrimEnd('\0')),
                            ["PCI Subvendor"] = sub.ToString("X4"),
                            ["Партнёр PCI"] = sub switch { 0x1043 => "ASUS", 0x1462 => "MSI", 0x1458 => "Gigabyte", 0x19da => "Zotac", 0x3842 => "EVGA", 0x10de => "NVIDIA", 0x1002 => "AMD", _ => NA }
                        };
                        row.Put("Выделено МиБ", *(ulong*)(data + 272) / 1048576d); list.Add(row);
                    }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return list;
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32")] static extern bool DeviceIoControl(SafeFileHandle h, uint control, byte* input, uint length, byte* output, uint capacity, out uint returned, nint async);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern uint QueryDosDevice(string name, StringBuilder buffer, uint length);
    public static Dictionary<string, string> Volumes()
    {
        var map = new Dictionary<string, string>();
        foreach (var drive in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed || x.DriveType == DriveType.Removable))
        {
            var letter = drive.Name[..2];
            using var h = CreateFile(@"\\.\" + letter, 0, 3, 0, 3, 0, 0);
            fixed (byte* b = new byte[512])
            {
                if (!h.IsInvalid && DeviceIoControl(h, 0x560000, null, 0, b, 512, out var n, 0) && n >= 32 && *(uint*)b == 1)
                {
                    map[letter] = (*(uint*)(b + 8)).ToString();
                    var device = new StringBuilder(512);
                    if (QueryDosDevice(letter, device, 512) != 0) map[device.ToString()] = map[letter];
                }
            }
        }
        return map;
    }
    public static List<Row> Nvme()
    {
        List<Row> rows = [];
        for (uint index = 0; index < 32; index++)
        {
            if (QueryDosDevice("PhysicalDrive" + index, new StringBuilder(512), 512) == 0) continue;
            using var h = CreateFile(@"\\.\PhysicalDrive" + index, 0, 3, 0, 3, 0, 0); if (h.IsInvalid) continue;
            fixed (byte* b = new byte[560])
            {
                uint* q = (uint*)b; q[0] = 50; q[2] = 3; q[3] = 2; q[4] = 2; q[6] = 40; q[7] = 512;
                if (!DeviceIoControl(h, 0x2d1400, b, 560, b, 560, out var count, 0) || count < 560 || q[0] != 48 || q[2] != 3 || q[6] != 40 || q[7] < 512) continue;
                byte* log = b + 48;
                Row r = new() { ["Диск"] = index.ToString() };
                r.Put("Критические флаги", log[0]); r.Put("Износ %", log[5]);
                var kelvin = log[1] + 256 * log[2]; if (kelvin is > 200 and < 500) r.Put("°C", kelvin - 273.15);
                r["Шина"] = "NVMe";
                r.Put("Резерв %", log[3]); r.Put("Порог резерва %", log[4]);
                r.Put("Прочитано ТБ", *(ulong*)(log + 32) * 0.000000512);
                r.Put("Записано ТБ", *(ulong*)(log + 48) * 0.000000512);
                r.Put("Нештатные отключения", *(ulong*)(log + 144));
                r.Put("Записи журнала ошибок", *(ulong*)(log + 176));
                r.Put("Минут выше порога предупреждения", *(uint*)(log + 192));
                r.Put("Минут критической температуры", *(uint*)(log + 196));
                r["Температурный флаг"] = Val((log[0] & 2) != 0);
                if (log[5] <= 100) r.Put("До номинального ресурса %", 100 - log[5]);
                r.Put("Включения", *(ulong*)(log + 112)); r.Put("Часы", *(ulong*)(log + 128)); r.Put("Ошибки носителя", *(ulong*)(log + 160));
                rows.Add(r);
            }
        }
        return rows;
    }
}
