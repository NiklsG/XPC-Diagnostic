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
    const string bg = "#0D0E14", panel = "#181A25", accent = "#805CF5", muted = "#A6ADC3", green = "#46C780", amber = "#E5AD55", red = "#EF626D";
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
        Button b = new() { BorderBrush = Brushes.Transparent, Content = s, Foreground = Brushes.White, Background = primary ? new LinearGradientBrush(Color.FromRgb(57, 132, 245), Color.FromRgb(128, 92, 245), 15) : B("#242536"), Padding = new(17, 12, 17, 12), Margin = new(0, 5, 8, 5), Cursor = System.Windows.Input.Cursors.Hand, FontWeight = FontWeights.SemiBold };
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
        var view = new Viewbox { Child = root, StretchDirection = StretchDirection.Both };
        Content=view; SizeChanged+=(_,_)=>ResizeRoot();
        PreviewKeyDown+=(_,e)=>{if(expert && e.Key==System.Windows.Input.Key.K && System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control){e.Handled=true;Search();}};
        timer.Tick += (_, _) => Health();
        Closed += (_, _) => { closed = true; if(interactive && prefs.Recent?.Count>0)SaveOptions(); lifetime.Cancel(); sectionStop?.Cancel(); cancellation?.Cancel(); timer.Stop(); service.Updated -= Deliver; service.Dispose(); csv?.Dispose(); if (Hardware.Enabled) Task.Run(Hardware.Close).Wait(1200); };
        Loaded += async (_, _) =>
        {
            ShowPage(expert?nav.Route(Math.Clamp(prefs.Home,0,8)):0);
            Installer.Ready();
            if (!interactive) StartMonitoring();
            else if (!await Welcome()) return;
            await InitialData();
        };
    }
    void ShowPage(int index)
    {
        renderId++; sectionStop?.Cancel(); ramText=null; tiles.Clear(); directStatus = null; summaryGrid = null; page = index; menu.Children.Clear(); charts.Clear(); status.Text = busy ? "●  Идёт проверка" : report == null ? "●  Готов к проверке" : "●  Проверка завершена";
        foreach (var control in new FrameworkElement[] { mode, period, order, comment, online, startup, processNames, html, json, zip, stage, progress }) if (control.Parent is Panel p) p.Children.Remove(control);
        sidebar.Visibility = expert ? Visibility.Visible : Visibility.Collapsed; body.MaxWidth = expert ? 1510 : 1060;
        body.Children.Clear(); if (!expert) body.Children.Add(top); scroll.ScrollToTop();
        body.BeginAnimation(OpacityProperty, new DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(220)));
        void Add(UIElement el) => body.Children.Add(el);
        if(expert)Shell(index);
        updateBadge = Btn("", () => _ = CheckUpdates(true));
        Badge(); Add(updateBadge);
        if (!expert) Add(Label(Analysis.Admin ? "●  Администратор" : "●  Ограниченный режим • обычные права", 13, muted));
        if (busy) Add(Card(stage,progress,Line(Btn("Отменить диагностику",()=>{cancellation?.Cancel();stage.Text="Завершение текущего чтения…";}))));
        if(expert){RoutePage(index);return;}
        if(index==14){SupportPage(14);return;}
        Overview();
        if(busy)return;
        if(report!=null)Results(0);else LaunchForm();
    }
    void LaunchForm()
    {
        body.Children.Add(Card(Label("Параметры проверки",19,"#F1F2F7",true),
            Line(mode,period), Label("Номер заказа   ·   необязательно",13,muted),order,
            Label("Что происходит с компьютером?",14),comment,online,
            Label("Результаты сохраняются на этом ПК. Не указывайте пароли и личные данные.",13,muted),
            new Expander{Header="Подробнее",Foreground=B(muted),Content=Label(History.Limits,13,muted)},Line(Launch())));
        if(expert)body.Children.Add(DriverCard());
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
        if (busy || updating || elevating || archive!=null) return;
        sectionStop?.Cancel();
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
        finally { cancellation?.Dispose(); cancellation=null; busy = false; online.IsChecked = false; if (!closed) {sections.Clear();cache.Clear();ShowPage(expert && report!=null?24:0);} }
        if (!closed && report != null) Completed(report);
    }
    void Save() {if(archive!=null)ExportOriginal(archive.Path);else SaveCopy(false);}
    async void SaveCopy(bool extended)
    {
        if (html.IsChecked != true && json.IsChecked != true) { MessageBox.Show("Выберите HTML или JSON в настройках."); return; }
        OpenFolderDialog dialog = new(); if (dialog.ShowDialog() != true) return;
        var r = report; bool h = html.IsChecked == true, j = json.IsChecked == true, z = zip.IsChecked == true;
        var dest = Path.Combine(dialog.FolderName, Export.Name(r) + (extended ? "_Expert" : ""));
        if (Directory.Exists(dest)) { MessageBox.Show("Папка уже существует. Выберите другую папку."); return; }
        try { await Task.Run(() => Export.Save(r, dest, h, j, z, extended)); Open(dest); } catch { MessageBox.Show("Ошибка записи отчёта."); }
    }
    void BeginCsv(string path)
    {
        csv=new StreamWriter(path,false,new UTF8Encoding(true)){AutoFlush=true};
        csv.WriteLine("Время;"+string.Join(';',Sensors.Keys));
    }
    void Record()
    {
        if (csv != null) { csv.Dispose(); csv = null; }
        else
        {
            SaveFileDialog d = new() { FileName = "XPC_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv", Filter = "CSV|*.csv" };
            if (d.ShowDialog() != true) return;
            try{BeginCsv(d.FileName);}catch(Exception e){csv?.Dispose();csv=null;Notice("Запись недоступна",Audit.Error(e),"Закрыть");}
        }
        ShowPage(2);
    }
}



