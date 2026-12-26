using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

record DriverCheck(string Version, string Service, string Interface, int? OpenError, string Startup);
static class Pawn
{
    // Exact x64 package verified with Get-AuthenticodeSignature (Microsoft Windows Hardware Compatibility Publisher).
    const string Trusted = "FCA6E7D58B0CF38DBB913A2B9E532F48629145D395F454B16A9F58E97B8D3940";
    [DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle Open(string name, uint access, uint sharing, nint sa, uint mode, uint attrs, nint template);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint OpenSCManager(string host, string db, uint rights);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint OpenService(nint scm, string name, uint rights);
    [DllImport("advapi32", EntryPoint = "StartServiceW", SetLastError = true)] static extern bool StartService(nint service, int count, nint args);
    [DllImport("advapi32")] static extern bool CloseServiceHandle(nint handle);
    static string Image()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
        if (key?.GetValue("Type") is not 1) return null;
        var path = (key.GetValue("ImagePath") as string)?.Trim('"');
        if (path == null) return null;
        if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), path[12..]);
        if (path.StartsWith(@"\??\")) path = path[4..];
        if (!Regex.IsMatch(path, @"^[a-zA-Z]:\\") || !Path.GetFileName(path).Equals("PawnIO.sys", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFullPath(path);
    }
    static string StartTrusted()
    {
        var path = Image();
        if (path == null) return "Не определён файл драйвера";
        using var file = File.OpenRead(path);
        if (Convert.ToHexString(SHA256.HashData(file)) != Trusted) return "Сборка не входит в список доверенных для автозапуска";
        var scm = OpenSCManager(null, null, 1);
        if (scm == 0) return "SCM • " + Marshal.GetLastWin32Error();
        try
        {
            var service = OpenService(scm, "PawnIO", 16);
            if (service == 0) return "Нет доступа к запуску • " + Marshal.GetLastWin32Error();
            try
            {
                if (Image() != path) return "Изменилась конфигурация службы";
                if (!StartService(service, 0, 0)) return "StartService • " + Marshal.GetLastWin32Error();
                for (int i = 0; i < 20; i++) { Thread.Sleep(200); if (Audit.Driver() == "запущен") return "Служба запущена"; }
                return "Истекло ожидание службы";
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(scm); }
    }
    public static DriverCheck Check(bool start)
    {
        string version = NA, action = "Не требовался", service = Audit.Driver();
        try
        {
            if (Image() is string path) version = FileVersionInfo.GetVersionInfo(path).FileVersion ?? NA;
            if (start && service.StartsWith("остановлен"))
            {
                action = Analysis.Admin ? StartTrusted() : "Недостаточно прав для запуска";
                service = Audit.Driver();
            }
            if (service != "запущен") return new(version, service, "Не проверялся", null, action);
            for (int i = 0; ; i++)
            {
                using var h = Open(@"\\?\GLOBALROOT\Device\PawnIO", 3, 3, 0, 3, 0, 0);
                int error = Marshal.GetLastWin32Error();
                if (!h.IsInvalid) return new(version, service, "Устройство открыто", 0, action);
                if (!start || error != 2 || i >= 5) return new(version, service, error switch
                {
                    2 or 3 => "Устройство PawnIO не найдено • проверьте регистрацию ROOT\\PawnIO",
                    5 => "Недостаточно прав для доступа к устройству",
                    _ => "Сбой открытия устройства"
                }, error, action);
                Thread.Sleep(200);
            }
        }
        catch (Exception e) { return new(version, service, Audit.Error(e), null, action); }
    }
    public static string Intel(IHardware hardware)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        try
        {
            var wrapper = hardware.GetType().GetField("_pawnModule", flags)?.GetValue(hardware);
            var handle = wrapper?.GetType().GetField("_pawnIO", flags)?.GetValue(wrapper) as PawnIo;
            return handle == null ? "Состояние не определено" : handle.IsLoaded ? "Загружен" : "Модуль недоступен";
        }
        catch (Exception ex) { return Audit.Error(ex); }
    }
}
