static class EventReview
{
    internal static void Apply(List<Block> data, DateTime now)
    {
        List<Row> Get(string title) => data.Find(b => b.Title == title)?.Rows ?? [];
        bool known = DateTime.TryParse(Get("Windows").FirstOrDefault()?.S("Загрузка"), out var boot);
        var disks = Get("Накопители").Where(d => d.N("Диск") != null && (d.N("Критические флаги") > 0 || d.S("Здоровье") is "Плохо" or "Внимание")).ToArray();
        bool display = Get("Устройства").Any(x => Analysis.Problem(x) && x.S("Класс").Equals("Display",StringComparison.OrdinalIgnoreCase));
        var crashes = Get("BSOD");
        foreach (var r in Get("System").Concat(Get("Application")).Concat(crashes).Concat(Get("Инциденты")))
        {
            bool valid = DateTime.TryParse(r.S("Дата"), out var date) && date <= now;
            bool session = valid && known && date >= boot;
            bool recent = valid && date >= now.AddDays(-7);
            r["Текущий сеанс"] = !valid || !known ? NA : Val(session);
            r["Период"] = !valid ? "Дата неизвестна" : recent ? "Недавний инцидент" : "Историческое событие";
            bool repeated = r.N("Повторений за период") > 1 || crashes.Count > 1 && crashes.Contains(r);
            r["Повторяемость"] = repeated ? "Повторяется" : "Единичное событие";
            bool related = session && (r.S("Описание") == "Видеодрайвер" && display ||
                disks.Any(d => r.S("Привязка").StartsWith("Кандидат • диск " + d.S("Диск") + " • ")));
            r["Оценка события"] = related ? "Есть актуальное замечание по компоненту • связь требует проверки" : "Текущая неисправность не подтверждена";
        }
    }
    public static bool Matches(Row r, int index, DateTime now) => index switch {
        0 => true, 1 => r.S("Текущий сеанс") == "Да",
        _ => DateTime.TryParse(r.S("Дата"), out var t) && t <= now && t >= now.AddDays(index == 2 ? -1 : index == 3 ? -7 : -30)
    };
}
