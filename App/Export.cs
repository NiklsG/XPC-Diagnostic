using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
static class Export
{
    static string E(string s) => System.Net.WebUtility.HtmlEncode(s);
    public static string Summary(Report r) => $"Замечаний: {r.Checks.Count(x => x.Level >= Status.Внимание)}   •   История: {r.Checks.Count(x => x.Level == Status.История)}   •   Информация: {r.Checks.Count(x => x.Level == Status.Информация)}   •   Недоступно правил: {r.Checks.Count(x => x.Level == Status.Недоступно)}";
    public static string Brief(Report r) => $"XPC {r.AppVersion} • {r.Time:g} • {r.Mode} • {(r.Days == 0 ? "Вся доступная история Windows" : r.Days + " дн.")}\nЗаказ {r.Order} • {r.Comment}\n{Summary(r)}\n" + string.Join("\n", r.Data.Where(b => b.Title is "Процессор" or "Видеокарта" or "Накопители" or "Память").SelectMany(b => b.Rows.Select(x => b.Title + " • " + (b.Title == "Память" ? x.S("ГиБ") + " ГиБ" : x.S("Модель"))))) + "\n" + string.Join("\n", r.Checks.Where(x => x.Level >= Status.Внимание || x.Level is Status.История or Status.Информация).Select(x => x.State + " • " + x.Title + " • " + x.Description + " • " + x.Value + " • " + x.Advice));
    public static string Html(Report r)
    {
        StringBuilder b = new("""
<!doctype html><html lang="ru"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>XPC Diagnostic</title><style>
body{background:#090B10;color:white;font:16px/1.55 Segoe UI,sans-serif;max-width:980px;margin:5% auto;padding:16px}
strong,button{background:linear-gradient(120deg,#3b82f6,#8b5cf6);color:white;padding:8px 14px;border:0;border-radius:10px}
button{float:right;cursor:pointer}details,article{background:#151823;border:1px solid #252938;border-radius:14px;padding:16px;margin:10px 0}
summary{font-weight:bold;cursor:pointer}p,small,dt{color:#94a3b8}dl{display:grid;grid-template-columns: minmax(100px,32%) auto;border-top:1px solid #303441;padding-top:10px}
dd{margin:0}body{overflow-wrap:anywhere}article{border-left:4px solid #94a3b8}.s1{border-color:#22c55e}.s2{border-color:#f59e0b}.s3{border-color:#ef4444}
@media print{body,article,details,strong{background:white;color:black}p,small,dt{color:#333}button{display:none}article,dl{break-inside:avoid}}
</style><body><button onclick="document.querySelectorAll('details').forEach(d=>d.open=true);window.print()">Печать / PDF</button>
""");
        b.Append($"<h2><strong>XPC</strong> Diagnostic · {E(r.AppVersion)}</h2>");
        b.Append($"<p>{r.Time:dd.MM.yyyy HH:mm:ss} · {E(r.Mode)} · {(r.Days == 0 ? "Вся доступная история Windows" : r.Days + " дн.")}</p><h1>{Summary(r)}</h1><p>{r.ReportId} · {r.DurationSeconds:F1} с · Администратор {Val(r.Administrator)}</p>");
        if (r.Order != "") b.Append($"Заказ № {E(r.Order)}");
        b.Append($"<p>{E(r.Comment)}</p>Результаты относятся только к периоду наблюдения. Предупреждение требует проверки.");
        foreach (var g in r.Checks.GroupBy(f => f.Level))
        {
            b.Append($"<details {(g.Key >= Status.Внимание ? "open" : "")}><summary>{g.First().State} · {g.Count()}</summary>");
            foreach (var f in g)
            {
                b.Append($"<article class=s{(int)f.Level}><small>{E(f.Id)}</small><h3>{E(f.Title)} · {E(f.Value)}</h3>{E(f.Description)}");
                if (f.Level >= Status.Внимание) b.Append($"<p>Возможные причины · {E(f.Causes)}</p>Специалисту · {E(f.Advice)}");
                b.Append("</article>");
            }
            b.Append("</details>");
        }
        b.Append("<h2>Конфигурация и измерения</h2>");
        b.Append($"<p>{E(r.ReportMode)} • {E(r.HardwareDiagnostics.CountsText())}</p>");
        if (r.ReportMode == "Расширенный") b.Append("<details><summary>Исходные показания</summary><pre>" + E(r.HardwareDiagnostics.Text()) + "</pre></details>");
        foreach (var part in r.Data.OrderByDescending(x => x.Title == Insights.Advice))
        {
            b.Append($"<details><summary>{E(part.Title)} · {part.Rows.Count}</summary>");
            if (r.ReportMode == "Расширенный") b.Append($"<small>{E(part.Source)} • {part.CollectedAt:s} • {E(part.QualityStatus)}</small>");
            if (part.Rows.Count == 0) b.Append(E(Empty(part)));
            foreach (var row in part.Rows)
            {
                b.Append("<dl>"); foreach (var pair in row) b.Append($"<dt>{E(pair.Key)}</dt><dd>{E(pair.Value ?? NA)}</dd>"); b.Append("</dl>");
            }
            b.Append("</details>");
        }
        return b.Append($"<footer><small>{Core.Copyright}</small></footer></body></html>").ToString();
    }
    public static string Empty(Block b) => b.Title == "Блок питания" ? "Модель и мощность недоступны через Windows" : b.Error is "AccessDenied" or "UnauthorizedAccessException" ? "Нет доступа. Можно повторить с правами администратора." : b.Error is "InvalidClass" or "NotSupported" or "InvalidNamespace" ? "Источник недоступен на этом ПК" : b.Error ?? (b.Title is "System" or "Application" or "Устройства" or "BSOD" or "Подкачка" or "Обновления • 30 дней" ? "Нет записей" : NA);
    public static string Name(Report r) => "XPC_Diagnostic_" + (r.Order.Length > 0 ? Regex.Replace(r.Order, @"[^0-9A-Za-z_-]", "_") + "_" : "") + r.Time.ToString("yyyy-MM-dd_HH-mm-ss");
    public static Report ForExport(Report r, bool extended)
    {
        if (extended) return r;
        List<Block> blocks = [];
        foreach (var b in r.Data)
        {
            if (b.Title is Applications.Details or "Реестр устройств" or "Страницы памяти") continue;
            if (b.Title == "Вентиляторы")
            {
                blocks.Add(b with { Rows = b.Rows.Where(row => row.S("Статус") == Quality.Valid).ToList() });
                continue;
            }
            if (b.Title == "Датчики")
            {
                var rows = new List<Row>();
                foreach (var frame in b.Rows)
                {
                    Row row = new();
                    foreach (var p in frame)
                    {
                        string key = p.Key.Replace("Источник • ", "").Replace("Замер • ", "");
                        if (key.StartsWith("RPM • ") || key.StartsWith("Ядро • ") || key.StartsWith("Плата • ") || key.StartsWith("CPU Core #")) continue;
                        row[p.Key] = p.Value;
                    }
                    rows.Add(row);
                }
                blocks.Add(b with { Rows = rows }); continue;
            }
            if (b.Title == "Драйверы" && !r.Data.Any(x=>x.Title==Configurations.Current)) { blocks.Add(b with { Rows = b.Rows.Where(x => x.S("Класс") is "DISPLAY" or "Display" or "Net" or "NET" or "MEDIA" or "Bluetooth").ToList() }); continue; }
            blocks.Add(b);
        }
        var snap = r.HardwareDiagnostics;
        return r with { ReportMode = "Стандартный", Data = blocks, HardwareDiagnostics = snap with { Sensors = snap.Sensors.Select(c => c with { RawRedacted = c.Received && !c.Available, RawValue = null }).ToArray() } };
    }
    public static void Save(Report r, string folder, bool html, bool json, bool zip, bool extended = false)
    {
        r = ForExport(r, extended);
        Directory.CreateDirectory(folder);
        var name = Path.Combine(folder, Name(r));
        List<string> files = [];
        if (html) { File.WriteAllText(name + ".html", Html(r)); files.Add(name + ".html"); }
        if (json)
        {
            File.WriteAllText(name + ".json", Serialize(r)); files.Add(name + ".json");
        }
        if (zip) { using var stream = File.Create(name + ".zip"); using ZipArchive archive = new(stream, ZipArchiveMode.Create); foreach (var file in files) archive.CreateEntryFromFile(file, Path.GetFileName(file)); }
    }
    public static string Serialize(Report r) => JsonSerializer.Serialize(r, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = false, Converters = { new JsonStringEnumConverter() } });
}



