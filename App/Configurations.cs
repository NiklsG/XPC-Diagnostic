using System.Text.Json;
record Observation(DateTime Time, Row Parts, Row State, Dictionary<string,string[]> Failures)
{
    public string Key { get; } = Incidents.Id(string.Join("\n",Parts.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value)));
}
static class Configurations
{
    public const string Changes="История оборудования", Current="Снимок оборудования", Comparison="Сравнение отчётов", Unknown="Конфигурация неизвестна";
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XPC Diagnostic");
    public static Observation Capture(List<Block> data, DateTime time)
    {
        List<Row> Rows(string key)=>data.Find(b=>b.Title==key && b.Error==null)?.Rows ?? [];
        Row parts=new(), state=new();
        void Join(Row result,string name,IEnumerable<Row> rows, params string[] fields)
        {
            var values=rows.Select(r=>fields.Select(r.S).ToArray()).ToArray();
            if(values.Length==0 || values.Any(a=>a.Any(v=>v==NA || string.IsNullOrWhiteSpace(v)))) return;
            result[name]=string.Join(" • ",values.Select(a=>string.Join(" / ",a)).Order(StringComparer.Ordinal));
        }
        Join(parts,"Процессор",Rows("Процессор"),"Модель");
        Join(parts,"Плата",Rows("Плата"),"Модель");
        Join(parts,"BIOS",Rows("BIOS"),"Версия");
        Join(parts,"Видеокарта",Rows("Видеокарта"),"Модель");
        Join(parts,"Видеодрайвер",Rows("Видеокарта"),"Модель","Драйвер");
        var ram=Rows("Память").Where(x=>x.ContainsKey("Слот")).ToList();
        Join(parts,"Модули ОЗУ",ram,"Слот","ГиБ");
        Join(parts,"Артикулы ОЗУ",ram,"Слот","Артикул");
        Join(parts,"Накопители",Rows("Накопители").Where(x=>x.ContainsKey("Модель")),"Модель","ГиБ");
        Join(parts,"Windows",Rows("Windows"),"Windows","Версия","Сборка");
        foreach(var group in Rows("Драйверы").Where(r=>r.S("Есть")!="Нет" && Regex.IsMatch(r.S("Класс"),"^(Net|Media|Bluetooth|SCSIAdapter|HDC|System|USB)$",RegexOptions.IgnoreCase)).GroupBy(r=>r.S("Класс").ToUpperInvariant()))
            Join(parts,"Драйверы "+group.Key,group,"Устройство","Версия");
        foreach(var k in new[]{"Настроено MT/s","мВ"}) Join(state,"ОЗУ • "+k,ram,"Слот",k);
        foreach(var r in Rows(RamReport.Prefix+RamReport.Timings).Where(x=>x.N("Значение")!=null))
            state["Тайминги • "+r.S("Параметр")]=r.S("Значение");
        foreach(var k in new[]{"Secure Boot","Игровой режим","HAGS (настройка)","Загрузка ОС"}) Join(state,"Windows • "+k,Rows("Windows"),k);
        foreach(var k in new[]{"VBS (2 работает)","Службы (2 целостность памяти)"}) Join(state,"Windows • "+k,Rows("VBS"),k);
        foreach(var k in new[]{"Здоровье","Критические флаги","Ошибки носителя","Износ %"})
            Join(state,"SMART • "+k,Rows("Накопители").Where(x=>x.S("Модель")!=NA && x.S(k)!=NA),"Модель",k);
        Join(state,"SMART • прогноз отказа",Rows("SMART"),"Прогноз отказа");
        foreach(var r in Rows("Тома")) Join(state,"Свободно ГиБ • "+r.S("Том"),[r],"Свободно ГиБ");
        var events=Rows(Insights.Timeline);
        if(events.Count==0) events=Rows("System").Concat(Rows("Application")).ToList();
        var failures=events.Where(r=>!Incidents.Info(r)).GroupBy(Incidents.Signature).ToDictionary(g=>g.Key,g=>g.Select(r=>r.S("Дата")).Distinct().Order().ToArray());
        return new(time,parts,state,failures);
    }
    public static List<Row> Compare(Observation old, Observation next, bool hardwareOnly=false)
    {
        List<Row> result=[];
        void Add(string name,string before,string after,string kind)=>result.Add(new(){["Дата"]=next.Time.ToString("s"),["Ранее"]=old.Time.ToString("s"),["Раздел"]=name,["Было"]=before,["Стало"]=after,["Вывод"]=kind});
        void Diff(Row a,Row b)
        {
            foreach(var key in a.Keys.Union(b.Keys).Order())
                if(a.S(key)!=b.S(key))
                {
                    bool unknown=a.S(key)==NA || b.S(key)==NA;
                    if(!hardwareOnly || !unknown) Add(key,a.S(key),b.S(key),unknown?"Недостаточно данных":"Изменение обнаружено");
                }
        }
        Diff(old.Parts,next.Parts);
        if(hardwareOnly) return result;
        Diff(old.State,next.State);
        foreach(var sig in old.Failures.Keys.Union(next.Failures.Keys))
        {
            var a=old.Failures.GetValueOrDefault(sig)??[]; var b=next.Failures.GetValueOrDefault(sig)??[];
            if(b.Length==0) Add(sig,a.LastOrDefault()??NA,NA,"В новом отчёте не наблюдалось • устранение не подтверждено");
            else if(a.Length==0 || b.Except(a).Any())
                Add(sig,a.LastOrDefault()??NA,b.Last(),DateTime.TryParse(b.Last(),out var when) && when>old.Time ? a.Length==0?"Новая ошибка":"Повторилась после проверки":"Ранее отсутствовало в выборке");
        }
        return result;
    }
    public static Observation Import(string path)
    {
        using var file=File.OpenRead(path);
        if(file.Length>128*1024*1024) throw new InvalidDataException("Предел импорта — 128 МиБ");
        using var doc=JsonDocument.Parse(file);
        var root=doc.RootElement;
        var blocks=new List<Block>();
        foreach(var b in root.GetProperty("Data").EnumerateArray())
        {
            var title=b.GetProperty("Title").GetString();
            if(title is null || title==Comparison || title==Changes) continue;
            var rows=b.GetProperty("Rows").Deserialize<List<Row>>() ?? [];
            if(rows.Any(r=>r==null)) throw new InvalidDataException();
            blocks.Add(new(title,rows,b.TryGetProperty("Error",out var err)?err.GetString():null));
        }
        return Capture(blocks,root.GetProperty("Time").GetDateTime());
    }
    public static List<Observation> Load(string folder)
    {
        var path=Path.Combine(folder,"configurations.json");
        if(!File.Exists(path)) return [];
        using var stream=File.OpenRead(path);
        var snapshots=JsonSerializer.Deserialize<List<Observation>>(stream) ?? throw new InvalidDataException();
        if(!snapshots.Select(s=>s.Time).SequenceEqual(snapshots.Select(s=>s.Time).Order()) || snapshots.Any(s=>s?.Parts==null || s.State==null || s.Failures==null || s.Failures.Values.Any(v=>v==null))) throw new InvalidDataException();
        return snapshots;
    }
    public static List<Row> Log(List<Observation> snapshots)
    {
        List<Row> result=[];
        Row known=new();
        foreach(var s in snapshots.OrderBy(x=>x.Time))
        {
            foreach(var (key,value) in s.Parts)
            {
                if(known.TryGetValue(key,out var before) && value!=before)
                    result.Add(new(){["Дата"]=s.Time.ToString("s"),["Раздел"]=key,["Было"]=before,["Стало"]=value,["Конфигурация"]=s.Key});
                known[key]=value;
            }
        }
        return result;
    }
    public static string At(List<Observation> snapshots,DateTime time)
    {
        int lo=0, hi=snapshots.Count;
        while(lo<hi)
        {
            int mid=lo+(hi-lo)/2;
            if(snapshots[mid].Time<=time)lo=mid+1; else hi=mid;
        }
        int i=lo-1;
        if(i<0 || snapshots[i].Parts.Count==0) return Unknown;
        if(i+1<snapshots.Count && snapshots[i].Time!=time && snapshots[i].Key!=snapshots[i+1].Key) return Unknown;
        return snapshots[i].Key;
    }
    public static void Save(string folder,List<Observation> snapshots)
    {
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,"configurations.json"); var tmp=path+"."+Guid.NewGuid().ToString("N");
        using(var stream=File.Open(tmp,FileMode.CreateNew)) JsonSerializer.Serialize(stream,snapshots.Select((x,i)=>i==snapshots.Count-1?x:x with {Failures=new(),State=new()}));
        File.Move(tmp,path,true);
    }
}
