using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media.Animation;
using System.Windows.Automation;
sealed class HardwareMonitoringService : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly Func<Task<Row>> sample;
    readonly TimeSpan interval;
    public event Action<Row> Updated;
    Task loop;
    long nextStorage;
    Row volume;
    void Storage(Row row)
    {
        if (sample != (Func<Task<Row>>)Sensors.Sample) return;
        if (Environment.TickCount64 >= nextStorage)
        {
            nextStorage = Environment.TickCount64 + 30000;
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                volume = new(); volume.Put("Том ГБ", d.TotalSize / 1073741824d); volume.Put("Том свободно ГБ", d.TotalFreeSpace / 1073741824d);
            }
            catch { volume = null; }
        }
        if (volume != null) foreach (var p in volume) row[p.Key] = p.Value;
    }
    public string LastError { get; private set; }
    public int Starts { get; private set; }
    public HardwareMonitoringService(Func<Task<Row>> source = null, int milliseconds = 1000)
    {
        sample = source ?? Sensors.Sample; interval = TimeSpan.FromMilliseconds(milliseconds);
    }
    public void Start()
    {
        lock (stop)
        {
            if (loop != null || stop.IsCancellationRequested) return;
            Starts++; loop = Task.Run(Run);
        }
    }
    async Task Run()
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            do
            {
                try
                {
                    var row = await sample().WaitAsync(stop.Token);
                    if (stop.IsCancellationRequested) break; Storage(row); if (stop.IsCancellationRequested) break;
                    LastError = null;
                    foreach (Action<Row> next in Updated?.GetInvocationList() ?? [])
                    {
                        try { next(row); } catch (Exception ex) { LastError = Audit.Error(ex); }
                    }
                }
                catch (Exception ex) when (!stop.IsCancellationRequested) { LastError = Audit.Error(ex); }
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
    public async Task<List<Row>> Capture(int count)
    {
        List<Row> rows = []; var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Add(Row row)
        {
            lock (rows)
            {
                if (rows.Count >= count) return;
                Row copy = new(); foreach (var p in row) copy[p.Key] = p.Value;
                rows.Add(copy); if (rows.Count == count) done.TrySetResult();
            }
        }
        Updated += Add;
        try
        {
            Start();
            try { await done.Task.WaitAsync(interval * count + TimeSpan.FromSeconds(3), stop.Token); } catch (TimeoutException) { }
            lock (rows) return rows.ToList();
        }
        finally { Updated -= Add; }
    }
    public void Dispose() => stop.Cancel();
}
sealed class LiveViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    public Row Reading { get; private set; } = new();
    public long Stamp { get; private set; } = -1;
    readonly long opened = Environment.TickCount64;
    public bool Stale(long now) => now - (Stamp < 0 ? opened : Stamp) > 5000;
    public string Status => Stamp < 0 ? (Stale(Environment.TickCount64) ? "Данные устарели" : "Ожидание показаний") : (Stale(Environment.TickCount64) ? "●  Данные устарели" : "●  Мониторинг активен") + "    ·    Последнее обновление: " + Reading.S("Время");
    public void Notify() => PropertyChanged?.Invoke(this, new(nameof(Status)));
    public void Apply(Row r, long stamp) { Reading = r; Stamp = stamp; Notify(); PropertyChanged?.Invoke(this, new(nameof(Reading))); }
}
partial class Dashboard
{
    readonly HardwareMonitoringService service = new();
    readonly LiveViewModel live = new();
    readonly Dictionary<string, (TextBlock text, ProgressBar bar)> tiles = new();
    TextBlock directStatus, indicator;
    CheckBox directSwitch;
    Button retry;
    bool switching, closed;
    Row systemVolume;
    internal static string Driver(Row r)
    {
        var value = r.S("Драйвер");
        var m = Regex.Match(value, @"^\d+\.0\.(1[0-9])\.(\d{4})$");
        if (!m.Success || !r.S("Модель").Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return value;
        string digits = m.Groups[1].Value[^1] + m.Groups[2].Value;
        return digits[..3] + "." + digits[3..];
    }
    void StartMonitoring()
    {
        if (timer.IsEnabled) return;
        service.Updated += Deliver; service.Start(); timer.Start();
    }
    void Deliver(Row r)
    {
        long stamp = Environment.TickCount64;
        if (closed) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (closed) return;
            live.Apply(r, stamp); TickSensors(r); Paint(); Health();
        }));
    }
    void Health()
    {
        live.Notify();
        watchStatus.Text=archive!=null?"Просмотр отчёта":live.Status.Split("    ·")[0];
        if (indicator != null) { indicator.Foreground = B(live.Stale(Environment.TickCount64) ? amber : green); indicator.ToolTip = service.LastError; }
        if (directStatus == null) return;
        var state = Hardware.State;
        directStatus.Text = switching ? "Инициализация" : busy && prefs.Direct && !Hardware.Enabled ? "Пауза для чтения ОЗУ" : !Hardware.Enabled ? "Прямой опрос выключен" :
         state.Initialization.StartsWith("Ошибка") ? "Ошибка инициализации • " + state.Initialization :
         state.Initialization is "Не запущена" or "Закрыта" or "Инициализация" ? "Инициализация" :
         state.PawnIO?.OpenError is > 0 ? state.PawnIO.Interface + " • Win32 " + state.PawnIO.OpenError :
         state.Errors.Length > 0 || !state.Driver.StartsWith("запущен") || state.Sensors.Length == 0 ? "Ограниченный доступ • PawnIO " + state.Driver : "Мониторинг активен";
        if (directSwitch != null) { directSwitch.IsChecked = busy ? prefs.Direct : Hardware.Enabled; directSwitch.IsEnabled = !switching && !busy; }
        if (retry != null) retry.Visibility = Hardware.Enabled ? Visibility.Visible : Visibility.Collapsed;
    }
    async Task ChangeDirect(bool enable, bool restart = false, bool initial = false)
    {
        if (busy) { directSwitch.IsChecked = Hardware.Enabled; return; }
        if (switching) { if (directSwitch != null) directSwitch.IsChecked = Hardware.Enabled; return; }
        if (!initial && enable && !Hardware.Enabled && MessageBox.Show("Разрешить LibreHardwareMonitorLib опрашивать процессор, видеокарту и плату при каждом запуске? Выбор можно изменить в настройках. Для части датчиков библиотека обращается к уже установленному драйверу PawnIO и загружает его модули. Возможен запуск установленного доверенного драйвера. Приложение не устанавливает драйвер и не изменяет защиту Windows.", "Расширенный мониторинг", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            directSwitch.IsChecked = false; return;
        }
        switching = true; if (directSwitch != null) directSwitch.IsEnabled = false;
        if (!initial) { prefs.Direct = enable; SaveOptions(); } Health();
        try
        {
            if (restart || !enable) await Task.Run(Hardware.Close).WaitAsync(TimeSpan.FromSeconds(6));
            if (!closed && enable) await Hardware.Begin();
        }
        catch (Exception ex) { MessageBox.Show("Не удалось перезапустить опрос • " + Audit.Error(ex)); }
        finally { switching = false; if (directSwitch != null) { directSwitch.IsEnabled = true; directSwitch.IsChecked = Hardware.Enabled; } Health(); }
    }
    Border DriverCard()
    {
        directSwitch = Tick("Расширенный мониторинг оборудования", Hardware.Enabled);
        directSwitch.Click += async (_, _) => await ChangeDirect(directSwitch.IsChecked == true);
        directStatus = Label("", 13, muted);
        retry = Btn("Повторно инициализировать датчики", async () => await ChangeDirect(true, true));
        Health();
        return Card(Line(directSwitch, directStatus), Label("Позволяет получать температуры процессора, обороты вентиляторов и дополнительные показатели. Для некоторых датчиков необходимы права администратора.", 13, muted), retry);
    }
    void Overview()
    {
        indicator = Label("", 14, green); indicator.DataContext = live;
        indicator.SetBinding(TextBlock.TextProperty, new Binding(nameof(LiveViewModel.Status)) { Mode = BindingMode.OneWay });
        AutomationProperties.SetAutomationId(indicator, "LiveStatus");
        body.Children.Add(Label("Текущее состояние ПК",22,"#FFFFFF",true));
        body.Children.Add(indicator);
        summaryGrid = GridFor(expert?288:215); body.Children.Add(summaryGrid); FillOverview(summaryGrid);
    }
    void Paint()
    {
        var r = live.Reading;
        if (r.N("Том ГБ") is double totalSize && totalSize > 0 && r.N("Том свободно ГБ") is double freeSize)
        {
            systemVolume = new Row(); systemVolume.Put("ГиБ", totalSize); systemVolume.Put("Свободно ГиБ", freeSize); systemVolume.Put("Свободно %", 100 * freeSize / totalSize);
        }
        string Temp(string key) => r.N(key + " °C") is double t ? $"  ·  {t:F0} °C" : "";
        foreach (var (title, controls) in tiles)
        {
            double? n = title switch { "Процессор" => r.N("CPU %"), "Видеокарта" => r.N("GPU %"), "Память" => r.N("RAM %"), _ => 100 - systemVolume?.N("Свободно %") };
            var load = n.HasValue ? $"Загрузка {n:F1}%" : "Загрузка —";
            controls.text.Text = title switch
            {
                "Процессор" => load + Temp("CPU") + (r.N("CPU МГц") is double hz?$"\n{hz:F0} МГц":""),
                "Видеокарта" => load + Temp("GPU") + (r.N("VRAM МиБ") is double v ? $"\nVRAM  {v / 1024:F2}" + (r.N("Всего VRAM МиБ") is double total ? $" / {total / 1024:F2}" : "") + " ГБ" : "\nVRAM —"),
                "Память" => (r.N("RAM ГБ") is double used ? $"{used:F2} / {r.N("Всего RAM ГБ"):F2} ГБ\n" : "") + load + (r.N("Доступно ГиБ") is double freeRam?$"  ·  свободно {freeRam:F1} ГиБ":""),
                _ => systemVolume?.N("Свободно ГиБ") is double free ? $"Свободно {free:F0} ГБ из {systemVolume.N("ГиБ"):F0} ГБ\nСистемный том" + (r.N("Диск °C") is double t?$"   •   макс. {t:F0} °C":"") : "Свободное место —"
            };
            var bar = controls.bar; bar.Visibility = n.HasValue ? Visibility.Visible : Visibility.Hidden;
            if (n.HasValue)
            {
                var from = bar.Value; double target = Math.Clamp(n.Value, 0, 100); bar.Value = target;
                bar.BeginAnimation(ProgressBar.ValueProperty, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(350)) { FillBehavior = FillBehavior.Stop });
            }
        }
    }
}
