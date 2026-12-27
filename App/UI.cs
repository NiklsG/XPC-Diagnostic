using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;
using Brush = System.Windows.Media.Brush;
using Path = System.IO.Path;
using static System.Windows.HorizontalAlignment;

partial class Dashboard : Window
{
    const string bg = "#090B10", panel = "#151823", accent = "#8B5CF6", muted = "#94A3B8", green = "#22C55E", amber = "#F59E0B", red = "#EF4444";
    static Brush B(string color) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    static readonly string[] pages = ["Обзор", "Комплектующие", "Мониторинг", "Диагностика", "Ошибки Windows", "Драйверы", "Сеть", "Отчёты", "Настройки", "Компоненты Windows", "Синие экраны", "Накопители", "Отладка датчиков", "Оперативная память", "Рекомендации", "Приложения", "Хронология", "История оборудования", "Сравнение отчётов"];
    readonly StackPanel menu = new(), body = new();
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBox order = Input("Номер заказа", 32), comment = Input("Описание проблемы", 700);
    readonly ComboBox mode = Choice(Scan.Modes, 1), period = Choice(["7 дней", "14 дней", "30 дней", "90 дней", History.All], 2);
    readonly CheckBox online = Tick("Проверить интернет и домашнюю сеть. Перед отправкой запросов я увижу адреса.", false);
    readonly CheckBox html = Tick("HTML", true), json = Tick("JSON", true), zip = Tick("ZIP", true);
    readonly TextBlock stage = Label("", 14, muted);
    readonly ProgressBar progress = new() { Height = 7, Foreground = B(accent), Background = B(bg), BorderThickness = new(0), Margin = new(0, 10, 0, 10) };
    readonly List<Block> preview = [];
    Report report;
    string folder, systemDisk;
    int page;
    bool busy;
    CancellationTokenSource cancellation;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    StreamWriter csv;
    readonly Dictionary<string, (double min, double sum, double max, long n)> stats = new();
    [STAThread]
    public static void Main()
    {
        if (Environment.GetCommandLineArgs().Contains("--verify-resources")) { Environment.ExitCode = Audit.Complete ? 0 : 4; return; }
        if (Environment.GetCommandLineArgs() is [_, "--apply-update"]) { Installer.Run(); return; }
        var app = new Application();
        app.DispatcherUnhandledException += (_, e) => { MessageBox.Show("Не удалось выполнить операцию. " + e.Exception.GetType().Name, "XPC"); e.Handled = true; };
        app.Run(new Dashboard());
    }
    static TextBlock Label(string s, double size = 15, string color = "#F8FAFC", bool bold = false) => new() { Text = s, FontSize = size, Foreground = B(color), TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new(0, 3, 0, 3) };
    static StackPanel Stack(params UIElement[] elements)
    {
        StackPanel p = new(); foreach (var el in elements) p.Children.Add(el); return p;
    }
    static WrapPanel Line(params UIElement[] elements)
    {
        WrapPanel p = new(); foreach (var el in elements) p.Children.Add(el); return p;
    }
    static Border Card(params UIElement[] children) => new() { Background = B(panel), BorderBrush = B("#252938"), BorderThickness = new(1), CornerRadius = new(14), Padding = new(16), Margin = new(0, 0, 12, 12), Child = Stack(children) };
    static TextBox Input(string title, int count) => new() { ToolTip = title, MaxLength = count, Padding = new(11), Background = B(bg), Foreground = Brushes.White, CaretBrush = Brushes.White, BorderBrush = B("#303548"), Margin = new(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap };
    static CheckBox Tick(string s, bool value)
    {
        var box = new CheckBox { Content = Label(s, 13, muted), IsChecked = value, VerticalContentAlignment = VerticalAlignment.Center, Margin = new(0, 6, 16, 6) };
        System.Windows.Automation.AutomationProperties.SetName(box, s); return box;
    }
    static ComboBox Choice(string[] options, int index) => new() { ItemsSource = options, SelectedIndex = index, Padding = new(10), Margin = new(0, 6, 14, 10), MinWidth = 130 };
    static Button Btn(string s, Action click, bool primary = false)
    {
        Button b = new() { BorderBrush = Brushes.Transparent, Content = s, Foreground = Brushes.White, Background = primary ? new LinearGradientBrush(Color.FromRgb(59, 130, 246), Color.FromRgb(139, 92, 246), 15) : B("#24293A"), Padding = new(17, 12, 17, 12), Margin = new(0, 5, 8, 5), Cursor = System.Windows.Input.Cursors.Hand, FontWeight = FontWeights.SemiBold };
        b.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button"><Border Name="Surface" CornerRadius="10" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" Padding="{TemplateBinding Padding}"><ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/></Border><ControlTemplate.Triggers><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Surface" Property="BorderBrush" Value="#C4B5FD"/></Trigger><Trigger Property="IsMouseOver" Value="True"><Setter Property="Opacity" Value=".78"/></Trigger><Trigger Property="IsPressed" Value="True"><Setter Property="Opacity" Value=".55"/></Trigger></ControlTemplate.Triggers></ControlTemplate>
""");
        b.Click += (_, _) => click(); return b;
    }
    internal Dashboard(bool interactive = true)
    {
        LoadOptions(); Theme(); Title = "XPC Diagnostic"; Background = B(bg); FontFamily = new("Segoe UI"); FontSize = 15;
        Width = Math.Min(1320, SystemParameters.WorkArea.Width); Height = Math.Min(890, SystemParameters.WorkArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen; UseLayoutRounding = true;
        DockPanel root = new() { Background = B(bg) };
        var brand = Label("XPC", 33, "#A79BFF", true); brand.FontStyle = FontStyles.Italic;
        comment.MinHeight = 78; comment.AcceptsReturn = true; comment.MaxHeight = 180; comment.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var side = sidebar = Side(brand); LoadCharts();
        DockPanel.SetDock(side, Dock.Left); root.Children.Add(side);
        scroll.Content = body; scroll.Padding = new(20, 12, 10, 14); root.Children.Add(scroll);
        var view = new Viewbox { Child = root, StretchDirection = StretchDirection.DownOnly };
        Content = view; SizeChanged += (_, _) => { double w = Math.Max(820, ActualWidth - 18); root.Width = w; root.Height = Math.Max(570, (ActualHeight - 42) * w / Math.Max(1, ActualWidth - 18)); };
        timer.Tick += (_, _) => Health();
        Closed += (_, _) => { closed = true; cancellation?.Cancel(); timer.Stop(); service.Updated -= Deliver; service.Dispose(); csv?.Dispose(); if (Hardware.Enabled) Task.Run(Hardware.Close).Wait(1200); };
        Loaded += async (_, _) =>
        {
            ShowPage(0);
            Installer.Ready();
            if (!interactive) StartMonitoring();
            else if (!await Welcome()) return;
            var data = await Task.WhenAll(Inventory.Jobs(true).Where(j => j.Title is "Процессор" or "Память" or "Видеокарта" or "Накопители" or "Windows" or "Тома").Select(j => Run(j)));
            try { var map = await Task.Run(Native.Volumes).WaitAsync(TimeSpan.FromSeconds(2)); systemDisk = map.GetValueOrDefault(Environment.SystemDirectory[..2]); } catch { }
            preview.AddRange(data); systemVolume = preview.Find(b => b.Title == "Тома")?.Rows.Find(t => t.S("Системный") == "Да"); if (page is 0 or 3 && summaryGrid != null) FillOverview(summaryGrid); else if (page == 1 && !busy && report == null) ShowPage(page);
        };
    }
    void ShowPage(int index)
    {
        tiles.Clear(); directStatus = null; summaryGrid = null; page = index; menu.Children.Clear(); charts.Clear(); status.Text = busy ? "●  Идёт проверка" : report == null ? "●  Готов к проверке" : "●  Проверка завершена";
        string icons = "\uE80F\uE950\uE9D9\uE9D5\uE7BA\uE964\uE774\uE8A5\uE713\uE9D9\uE7F4\uEDA2\uE9D9\uE964\uE946\uE71D\uE81C\uE823\uE8B1";
        foreach (int i in expert ? new[] { 0, 1, 13, 2, 15, 3, 14, 4, 16, 17, 18, 10, 5, 11, 6, 9, 12, 7, 8 } : new[] { 0 })
        {
            if (expert && i is 0 or 3 or 9) { var h = Label(i == 0 ? "ОСНОВНОЕ" : i == 3 ? "ДИАГНОСТИКА" : "СИСТЕМА", 11, muted, true); h.Margin = new(10, 7, 0, 1); menu.Children.Add(h); }
            int n = i; var button = Btn("", () => ShowPage(n), index == i);
            var icon = Label(icons[i].ToString(), 16); icon.FontFamily = new("Segoe MDL2 Assets"); icon.Margin = new(0, 3, 10, 0);
            button.Content = Line(icon, Label(pages[i], 14)); button.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left; button.Padding = new(8, 2, 3, 2); button.Margin = new(0);
            if (index != i) button.Background = Brushes.Transparent; menu.Children.Add(button);
        }
        foreach (var control in new FrameworkElement[] { mode, period, order, comment, online, startup, processNames, html, json, zip, stage, progress }) if (control.Parent is Panel p) p.Children.Remove(control);
        sidebar.Visibility = expert ? Visibility.Visible : Visibility.Collapsed; body.MaxWidth = expert ? double.PositiveInfinity : 1060;
        body.Children.Clear(); if (!expert) body.Children.Add(top); scroll.ScrollToTop();
        body.BeginAnimation(OpacityProperty, new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(220)));
        void Add(UIElement el) => body.Children.Add(el);
        if (expert) { Add(Label(index == 9 ? Sources.Title : pages[index], 30, "#FFFFFF", true)); Add(new Border { Height = 16 }); }
        updateBadge = Btn("", () => _ = CheckUpdates(true));
        Badge(); Add(updateBadge);
        if (!expert) Add(Label(Analysis.Admin ? "●  Администратор" : "●  Ограниченный режим • обычные права", 13, muted));
        if(index==17) { HardwareHistory(); return; }
        if(index==18) { ComparePage(); return; }
        if(index==16 && report!=null) { IncidentPage(); return; }
        if (index is 14 or 15 or 16) { SupportPage(index); return; }
        if (index == 5 && report != null) { Add(DataTable(Rows("Реестр устройств"), ["Состояние", "Устройство", "Код", "Виртуальное", "Производитель", "Версия", "Дата драйвера", "Hardware ID", "Класс"])); return; }
        if (index == 13) { MemoryPage(); return; }
        if (index == 12) { DebugPage(); return; }
        if (index == 2) { Monitoring(); return; }
        if (index == 9)
        {
            Add(Card(Label("Источники последней диагностики", 19), Label("Отсутствие класса может зависеть от сборки Windows, драйвера или прав. Проверка не изменяет систему. Резервный источник может вернуть меньше полей.", 14, muted)));
            var sources = report?.Data.Find(b => b.Title == Sources.Title);
            if (sources == null) Add(Btn("Перейти к диагностике", () => ShowPage(3), true));
            else foreach (var r in sources.Rows)
            {
                var state = r.S("Результат");
                var issues = r.S("Недоступные источники или пустые ответы");
                Add(Card(Label(r.S("Раздел") + "   ·   " + state, 16, state == "Основной источник" ? green : state == "Резервный источник" ? amber : muted),
                    Label(issues == "—" ? "" : issues, 13, muted), Label("Источник данных   ·   " + r.S("Использован источник"), 14)));
            }
            return;
        }
        if (index == 8)
        {
            Add(UpdateCard());
            Add(Card(Label("Конфиденциальность следующего отчёта", 18), startup, processNames)); Add(DriverCard());
            Add(Card(Label("Расширенная диагностика", 20), Label("Права администратора могут открыть доступ к SMART, TPM и заголовкам дампов. Номер заказа и описание переносятся в новое окно для той же учётной записи.", 14, muted),
             new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator) ? Label("Запущено с повышенными правами", 15, green) :
             Btn("Перезапустить от имени администратора", Restart)));
            Add(Card(Label("Форматы при сохранении", 19), Line(html, json, zip), Label("После проверки HTML, JSON и ZIP автоматически сохраняются в локальной папке XPC Diagnostic в LocalAppData. Перед отправкой проверьте содержимое.", 14, muted), Btn("Лицензии компонентов", Licenses)));
            const string projectUrl = "https://github.com/" + Release.Repo;
            Add(Card(Label("О программе", 19),
                Label("XPC Diagnostic   •   " + Core.Version, 16, "#B9AEFF", true),
                Label("Автор и разработчик   •   " + Core.Author, 14, muted),
                Line(Btn("GitHub   ·   " + Release.Repo, () => Open(projectUrl)))));
            return;
        }
        if (index is 0 or 3) { Overview(); if (expert && !busy && report == null) Add(DriverCard()); }
        if (index == 4 && report != null) { EventsPage(); return; }
        if (index is 10 or 11) { StorageOrCrash(index); return; }
        if (busy) { Add(Card(stage, progress,Btn("Отменить диагностику",()=>{ if(cancellation!=null){ cancellation.Cancel();stage.Text="Отмена • завершение текущего чтения"; } }))); if (index is 0 or 3 or 7) return; }
        if (!busy && report != null && index is 0 or 3 or 7)
        {
            Results(index); return;
        }
        if (!busy && index is 0 or 3 or 6)
        {
            Add(Card(Label("При запуске программа соберёт характеристики компьютера, температуры, показатели оборудования и системные ошибки. Отчёт останется на вашем ПК" + (RamProbe.Installed ? " Для проверки памяти используется установленный CPU-Z." : ""), 14, muted), Line(mode, period, Launch()), Label(History.Limits,13,muted),
             Label("Номер заказа   ·   необязательно", 13, muted), order, Label("Описание проблемы   ·   без личных данных и паролей", 13, muted), comment,
             Label("В отчёт могут войти имена программ и коды сбоев. Данные не отправляются автоматически.", 13, muted),
             online));
            if (index != 6) return;
        }
        var blocks = report?.Data ?? preview;
        if (report == null) Add(Label("Для получения всех данных запустите диагностику в разделе «Обзор».", 15, muted));
        foreach (var b in blocks.Where(b => index switch { 4 => b.Title is "System" or "Application" or "BSOD", 5 => b.Title is "Драйверы" or "Устройства" or "Видеокарта", 6 => b.Title is "Сетевые интерфейсы" or "Сеть" or "Частоты Wi-Fi" or "Профили сети" or "IP • настройки" or "Wi-Fi" or "Проверка сети", _ => true })) Details(b);
        if (index == 4) Add(Card(Label("Справочник BSOD", 19), Label(string.Join("\n", History.Codes.Select(p => $"0x{p.Key:X8}    {p.Value}")), 14, muted)));
    }
    void Licenses()
    {
        var asm = typeof(Dashboard).Assembly;
        var text = new StringBuilder();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            using var reader = new StreamReader(asm.GetManifestResourceStream(name)); text.AppendLine(name).AppendLine(reader.ReadToEnd());
        }
        new Window { Owner = this, Title = "Лицензии компонентов", Width = 720, Height = 510, Content = new TextBox { Text = text.ToString(), IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto } }.ShowDialog();
    }
    void ShowPageForm() { report = null; ShowPage(3); }
    void Details(Block b)
    {
        var e = new Expander { Foreground = Brushes.White, Header = $"{b.Title}    ·    {b.Rows.Count}", FontWeight = FontWeights.SemiBold };
        e.Expanded += (_, _) =>
        {
            if (e.Content != null) return;
            var p = new StackPanel();
            if (b.Rows.Count == 0) p.Children.Add(Label(Export.Empty(b), 14, muted));
            foreach (var row in b.Rows) p.Children.Add(Label("\n" + string.Join("\n", row.Select(x => x.Key + "    " + x.Value)), 14, muted));
            e.Content = p;
        }; body.Children.Add(Card(e));
    }
    static void Open(string path) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { MessageBox.Show("Не удалось открыть файл, папку или ссылку."); } }
    async void Start()
    {
        if (busy || updating || elevating) return;
        if (switching) { Notice("Инициализация датчиков", "Дождитесь окончания инициализации.", "Закрыть"); return; }
        int m = mode.SelectedIndex, days = new[] { 7, 14, 30, 90, 0 }[period.SelectedIndex];
        if (online.IsChecked == true && MessageBox.Show("Проверить связь с роутером и 1.1.1.1 и запросить адрес example.com у вашей службы DNS? При отказе продолжится локальная проверка.", "Проверка сети", MessageBoxButton.YesNo) != MessageBoxResult.Yes) online.IsChecked = false;
        var prior=report;
        cancellation=new();
        busy = true; report = null; progress.Value = 0; stage.Text = "Определение комплектующих"; ShowPage(0);
        try
        {
            var snapshot = await Scan.Start(m, days, online.IsChecked == true, order.Text, comment.Text, new Progress<(int, string)>(x => { progress.Value = Math.Max(progress.Value, x.Item1); stage.Text = $"{progress.Value}%   ·   {x.Item2}"; }), startup.IsChecked == true, processNames.IsChecked == true, service, prefs.Direct,cancellation.Token, Configurations.Folder); report = snapshot;
            cancellation.Dispose(); cancellation=null; stage.Text="Запись отчёта";
            folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XPC Diagnostic", Export.Name(report));
            await Task.Run(() => Export.Save(report, folder, true, true, true));
            progress.Value = 100; stage.Text = "100%   ·   Готово"; await Task.Delay(350);
        }
        catch (OperationCanceledException) { report=prior; return; }
        catch (Exception e) { MessageBox.Show("Не удалось завершить сбор или сохранение. " + e.GetType().Name); }
        finally { cancellation?.Dispose(); cancellation=null; busy = false; online.IsChecked = false; if (!closed) ShowPage(0); }
        if (!closed && report != null) Completed(report);
    }
    void Save() => SaveCopy(false);
    async void SaveCopy(bool extended)
    {
        if (html.IsChecked != true && json.IsChecked != true) { MessageBox.Show("Выберите HTML или JSON в настройках."); return; }
        OpenFolderDialog dialog = new(); if (dialog.ShowDialog() != true) return;
        var r = report; bool h = html.IsChecked == true, j = json.IsChecked == true, z = zip.IsChecked == true;
        var dest = Path.Combine(dialog.FolderName, Export.Name(r) + (extended ? "_Expert" : ""));
        if (Directory.Exists(dest)) { MessageBox.Show("Папка уже существует. Выберите другую папку."); return; }
        try { await Task.Run(() => Export.Save(r, dest, h, j, z, extended)); Open(dest); } catch { MessageBox.Show("Ошибка записи отчёта."); }
    }
    void Record()
    {
        if (csv != null) { csv.Dispose(); csv = null; }
        else
        {
            SaveFileDialog d = new() { FileName = "XPC_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv", Filter = "CSV|*.csv" };
            if (d.ShowDialog() != true) return;
            csv = new StreamWriter(d.FileName, false, new UTF8Encoding(true)) { AutoFlush = true }; csv.WriteLine("Время;" + string.Join(';', Sensors.Keys));
        }
        ShowPage(2);
    }
}



