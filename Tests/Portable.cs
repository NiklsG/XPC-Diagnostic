using System.Diagnostics;
using System.Windows.Automation;
static class Portable
{
    public static void Check()
    {
        using var p = Process.Start(new ProcessStartInfo(Path.GetFullPath("portable/XPC Diagnostic.exe")) { UseShellExecute = true });
        try
        {
            p.WaitForInputIdle(15000); Thread.Sleep(2500); p.Refresh();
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
        finally { p.Refresh(); if (!p.HasExited && p.MainWindowTitle == "XPC Diagnostic") p.CloseMainWindow(); }
    }
}
