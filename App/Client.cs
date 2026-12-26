using System.Windows;
using System.Windows.Controls;
using System.IO.Pipes;
using System.Security.Principal;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
partial class Dashboard
{
    Border sidebar;
    readonly DockPanel top = new() { Margin = new(0, 0, 0, 12) };
    readonly TextBox logBox = new() { IsReadOnly = true, FontFamily = new("Consolas"), FontSize = 14, Background = B(panel), Foreground = B("#F8FAFC"), Padding = new(12), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 440 };
    [DllImport("kernel32")] static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint id);
    bool elevating;
    async void Restart() => await Elevate();
    async Task<bool> Elevate()
    {
        if (elevating || updating || switching || busy || csv != null) { MessageBox.Show("Сначала завершите диагностику и запись."); return false; }
        try
        {
            elevating = true; IsEnabled = false;
            var id = Guid.NewGuid().ToString("N");
            using var pipe = new NamedPipeServerStream("XPC-" + id, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath, "--restore " + id) { UseShellExecute = true, Verb = "runas" });
            using var timeout = new CancellationTokenSource(15000);
            await pipe.WaitForConnectionAsync(timeout.Token);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) || pid != child.Id) throw new IOException();
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new[] { order.Text, comment.Text, "edit", mode.SelectedIndex.ToString(), period.SelectedIndex.ToString(), online.IsChecked.ToString(), startup.IsChecked.ToString(), processNames.IsChecked.ToString() });
            await pipe.WriteAsync(BitConverter.GetBytes(bytes.Length), timeout.Token);
            await pipe.WriteAsync(bytes, timeout.Token);
            byte[] ack = new byte[1]; await pipe.ReadExactlyAsync(ack, timeout.Token);
            if (ack[0] == 1) { Close(); return true; }
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { }
        catch { Notice("Ограниченный режим", "Передача данных не состоялась. Данные сохранены в текущем окне.", "Закрыть"); }
        finally { elevating = false; if (!closed) IsEnabled = true; }
        return false;
    }
    async Task Restore()
    {
        var args = Environment.GetCommandLineArgs();
        if (!Analysis.Admin || args.Length != 3 || args[1] != "--restore" || !Guid.TryParseExact(args[2], "N", out _)) return;
        try
        {
            using var pipe = new NamedPipeClientStream(".", "XPC-" + args[2], PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            using var timeout = new CancellationTokenSource(10000);
            await pipe.ConnectAsync(timeout.Token);
            var size = new byte[4]; await pipe.ReadExactlyAsync(size, timeout.Token);
            int n = BitConverter.ToInt32(size); if (n is < 2 or > 12000) return;
            byte[] data = new byte[n]; await pipe.ReadExactlyAsync(data, timeout.Token);
            var fields = System.Text.Json.JsonSerializer.Deserialize<string[]>(data);
            if (fields.Length != 8 || fields[0].Length > order.MaxLength || fields[1].Length > comment.MaxLength) return;
            order.Text = fields[0]; comment.Text = fields[1];
            mode.SelectedIndex = Math.Clamp(int.Parse(fields[3]), 0, mode.Items.Count - 1);
            period.SelectedIndex = Math.Clamp(int.Parse(fields[4]), 0, period.Items.Count - 1);
            online.IsChecked = fields[5] == "True"; startup.IsChecked = fields[6] == "True"; processNames.IsChecked = fields[7] == "True";
            await pipe.WriteAsync(new byte[] { 1 }, timeout.Token);
            // Continue editing after handoff. Network consent remains local to each scan.
        }
        catch { MessageBox.Show("Поля заказа не перенесены. Вернитесь в исходное окно."); }
    }
    void DebugPage()
    {
        if (logBox.Parent is Panel old) old.Children.Remove(logBox);
        body.Children.Add(DriverCard());
        body.Children.Add(Line(Btn("Установка и восстановление PawnIO", Wizard), Btn("Повторить диагностику", Start)));
        foreach (var p in Rows("PawnIO")) body.Children.Add(Label(TextOf(p), 14, muted));
        if (Rows("Вентиляторы").Count > 0) body.Children.Add(DataTable(Rows("Вентиляторы"), ["Назначение", "Канал", "Сейчас RPM", "Мин. RPM", "Макс. RPM", "Среднее RPM", "Контроллер", "Статус"]));
        body.Children.Add(Line(Btn("Экспорт журнала TXT", () =>
        {
            var d = new SaveFileDialog { FileName = "XPC_Sensors_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt", Filter = "TXT|*.txt" };
            if (d.ShowDialog() == true) File.WriteAllText(d.FileName, logBox.Text, new UTF8Encoding(true));
        }, true), Label("Снимок последнего опроса • без путей и серийных номеров", 13, muted)));
        body.Children.Add(logBox); RefreshAudit();
    }
    void RefreshAudit()
    {
        var x = logBox.HorizontalOffset; var y = logBox.VerticalOffset;
        var last = !Hardware.Enabled ? report?.HardwareDiagnostics : null;
        if (last != null)
        {
            if (ReferenceEquals(last, shownSnapshot)) return;
            shownSnapshot = last;
            logBox.Text = "Последняя диагностика\n" + last.Text() + "\n\n" + string.Join("\n", report.Unavailable.Select(p => p.Key + " • " + p.Value));
            logBox.ScrollToHorizontalOffset(x); logBox.ScrollToVerticalOffset(y);
            return;
        }
        shownSnapshot = null;
        logBox.Text = Hardware.State.Text() + "\n\n" + Hardware.PowerReason + "\n" + string.Join("\n", Sensors.Keys.Select(k => k + " • " + (latestReading.N(k) != null ? latestReading.S(k) + " • " + latestReading.S("Источник • " + k) : Hardware.Missing(k))));
        logBox.ScrollToHorizontalOffset(x); logBox.ScrollToVerticalOffset(y);
    }
    Snapshot shownSnapshot;
    Row latestReading = new();
}
