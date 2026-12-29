using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Security.Cryptography;
using System.Diagnostics;
partial class Dashboard
{
    void SupportPage(int index)
    {
        if (report == null) { body.Children.Add(Card(Label("Запустите диагностику для сбора сведений."), Launch())); return; }
        if (index == 14)
        {
            if (!expert) body.Children.Add(Btn("← К результатам", () => ShowPage(0)));
            var tips = Rows(Insights.Advice);
            if (tips.Count == 0) body.Children.Add(Card(Label("По полученным данным рекомендаций нет. Проверьте доступность источников.")));
            foreach (var tip in tips)
            {
                var priority = tip.S("Приоритет"); var tone = priority.StartsWith("Крит") ? "#FF7781" : priority.StartsWith("Треб") ? amber : green;
                var panel = new StackPanel();
                panel.Children.Add(Label(priority, 14, tone, true)); panel.Children.Add(Label(tip.S("Обнаружено"), 19, "#FFFFFF", true));
                panel.Children.Add(Label(tip.S("Действия"), 16));
                if (expert) foreach (var k in new[] { "Основание", "Почему важно", "Последствия", "Уверенность" }) panel.Children.Add(Label(k + "   ·   " + tip.S(k), 14, muted));
                if(expert)
                {
                    var finding=report.Checks.Find(f=>f.Title==tip.S("Обнаружено"));
                    if(finding!=null)panel.Children.Add(Label("Гипотезы • "+finding.Causes,14,muted));
                    panel.Children.Add(Line(Btn("Копировать",()=>CopyText(TextOf(tip))),Btn("Результаты",()=>ShowPage(24))));
                }
                body.Children.Add(Card(panel));
            }
            return;
        }
        if (index == 15)
        {
            foreach (var x in Rows(Insights.Memory)) body.Children.Add(Card(Label(TextOf(x))));
            var apps = Rows(Applications.Title);
            if (apps.Count == 0) { body.Children.Add(Label("Нет сведений по приложениям. Проверьте разрешение на сбор имён и доступность счётчиков Windows.")); return; }
            body.Children.Add(Label("Физическая память по приватным страницам. Общие страницы не суммируются. Ввод и вывод включают операции с файлами, сетью и устройствами.", 14, muted));
            string[] metrics = ["Private WS МиБ", "Private Bytes МиБ", "ЦП %", "GPU %", "VRAM МиБ", "Ввод МиБ/с", "Вывод МиБ/с"];
            var choice = Choice(metrics, 0); body.Children.Add(choice); var list = new StackPanel(); body.Children.Add(list);
            void Render()
            {
                list.Children.Clear(); int rank = 0;
                foreach (var a in apps.OrderByDescending(r => r.N(metrics[choice.SelectedIndex])))
                {
                    string summary = $"{++rank}.  {a.S("Приложение")}    × {a.S("Процессов")}     {metrics[choice.SelectedIndex]}   {a.S(metrics[choice.SelectedIndex])}";
                    var exp = new Expander { Header = Label(summary, 15, "#F8FAFC", true) };
                    exp.Expanded += (_, _) =>
                    {
                        if (exp.Content != null) return;
                        var children = Rows(Applications.Details).Where(r => r.S("Группа") == a.S("Группа")).ToList();
                        exp.Content = Stack(Label(TextOf(a), 14, muted), DataTable(children, ["Процесс", "PID", "WS МиБ", .. metrics]));
                    };
                    list.Children.Add(exp);
                }
            }
            choice.SelectionChanged += (_, _) => { if (choice.SelectedIndex >= 0) Render(); }; Render(); return;
        }
        if (index == 16)
        {
            body.Children.Add(Label("Соседние события не доказывают общую причину. Подробности и повторения доступны в журнале Windows.", 14, muted));
            body.Children.Add(DataTable(Rows(Insights.Timeline), ["Дата", "Период", "Оценка события", "Событие", "Приложение", "Код", "Связанные события", "Уверенность связи", "Возможные причины", "Действия", "Повторений", "Диск"]));
        }
    }
    static DataGrid DataTable(List<Row> rows, string[] keys)
    {
        var table = Table(); table.Height = Math.Clamp(rows.Count * 48 + 60, 125, 480);
        foreach (var key in keys) table.Columns.Add(new DataGridTextColumn { Header = key, Width = key == "PID" ? 76 : key.Length > 10 ? 206 : 140, Binding = new Binding("[" + key + "]") { FallbackValue = "—", TargetNullValue = "—" }, SortMemberPath = "[" + key + "]" });
        table.ItemsSource = rows; return table;
    }
    void Wizard()
    {
        if (busy || Hardware.Enabled) { MessageBox.Show("Сначала завершите диагностику и выключите прямой опрос."); return; }
        var result = MessageBox.Show("Для установки или восстановления PawnIO используйте официальную подписанную версию 2.2.0. Скачанный файл будет проверен перед запуском. Выбирайте Official. Не используйте Unrestricted.\n\nДа — открыть сайт PawnIO. После скачивания повторно откройте мастер.\nНет — выбрать скачанный файл.\nОтмена — выйти.", "PawnIO • шаг 1 из 2", MessageBoxButton.YesNoCancel, MessageBoxImage.Information, MessageBoxResult.Cancel);
        if (result == MessageBoxResult.Yes) { Open("https://pawnio.eu/"); return; }
        if (result != MessageBoxResult.No) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "PawnIO_setup.exe|PawnIO_setup.exe" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            using var file = File.OpenRead(dialog.FileName);
            if (file.Length > 100_000_000 || Convert.ToHexString(SHA256.HashData(file)) != "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032") { MessageBox.Show("Файл не совпадает с проверенным подписанным выпуском 2.2.0. Запуск отменён."); return; }
            if (MessageBox.Show("Запустить официальный установщик PawnIO с повышением прав? Установка или восстановление изменит драйверы Windows. Выберите Official и подтвердите действие в установщике. После завершения повторите диагностику.", "PawnIO • шаг 2 из 2", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory });
        }
        catch (Exception ex) { MessageBox.Show("Установщик не запущен • " + Audit.Error(ex)); }
    }
}
