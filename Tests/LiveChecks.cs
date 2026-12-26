using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Diagnostics;
using System.Windows.Media;
partial class Dashboard
{
    internal static void LiveChecks()
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            var app = new Application();
            var w = new Dashboard();
            app.DispatcherUnhandledException += (_, e) => { failure = e.Exception; e.Handled = true; w.Close(); };
            w.ContentRendered += Run;
            async void Run(object sender, EventArgs args)
            {
                w.ContentRendered -= Run;
                try { await w.Exercise(); } catch (Exception ex) { failure = ex; } finally { w.Close(); }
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
            busy = true; report = null; ShowPage(0);
            var tile = tiles["Процессор"];
            var scan = Scan.Start(0, 7, false, "", "", new Progress<(int, string)>(), false, false, service);
            await Active("during");
            Require(!scan.IsCompleted && ReferenceEquals(tile.text, tiles["Процессор"].text) && tile.bar.Visibility == Visibility.Visible, "in-place card");
            report = await scan; busy = false; ShowPage(0);
            var htmlNow = Export.Html(report);
            Require(report.Data.Single(b => b.Title == "Датчики").Rows.Count == 7, "seven frames");
            await Active("after");
            Require(Export.Html(report) == htmlNow, "immutable report");
            var button = Desc<Button>(body).First(b => b.ContextMenu != null);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(500); var popup = button.ContextMenu;
            Require(popup.IsOpen && popup.ActualWidth > 0 && popup.Template != null, "menu");
            popup.IsOpen = false;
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
