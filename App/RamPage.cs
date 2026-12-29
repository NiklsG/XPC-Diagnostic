using System.Windows.Controls;
using System.Windows.Data;
partial class Dashboard
{
    TextBlock ramText;
    static string MemoryText(IEnumerable<Row> rows) => string.Join("\n", rows.Select(r => r.ContainsKey("Профиль") ?
        $"{r.S("Модуль")}   {r.S("Профиль")}  {(r.S("Режим") == "Паспортный" ? "★" : "")} #{r.S("Строка")}    {r.S("МГц")} МГц    {r.S("В")} В    {r.S("tCL")}–{r.S("tRCD")}–{r.S("tRP")}–{r.S("tRAS")}–{r.S("tRC")}   {r.S("Сравнение")}" :
        $"{r.S("Параметр")}    {(r.S("Значение") == NA ? r.S("Статус") : r.S("Значение"))} {(r.S("Единица") == "—" ? "" : r.S("Единица"))}    ·    {r.S("Источник")}"));
    async void SaveMemoryCopy()
    {
        var original = report;
        if (original == null) return;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Локальная копия HTML, JSON и ZIP с серийными номерами модулей" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var output = Path.Combine(dialog.FolderName, "XPC_RAM_" + Guid.NewGuid().ToString("N"));
            var data = original.Data.ToList();
            var block = data.Find(b => b.Title == RamReport.Prefix + RamReport.Modules);
            if (block == null) return;
            var rows = block.Rows.Select(r =>
            {
                if (!r.S("Параметр").EndsWith(" • Серийный номер")) return r;
                var m = original.Data.Find(b => b.Title == "Память")?.Rows.FirstOrDefault(x => x.S("Слот") + " • Серийный номер" == r.S("Параметр"));
                if (m?.Serial == null) return r;
                Row copy = new(); foreach (var pair in r) copy[pair.Key] = pair.Value;
                copy["Значение"] = m.Serial; copy["Статус"] = "Данные получены"; return copy;
            }).ToList();
            data[data.IndexOf(block)] = block with { Rows = rows };
            await Task.Run(() => Export.Save(original with { Data = data }, output, true, true, true));
            Open(output);
        }
        catch (Exception e) { System.Windows.MessageBox.Show("Не удалось сохранить копию • " + Audit.Error(e)); }
    }
    static DataGrid RamTable(List<Row> rows, bool profiles)
    {
        var table = Table();
        table.Height = Math.Clamp(48 + rows.Count * 43, 132, 410);
        string[] columns = profiles ? ["Модуль", "Профиль", "Строка", "МГц", "В", "tCL", "tRCD", "tRP", "tRAS", "tRC", "CR", "Режим", "Сравнение", "Время"] : ["Параметр", "Значение", "Единица", "Источник", "Статус", "Время"];
        foreach (var key in columns)
        {
            double width = key switch { "Время" => 235, "Сравнение" => 220, "Значение" or "Параметр" or "Источник" => 190, "Профиль" or "Статус" => 155, "Модуль" or "Режим" => 130, "Единица" => 92, _ => 72 };
            table.Columns.Add(new DataGridTextColumn { Header = key, Binding = new Binding("[" + key + "]") { TargetNullValue = "—", FallbackValue = "—" }, Width = width });
        }
        table.ItemsSource = rows; return table;
    }
    void MemoryPage()
    {
        if (report != null && Rows("Память").Any(r => r.Serial != null))
            body.Children.Add(Line(Btn("Экспорт с серийными номерами…", SaveMemoryCopy), Label("В стандартном отчёте номера скрыты", 13, muted)));
        if (report == null) body.Children.Add(Card(Label("Запустите диагностику для чтения модулей, контроллера и SPD.", 16), Launch()));
        if(archive==null)body.Children.Add(Card(Label("Мониторинг   •   текущие показания", 18, green, true), ramText = Label(MemoryText(RamReport.Live(latestReading)), 15)));
        foreach (var title in new[] { RamReport.General, RamReport.Alerts, RamReport.Modules, RamReport.Timings, RamReport.Profiles, RamReport.Controller, RamReport.Monitor })
        {
            var rows = Rows(RamReport.Prefix + title);
            if (rows.Count == 0) continue;

            var content = new StackPanel();
            if (title == RamReport.Modules) foreach (var m in Rows("Память").Where(x => x.Serial != null))
                content.Children.Add(Label(m.S("Слот") + " • Серийный номер    " + m.Serial + "  (только здесь)", 14, muted));
            var profiles = title == RamReport.Profiles && rows[0].ContainsKey("Профиль");
            if (profiles) content.Children.Add(Label("CPU-Z • SPD    Тайминги указаны в тактах. Совпадение не подтверждает выбор профиля в BIOS.", 14, muted));
            if (title == RamReport.Alerts) foreach (var item in rows) content.Children.Add(Label(item.S("Параметр") + "   ·   " + item.S("Значение"), 15, item.S("Параметр") == "Сведения" ? muted : amber));
            else content.Children.Add(RamTable(rows, profiles));
            var panel = new Expander { Header = Label(title + (title == RamReport.Monitor ? " • снимок отчёта" : ""), 17, "#F8FAFC", true), IsExpanded = title is RamReport.General or RamReport.Alerts or RamReport.Timings, Content = content };
            body.Children.Add(Card(panel));
        }
    }
}
