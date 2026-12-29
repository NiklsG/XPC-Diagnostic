using Microsoft.Win32;
sealed class SectionData
{
    internal static readonly Dictionary<int,string[]> Titles=new()
    {
        [1]=["Процессор","Видеокарта","Память","Плата","BIOS","Накопители","Тома","Мониторы","Windows"],
        [20]=["Процессор","ЦП • топ 10"],[21]=["Видеокарта","Видеопамять DXGI","Счётчик видеопамяти","Телеметрия GPU","PCIe"],
        [22]=["Плата","BIOS","Блок питания","PawnIO"],[23]=["Мониторы","Экраны","Подключения"],
        [13]=["Память","Слоты","Подкачка","RAM • топ 10"],[11]=["Накопители","Тома","Разделы","Подключения дисков","Ресурс дисков","NVMe SMART","SMART"],
        [9]=["Windows","Активация","TPM","VBS","Защитник","Питание","Службы","Обновления • 30 дней","PawnIO",Sources.Title],
        [15]=[Applications.Title,Applications.Details,"Установленные приложения","Автозагрузка",Insights.Memory],
        [5]=["Устройства","Драйверы","Реестр устройств"],
        [6]=["Сетевые интерфейсы","Сеть","Профили сети","IP • настройки","Маршруты IPv4","Wi-Fi","Частоты Wi-Fi","Проверка сети"],
        [25]=["System","Application","BSOD","Windows","Инциденты",Insights.Timeline]
    };
    public static int Key(int page)=>page is 4 or 10 or 26 or 16 ? 25:page;
    readonly Dictionary<int,Task<List<Block>>> requests=new();
    public void Clear()=>requests.Clear();
    public Task<List<Block>> Read(int key,CancellationToken token,bool refresh=false)
    {
        if(requests.TryGetValue(key,out var task) && (!task.IsCompleted || !refresh && task.IsCompletedSuccessfully))return task;
        return requests[key]=Task.Run(()=>ReadCore(key,token),token);
    }
    static List<Row> Installed()
    {
        var rows=new List<Row>();
        foreach(var hive in new[]{Registry.LocalMachine,Registry.CurrentUser})
        foreach(var path in new[]{@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"})
        {
            using var root=hive.OpenSubKey(path);
            if(root==null)continue;
            foreach(var name in root.GetSubKeyNames())
            {
                using var item=root.OpenSubKey(name);
                if(item?.GetValue("DisplayName") is string title && title.Length>0)
                    rows.Add(new(){["Название"]=title,["Версия"]=item.GetValue("DisplayVersion") as string??NA,["Издатель"]=item.GetValue("Publisher") as string??NA});
            }
        }
        return rows.OrderBy(x=>x.S("Название")).ToList();
    }
    static async Task<List<Block>> ReadCore(int key,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var jobs=Inventory.Jobs(false).Where(j=>Titles[key].Contains(j.Title)).ToList();
        if(key==9)jobs.Add(new("Службы",()=>Q("Win32_Service","DisplayName=Служба|State=Состояние|StartMode=Запуск")));
        if(key==6)jobs.Add(new("Маршруты IPv4",()=>Q("Win32_IP4RouteTable","Destination=Назначение|Mask=Маска|NextHop=Шлюз|InterfaceIndex=Интерфейс|Metric1=Метрика")));
        if(key==15){jobs.Add(new(Applications.Title,Applications.Collect));jobs.Add(new("Установленные приложения",Installed));}
        var data=new List<Block>();
        foreach(var j in jobs)
        {
            token.ThrowIfCancellationRequested();
            data.Add(await Run(j,20).WaitAsync(token));
        }
        if(key==15)Applications.Split(data);
        if(key==13)RamReport.Build(data,new RamProbeResult{State="SPD доступен при полной диагностике"});
        if(key==25)
        {
            var coverage=new List<Row>();
            foreach(var log in new[]{"System","Application"})
            {
                var info=new Row();coverage.Add(info);
                data.Add(History.Read(log,30,info,token,new Progress<(int,string)>()));
            }
            data.Add(new(History.Coverage,coverage));
            data.Add(await Run(new("BSOD",()=>History.Dumps(30))).WaitAsync(token));
        }
        var sources=data.Where(x=>x.Provenance!=null).Select(x=>x.Provenance).ToList();
        token.ThrowIfCancellationRequested();
        Dictionary<string,string> map=new();
        if(key is 1 or 11 or 25)try{map=Native.Volumes();}catch{}
        Analysis.Prepare(data,map);
        if(key==25)
        {
            List<Row> Get(string s)=>data.Find(b=>b.Title==s)?.Rows??[];
            EventReview.Apply(data,DateTime.Now);
            var events=Incidents.Group(Get("System").Concat(Get("Application")),Get("BSOD"),Get("Инциденты"));
            data.Add(new(Insights.Timeline,events));
            var boot=DateTime.TryParse(Get("Windows").FirstOrDefault()?.S("Загрузка"),out var date)?date:DateTime.MinValue;
            Incidents.Classify(events,Configurations.Load(Configurations.Folder),DateTime.Now,boot);
        }
        data.Add(new(Sources.Title,sources));
        token.ThrowIfCancellationRequested();
        return data;
    }
}
partial class Dashboard
{
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource sectionStop;
    readonly SectionData sections=new();
    readonly Dictionary<int,List<Block>> cache=new();
    List<Block> VisibleData=>archive!=null?report.Data:cache.GetValueOrDefault(SectionData.Key(page))??report?.Data??preview;
    DateTime EventTime=>cache.ContainsKey(25)&&archive==null?DateTime.Now:report?.Time??DateTime.Now;
    int EventDays=>cache.ContainsKey(25)&&archive==null?30:report?.Days??30;
    async Task InitialData()
    {
        _=LastArchive();
        try
        {
            var data=await Task.WhenAll(Inventory.Jobs(true).Where(j=>j.Title is "Процессор" or "Память" or "Видеокарта" or "Накопители" or "Windows" or "Тома" or "Плата" or "SMART").Select(j=>Run(j)));
            try { var map=await Task.Run(Native.Volumes).WaitAsync(TimeSpan.FromSeconds(2));systemDisk=map.GetValueOrDefault(Environment.SystemDirectory[..2]); }catch{}
            if(closed)return;
            preview.AddRange(data);systemVolume=preview.Find(b=>b.Title=="Тома")?.Rows.Find(t=>t.S("Системный")=="Да");
            if(archive==null && page==0 && summaryGrid!=null)FillOverview(summaryGrid);
        }catch(Exception e){if(!closed)status.Text="Основные сведения • "+Audit.Error(e);}
    }
    int renderId;
    async void LoadSection(int key,bool refresh=false)
    {
        var request=renderId;
        sectionStop?.Cancel();
        var owner=sectionStop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=owner.Token;
        var info=Label("Читаем локальные данные…",14,muted);
        var stop=Btn("Отменить",()=>{if(!token.IsCancellationRequested)owner.Cancel();});
        body.Children.Add(Card(Line(info,stop)));
        try
        {
            var result=await sections.Read(key,token,refresh);
            if(closed||request!=renderId || archive!=null ||busy)return;
            token.ThrowIfCancellationRequested();
            cache[key]=result;ShowPage(page);
        }
        catch(Exception ex)
        {
            if(!closed&&request==renderId)
            {
                info.Text=ex is OperationCanceledException?"Чтение отменено":"Не удалось получить данные • "+Audit.Error(ex);
                stop.Visibility=System.Windows.Visibility.Collapsed;
                body.Children.Add(Line(Btn("Повторить",()=>ShowPage(page))));
            }
        }
        finally{if(sectionStop==owner)sectionStop=null;owner.Dispose();}
    }
}
