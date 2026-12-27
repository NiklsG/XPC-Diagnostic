using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Data;
using Path = System.IO.Path;
partial class Dashboard
{
    static string preference => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XPC Diagnostic", "mode.txt");
    bool expert;
    readonly TextBlock status = Label("", 13, green);
    readonly CheckBox startup = Tick("Включать автозагрузку", true), processNames = Tick("Включать имена фоновых процессов", true);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h, int attr, ref int value, int size);
    static void DarkTitle(Window window)
    {
        var h = new WindowInteropHelper(window).Handle;
        int on = 1;
        if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4);
    }
    void Theme()
    {
        SourceInitialized += (_, _) => DarkTitle(this);
        Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse("""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
<Style TargetType="ScrollBar">
<Setter Property="Width" Value="11"/><Setter Property="Template"><Setter.Value>
<ControlTemplate TargetType="ScrollBar"><Border Background="#10121A"><Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="{TemplateBinding Orientation}">
<Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0"/></Track.DecreaseRepeatButton>
<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="#49526D" CornerRadius="5" Margin="2"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
<Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0"/></Track.IncreaseRepeatButton>
</Track></Border></ControlTemplate></Setter.Value></Setter>
<Style.Triggers><Trigger Property="Orientation" Value="Horizontal"><Setter Property="Width" Value="Auto"/><Setter Property="Height" Value="14"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar"><Track x:Name="PART_Track" Orientation="Horizontal"><Track.Thumb><Thumb Background="#49526D"/></Track.Thumb></Track></ControlTemplate></Setter.Value></Setter></Trigger></Style.Triggers>
</Style>
<Style TargetType="ComboBox"><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBox">
<Grid><ToggleButton Focusable="False" IsChecked="{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}">
<ToggleButton.Template><ControlTemplate TargetType="ToggleButton"><Border CornerRadius="8" BorderBrush="#343950" BorderThickness="1" Background="#202436"><TextBlock Text="⌄" HorizontalAlignment="Right" Margin="8" Foreground="#AAB4CA"/></Border></ControlTemplate></ToggleButton.Template>
</ToggleButton><ContentPresenter Content="{TemplateBinding SelectionBoxItem}" Margin="12,9,32,9" IsHitTestVisible="False" TextElement.Foreground="#F8FAFC"/>
<Popup Name="PART_Popup" Placement="Bottom" IsOpen="{TemplateBinding IsDropDownOpen}" AllowsTransparency="True"><Border Background="#151823" CornerRadius="9" Padding="4" BorderThickness="1" BorderBrush="#292D3D" MinWidth="{TemplateBinding ActualWidth}"><ScrollViewer MaxHeight="270"><ItemsPresenter/></ScrollViewer></Border></Popup>
<Border x:Name="Focus" BorderThickness="1" CornerRadius="8" IsHitTestVisible="False"/></Grid><ControlTemplate.Triggers><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Focus" Property="BorderBrush" Value="#C4B5FD"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType="ComboBoxItem"><Setter Property="Padding" Value="10,6"/><Setter Property="Foreground" Value="White"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBoxItem"><Border Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}"><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter Property="Background" Value="#252B40"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
</ResourceDictionary>
""".Replace("</ResourceDictionary>", darkTemplates + "</ResourceDictionary>"));
    }
    Border Side(TextBlock brand)
    {
        try { expert = File.Exists(preference) && File.ReadAllText(preference) == "expert"; } catch { }
        var remember = Tick("Запомнить выбор", File.Exists(preference));
        void Store() { try { if (remember.IsChecked == true) { Directory.CreateDirectory(Path.GetDirectoryName(preference)); File.WriteAllText(preference, expert ? "expert" : "simple"); } else if (File.Exists(preference)) File.Delete(preference); } catch { MessageBox.Show("Не удалось сохранить режим."); } }
        remember.Click += (_, _) => Store();
        var toggle = Btn("", () => { });
        void Update() => toggle.Content = expert ? "Простой режим" : "Экспертный режим";
        var modeButton = Btn("Экспертный режим", () => toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        DockPanel.SetDock(modeButton, Dock.Right); top.Children.Add(modeButton);
        if (!Analysis.Admin) { var elevate = Btn("Перезапустить от имени администратора", Restart); DockPanel.SetDock(elevate, Dock.Right); top.Children.Add(elevate); }
        top.Children.Add(Label("XPC   /   Diagnostic   " + Core.Version, 21, "#B9AEFF", true));
        Update(); toggle.Click += (_, _) => { expert = !expert; Update(); Store(); ShowPage(0); };
        var dock = new DockPanel();
        toggle.Padding = new(10, 8, 10, 8); var bottom = Stack(toggle, remember, Label("XPC Diagnostic   " + Core.Version, 13, muted), Label(Analysis.Admin ? "Администратор" : "Обычные права", 13, muted), status,
            Label("Developed by " + Core.Author, 12, muted));
        DockPanel.SetDock(bottom, Dock.Bottom); dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Stack(brand, Label("DIAGNOSTIC", 12, muted, true), menu) });
        return new Border { Child = dock, Background = B("#0F1119"), Width = 244, Padding = new(16, 12, 8, 14) };
    }
    UniformGrid GridFor(int min, int max = 4)
    {
        var grid = new UniformGrid { Columns = 2 };
        grid.SizeChanged += (_, _) => grid.Columns = Math.Clamp((int)(grid.ActualWidth / min), 1, max); return grid;
    }
    Button Launch() { var b = Btn("Начать диагностику     →", Start, true); b.FontSize = 18; b.Height = 56; return b; }
    List<Row> Rows(string title) => (report?.Data ?? preview).Find(b => b.Title == title)?.Rows ?? [];
    UniformGrid summaryGrid;
    void FillOverview(UniformGrid g)
    {
        g.Children.Clear(); tiles.Clear();
        foreach (var (title, icon) in new[] { ("Процессор", "\uE950"), ("Видеокарта", "\uE7F4"), ("Память", "\uE964"), ("Накопители", "\uEDA2") })
        {
            var rows = preview.Find(b => b.Title == title)?.Rows ?? []; var r = title == "Видеокарта" ? rows.FirstOrDefault(x => x.S("Модель").Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) ?? rows.FirstOrDefault() ?? new() : rows.FirstOrDefault() ?? new();
            var symbol = Label(icon, 21, "#9D91FF"); symbol.FontFamily = new("Segoe MDL2 Assets"); symbol.Margin = new(0, 3, 10, 0);
            if (title == "Накопители" && systemDisk != null) r = rows.Find(x => x.S("Диск") == systemDisk) ?? r;
            var model = title == "Память" ? r.S("Производитель") + " " + r.S("Тип") : r.S("Модель");
            var sub = title switch { "Видеокарта" => "Драйвер " + Driver(r), "Процессор" => r.S("Ядра") + " ядер  /  " + r.S("Потоки") + " потоков", _ => "" };
            var text = Label("", 14); System.Windows.Automation.AutomationProperties.SetAutomationId(text, "Live" + title);
            var bar = new ProgressBar { Height = 5, Maximum = 100, BorderThickness = new(0), Background = B(bg), Foreground = B("#06B6D4"), Margin = new(0, 6, 0, 0) };
            tiles[title] = (text, bar);
            g.Children.Add(Card(Line(symbol, Label(title, 14, muted)), Label(preview.Count == 0 ? "Чтение…" : model, 15, "#F8FAFC", true), Label(preview.Count == 0 ? "" : sub, 13, muted), text, bar));
        }
        Paint();
    }
    static string Tone(Status s) => s switch { Status.Норма => green, Status.Внимание => amber, Status.Серьёзно => red, _ => muted };
    void Results(int index)
    {
        var r = report;
        if(index==0) SummaryCards();
        var g = GridFor(160);
        foreach (var (level, title) in new[] { (Status.Норма, "Без замечаний"), (Status.Внимание, "Предупреждения"), (Status.Серьёзно, "Критические"), (Status.Недоступно, "Недоступно") })
            g.Children.Add(Card(Label(title, 14, muted), Label(r.Checks.Count(x => x.Level == level).ToString(), 30, Tone(level), true)));
        body.Children.Add(Label($"Выполнено {r.Checks.Count(x => x.Completed)} из {r.Checks.Count} проверок   •   {r.Time:g}", 16));
        body.Children.Add(g);
        foreach (var f in r.Checks.Where(x => !x.Completed || x.Id.StartsWith("LOG-") && x.Value != "0" && x.Level == Status.Норма))
            body.Children.Add(Label(f.Title + "   •   " + (f.Completed ? "События" : f.State) + "   •   " + f.Description, 14, muted));
        body.Children.Add(Btn("Рекомендации по результатам", () => ShowPage(14), true));
        if (expert) body.Children.Add(Btn("Сохранить расширенный отчёт", () => SaveCopy(true)));
        var more = Btn("Ещё  ⌄", () => { });
        var popup = DarkMenu(more);
        void Item(string name, Action a) { var item = new MenuItem { Header = name }; item.Click += (_, _) => a(); popup.Items.Add(item); }
        Item("Открыть папку", () => Open(folder)); Item("Повторить диагностику", Start); Item("Изменить параметры", ShowPageForm);
        Item("Скопировать сводку для технической поддержки", () => Clipboard.SetText(Export.Brief(r)));
        more.ContextMenu = popup; more.Click += (_, _) => popup.IsOpen = true;
        body.Children.Add(Line(Btn("Сохранить отчёт", Save, true), Btn("Посмотреть отчёт", () => Open(Path.Combine(folder, Export.Name(r) + ".html"))), more));
        foreach (var f in r.Checks.Where(x => x.Level >= Status.Внимание))
        {
            int target = f.Id switch { "DRV" or "PNP" => 5, "SPACE" or "SMART" or "TEMP-Диск" or "HEALTH" => 11, "NET" => 6, "LOG-BSOD" => 10, _ when f.Id.StartsWith("LOG") => 4, _ when f.Id.StartsWith("TEMP") => 2, _ => 1 };
            var jump = Btn("Перейти • " + pages[target], () => { if (!expert) { expert = true; ShowPage(target); } else ShowPage(target); });
            jump.Visibility = expert ? Visibility.Visible : Visibility.Collapsed;
            body.Children.Add(Card(new Expander { Foreground = B(Tone(f.Level)), Header = "●   " + f.Title + "    " + f.Value, Content = Stack(Label(f.Description), Label("Возможные причины • " + f.Causes, 14, muted), Label(f.Advice), jump) }));
        }
        if (expert) { body.Children.Add(Btn(Sources.Title, () => ShowPage(9))); if (index == 7) foreach (var b in r.Data) Details(b); else if (index == 3) foreach (var f in r.Checks.Where(x => x.Level < Status.Внимание)) body.Children.Add(Label(f.Title + "    " + f.Value, 14, Tone(f.Level))); }
    }
    static string TextOf(Row r) => string.Join("\n", r.Where(x => !x.Key.StartsWith("RAW ")).Select(x => x.Key + "    " + x.Value));
    void StorageOrCrash(int i)
    {
        var name = i == 10 ? "BSOD" : "Накопители";
        if (Rows(name).Count == 0) body.Children.Add(Card(Label(report == null ? "Сначала запустите диагностику" : report.Data.Find(b => b.Title == name)?.Error ?? "Записей нет")));
        foreach (var r in Rows(name))
        {
            var head = i == 10 ? r.S("Дата") + "   •   " + r.S("Название") : r.S("Диск") + "   •   " + r.S("Модель");
            var table = Table(); table.Columns.Add(new DataGridTextColumn { Header = i == 10 ? "Параметр" : "Показатель / SMART", Binding = new Binding("Key"), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
            table.Columns.Add(new DataGridTextColumn { Header = "Значение", Binding = new Binding("Value"), Width = new DataGridLength(3, DataGridLengthUnitType.Star) });
            var fields = r.ToList();
            foreach (var key in i == 10 ? new[] { "BugCheck", "Параметр 1", "Параметр 2", "Параметр 3", "Параметр 4", "Дамп", "Связанные события" } : new[] { "Шина", "ГиБ", "°C", "Часы", "Включения", "Износ %", "Критические флаги", "Ошибки носителя", "Прочитано ТБ", "Записано ТБ" })
                if (!r.ContainsKey(key)) fields.Add(new(key, NA));
            table.ItemsSource = fields; table.MaxHeight = 550;
            body.Children.Add(Card(Label(head, 18, "#A7B3FF", true), table));
        }
        if (i == 10 && Rows("BSOD").Any()) foreach (var b in report.Data.Where(b => b.Title == "System")) Details(b);
        if (i == 10) body.Children.Add(Card(Label("Справочник BSOD", 18), Label(string.Join("\n", History.Codes.Select(x => $"0x{x.Key:X8}    {x.Value}")), 14, muted)));
        else foreach (var b in report?.Data.Where(b => b.Title is "SMART" or "Разделы" or "Тома") ?? []) Details(b);
    }
    static DataGrid Table()
    {
        var header = new Style(typeof(DataGridColumnHeader)); header.Setters.Add(new Setter(BackgroundProperty, B("#252938"))); header.Setters.Add(new Setter(ForegroundProperty, Brushes.White)); header.Setters.Add(new Setter(PaddingProperty, new Thickness(8)));
        var cell = new Style(typeof(TextBlock)); cell.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap)); cell.Setters.Add(new Setter(MarginProperty, new Thickness(6)));
        var grid = new DataGrid { HeadersVisibility = DataGridHeadersVisibility.Column, ColumnHeaderStyle = header, AutoGenerateColumns = false, IsReadOnly = true, GridLinesVisibility = DataGridGridLinesVisibility.None, Background = B(panel), BorderThickness = new(0), Foreground = Brushes.White, RowBackground = B(panel), AlternatingRowBackground = B("#1D2130"), FontSize = 13, SelectionMode = DataGridSelectionMode.Single };
        grid.Resources[typeof(TextBlock)] = cell;

        grid.Loaded += (_, _) => { foreach (var col in grid.Columns.OfType<DataGridTextColumn>()) col.ElementStyle = cell; }; return grid;
    }
    void EventsPage()
    {
        var rows = Rows("System").Concat(Rows("Application")).OrderByDescending(x => x.S("Дата")).ToList();
        var search = Input("Поиск по событиям", 90); search.Width = 185; search.Margin = new(0, 6, 12, 10);
        ComboBox Filter(string key, string prompt) => Choice([prompt, .. rows.Select(x => x.S(key)).Where(x => x != NA).Distinct().Order()], 0);
        var severity = Filter("Статус", "Важность"); var category = Filter("Категория", "Компонент"); var app = Filter("Приложение", "Приложение");
        var history = new StackPanel();
        var days = Choice([History.All, "Текущий сеанс Windows", "Последние 24 часа", "Последние 7 дней", "Последние 30 дней"], 0);
        var grid = Table(); grid.Height = Math.Clamp(72 + rows.Count * 46, 175, 450);
        var side = Label("", 14); side.Width = 245;
        var details = new ScrollViewer { Content = side, Height = grid.Height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        var layout = new DockPanel(); DockPanel.SetDock(details, Dock.Right); layout.Children.Add(details); layout.Children.Add(grid);
        foreach (var key in new[] { "Статус", "Дата", "Период", "Повторяемость", "Оценка события", "Категория", "Источник", "Код", "Описание", "Количество" })
        {
            grid.Columns.Add(new DataGridTextColumn { Binding = new Binding("[" + key + "]"), Header = key, SortMemberPath = "[" + key + "]", Width = key is "Код" or "Количество" ? 85 : 130 });
        }
        void Refresh()
        {
            history.Children.Clear();
            foreach (var x in Rows("Инциденты").Where(x => EventReview.Matches(x, days.SelectedIndex, report.Time)).Reverse().Take(100))
                history.Children.Add(Label("●   " + x.S("Дата") + "    " + x.S("Инцидент") + "   " + x.S("События"), 14, muted));
            details.Visibility = Visibility.Collapsed;
            bool Ok(Row r, string k, ComboBox f) => f.SelectedIndex == 0 || r.S(k) == (string)f.SelectedItem;
            grid.ItemsSource = rows.Where(r => Ok(r, "Статус", severity) && Ok(r, "Категория", category) && Ok(r, "Приложение", app) &&
             EventReview.Matches(r, days.SelectedIndex, report.Time) && TextOf(r).Contains(search.Text, StringComparison.OrdinalIgnoreCase))
             .GroupBy(r => string.Join("|", new[] { "Источник", "Код", "Файл", "Версия", "Модуль", "Исключение", "Устройство события", "BugCheck", "Статус", "Период", "Оценка события" }.Select(r.S))).Select(g =>
             {
                 Row r = new(); foreach (var pair in g.First()) r[pair.Key] = pair.Value; r.Put("Количество", g.Count());
                 r["Записи"] = string.Join("\n", g.Select(x => x.S("Дата") + " " + (x.ContainsKey("Инцидент") ? x.S("Инцидент") : ""))); return r;
             }).ToList();
        }
        grid.Sorting += (_, e) =>
        {
            e.Handled = true;
            var k = (string)e.Column.Header;
            bool descending = e.Column.SortDirection != System.ComponentModel.ListSortDirection.Descending;
            e.Column.SortDirection = descending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending;
            if (CollectionViewSource.GetDefaultView(grid.ItemsSource) is ListCollectionView view)
                view.CustomSort = Comparer<Row>.Create((a, b) => (descending ? -1 : 1) * (k is "Код" or "Количество" ? Nullable.Compare(a.N(k), b.N(k)) : string.Compare(a.S(k), b.S(k), StringComparison.CurrentCultureIgnoreCase)));
        };
        grid.SelectionChanged += (_, _) => { if (grid.SelectedItem is Row r) { details.Visibility = Visibility.Visible; side.Text = TextOf(r); } };
        foreach (var f in new[] { severity, category, app, days }) f.SelectionChanged += (_, _) => Refresh();
        search.TextChanged += (_, _) => Refresh(); Refresh();
        body.Children.Add(Card(Label(report.Days == 0 ? History.All+" • "+History.Limits : $"Фильтры применяются к собранным данным за {report.Days} дн.", 14, muted), Line(search, days, severity, category, app), layout));
        body.Children.Add(Label("Последние 100 инцидентов перезапуска • полная выборка в разделе «Хронология»", 16));
        if (Rows("Инциденты").Count == 0) body.Children.Add(Label("Нет записей за выбранный период", 14, muted));
        body.Children.Add(history);
    }
}
