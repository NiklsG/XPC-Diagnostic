using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using System.Diagnostics;
using System.Net.Http;

partial class Dashboard
{
    Button updateBadge;
    TextBlock updateStatus;
    bool updating, checking;
    Release pending;
    string updateText = "";
    void Badge()
    {
        if (updateBadge == null) return;
        updateBadge.Visibility = pending == null ? Visibility.Collapsed : Visibility.Visible;
        updateBadge.Content = "●   Доступна версия " + pending?.Tag;
        if (updateStatus != null) updateStatus.Text = "Последняя проверка • " + (prefs.Last?.ToString("g") ?? "ещё не выполнялась") + "\n" + updateText;
    }
    Border UpdateCard()
    {
        var auto = Tick("Проверять обновления при запуске", prefs.Automatic);
        var preview = Tick("Получать тестовые версии", prefs.Preview);
        auto.Click += (_,_) => { prefs.Automatic = auto.IsChecked == true; SaveOptions(); };
        preview.Click += (_,_) => { prefs.Preview = preview.IsChecked == true; pending = null; updateText = ""; SaveOptions(); Badge(); };
        updateStatus = Label("", 14, muted); Badge();
        return Card(Label("Обновления   •   " + Core.Version, 19), auto, preview, updateStatus, Btn("Проверить обновления", () => _ = CheckUpdates(true), true));
    }
    static string UpdateError(Exception ex) => ex switch
    {
        HttpRequestException h when h.Message.StartsWith("GitHub") => h.Message,
        HttpRequestException => "Нет соединения с GitHub. Проверьте доступ к интернету.",
        OperationCanceledException => "Запрос отменён или истекло время ожидания.",
        InvalidDataException or IOException or UnauthorizedAccessException => ex.Message,
        _ => "Не удалось проверить данные выпуска • " + ex.GetType().Name
    };
    async Task CheckUpdates(bool manual)
    {
        if (checking || updating || closed) return;
        checking = true; updateText = "Проверка GitHub…"; Badge();
        bool previews = prefs.Preview;
        try
        {
            var next = await Task.Run(() => Releases.Latest(previews));
            if (closed || previews != prefs.Preview) return;
            prefs.Last = DateTime.Now; SaveOptions();
            pending = next;
            updateText = next == null ? "Более новых версий нет." : "Доступно обновление " + next.Tag;
            if (next == null) return;
            if (!manual && prefs.Skip == next.Tag) { pending = null; updateText = "Пропущена версия " + next.Tag; return; }
            if (!manual && (!prefs.Automatic || busy || !IsEnabled || OwnedWindows.Count > 0)) return;
            int action = Notice("Доступна новая версия XPC Diagnostic",
                $"Текущая версия   {Core.Version}\nНовая версия   {next.Tag}   •   {next.Size / 1048576d:F1} МиБ\n\n{next.Notes}\n\nИсточник • GitHub / {Release.Repo}. Для выпусков без цифровой подписи доверие основано на доступе к репозиторию через HTTPS. SHA-256 проверяет целостность файла.",
                "Обновить сейчас", "Позже", "Пропустить эту версию");
            if (action == 2) { prefs.Skip = next.Tag; pending = null; updateText = "Пропущена версия " + next.Tag; SaveOptions(); }
            if (action == 0) await UpdateNow(next);
        }
        catch (Exception ex) { updateText = UpdateError(ex); if (manual && !closed) Notice("Проверка обновлений", updateText, "Закрыть"); }
        finally { checking = false; if (!closed) Badge(); }
    }
    async Task UpdateNow(Release next)
    {
        if (busy || switching || elevating || csv != null) { Notice("Обновление отложено", "Дождитесь завершения диагностики, записи и инициализации датчиков.", "Закрыть"); return; }
        updating = true;
        string folderPath = null, path = null;
        bool sent = false;
        try
        {
            folderPath = Installer.Workspace();
            path = Path.Combine(folderPath, "Package.exe");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            var bar = new ProgressBar { Height = 8, Maximum = next.Size, Foreground = B(accent), Background = B(panel), Margin = new(0,12,0,12) };
            var info = Label("Получение контрольной суммы…", 14, muted);
            var dialog = Popup("Обновление " + next.Tag, bar, info, Btn("Отменить", timeout.Cancel));
            var clock = Stopwatch.StartNew();
            var progress = new Progress<long>(n =>
            {
                bar.Value = n;
                info.Text = $"{n * 100d / next.Size:F0} %   •   {n / Math.Max(.01, clock.Elapsed.TotalSeconds) / 1048576:F2} МиБ/с   •   осталось {(next.Size-n)/1048576d:F1} МиБ";
            });
            string hash = null;
            Exception failure = null;
            bool finished = false;
            dialog.Closing += (_, e) => { if (!finished) { e.Cancel = true; timeout.Cancel(); } };
            dialog.Loaded += async (_,_) =>
            {
                try
                {
                    hash = await Task.Run(() => Releases.Download(next, path, progress, timeout.Token));
                    info.Text = "Проверка файла и цифровой подписи…";
                    await Task.Run(() => Releases.Validate(path, next.Tag, hash));
                    timeout.Token.ThrowIfCancellationRequested();
                }
                catch (Exception ex) { failure = ex; }
                finally { finished = true; dialog.Close(); }
            };
            dialog.ShowDialog();
            if (failure != null) { Notice("Загрузка остановлена", UpdateError(failure), "Закрыть"); return; }
            if (closed || busy || hash == null) return;
            SaveOptions();
            try
            {
                IsEnabled = false;
                await Installer.Start(path, next, hash);
                sent = true; Close();
            }
            catch (Exception ex)
            {
                IsEnabled = true;
                if (Notice("Автоматическая замена недоступна", UpdateError(ex), "Сохранить новую версию", "Отмена") != 0) return;
                var save = new SaveFileDialog { Filter = "Программа|*.exe", FileName = Release.Asset, InitialDirectory = Downloads() };
                if (save.ShowDialog(this) != true) return;
                using var locked = File.OpenRead(path);
                Releases.Validate(path, next.Tag, hash);
                File.Copy(path, save.FileName, false);
                Notice("Обновление сохранено", save.FileName, "Закрыть");
            }
        }
        catch (Exception ex) { if (!closed) Notice("Обновление не выполнено", UpdateError(ex), "Закрыть"); }
        finally
        {
            updating = false;
            if (!sent && path != null)
            {
                Installer.TryDelete(path);
                Installer.TryDelete(Path.Combine(folderPath,"Updater.exe"));
                try { Directory.Delete(folderPath); } catch { }
            }
        }
    }
}
