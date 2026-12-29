using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using Path=System.IO.Path;

record SavedReport(string Path,string Version,string Kind,Report Data)
{
    internal static SavedReport Read(string path,bool external=true)
    {
        if(!System.IO.Path.GetExtension(path).Equals(".json",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        using var file=File.OpenRead(path);
        if(file.Length>128*1024*1024)throw new InvalidDataException("Предел размера отчёта — 128 МиБ.");
        using var doc=JsonDocument.Parse(file,new(){MaxDepth=32});
        var root=doc.RootElement;
        string Field(string key,string alt="")=>root.TryGetProperty(key,out var v)?v.GetString()??alt:alt;
        if(!Regex.IsMatch(Field("SchemaVersion","1.0"),@"^1\.\d+(\.\d+)?$"))throw new InvalidDataException("Версия схемы не поддерживается.");
        var time=root.GetProperty("Time").GetDateTime();
        var data=new List<Block>();
        int total=0;
        foreach(var b in root.GetProperty("Data").EnumerateArray())
        {
            string title=b.GetProperty("Title").GetString();
            if(string.IsNullOrWhiteSpace(title)||title.Length>256||data.Count>=512)throw new InvalidDataException();
            var items=b.GetProperty("Rows");
            if((total+=items.GetArrayLength())>200000)throw new InvalidDataException();
            var rows=new List<Row>();
            foreach(var item in items.EnumerateArray())
            {
                var row=new Row();
                foreach(var field in item.EnumerateObject())
                {
                    if(field.Name.Length>256||row.Count>=1024||field.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)throw new InvalidDataException();
                    var val=field.Value.ToString();
                    if(val.Length>262144)throw new InvalidDataException();
                    row[field.Name]=val;
                }
                rows.Add(row);
            }
            data.Add(new(title,rows,b.TryGetProperty("Error",out var e)?e.GetString():null){CollectedAt=time});
        }
        if(data.Count==0 || !data.Any(b=>b.Title is "Процессор" or "Windows" or "Память" or "Видеокарта" or "Накопители" or "System" or "BSOD" or "Датчики"))throw new InvalidDataException("Нет знакомых разделов XPC.");
        var checks=new List<Finding>();
        if(root.TryGetProperty("Checks",out var c))
        {
            if(c.GetArrayLength()>2000)throw new InvalidDataException();
            checks=c.Deserialize<List<Finding>>(new JsonSerializerOptions{Converters={new JsonStringEnumConverter()}});
            if(checks.Any(x=>x?.Id==null||x.Title==null||!Enum.IsDefined(x.Level)))throw new InvalidDataException();
        }
        // Old reports used a green check for non-empty historical logs.
        for(int i=0;i<checks.Count;i++)
            if(checks[i] is {Level:Status.Норма} old && old.Id.StartsWith("LOG-") && int.TryParse(old.Value,out int count) && count>0)
                checks[i]=old with {Level=Status.История};
        var empty=new Snapshot(NA,NA,NA,NA,[],[],[],time);
        var snapshot=empty;
        if(root.TryGetProperty("HardwareDiagnostics",out var hardware)&&hardware.ValueKind==JsonValueKind.Object)
        {
            try
            {
                var parsed=hardware.Deserialize<Snapshot>();
                if(parsed?.Sensors!=null&&parsed.Sensors.Length<=4096&&parsed.Sensors.All(x=>x?.Name!=null && x.SensorType!=null))snapshot=parsed;
                if(snapshot.Sensors.Length>0 && hardware.TryGetProperty("Sensors",out var items))
                {
                    for(int i=0;i<snapshot.Sensors.Length;i++)
                    {
                        var sensor=snapshot.Sensors[i];
                        if(!sensor.Received && sensor.QualityStatus is Quality.Estimated or Quality.Invalid &&
                           items[i].TryGetProperty("Available",out var original) && original.ValueKind==JsonValueKind.True)
                            snapshot.Sensors[i]=sensor with { RawRedacted=true };
                    }
                    foreach(var row in data.Where(b=>b.Title=="Аппаратный мониторинг").SelectMany(b=>b.Rows))
                    {
                        row.Remove("Недоступных");
                        row["Каналов с данными"]=$"{snapshot.ReceivedCount} из {snapshot.SensorCount}";
                        row.Put("Достоверных",snapshot.ReliableCount);
                        row.Put("Сомнительных",snapshot.SuspiciousCount);
                        row.Put("Без показаний",snapshot.MissingCount);
                        row.Put("Не поддерживаются",snapshot.UnsupportedCount);
                    }
                }
            }
            catch(JsonException){ /* Older sensor formats remain accessible in Data. */ }
        }
        return new(path,Field("AppVersion","версия неизвестна"),external?"Импортированный отчёт":"Сохранённый отчёт",
            new(Field("Order"),Field("Comment"),Field("Mode"),root.TryGetProperty("Days",out var days)?days.GetInt32():0,time,data,checks){HardwareDiagnostics=snapshot,DirectPolling=root.TryGetProperty("DirectPolling",out var enabled)&&enabled.ValueKind==JsonValueKind.True,Administrator=root.TryGetProperty("Administrator",out var admin)&&admin.ValueKind==JsonValueKind.True});
    }
    internal static IEnumerable<string> Local()
    {
        if(!Directory.Exists(Configurations.Folder))yield break;
        foreach(var dir in Directory.EnumerateDirectories(Configurations.Folder,"XPC_Diagnostic_*").OrderByDescending(Directory.GetLastWriteTimeUtc))
        {
            if(File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))continue;
            foreach(var path in Directory.EnumerateFiles(dir,"XPC_Diagnostic_*.json"))
                if(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))yield return path;
        }
    }
}
partial class Dashboard
{
    sealed record RowDisplay(Row Source){public string Text=>TextOf(Source);}
    SavedReport archive,lastArchive;
    Report local;
    TextBlock lastLabel;
    async Task LastArchive()
    {
        try
        {
            lastArchive=await Task.Run(()=>{
                foreach(var p in SavedReport.Local())
                {
                    if(lifetime.IsCancellationRequested)break;
                    try{return SavedReport.Read(p,false);}catch(Exception e) when (e is not OutOfMemoryException){}
                }
                return null;
            });
            if(!closed&&lastLabel!=null&&archive==null&&report==null)lastLabel.Text=LastText();
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    string LastText()=>lastArchive==null?"Проверок пока нет. Для оценки состояния запустите диагностику.":
        $"Сохранённый снимок   •   {lastArchive.Data.Time:g}   •   {(lastArchive.Data.Time<DateTime.Now.AddDays(-1)?"данные устарели":"данные на момент проверки")}\n"+Counts(lastArchive.Data);
    void ExitArchive(){report=local;archive=null;local=null;ShowPage(0);}
    void ViewArchive(SavedReport saved)
    {
        if(busy||saved==null)return;
        if(csv!=null){Notice("Идёт запись мониторинга","Завершите запись текущего ПК перед просмотром отчёта.","Закрыть");return;}
        if(archive==null)local=report;
        archive=saved;report=saved.Data;sectionStop?.Cancel();expert=true;ShowPage(0);
    }
    async void ReadArchive(string path=null)
    {
        bool foreign=path==null;
        if(busy)return;
        if(foreign)
        {
            var dialog=new OpenFileDialog{Filter="XPC JSON|*.json"};
            if(dialog.ShowDialog(this)!=true)return;
            path=dialog.FileName;
        }
        try{var item=await Task.Run(()=>SavedReport.Read(path,foreign)); if(!closed)ViewArchive(item);}
        catch(Exception ex){if(!closed)Notice("Не удалось открыть отчёт",ex is InvalidDataException?ex.Message:"Проверьте доступ, формат JSON и версию отчёта.","Закрыть");}
    }
    async void ExportOriginal(string path)
    {
        var dialog=new SaveFileDialog{FileName=Path.GetFileName(path),Filter="JSON|*.json"};
        if(dialog.ShowDialog(this)!=true)return;
        try{await Task.Run(()=>File.Copy(path,dialog.FileName,false));}
        catch{Notice("Не удалось сохранить копию","Выберите новое имя и доступную папку.","Закрыть");}
    }
    async void ArchiveList()
    {
        body.Children.Add(Line(Btn("Открыть JSON…",()=>ReadArchive(),true),Btn("Обновить список",()=>ShowPage(7))));
        if(report!=null && archive==null && folder!=null)body.Children.Add(Line(Btn("Сохранить отчёт",Save),Btn("Расширенный отчёт",()=>SaveCopy(true)),Btn("Открыть HTML",()=>Open(Path.Combine(folder,Export.Name(report)+".html")))));
        if(report!=null)
        {
            var raw=new Expander{Header="Все разделы отчёта",Foreground=B("#B9AEFF")};
            raw.Expanded+=(_,_)=>{
                if(raw.Content!=null)return;
                var groups=new StackPanel();
                foreach(var b in report.Data)
                {
                    var entry=new Expander{Header=Label(b.Title+"   •   "+b.Rows.Count),Foreground=B(muted)};
                    entry.Expanded+=(_,_)=>{
                        if(entry.Content!=null)return;
                        var rows=Table();rows.Height=280;
                        rows.Columns.Add(new DataGridTextColumn{Header="Запись",Binding=new System.Windows.Data.Binding("Text"),Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
                        rows.ItemsSource=b.Rows.Select(x=>new RowDisplay(x)).ToList();
                        entry.Content=b.Rows.Count==0?Label(Export.Empty(b)):rows;
                    };
                    groups.Children.Add(entry);
                }
                raw.Content=groups;
            };
            body.Children.Add(Card(raw));
        }
        if(!IsLoaded)return;
        var id=renderId;
        var state=Label("Читаем сохранённые отчёты…",14,muted);body.Children.Add(state);
        try
        {
            var rows=await Task.Run(()=>{
                var list=new List<Row>();
                foreach(var p in SavedReport.Local())
                {
                    if(lifetime.IsCancellationRequested||renderId!=id)break;
                    try{
                        var s=SavedReport.Read(p,false);var r=s.Data;
                        string Model(string title)=>r.Data.Find(b=>b.Title==title)?.Rows.FirstOrDefault()?.S("Модель")??NA;
                        list.Add(new(){["Дата"]=r.Time.ToString("yyyy-MM-dd HH:mm"),["Заказ"]=r.Order,["Конфигурация"]=Model("Процессор")+" • "+Model("Видеокарта"),["Внимание"]=r.Checks.Count(x=>x.Level==Status.Внимание).ToString(),["Критично"]=r.Checks.Count(x=>x.Level==Status.Серьёзно).ToString(),["Версия"]=s.Version,["МиБ"]=(new FileInfo(p).Length/1048576d).ToString("F2"),["Файл"]=p});
                    }catch(Exception e) when(e is not OutOfMemoryException){list.Add(new(){["Конфигурация"]="Ошибка чтения",["Файл"]=p});}
                }
                return list;
            });
            if(closed||renderId!=id)return;
            state.Text=rows.Count==0?"Локальных JSON пока нет. Можно открыть отчёт с другого компьютера.":"Выберите сохранённый снимок";
            if(rows.Count==0)return;
            var grid=DataTable(rows.OrderByDescending(r=>r.S("Дата")).ToList(),["Дата","Заказ","Конфигурация","Внимание","Критично","Версия","МиБ"]);
            grid.SelectedIndex=0;
            string Selected()=>((Row)grid.SelectedItem)?.S("Файл");
            async void Compare()
            {
                var selectedFile=Selected();if(csv!=null||busy)return;try{var s=await Task.Run(()=>SavedReport.Read(selectedFile,false));if(!closed&&!busy){ViewArchive(s);ShowPage(18);}}
                catch{Notice("Сравнение","Не удалось прочитать файл.","Закрыть");}
            }
            void Delete()
            {
                string p=Selected();
                if(p==null||p==archive?.Path||Notice("Удалить только JSON?",Path.GetFileName(p)+"\nHTML и ZIP останутся на диске.","Удалить","Отмена")!=0)return;
                try{File.Delete(p);lastArchive=null;_=LastArchive();ShowPage(7);}catch{Notice("Ошибка","Файл недоступен.","Закрыть");}
            }
            body.Children.Add(Card(grid,Line(Btn("Открыть",()=>ReadArchive(Selected())),Btn("Экспорт",()=>ExportOriginal(Selected())),Btn("Сравнить",Compare),Btn("Папка",()=>{if(Selected()!=null)Open(Path.GetDirectoryName(Selected()));}),Btn("Удалить JSON",Delete))));
        }catch{state.Text="Не удалось прочитать локальный архив.";}
    }
}
