using System.Security.Cryptography;

static class Incidents
{
    public const string Stats="Статистика инцидентов", Active="Активная неисправность", Possible="Потенциально актуальная проблема",
        Recent="Недавний инцидент", Past="Исторический инцидент", Information="Информационное событие", Insufficient="Недостаточно данных";
    public static string Id(string key)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];
    public static string Identity(Row r)=>Id(string.Join("|",new[]{"Журнал","Запись","Источник","Код","Дата","BugCheck","Параметр 1","Файл","Исключение"}.Select(r.S)));
    static string Kind(Row r)=>r.GetValueOrDefault("Событие")??r.S("Описание");
    public static bool Info(Row r)=>Kind(r) is "Тест памяти" or "Отчёт Windows" or "Очистка журнала" or "Загрузка системы";
    public static string Signature(Row r)
    {
        if(r.S("Сигнатура")!=NA) return r.S("Сигнатура");
        if(r.S("BugCheck")!=NA || Kind(r)=="BSOD") return "BSOD • "+(r.S("BugCheck")!=NA?r.S("BugCheck"):r.S("Код"));
        return string.Join(" • ",new[]{Kind(r),r.S("Источник"),r.S("Код ядра")!=NA?r.S("Код ядра"):r.S("Код"),r.S("Приложение"),r.S("Модуль"),r.S("Исключение"),r.S("Устройство события")}.Where(s=>s!=NA));
    }
    static DateTime Date(Row r)=>DateTime.TryParse(r.S("Дата"),out var date)?date:DateTime.MinValue;
    static string Parameters(Row r)=>string.Join("/",new[]{"BugCheck","Параметр 1","Параметр 2","Параметр 3","Параметр 4"}.Select(k=>r.S(k).Replace("0x","").TrimStart('0').ToUpperInvariant()));
    public static List<Row> Group(IEnumerable<Row> source,List<Row> crashes,List<Row> links)
    {
        var seen=new HashSet<(string,string)>();
        var rows=source.Where(r=>r.S("Запись")==NA || seen.Add((r.S("Журнал"),r.S("Запись")))).Distinct().OrderBy(Date).ToList();
        foreach(var r in rows) r.TryAdd("Инцидент",Identity(r));
        foreach(var d in crashes) d.TryAdd("Инцидент",Identity(d));
        var lookup=crashes.ToLookup(Parameters);
        var apps=rows.Where(x=>x.S("Источник")=="Application Error").ToLookup(x=>(x.S("Приложение"),x.S("Исключение")));
        var matches=new List<(Row wer, Row target)>();
        foreach(var wer in rows.Where(x=>x.S("Источник")=="Windows Error Reporting" && Date(x)!=DateTime.MinValue))
        {
            bool blue=Kind(wer)=="WER BlueScreen";
            if(blue ? Parameters(wer).Contains(NA.ToUpperInvariant()) : wer.S("Исключение")==NA || wer.S("Приложение")==NA) continue;
            var options=blue?lookup[Parameters(wer)]:apps[(wer.S("Приложение"),wer.S("Исключение"))];
            var near=options.Where(t=>Math.Abs((Date(wer)-Date(t)).TotalSeconds)<=(blue?120:15) &&
                new[]{"Версия","Модуль"}.All(k=>wer.S(k)==NA || t.S(k)==NA || t.S(k)==wer.S(k))).Take(2).ToList();
            if(near.Count==1) matches.Add((wer,near[0]));
        }
        foreach(var pair in matches)
            {
                pair.wer["Инцидент"]=pair.target.S("Инцидент");
                if(Kind(pair.wer)=="WER BlueScreen") pair.wer["Связь WER"]="Код и четыре параметра совпали с единственным BSOD";
            }
        var byId=crashes.GroupBy(x=>x.S("Инцидент")).ToDictionary(g=>g.Key,g=>g.First());
        var associated=links.GroupBy(x=>x.S("Инцидент")).ToDictionary(g=>g.Key,g=>g.First());
        List<Row> result=[];
        var journalIds=rows.Select(r=>r.S("Инцидент")).ToHashSet();
        foreach(var group in rows.Concat(crashes.Where(r=>!journalIds.Contains(r.S("Инцидент")))).GroupBy(r=>r.S("Инцидент")))
        {
            var bs=byId.GetValueOrDefault(group.Key);
            var main=bs??group.FirstOrDefault(x=>x.S("Источник")!="Windows Error Reporting")??group.First();
            var link=associated.GetValueOrDefault(group.Key);
            var off=link?.S("Отключение")??NA;
            string type=bs!=null?"BSOD":Kind(main);
            var labels=string.Join(" + ",group.Select(r=>r.S("Источник")+" "+r.S("Код")+" №"+r.S("Запись")));
            if(main.S("Источник")==NA && main.ContainsKey("Изменён")) labels="Только заголовок дампа";
            Row item=new(){["Инцидент"]=group.Key,["Событие"]=type,["Дата"]=off!=NA?off:main.S("Дата"),
                ["Основание времени"]=off!=NA?"Отключение из 6008":main.S("Источник")==NA && main.ContainsKey("Изменён")?"Изменение дампа":"Время регистрации события",
                ["Код"]=new[]{"BugCheck","Код ядра","Исключение","Код"}.Select(main.S).FirstOrDefault(v=>v!=NA)??NA,
                ["Некорректное выключение"]=Val(group.Any(x=>x.S("Описание")=="Некорректное выключение")),["Сигнатура"]=Signature(main),["Связанные события"]=labels,["Уверенность связи"]=group.Count()==1?"Отдельная запись":link?.S("Связь")??"Вероятная • совпали параметры и время",
                ["Статус"]=bs!=null?"Критично":main.S("Статус"),["Действия"]=main.S("Проверить"),["Записей"]=group.Count(x=>x.ContainsKey("Журнал")).ToString()};
            foreach(var k in new[]{"Приложение","Возможные причины","Привязка","Текущий сеанс","Оценка события","Период","Название","Расшифровка","Дамп","BugCheck","Загрузка"})
                if(main.ContainsKey(k)) item[k]=main.S(k);
            if(link!=null) item["Загрузка"]=link.S("Загрузка");
            if(group.Any(x=>x.ContainsKey("Связь WER"))) item["Уверенность связи"]+=" • WER подтверждён кодом и четырьмя параметрами";
            if(bs!=null) { bs["Связанные записи"]=item.S("Записей"); bs["Связанные события"]=labels; bs["Время инцидента"]=item.S("Дата"); bs["Основание времени"]=item.S("Основание времени"); }
            result.Add(item);
        }
        return result.OrderByDescending(Date).ToList();
    }
    public static void Classify(List<Row> timeline,List<Observation> snapshots,DateTime now,DateTime boot)
    {
        var lastChange=snapshots.Zip(snapshots.Skip(1)).Where(x=>x.First.Key!=x.Second.Key).Select(x=>x.Second.Time).LastOrDefault();
        foreach(var group in timeline.GroupBy(Signature))
        {
            var list=group.ToList();
            foreach(var r in list)
            {
                var t=Date(r);
                r["Конфигурация"]=Configurations.At(snapshots,t);
                r.Put("Повторений",list.Count);
                r["Текущий сеанс"]=boot==DateTime.MinValue || t==DateTime.MinValue?NA:Val(t>=boot);
                r["Период"]=t==DateTime.MinValue || t>now?NA:t<now.AddDays(-7)?"Историческое событие":Recent;
            }
            var counts=list.Where(x=>x.S("Период")==Recent).GroupBy(r=>r.S("Конфигурация")).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var r in list)
            {
                var cfg=r.S("Конфигурация");
                bool changed=cfg!=Configurations.Unknown && cfg!=snapshots.LastOrDefault()?.Key;
                bool corroborated=r.S("Оценка события").StartsWith("Есть актуальное") && r.S("Текущий сеанс")=="Да";
                bool repeated=counts.GetValueOrDefault(cfg)>1;
                (string status,string why,string confidence)=Info(r)?(Information,"Служебная запись журнала","Высокая"):
                    r.S("Период")==NA?(Insufficient,"Нет надёжной даты","Низкая"):
                    changed?(Past,"После события обнаружено изменение оборудования, ОС или драйвера","Средняя"):
                    r.S("Период")!=Recent?(Past,"Событие старше семи суток","Высокая для даты"):
                    corroborated?(Possible,"В этом сеансе есть текущее замечание по подсистеме. Связь требует проверки","Средняя"):
                    repeated?(Possible,"Повторение сигнатуры за семь суток","Средняя"):
                    (Recent,"Недавняя запись без независимого подтверждения текущей неисправности","Средняя");
                r["Актуальность"]=status; r["Основание"]=why+" • "+r.S("Уверенность связи");
                if(cfg==Configurations.Unknown) r["Основание"]+=" • "+Configurations.Unknown;
                else if(!changed && lastChange!=default && Date(r)>=lastChange)
                    r["Основание"]+=" • зафиксировано после обнаруженного изменения конфигурации";
                r["Уверенность"]=confidence;
            }
        }
    }
    public static void Enrich(List<Block> data, List<Row> timeline, DateTime now, string folder,CancellationToken token)
    {
        List<Row> Rows(string key)=>data.Find(b=>b.Title==key)?.Rows??[];
        var obs=Configurations.Capture(data,now);
        List<Observation> snapshots=[];
        string error=null;
        if(folder!=null) try { snapshots=Configurations.Load(folder); } catch(Exception e) { error=Audit.Error(e); }
        var previous=snapshots.LastOrDefault();
        snapshots.Add(obs);
        var log=Configurations.Log(snapshots);
        data.Add(new(Configurations.Current,[obs.Parts]));
        data.Add(new(Configurations.Changes,log,error));
        var catalog=snapshots.DistinctBy(x=>x.Key).Select(x=>{Row row=new(){["Дата"]=x.Time.ToString("s"),["Конфигурация"]=x.Key}; foreach(var p in x.Parts) row[p.Key]=p.Value;return row;}).ToList();
        data.Add(new("Конфигурации",catalog));
        if(previous!=null) data.Add(new(Configurations.Comparison,Configurations.Compare(previous,obs)));
        DateTime.TryParse(Rows("Windows").FirstOrDefault()?.S("Загрузка"),out var boot);
        Classify(timeline,snapshots,now,boot);
        data.Add(new("Частота инцидентов",Enumerable.Range(0,3).SelectMany(scale=>Trends.Buckets(timeline,scale)).ToList()));
        var ids=timeline.ToDictionary(x=>x.S("Инцидент"));
        foreach(var r in Rows("System").Concat(Rows("Application")).Concat(Rows("BSOD")).Concat(Rows("Инциденты")))
            if(ids.TryGetValue(r.S("Инцидент"),out var match))
                foreach(var k in new[]{"Конфигурация","Повторений","Актуальность","Основание","Уверенность оценки"})
                    r[k]=match.S(k=="Уверенность оценки"?"Уверенность":k);
        var logs=Rows("System").Concat(Rows("Application")).Concat(Rows("Загрузки Windows")).ToList();
        foreach(var c in Rows(History.Coverage))
        {
            var clear=logs.Where(x=>x.S("Очищен")==c.S("Журнал")).OrderByDescending(Date).FirstOrDefault();
            if(clear!=null) c["Очистка или перезапись"]="Eventlog 104 • "+clear.S("Дата");
        }
        var failures=timeline.Where(x=>!Info(x)).ToList();
        Row stats=new();
        stats.Put("Просмотрено записей журналов",Rows(History.Coverage).Sum(x=>x.N("Просмотрено записей журнала")));
        stats.Put("Записей в выборке",logs.Count);
        stats.Put("Уникальных инцидентов",failures.Count);
        stats.Put("Повторяющихся проблем",failures.GroupBy(Signature).Count(g=>g.Count()>1));
        stats.Put("Исторических инцидентов",failures.Count(x=>x.S("Актуальность")==Past));
        stats.Put("Потенциально актуальных проблем",failures.Where(x=>x.S("Актуальность")==Possible).DistinctBy(Signature).Count());
        data.Add(new(Stats,[stats]));
        token.ThrowIfCancellationRequested();
        if(folder!=null && error==null) try { Configurations.Save(folder,snapshots); } catch(Exception e) { data.Add(new("Ошибка записи истории",[],Audit.Error(e))); }
    }
}
