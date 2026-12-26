using System.Diagnostics;
using System.Windows.Automation;
static class Portable
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint GetWindow(nint hwnd, uint command);
    public static void Check()
    {
        using var p = Process.Start(new ProcessStartInfo(Path.GetFullPath("portable/XPC Diagnostic.exe")) { UseShellExecute = true });
        try
        {
            p.WaitForInputIdle(15000); Thread.Sleep(2500); p.Refresh();
            var popup = GetWindow(p.MainWindowHandle, 6); // GW_ENABLEDPOPUP
            if (popup != 0 && popup != p.MainWindowHandle || p.MainWindowTitle.StartsWith("Для полной диагностики"))
            {
                var dialog = AutomationElement.FromHandle(popup == 0 ? p.MainWindowHandle : popup);
                var skip = dialog.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty,"Продолжить без прав администратора"));
                if (skip == null) throw new Exception("Missing startup choice • " + dialog.Current.Name);
                ((InvokePattern)skip.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                Thread.Sleep(2500); p.Refresh();
            }
            var root = AutomationElement.FromHandle(p.MainWindowHandle);
            var keys = new[] { "LiveStatus", "LiveПроцессор", "LiveВидеокарта", "LiveПамять" };
            var readings = keys.ToDictionary(x => x, x => new HashSet<string>());
            var watch = Stopwatch.StartNew();
            do
            {
                foreach (var key in keys)
                {
                    var element = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, key));
                    if (element == null) throw new InvalidOperationException(key + " missing");
                    readings[key].Add(element.Current.Name);
                }
                Thread.Sleep(830);
            } while (watch.Elapsed.TotalSeconds < 61);
            foreach (var key in keys) Console.WriteLine($"{key} {readings[key].Count}");
            Console.WriteLine($"Elapsed {watch.Elapsed.TotalSeconds:F2}s");
            if (readings["LiveStatus"].Count < 50 || readings["LiveПроцессор"].Count < 3) throw new Exception("Stale UI");
        }
        finally { p.Refresh(); if (!p.HasExited && p.MainWindowTitle == "XPC Diagnostic") p.CloseMainWindow(); if (!p.WaitForExit(3000)) p.Kill(); }
    }
}
