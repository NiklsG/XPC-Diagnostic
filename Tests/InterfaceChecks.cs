using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
partial class Dashboard
{
    internal static async Task ModelChecks(Action<bool,string> check,bool local)
    {
        var nav=new NavigationModel();
        check(NavigationModel.Groups.Length==9 && NavigationModel.Groups.SelectMany(x=>x.Routes).Distinct().Count()==33,"navigation");
        nav.Visit(21);nav.Visit(17);check(nav.Route(1)==21 && nav.Tab==0,"retain tab");
        check(Library.All.Length==379&&Library.ById.Count==379&&Library.All.All(a=>a.summary.Length>5&&a.Url.StartsWith("https://learn.microsoft.com/")),"catalog");
        foreach(var q in new[]{"0x00000124","124","292","WHEA_UNCORRECTABLE","неисправимую"})
            check(Library.Search(q).Any(x=>x.code==0x124),"library "+q);
        check(Library.ById[0x119].Text().Contains("отправки команды"),"subtype");
        check(Sensors.Keys.Count(k=>MatchesTab(k,0))==7&&Sensors.Keys.All(k=>MatchesTab(k,6)),"charts");
        var dir=Directory.CreateTempSubdirectory("XpcInterface");
        string path=System.IO.Path.Combine(dir.FullName,"x.json");
        var prefs=new Preferences{Compact=true,Home=4,Dense=true,Scale=3,ChartSize=2,Stars=[0x124]};
        prefs.Write(path);
        check(Preferences.Load(path) is {Compact:true,Home:4,Dense:true,Scale:3,ChartSize:2,Stars.Count:1},"view preferences");
        foreach(var json in new[]{"{","{\"SchemaVersion\":\"99.0\"}",new string('[',40)+new string(']',40)})
        {
            File.WriteAllText(path,json);
            try{SavedReport.Read(path);check(false,"invalid report accepted");}
            catch(Exception e)when(e is InvalidDataException or System.Text.Json.JsonException){check(true,"invalid report rejected");}
        }
        using(var stream=File.Create(path))stream.SetLength(128*1024*1024+1);
        try{SavedReport.Read(path);check(false,"size");}catch(InvalidDataException){check(true,"size");}
        File.Delete(path);dir.Delete();
        var loader=new SectionData();
        using var cts=new CancellationTokenSource();cts.Cancel();
        try{await loader.Read(20,cts.Token);check(false,"cancel");}catch(OperationCanceledException){check(true,"cancel");}
        if(local)
        {
            foreach(var key in SectionData.Titles.Keys)
            {
                var t=loader.Read(key,default);
                check(ReferenceEquals(t,loader.Read(key,default)),"shared load");
                var items=await t;
                check(items.Count>0&&ReferenceEquals(t,loader.Read(key,default)),"cached "+key);
                Console.WriteLine($"section {key} • {items.Count} blocks, {items.Sum(b=>b.Rows.Count)} rows");
            }
        }
    }
    internal void CheckArchive(Report test,Action<bool,string> check)
    {
        var path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid()+".json");
        BeginCsv(path);
        TickSensors(new Row{["Время"]="12:00:00",["CPU %"]="25"});
        csv.Dispose();csv=null;
        check(File.ReadLines(path).Count()==2,"CSV recording");
        WriteHistory(path);
        check(File.ReadLines(path).Count()==history.Count+1,"CSV history");
        var json=Export.Serialize(test);
        File.WriteAllText(path,json);
        var original=report;
        ViewArchive(SavedReport.Read(path));
        check(archive!=null&&VisibleData==archive.Data.Data&&report.AppVersion==Core.Version,"archive isolation");
        foreach(var i in new[]{1,2,3,4,5,6,9,10,11,12,13,14,15,16,17,18,24,25,26})ShowPage(i);
        check(tiles.Count==0&&charts.Count==0&&ramText==null&&File.ReadAllText(path)==json,"archive is read only");
        ExitArchive();check(archive==null&&report==original,"return to PC");File.Delete(path);
    }
    internal async Task Walk()
    {
        expert=true;
        for(int i=0;i<60&&preview.Count==0;i++)await Task.Delay(250);
        if(!preview.Any(x=>x.Title=="Процессор"))throw new Exception("Startup inventory");
        foreach(var n in new[]{1,20,21,22,23,11,13,9,15,5,6,25,4,26,10,16,19,17,7,18,8,27,28,29,30,31,12,32})
        {
            ShowPage(n);await Task.Delay(150);
            for(int i=0;i<240&&sectionStop!=null;i++)await Task.Delay(250);
            if(SectionData.Titles.ContainsKey(SectionData.Key(n))&&!cache.ContainsKey(SectionData.Key(n)))throw new Exception("No data "+n);
            if(nav.Route(nav.Group)!=page)throw new Exception("Lost route "+n);
            Console.WriteLine("OK route "+n);
        }
        foreach(var size in new[]{0,1,2})for(int i=0;i<7;i++)
        {
            prefs.ChartSize=size;nav.MonitorTab=i;ShowPage(2);await Task.Delay(100);
            if(charts.Any(p=>!MatchesTab(p.Key,i)))throw new Exception("Wrong chart");
        }
        if(lastArchive!=null)
        {
            ViewArchive(lastArchive);
            foreach(int i in new[]{1,13,11,25,10,16,24,14,2,7,17,18}){ShowPage(i);await Task.Delay(100);}
            ExitArchive();Console.WriteLine("Local report: OK");
        }
        prefs.Compact=true;ShowPage(19);await Task.Delay(150);
        if(sidebar.Width>=100)throw new Exception("compact rail");
        OpenCode("0x124");if(articleId!=0x124)throw new Exception("jump to article");
        bool found=false;
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>
        {
            var popup=OwnedWindows.Cast<Window>().Single();
            try
            {
                Desc<TextBox>(popup).First().Text="0x00000124";
                found=Desc<ListBox>(popup).Single().Items.Cast<string>().Any(s=>s.Contains("WHEA_UNCORRECTABLE"));
            }
            finally { popup.Close(); }
        }));
        Search();
        if(!found)throw new Exception("Global search");
        prefs.Stars=[0x124];bookSearch="";bookArea=1;ShowPage(19);await Task.Delay(150);
        var articles=Desc<ListBox>(body).Single();
        if(articles.Items.Count!=1 || articles.SelectedItem is not Article {code:0x124})throw new Exception("Favorites");
        var area=Library.ById[0x124].category;
        Desc<ComboBox>(body).Single().SelectedIndex=area+3;
        if(articles.Items.Count!=Library.All.Count(a=>a.category==area))throw new Exception("Category filter");
        Console.WriteLine("OK search, favorites, category");
        expert=false;ShowPage(0);if(sidebar.IsVisible)throw new Exception("simple mode");
        Console.WriteLine("WALK PASS");
    }
    internal void PrepareScreenshot()=>body.BeginAnimation(OpacityProperty,null);
}
