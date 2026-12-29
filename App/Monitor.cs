using Path = System.IO.Path;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Controls.Primitives;
partial class Dashboard
{
    readonly Dictionary<string, (TextBlock value, TextBlock range, Canvas graph, TextBlock axis)> charts = new();
    readonly List<(DateTime time, double?[] values)> history = [];
    readonly HashSet<string> hidden = [];
    readonly TextBlock telemetry = Label("", 13, muted);
    int interval = 1;
    string focus,overlay;

    static string Unit(string key)=>key.Split(' ')[^1];
    internal static bool MatchesTab(string key,int tab)=>tab switch
    {
        0=>Sensors.Keys.Take(6).Contains(key)||key=="Диск °C",
        1=>key.StartsWith("CPU")||key.StartsWith("Ядра"),
        2=>key.StartsWith("GPU")||key.StartsWith("VRAM")||key.StartsWith("Hot"),
        3=>Regex.IsMatch(key,"^(RAM|Память|Доступно|Лимит|Подкачка|Выделено|DRAM)"),
        4=>key.StartsWith("Диск"),
        5=>key.Contains("об/мин")||key.Contains("вентилятор"),
        _=>true
    };
    void Expand(string key)
    {
        var graph=new Canvas{Background=B(panel),ClipToBounds=true};
        var dock=new DockPanel{Margin=new(28)};
        var full=new Window{Owner=this,Title=key,WindowStyle=WindowStyle.None,WindowState=WindowState.Maximized,Background=B(bg),Content=dock};
        var header=Line(Label(key,24),Btn("Закрыть   Esc",full.Close));
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var bottom=Stack(Label("",17),Label("",15,muted));
        DockPanel.SetDock(bottom,Dock.Bottom);dock.Children.Add(bottom);dock.Children.Add(graph);
        void PaintLarge()
        {
            if(!charts.TryGetValue(key,out var c))return;
            ((TextBlock)bottom.Children[0]).Text=c.value.Text+"    "+c.range.Text;
            ((TextBlock)bottom.Children[1]).Text=c.axis.Text;
            graph.Background=new VisualBrush(c.graph){Stretch=Stretch.Fill};
            graph.Tag=c.graph.Tag;
        }
        var refresh=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
        refresh.Tick+=(_,_)=>PaintLarge();
        graph.MouseMove+=(_,e)=>Hover(graph,key,e.GetPosition(graph).X/Math.Max(1,graph.ActualWidth));
        full.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)full.Close();};
        refresh.Start();PaintLarge();
        try{full.ShowDialog();}finally{refresh.Stop();}
    }

    Expander unavailable;
    TextBlock reasons;
    List<string> layout = Sensors.Keys.ToList();
    string settingsPath => Path.Combine(Path.GetDirectoryName(preference), "charts.txt");
    void LoadCharts()
    {
        try
        {
            if (!File.Exists(settingsPath)) return;
            var saved = File.ReadAllLines(settingsPath);

            layout = saved.Select(x => x.TrimStart('-')).Where(Sensors.Keys.Contains).Concat(Sensors.Keys).Distinct().ToList();
            foreach (var k in Sensors.Keys) if (saved.Contains("-" + k)) hidden.Add(k);
        }
        catch { }
    }
    void SaveCharts()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)); File.WriteAllLines(settingsPath, layout.Select(k => (hidden.Contains(k) ? "-" : "") + k)); } catch { MessageBox.Show("Не удалось сохранить выбор графиков."); }
    }
    void MoveChart(string key, int offset)
    {
        var visible=layout.Where(k=>!hidden.Contains(k)&&MatchesTab(k,nav.MonitorTab)).ToList();
        int dest=visible.IndexOf(key)+offset;
        if(dest<0||dest>=visible.Count)return;
        int i=layout.IndexOf(key),j=layout.IndexOf(visible[dest]);
        (layout[i], layout[j]) = (layout[j], layout[i]); SaveCharts(); ShowPage(2);
    }
    void Hover(Canvas canvas, string key, double ratio)
    {
        if (canvas.Tag is not ValueTuple<int, int> bounds || bounds.Item2 >= history.Count) return;
        var begin = history[bounds.Item1].time;
        var time = begin + (history[bounds.Item2].time - begin) * ratio;
        var p = history.MinBy(x => Math.Abs((time - x.time).Ticks));
        var n = p.values[Array.IndexOf(Sensors.Keys, key)];
        canvas.ToolTip = $"{p.time:HH:mm:ss}   {key}   {Val(n)}"+(focus==key && overlay!=null?$"   {overlay}   {Val(p.values[Array.IndexOf(Sensors.Keys,overlay)])}":"");
    }
    static string ColorFor(string key) => key.Contains("об/мин") || key.Contains("вентилятор") ? "#2DD4BF" : key.StartsWith("VRAM") ? "#3B82F6" : key.StartsWith("RAM") ? "#8B5CF6" : key.StartsWith("Диск") ? amber : key.StartsWith("GPU") || key.StartsWith("Hot") ? green : "#06B6D4";
    void Monitoring()
    {

        var periods = Choice(["30 секунд", "1 минута", "5 минут", "15 минут", "Вся сессия"], interval);
        periods.SelectionChanged += (_, _) => { interval = periods.SelectedIndex; Draw(); };
        var options = Btn("Датчики", () => { });
        options.Click += (_, _) =>
        {
            var popup = DarkMenu(options);
            foreach (var key in Sensors.Keys)
            {
                var item = new MenuItem { Header = key, IsCheckable = true, IsChecked = !hidden.Contains(key), StaysOpenOnClick = true };
                item.Click += (_, _) => { if (item.IsChecked) hidden.Remove(key); else hidden.Add(key); }; popup.Items.Add(item);
            }
            popup.Closed += (_, _) => { SaveCharts(); focus = null; if (page == 2) ShowPage(2); }; popup.IsOpen = true;
        };
        body.Children.Add(Line(periods, Btn(csv == null ? "Начать запись" : "Остановить запись", Record, true), Btn("Сбросить статистику", () => { history.Clear(); stats.Clear(); ShowPage(2); }), Btn("Экспорт CSV", ExportHistory), options));
        if (telemetry.Parent is Panel old) old.Children.Remove(telemetry); body.Children.Add(telemetry);
        if (focus != null) body.Children.Add(Btn("← Все графики", () => { focus = null; ShowPage(2); }));
        var size=Choice(["Компактно","Стандартно","Крупно"],Math.Clamp(prefs.ChartSize,0,2));
        size.SelectionChanged+=(_,_)=>{prefs.ChartSize=size.SelectedIndex;SaveOptions();ShowPage(2);};
        var settings=Line(size,Label("Двойной щелчок по графику • сравнение",13,muted));
        if(focus!=null)
        {
            var keys=Sensors.Keys.Where(k=>k!=focus&&Unit(k)==Unit(focus)).ToList();
            var select=Choice(["Без сравнения",..keys],keys.IndexOf(overlay)+1);
            select.SelectionChanged+=(_,_)=>{overlay=select.SelectedIndex>0?keys[select.SelectedIndex-1]:null;Draw();};
            settings.Children.Add(select);
        }
        body.Children.Add(settings);
        var grid = GridFor(focus!=null?640:new[]{260,350,480}[size.SelectedIndex],focus==null?4:1);body.Children.Add(grid);
        foreach (var k in layout.Except(hidden).Where(k => focus == null ? MatchesTab(k,nav.MonitorTab) : k == focus))
        {
            var value = Label("Ожидание", 22, ColorFor(k), true); var range = Label("Мин. —     Сред. —     Макс. —", 13, muted);
            var graph = new Canvas { Background = Brushes.Transparent, Height = focus == null ? new[]{70,122,198}[size.SelectedIndex] : 345, ClipToBounds = true, Margin = new(0, 8, 0, 4) };
            var axis = Label("", 12, muted);
            charts[k] = (value, range, graph, axis);
            var card = Card(Line(Label(k + "   ", 15), Btn("↑", () => MoveChart(k, -1)), Btn("↓", () => MoveChart(k, 1)), Btn("⛶",()=>Expand(k))), value, graph, axis, range);
            card.MouseLeftButtonDown += (_, ev) => { if (ev.ClickCount == 2) { overlay=null; focus = focus == k ? null : k; ShowPage(2); } };
            graph.MouseMove += (_, ev) => Hover(graph, k, ev.GetPosition(graph).X / Math.Max(1, graph.ActualWidth));
            graph.SizeChanged += (_, _) => Draw();
            card.Visibility = Visibility.Collapsed; grid.Children.Add(card);
        }
        if(charts.Count==0)body.Children.Add(Label("Все показатели вкладки скрыты. Откройте «Датчики» и выберите нужные.",14,muted));
        reasons = Label("", 14, muted);
        unavailable = new Expander { Foreground = B(muted), Content = reasons, Header = "Ожидание показаний" };
        body.Children.Add(Card(unavailable));
        grid.SizeChanged += (_, _) => Draw(); Draw();
        body.Children.Add(DriverCard());
    }
    void ExportHistory()
    {
        var d = new Microsoft.Win32.SaveFileDialog { FileName = "XPC_Session.csv", Filter = "CSV|*.csv" };
        if (d.ShowDialog() != true) return;
        try{WriteHistory(d.FileName);}
        catch(Exception ex){Notice("Ошибка экспорта",Audit.Error(ex),"Закрыть");}
    }
    void WriteHistory(string path)
    {
        using var file = new StreamWriter(path, false, new UTF8Encoding(true));
        file.WriteLine("Время;" + string.Join(';', Sensors.Keys));
        foreach (var p in history) file.WriteLine(p.time.ToString("yyyy-MM-dd HH:mm:ss") + ";" + string.Join(';', p.values.Select(x => Val(x))));
    }
    internal void Append(DateTime now, double?[] data)
    {
        history.Add((now, data));
        if (history.Count > 7200)
        {
            var compact = history.Take(6000).Where((_, i) => i % 2 == 0).ToArray();
            history.RemoveRange(0, 6000); history.InsertRange(0, compact);
        }
        for (int i = 0; i < data.Length; i++) if (data[i] is double v)
        {
            var key = Sensors.Keys[i]; var a = stats.GetValueOrDefault(key, (v, 0d, v, 0L));
            stats[key] = (Math.Min(v, a.Item1), a.Item2 + v, Math.Max(v, a.Item3), a.Item4 + 1);
        }
    }
    void TickSensors(Row r)
    {
        latestReading = r; if (page == 13 && ramText != null) ramText.Text = MemoryText(RamReport.Live(r)); if (page == 12) RefreshAudit();
        telemetry.Text = "Обновление " + r.S("Время") + "  " + Hardware.PowerReason + "\nVRAM • " + r.S("Источник VRAM") + "  " + r.S("Замер VRAM") + "    Всего " + r.S("Всего VRAM МиБ") + " МиБ   /   Свободно " + r.S("Свободно VRAM МиБ") + " МиБ";
        try { csv?.WriteLine(r.S("Время") + ";" + string.Join(';', Sensors.Keys.Select(k => r.S(k)))); } catch { csv?.Dispose(); csv = null; MessageBox.Show("Запись прервана."); }
        Append(DateTime.Now, Sensors.Keys.Select(r.N).ToArray()); if (page == 2) Draw();
    }
    void Draw()
    {
        if (history.Count == 0 || page != 2 || unavailable == null) return;
        var missing = charts.Keys.Where(k => history[^1].values[Array.IndexOf(Sensors.Keys, k)] == null).ToList();
        unavailable.Header = "Недоступные датчики   •   " + missing.Count;
        unavailable.Visibility = missing.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        reasons.Text = string.Join("\n\n", missing.GroupBy(Hardware.Missing).Select(g => string.Join(", ", g) + "\n" + g.Key));
        var last = history[^1]; var since = last.time.AddSeconds(-new[] { 30, 60, 300, 900, 0 }[interval]);
        int lower = interval == 4 ? 0 : history.FindIndex(p => p.time >= since);
        foreach (var (key, c) in charts)
        {
            int column = Array.IndexOf(Sensors.Keys, key); var value = last.values[column];
            c.value.Text = value == null ? "Нет данных" : $"{value:F1} {key.Split(' ')[^1]}";
            if (stats.TryGetValue(key, out var s)) c.range.Text = $"Мин. {s.min:F1}    Сред. {s.sum / s.n:F1}    Макс. {s.max:F1}";
            var canvas = c.graph; canvas.Children.Clear(); var w = canvas.ActualWidth; if (w < 10) w = 10;
            if (canvas.Parent is StackPanel container && container.Parent is Border card) card.Visibility = value == null && focus == null ? Visibility.Collapsed : Visibility.Visible;
            if (value == null && focus == null) { canvas.Tag = null; continue; }
            int start = lower, end = history.Count - 1;
            while (start <= end && history[start].values[column] == null) start++;
            while (end >= start && history[end].values[column] == null) end--;
            c.axis.Text = ""; canvas.Tag = null;
            if (start > end) { var reason = Label(Hardware.Missing(key), 13, muted); reason.Width = w; canvas.Children.Add(reason); continue; }
            var first = history[start]; var span = Math.Max(.001, (history[end].time - first.time).TotalSeconds); canvas.Tag = (start, end); c.axis.Text = $"{first.time:HH:mm:ss}   —   {history[end].time:HH:mm:ss}  •  {latestReading.S("Источник • " + key)}"; double height = canvas.Height - 14;
            for (int i = 0; i <= 4; i++) canvas.Children.Add(new Line { X2 = w, Y1 = 6 + height / 4 * i, Y2 = 6 + height / 4 * i, Stroke = B("#2C3346") });
            var color = (Color)ColorConverter.ConvertFromString(ColorFor(key));
            var max = key.EndsWith("%") ? 100 : Math.Max(1, s.max * 1.08);
            if(focus==key&&overlay!=null&&Unit(key)==Unit(overlay)&&stats.TryGetValue(overlay,out var other))max=Math.Max(max,other.max*(Unit(key)=="%"?1:1.08));
            c.axis.Text+=$"   •   0 – {max:F1} {Unit(key)}";
            var points = new PointCollection();
            void Flush()
            {
                if (points.Count == 0) return;
                if (points.Count == 1) { var dot = new Ellipse { Width = 6, Height = 6, Fill = B(ColorFor(key)) }; Canvas.SetLeft(dot, Math.Max(0, points[0].X - 3)); Canvas.SetTop(dot, points[0].Y - 3); canvas.Children.Add(dot); points = new(); return; }
                var area = new PointCollection(points) { new(points[^1].X, height + 6), new(points[0].X, height + 6) };
                canvas.Children.Add(new Polygon { Points = area, Fill = new LinearGradientBrush(Color.FromArgb(95, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90) });
                canvas.Children.Add(new Polyline { Points = points, Stroke = B(ColorFor(key)), StrokeThickness = 2 }); points = new();
            }
            double previousX = -2;
            for (int i = start; i <= end; i++)
            {
                var p = history[i];
                if (i > start && (p.time - history[i - 1].time).TotalSeconds > 2.5) Flush();
                if (p.values[column] is not double x) { Flush(); previousX = -2; continue; }
                var px = (p.time - first.time).TotalSeconds / span * w;
                if (i < end && px - previousX < 1 && points.Count > 0) continue;
                points.Add(new Point(px, 6 + height - height * x / max)); previousX = px;
            }
            Flush();
            if(focus==key&&overlay!=null&&Unit(key)==Unit(overlay))
            {
                int second=Array.IndexOf(Sensors.Keys,overlay);
                c.axis.Text+="   •   оранжевый: "+overlay+"   "+Val(last.values[second]);
                var line=new PointCollection();
                void EndLine(){if(line.Count>1)canvas.Children.Add(new Polyline{Points=line,Stroke=B(amber),StrokeThickness=2});line=new();}
                for(int i=start;i<=end;i++){
                    var p=history[i];
                    if(i>start&&(p.time-history[i-1].time).TotalSeconds>2.5)EndLine();
                    if(p.values[second] is not double y){EndLine();continue;}
                    line.Add(new((p.time-first.time).TotalSeconds/span*w,6+height-height*y/max));
                }
                EndLine();
            }
        }
    }
}
