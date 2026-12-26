using System.Runtime.InteropServices;
using System.Management;
static class Links
{
    [StructLayout(LayoutKind.Sequential)] struct Key { public Guid fmt; public uint id; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int size, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_PropertyW(uint node, ref Key key, out uint type, out uint value, ref uint bytes, uint flags);
    public static void Read(string id, Row row, bool parent = false)
    {
        if (CM_Locate_DevNodeW(out var dev, id, 0) != 0) return;
        for (int i = 0; i < 8; i++)
        {
            var path = new StringBuilder(512); if (CM_Get_Device_IDW(dev, path, path.Capacity, 0) != 0) return;
            if (path.ToString().StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))
            {
                string[] keys = ["PCIe Gen", "PCIe x", "PCIe максимум Gen", "PCIe максимум x"];
                for (uint k = 0; k < 4; k++)
                {
                    uint len = 4; Key key = new() { fmt = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62"), id = 9 + k };
                    if (CM_Get_DevNode_PropertyW(dev, ref key, out var type, out var val, ref len, 0) == 0 && type is 3 or 5 or 7 && val is > 0 and <= 32)
                    {
                        row.Put(keys[k], val); row["Источник PCIe"] = parent ? "PnP • родительский контроллер" : "PnP • адаптер";
                    }
                }
                return;
            }
            if (!parent || CM_Get_Parent(out var up, dev, 0) != 0) return; dev = up;
        }
    }
    public static List<Row> Drives()
    {
        var ids = Q("Win32_DiskDrive", "Index=Диск|PNPDeviceID=Join|InterfaceType=Интерфейс Windows|Model=Модель Windows");
        var smart = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName,VendorSpecific FROM MSStorageDriver_FailurePredictData");
            using var result = search.Get();
            foreach (ManagementObject m in result) using (m)
            {
                if (m["VendorSpecific"] is not byte[] bytes || bytes.Length < 362) continue;
                Row row = new();
                for (int off = 2; off < 362; off += 12)
                {
                    var key = bytes[off] switch { 9 => "SMART 09 • RAW", 12 => "SMART 0C • RAW", 199 => "SMART C7 • CRC RAW", 5 => "SMART 05 • RAW", 197 => "SMART C5 • RAW", 198 => "SMART C6 • RAW", _ => null };
                    if (key != null) row.Put(key, BitConverter.ToUInt64(bytes, off + 5) & 0x0000FFFFFFFFFFFFUL);
                }
                smart[Regex.Replace(Val(m["InstanceName"]), @"_\d+$", "")] = row;
            }
        }
        catch { }
        foreach (var r in ids)
        {
            string id = r.S("Join"); r.Remove("Join");
            if (id == NA) continue;
            Read(id, r, true);
            if (smart.TryGetValue(id, out var attributes)) foreach (var pair in attributes) r[pair.Key] = pair.Value;
        }
        return ids;
    }
}
