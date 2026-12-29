using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Diagnostics;
using System.Windows.Media;
partial class Dashboard
{
    internal static void LiveChecks(bool walk=false)
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            var app = new Application();
            var w = new Dashboard(false);
            app.DispatcherUnhandledException += (_, e) => { failure = e.Exception; e.Handled = true; w.Close(); };
            w.ContentRendered += Run;
            async void Run(object sender, EventArgs args)
            {
                w.ContentRendered -= Run;
                try { if(walk)await w.Walk();else await w.Exercise(); } catch (Exception ex) { failure = ex; } finally { w.Close(); }
            }
            app.Run(w);
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        if (failure != null) throw failure;
    }
    static IEnumerable<T> Desc<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var sub in Desc<T>(child)) yield return sub;
        }
    }
    async Task Exercise()
    {
        var watch = Stopwatch.StartNew();
        int ticks = 0, painted = 0;
        HashSet<string> cpu = [];
        live.PropertyChanged += (_, ev) =>
        {
            if (ev.PropertyName != "Reading") return;
            ticks++;
            if (tiles.TryGetValue("Процессор", out var tile)) { cpu.Add(tile.text.Text); painted++; }
        };
        void Require(bool good, string check) { if (!good) throw new Exception(check); Console.WriteLine("OK " + check); }
        async Task Active(string phase)
        {
            var before = live.Stamp;
            await Task.Delay(2600);
            Require(live.Stamp > before && !live.Stale(Environment.TickCount64), phase);
        }
        await Active("before");
        for (int i = 0; i < 2; i++)
        {
            expert = false; busy = true; report = null; ShowPage(0);
            var tile = tiles["Процессор"];
            var scan = Scan.Start(0, 0, false, "", "", new Progress<(int, string)>(), false, false, service);
            await Active("during");
            Require(!scan.IsCompleted && ReferenceEquals(tile.text, tiles["Процессор"].text) && tile.bar.Visibility == Visibility.Visible, "in-place card");
            report = await scan; busy = false; ShowPage(0);
            var htmlNow = Export.Html(report);
            void ClickDialog(string text)
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    var dialog = OwnedWindows.Cast<Window>().Single();
                    var button = Desc<Button>(dialog).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == text);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }));
            }
            var jsonFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
            ClickDialog("Сохранить отчёт");
            Completed(report, d =>
            {
                Require(d.FileName.StartsWith("XPC_") && d.InitialDirectory.Length > 0, "save defaults");
                d.FileName = jsonFile;
                if (i == 0) return false;
                ClickDialog("Закрыть");
                return true;
            });
            if (i == 0) Require(!File.Exists(jsonFile), "cancel save");
            else
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(jsonFile));
                Require(doc.RootElement.GetProperty("ReportId").GetGuid() == report.ReportId, "saved latest snapshot");
                File.Delete(jsonFile);
            }
            Require(report.Data.Single(b => b.Title == "Датчики").Rows.Count == 7, "seven frames");
            await Active("after");
            Require(Export.Html(report) == htmlNow, "immutable report");
            var button = Desc<Button>(body).First(b => b.ContextMenu != null);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(500); var popup = button.ContextMenu;
            Require(popup.IsOpen && popup.ActualWidth > 0 && popup.Template != null, "menu");
            popup.IsOpen = false;
            // The incident shortcut belongs to the expert overview.
            expert = true; ShowPage(0); UpdateLayout();
            var openTimeline=Desc<Button>(body).First(b=>b.Content is string s && s.StartsWith("BSOD"));
            openTimeline.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(350);
            var incidents=Desc<DataGrid>(body).First();
            Require(page==16 && incidents.Items.Count==Rows(Insights.Timeline).Count(r=>r.S("Событие")=="BSOD"),"overview incident link");
            if(incidents.Items.Count>0) incidents.SelectedIndex=0;
            var pickers=Desc<ComboBox>(body).ToArray();
            pickers[1].SelectedIndex=0;
            foreach(var scale in new[]{0,1,2}) {pickers[0].SelectedIndex=scale; await Task.Delay(100);}
            Require(Desc<Canvas>(body).Any(c=>c.Children.Count>0) || Rows(Insights.Timeline).Count==0,"timeline chart");
            ShowPage(17); await Task.Delay(150);ShowPage(18);await Task.Delay(150);
            expert = true; ShowPage(2); await Active("expert charts");
            Require(charts["CPU %"].graph.Children.Count > 0, "chart drawn");
            WindowState = WindowState.Minimized; await Active("minimized");
            WindowState = WindowState.Normal; ShowPage(1); await Active("restored");
            expert = false; ShowPage(0);
            Width = i == 0 ? 880 : 1190; Height = 740;
            await Active("back to overview");
        }
        while (watch.Elapsed.TotalSeconds < 61) await Task.Delay(500);
        Require(service.Starts == 1 && ticks >= 55 && painted >= 25 && cpu.Count > 3, "one continuous cycle");
        Console.WriteLine($"Elapsed {watch.Elapsed.TotalSeconds:F1}s • {ticks} frames • {painted} overview updates • {cpu.Count} distinct CPU labels");
    }
}
