static class HistoryChecks
{
    internal static async Task Run(Action<bool,string> check)
    {
        var date=new DateTime(2026,1,1,10,0,0);
        List<Block> Fixture(string cpu,string board,string gpu,string version)=>[
            new("Процессор",[new(){["Модель"]=cpu}]),new("Плата",[new(){["Модель"]=board}]),
            new("BIOS",[new(){["Версия"]="1.0"}]),new("Windows",[new(){["Windows"]="Windows",["Версия"]="10",["Сборка"]="19045"}]),
            new("Видеокарта",[new(){["Модель"]=gpu,["Драйвер"]=version}]),
            new("Память",[new(){["Слот"]="A2",["ГиБ"]="16",["Артикул"]="DDR4",["Настроено MT/s"]="3200"}]),
            new("Тома",[new(){["Том"]="C:",["Свободно ГиБ"]="52"}]),
            new("Накопители",[new(){["Модель"]="SSD",["ГиБ"]="480",["Здоровье"]="Норма"}])];
        var data=Fixture("cpu","board","gpu","1");
        var old=Configurations.Capture(data,date);
        var same=Configurations.Capture(data,date.AddDays(1));
        var changed=Fixture("new","new","new","2");
        changed[5].Rows[0]["Настроено MT/s"]="2400";
        changed[6].Rows[0]["Свободно ГиБ"]="30";
        changed[7].Rows[0]["Здоровье"]="Внимание";
        var next=Configurations.Capture(changed,date.AddDays(2));
        List<Observation> saved=[old,same,next];
        check(Configurations.Compare(old,same).Count==0,"unchanged");
        check(Configurations.Log(saved).Count==4,"cpu board gpu driver");
        check(Configurations.Compare(old,next).Count==7,"smart ram free");
        check(Configurations.At(saved,date.AddSeconds(-1))==Configurations.Unknown,"unknown before");
        check(Configurations.At(saved,date.AddHours(2))==old.Key,"same bracket");
        check(Configurations.At(saved,date.AddHours(40))==Configurations.Unknown,"unknown gap");
        check(Configurations.Log([old,Configurations.Capture([],date.AddHours(2)),same]).Count==0,"missing source");
        var past=old with {Failures=new(){["A"]=[date.AddDays(-1).ToString("s")],["B"]=[date.AddDays(-1).ToString("s")]}};
        var later=same with {Failures=new(){["A"]=[date.AddHours(1).ToString("s")],["C"]=[date.AddHours(1).ToString("s")]}};
        var diff=Configurations.Compare(past,later);
        check(diff.Count==3 && diff.Any(r=>r.S("Вывод").Contains("устранение не подтверждено")) && diff.Any(r=>r.S("Вывод").Contains("Повторилась")) && diff.Any(r=>r.S("Вывод")=="Новая ошибка"),"new repeated absent");
        var dir=Directory.CreateTempSubdirectory("XPC-History-");
        Configurations.Save(dir.FullName,saved);
        check(Configurations.Load(dir.FullName).Last().Key==next.Key,"snapshot roundtrip");
        var legacy=Path.Combine(dir.FullName,"old.json");
        File.WriteAllText(legacy,System.Text.Json.JsonSerializer.Serialize(new{Time=date,SchemaVersion="1.2.2",Data=data}));
        check(Configurations.Import(legacy).Key==old.Key,"old JSON");
        File.WriteAllText(legacy,"{");
        try { Configurations.Import(legacy);check(false,"invalid file"); }catch(System.Text.Json.JsonException){check(true,"invalid file");}
        File.Delete(legacy);File.Delete(Path.Combine(dir.FullName,"configurations.json"));dir.Delete();
        Row Event(int id,string type,int secs,string name)=>new(){["Дата"]=date.AddSeconds(secs).ToString("s"),["Код"]=Val(id),["Описание"]=type,["Журнал"]="System",["Запись"]=Val(secs+100),["Источник"]=name};
        var power=Event(41,"Некорректное выключение",1,"Microsoft-Windows-Kernel-Power");
        var reboot=Event(12,"Загрузка системы",0,"Microsoft-Windows-Kernel-General");
        var off=Event(6008,"Некорректное выключение",4,"EventLog");
        var crash=Event(1001,"BSOD",7,"BugCheck");
        var wer=Event(1001,"WER BlueScreen",9,"Windows Error Reporting");
        foreach(var r in new[]{power,crash,wer})
        {
            r["BugCheck"]="0x00000119";
            for(int i=1;i<=4;i++)r["Параметр "+i]="0x2";
            Analysis.Decode(r);
        }
        check(crash.S("Название")=="VIDEO_SCHEDULER_INTERNAL_ERROR" && crash.S("Расшифровка").Contains("команд"),"119");
        var parsed=Analysis.Parse("<Event><EventData>"+string.Join("",new[]{"","1","BlueScreen","","","119","2","2","2","2"}.Select(v=>"<Data>"+v+"</Data>"))+"</EventData></Event>","Application","Windows Error Reporting",1001,"Отчёт Windows",date.AddSeconds(10),4);
        parsed["Запись"]="399";
        check(parsed.S("BugCheck")=="0x00000119","unnamed WER");
        var unknown=new Row{["BugCheck"]="0xFFEEFFEE"}; Analysis.Decode(unknown);
        check(unknown.S("Расшифровка")==NA && unknown.S("BugCheck")=="0xFFEEFFEE","unknown");
        List<Block> blocks=[new("System",[reboot,power,off,crash]),new("Application",[wer,parsed]),new("BSOD",[],"каталог не найден")];
        Analysis.Prepare(blocks,new());
        Insights.Build(blocks,Hardware.State);
        var incidents=blocks.Single(x=>x.Title==Insights.Timeline).Rows;
        check(incidents.Count==1 && incidents[0].S("Событие")=="BSOD","41 6008 1001 WER");
        check(blocks.Single(b=>b.Title=="BSOD").Rows[0].S("Дамп")=="Не подтверждён","no dump");
        check(blocks.Single(b=>b.Title==Incidents.Stats).Rows[0].N("Записей в выборке")==6,"raw count");
        Incidents.Classify(incidents,[],date.AddHours(1),date);
        check(incidents[0].S("Актуальность")==Incidents.Recent,"one recent");
        check(Analysis.Correlate([Event(41,"Некорректное выключение",1,"Kernel-Power"),Event(6008,"Некорректное выключение",3,"EventLog")]).Count==2,"no boot evidence");
        var clear=Analysis.Parse("<Event><UserData><LogFileCleared><Channel>Application</Channel></LogFileCleared></UserData></Event>","System","Microsoft-Windows-Eventlog",104,"Очистка журнала",date,4);
        check(clear.S("Очищен")=="Application","explicit log clear");
        check(Incidents.Group([Event(7,"Дисковая подсистема",1,"disk"),Event(4101,"Видеодрайвер",2,"Display")],[],[]).Count==2,"independent");
        var missingLog=History.Read("XPC-Missing-Log-"+Guid.NewGuid().ToString("N"),0,new(),default,new Progress<(int,string)>());
        check(missingLog.Error!=null,"unavailable");
        var empty=new List<Block>{new("System",[]),new("Application",[])};
        Insights.Build(empty,Hardware.State);
        check(empty.Single(b=>b.Title==Incidents.Stats).Rows[0].N("Уникальных инцидентов")==0,"empty");
        var many=Enumerable.Range(0,6000).Select(i=>Event(4101,"Видеодрайвер",-i*21600,"Display")).ToList();
        var events=Insights.Events(many);
        Incidents.Classify(events,[],date.AddDays(10),date);
        check(events.Count==6000 && events.All(r=>r.S("Актуальность")==Incidents.Past),"historical");
        check(Trends.Buckets(events,2).Count>48 && Trends.Buckets(events,1).Sum(r=>r.N("Инцидентов"))==6000,"four years");
        Incidents.Classify(events,saved,date.AddDays(2),date);
        check(events[0].S("Актуальность")==Incidents.Past,"configuration changed");
        using var cts=new CancellationTokenSource();cts.Cancel();
        try { await Scan.Start(0,0,false,"","",new Progress<(int,string)>(),token:cts.Token);check(false,"cancellation"); }
        catch(OperationCanceledException){check(true,"cancel");}
    }
}
