using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

// A private copy of this portable build handles replacement after the parent exits.
static class Installer
{
    record Plan(int Parent, string Tag, string Hash, string Key);
    public static string Workspace()
    {
        var dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "XPC-Update-" + Guid.NewGuid().ToString("N")));
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        var sid = Analysis.Admin ? new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) : WindowsIdentity.GetCurrent().User;
        acl.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        dir.Create(acl);
        return dir.FullName;
    }
    static string Signal(string key) => @"Local\XPC-" + key;
    public static void Ready()
    {
        if (Environment.GetCommandLineArgs() is [_, "--updated", var key] && Guid.TryParseExact(key, "N", out _) &&
            EventWaitHandle.TryOpenExisting(Signal(key), out var ready)) using (ready) { ready.Set(); UpdateLog.Write("Новая версия запущена."); }
    }
    static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    public static async Task Start(string path, Release release, string hash)
    {
        if (File.GetAttributes(Environment.ProcessPath).HasFlag(FileAttributes.ReadOnly)) throw new UnauthorizedAccessException("EXE доступен только для чтения.");
        string helper = Path.Combine(Path.GetDirectoryName(path), "Updater.exe");
        File.Copy(Environment.ProcessPath, helper);
        using var locked = File.OpenRead(helper);
        if (Hash(helper) != Hash(Environment.ProcessPath)) throw new InvalidDataException();
        var key = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, Signal(key));
        using var process = Process.Start(new ProcessStartInfo(helper, "--apply-update") { WorkingDirectory = Environment.SystemDirectory,
            RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true });
        process.StandardInput.WriteLine(JsonSerializer.Serialize(new Plan(Environment.ProcessId,release.Tag,hash,key)));
        process.StandardInput.Close();
        bool ok = await Task.Run(() =>
        {
            for (int i = 0; i < 600 && !process.HasExited; i++) if (ready.WaitOne(100)) return true;
            return false;
        });
        if (!ok) throw new IOException("Подготовить замену не удалось. Проверьте права на папку приложения.");
    }
    public static void Run()
    {
        string stage = null;
        bool accepted = false;
        try
        {
            var plan = JsonSerializer.Deserialize<Plan>(Console.ReadLine());
            if (!Guid.TryParseExact(plan.Key, "N", out _)) return;
            using var parent = Process.GetProcessById(plan.Parent);
            string target = parent.MainModule.FileName;
            if (target == Environment.ProcessPath || Hash(target) != Hash(Environment.ProcessPath)) return;
            string source = Path.Combine(AppContext.BaseDirectory, "Package.exe");
            stage = target + "." + Guid.NewGuid().ToString("N") + ".new.exe";
            File.Copy(source, stage);
            Releases.Validate(stage, plan.Tag, plan.Hash);
            using (var signal = EventWaitHandle.OpenExisting(Signal(plan.Key))) signal.Set();
            accepted = true;
            if (!parent.WaitForExit(90000)) return;
            try
            {
                if (Hash(target) != Hash(Environment.ProcessPath)) throw new IOException("Исходный EXE изменился");
                UpdateLog.Write("Замена EXE → " + plan.Tag);
                Swap(target, stage, () => Launch(target, plan.Hash));
                UpdateLog.Write("Замена EXE и перезапуск подтверждены.");
            }
            catch (Exception ex)
            {
                UpdateLog.Write("Ошибка замены или запуска: " + UpdateLog.Describe(ex));
                MessageBox.Show("Не удалось обновить XPC Diagnostic. " + ex.Message, "XPC");
                if (File.Exists(target) && Hash(target) == Hash(Environment.ProcessPath)) Process.Start(new ProcessStartInfo(target) { UseShellExecute = false });
            }
        }
        catch (Exception ex) { UpdateLog.Write("Ошибка установщика: " + UpdateLog.Describe(ex)); if (accepted) MessageBox.Show(ex.Message, "XPC"); }
        finally { if (stage != null) TryDelete(stage); if (accepted && new DirectoryInfo(AppContext.BaseDirectory).Name.StartsWith("XPC-Update-")) TryDelete(Path.Combine(AppContext.BaseDirectory, "Package.exe")); }
    }
    internal static void Swap(string target, string stage, Func<bool> launch)
    {
        var backup = target + "." + Guid.NewGuid().ToString("N") + ".bak";
        try
        {
            File.Replace(stage, target, backup);
            if (!launch()) throw new IOException("Новая версия не запустилась.");
        }
        catch
        {
            if (File.Exists(backup))
            {
                try { File.Move(backup, target, true); UpdateLog.Write("Предыдущая версия восстановлена."); }
                catch { throw new IOException("Восстановите предыдущий EXE из файла " + backup); }
            }
            throw;
        }
        TryDelete(backup);
    }
    static bool Launch(string target, string hash)
    {
        string key = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, Signal(key));
        using var locked = File.OpenRead(target);
        if (Hash(target) != hash) throw new InvalidDataException("Проверка итогового EXE не пройдена");
        using var child = Process.Start(new ProcessStartInfo(target, "--updated " + key) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target) });
        for (int i = 0; i < 600; i++)
        {
            if (child.HasExited) return false;
            if (ready.WaitOne(100)) return true;
        }
        child.Kill(); child.WaitForExit(5000);
        return false;
    }
    public static void TryDelete(string file) { try { File.Delete(file); } catch { } }
}
