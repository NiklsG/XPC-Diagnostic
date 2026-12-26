using System.Runtime.InteropServices;
static class RamFirmware
{
    [DllImport("kernel32", SetLastError = true)] static extern uint GetSystemFirmwareTable(uint provider, uint id, [Out] byte[] buffer, uint size);
    public static List<Row> Read(bool slots)
    {
        const uint RSMB = 0x52534D42;
        var size = GetSystemFirmwareTable(RSMB, 0, null, 0);
        if (size is < 8 or > 16777216) throw new InvalidDataException();
        var data = new byte[size];
        if (GetSystemFirmwareTable(RSMB, 0, data, size) != size) throw new IOException();
        return Parse(data, slots);
    }
    public static List<Row> Parse(byte[] data, bool slots)
    {
        List<Row> rows = []; HashSet<int> arrays = [];
        if (data.Length < 8 || BitConverter.ToUInt32(data, 4) > data.Length - 8) throw new InvalidDataException();
        int end = 8 + (int)BitConverter.ToUInt32(data, 4);
        for (int p = 8; p + 4 <= end && data[p] != 127;)
        {
            int type = data[p], len = data[p + 1];
            if (len < 4 || p + len > end) throw new InvalidDataException();
            int b = p + len;
            while (b + 1 < end && (data[b] != 0 || data[b + 1] != 0)) b++;
            if (b + 1 >= end) throw new InvalidDataException();
            int U16(int offset) => offset + 2 <= len ? BitConverter.ToUInt16(data, p + offset) : 0;
            int U8(int offset) => offset < len ? data[p + offset] : 0;
            int U32(int offset) => offset + 4 <= len ? BitConverter.ToInt32(data, p + offset) & int.MaxValue : 0;
            string[] strings = Encoding.UTF8.GetString(data, p + len, b - p - len).Split('\0');
            string Str(int offset) => Val(strings.ElementAtOrDefault(U8(offset) - 1));
            if (type == 16 && U8(5) == 3)
            {
                arrays.Add(U16(2));
                if (slots && U16(13) > 0) rows.Add(new() { ["Всего слотов"] = Val(U16(13)), ["Код коррекции"] = Val(U8(6)), ["Источник"] = "SMBIOS 16" });
            }
            if (!slots && type == 17 && arrays.Contains(U16(4)) && U16(12) != 0)
            {
                int size = U16(12);
                Row r = new()
                {
                    ["Источник"] = "SMBIOS 17",
                    ["Слот"] = Str(16),
                    ["Банк"] = Str(17),
                    ["Производитель"] = Str(23),
                    ["Артикул"] = Str(26),
                    ["Тип"] = U8(18) switch { 24 => "DDR3", 26 => "DDR4", 34 => "DDR5", 30 => "LPDDR4", 35 => "LPDDR5", _ => NA }
                };
                string sn = Str(24);
                if (sn != NA && !Regex.IsMatch(sn, "(?i)^(0+|F+|unknown|none|default string)$")) r.Serial = sn;
                if (size != 65535)
                {
                    double mb = size == 32767 ? U32(28) : (size & 32768) != 0 ? (size & 32767) / 1024d : size;
                    if (mb > 0) r.Put("ГиБ", mb / 1024);
                }
                void Set(string key, int value) { if (value > 0 && value != 65535) r.Put(key, value); }
                Set("Ранг", U8(27) & 15); Set("Ширина данных", U16(10)); Set("Полная ширина", U16(8));
                Set("SMBIOS MT/s", U16(21) == 65535 ? U32(84) : U16(21)); Set("Настроено MT/s", U16(32) == 65535 ? U32(88) : U16(32)); Set("мВ", U16(38));
                rows.Add(r);
            }
            p = b + 2;
        }
        return rows;
    }
}
