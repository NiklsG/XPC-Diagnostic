using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using System.Text.Json;
using System.Runtime.InteropServices;

sealed class Preferences
{
    public bool Compact {get;set;}
    public bool Dense {get;set;}
    public int Scale {get;set;} = 1;
    public int Home {get;set;}
    public int ChartSize {get;set;} = 1;
    public List<uint> Stars {get;set;} = [];
    public List<uint> Recent {get;set;} = [];
    public bool Direct { get; set; } = true;
    public bool Automatic { get; set; } = true;
    public bool Preview { get; set; }
    public string Skip { get; set; }
    public DateTime? Last { get; set; }
    public string LastTag { get; set; }
    public bool? LastPreview { get; set; }
    public bool Html { get; set; } = true;
    public bool Json { get; set; } = true;
    public bool Zip { get; set; } = true;
    public bool Startup { get; set; } = true;
    public bool Processes { get; set; } = true;
    public static Preferences Load(string path) => File.Exists(path) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? throw new InvalidDataException() : new();
    public void Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var tmp = path + Guid.NewGuid().ToString("N");
        using (var stream = File.Open(tmp, FileMode.CreateNew)) JsonSerializer.Serialize(stream, this);
        File.Move(tmp, path, true);
    }
}

partial class Dashboard
{
    Preferences prefs;
    string OptionsPath => Path.Combine(Path.GetDirectoryName(preference), "options.json");
    void LoadOptions()
    {
        try { prefs = Preferences.Load(OptionsPath); prefs.Stars??=[]; prefs.Recent??=[]; }
        catch { prefs = new() { Direct = false, Automatic = false }; stage.Text = "Не удалось прочитать настройки"; }
        foreach (var (box, value) in new[] { (html,prefs.Html), (json,prefs.Json), (zip,prefs.Zip), (startup,prefs.Startup), (processNames,prefs.Processes) })
        {
            box.IsChecked = value;
            box.Click += (_, _) => SaveOptions();
        }
    }
    void SaveOptions()
    {
        prefs.Html = html.IsChecked == true; prefs.Json = json.IsChecked == true; prefs.Zip = zip.IsChecked == true;
        prefs.Startup = startup.IsChecked == true; prefs.Processes = processNames.IsChecked == true;
        try { prefs.Write(OptionsPath); }
        catch { Notice("Настройки", "Нет доступа к файлу настроек. Изменения действуют до выхода.", "Закрыть"); }
    }
    Window Popup(string heading, params UIElement[] elements)
    {
        var content = Stack([Label("XPC   /   DIAGNOSTIC", 13, "#B9AEFF", true), Label(heading, 23, "#FFFFFF", true), ..elements]);
        content.Margin = new(24);
        var window = new Window { Owner = this, Title = heading, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(650, SystemParameters.WorkArea.Width), MaxHeight = SystemParameters.WorkArea.Height * .92,
            SizeToContent = SizeToContent.Height, Background = B(bg), FontFamily = FontFamily, FontSize = 15,
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content } };
        window.SourceInitialized += (_, _) => DarkTitle(window);
        return window;
    }
    int Notice(string heading, string message, params string[] choices)
    {
        int result = -1;
        var line = Line();
        var copy = Label(message, 15, "#CBD5E1"); copy.Margin = new(0,14,0,18);
        var dialog = Popup(heading, copy, line);
        foreach (var (i, title) in choices.Index())
        {
            var b = Btn(title, () => { result = i; dialog.Close(); }, i == 0);
            System.Windows.Automation.AutomationProperties.SetName(b,title);
            b.Content = Label(title, 14); b.MaxWidth = Math.Min(550, dialog.Width - 70);
            line.Children.Add(b);
        }
        dialog.ShowDialog(); return result;
    }
    async Task<bool> Welcome()
    {
        if (!Analysis.Admin && Environment.GetCommandLineArgs() is [_, "--restore", _]) { Close(); return false; }
        if (!Analysis.Admin && Notice("Для полной диагностики необходимы права администратора",
            "Для получения температур, частот, напряжений, системных журналов и дополнительных сведений об оборудовании рекомендуется запустить XPC Diagnostic от имени администратора.",
            "Запустить от имени администратора", "Продолжить без прав администратора") == 0 && await Elevate()) return false;
        await Restore();
        if (closed) return false;
        StartMonitoring();
        if (prefs.Direct) _ = ChangeDirect(true, initial:true);
        if (prefs.Automatic) _ = CheckUpdates(false);
        else UpdateLog.Write("Автоматическая проверка отключена в настройках.");
        return !closed;
    }
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    static string Downloads() => SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var path) == 0 ? path : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    void Completed(Report r, Func<SaveFileDialog,bool> choose = null)
    {
        int N(Status s) => r.Checks.Count(x => x.Level == s);
        var options = new List<string> { "Сохранить отчёт", "Посмотреть результаты", "Закрыть" };
        if (expert) options.Add("Сохранить расширенный отчёт");
        int selected = Notice("Диагностика завершена!",
            $"Проверок выполнено: {r.Checks.Count(x => x.Completed)} из {r.Checks.Count}.\nИстория: {N(Status.История)}. Информация: {N(Status.Информация)}.\nБез замечаний: {N(Status.Норма)}.\nПредупреждений: {N(Status.Внимание)}.\nКритических проблем: {N(Status.Серьёзно)}.\nНедоступных проверок: {N(Status.Недоступно)}.\nПропущено: {N(Status.Пропущено)}. Не поддерживается: {N(Status.НеПоддерживается)}. Требуют разрешения: {N(Status.Разрешение)}.\n\nСохраните диагностический отчёт и отправьте его специалисту технической поддержки XPC.", options.ToArray());
        if (selected == 1) { ShowPage(expert ? 24 : 0); if(!expert)scroll.ScrollToEnd(); }
        if (selected is 0 or 3) SaveJson(r, selected == 3, choose);
    }
    void SaveJson(Report r, bool extended, Func<SaveFileDialog,bool> choose)
    {
        var dialog = new SaveFileDialog { Filter = "JSON|*.json", InitialDirectory = Downloads(), FileName = "XPC_" + r.Time.ToString("yyyyMMdd_HHmmss") + (extended ? "_Expert" : "") + ".json" };
        if (!(choose?.Invoke(dialog) ?? dialog.ShowDialog(this) == true)) return;
        try
        {
            File.WriteAllText(dialog.FileName, Export.Serialize(Export.ForExport(r, extended)));
            int action = Notice("Отчёт сохранён", dialog.FileName, "Открыть папку с отчётом", "Скопировать путь к файлу", "Закрыть");
            if (action == 0) Open(Path.GetDirectoryName(dialog.FileName));
            if (action == 1) Clipboard.SetText(dialog.FileName);
        }
        catch (Exception ex) { Notice("Операция не выполнена", ex.Message, "Закрыть"); }
    }
}
