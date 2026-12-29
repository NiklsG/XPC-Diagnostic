using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using System.Windows.Data;
sealed class DayConverter:IValueConverter
{
    public object Convert(object value,Type type,object parameter,CultureInfo culture)=>DateTime.TryParse(value as string,out var date)?date.ToString("dd MMMM yyyy"):Core.NA;
    public object ConvertBack(object value,Type type,object parameter,CultureInfo culture)=>throw new NotSupportedException();
}

static class Trends
{
    public static readonly string[] Scales=["Дни","Недели","Месяцы"];
    static DateTime Start(DateTime d,int scale)=>scale switch { 2=>new(d.Year,d.Month,1),1=>d.Date.AddDays(-((int)d.DayOfWeek+6)%7),_=>d.Date };
    public static int Index(DateTime d,int scale)=>scale==2?d.Year*12+d.Month:DateOnly.FromDateTime(d).DayNumber/(scale==1?7:1);
    public static List<Row> Buckets(List<Row> rows,int scale)
    {
        var groups=rows.Where(r=>!Incidents.Info(r) && DateTime.TryParse(r.S("Дата"),out _)).GroupBy(r=>Start(DateTime.Parse(r.S("Дата")),scale)).OrderBy(g=>g.Key).ToList();
        if(groups.Count==0)return [];
        var mean=(double)groups.Sum(g=>g.Count())/(1+Index(groups.Last().Key,scale)-Index(groups.First().Key,scale));
        return groups.Select(g=>new Row{["Масштаб"]=Scales[scale],["Начало"]=g.Key.ToString("yyyy-MM-dd"),["Инцидентов"]=Val(g.Count()),["Частота"]=g.Count()>=3 && g.Count()>=2*mean?"Повышенная":"—"}).ToList();
    }
}
partial class Dashboard
{
    string selectedKind;
    void Jump(int index,string kind=null) { selectedKind=kind; expert=true; ShowPage(index); }
    static bool Includes(Row row,string kind)=>kind==null || row.S("Событие")==kind || kind=="Некорректное выключение" && row.S("Некорректное выключение")=="Да";
    void SummaryCards()
    {
        var current=Rows("Текущая диагностика");
        var metrics=Line();
        foreach(var f in report.Checks.Where(x=>x.Id is "RAM" or "HEALTH" or "SMART" or "PNP" or "DRV" || x.Id.StartsWith("TEMP-")))
        {
            var b=Btn(f.Title+"   "+(f.Completed?f.Value:f.State),()=>Jump(f.Id switch {"RAM"=>13,"HEALTH" or "SMART"=>11,"PNP" or "DRV"=>5,_=>2}));
            b.ToolTip=f.Description; metrics.Children.Add(b);
        }
        body.Children.Add(Card(Label($"Активные неисправности   {current.Count(x=>x.S("Актуальность")==Incidents.Active)}     •     Предупреждения   {current.Count(x=>x.S("Актуальность")!=Incidents.Active)}",17),metrics,
            Line(Btn("Рекомендации",()=>ShowPage(14)),Btn("История оборудования",()=>Jump(17)),Btn("Сравнить отчёты",()=>Jump(18)))));
        if(current.Count>0) Details(new("Текущая диагностика",current));
        var stats=Rows(Incidents.Stats).FirstOrDefault();
        var rows=Rows(Insights.Timeline);
        var links=Line();
        foreach(var kind in new[]{"BSOD","Некорректное выключение","Видеодрайвер","Дисковая подсистема","WHEA","Сбой игры","Сбой приложения"})
        {
            var source=kind is "Сбой игры" or "Сбой приложения"?"Application":"System";
            int n=rows.Count(x=>Includes(x,kind));
            var value=n==0 && report.Data.Find(b=>b.Title==source)?.Error!=null?"н/д":n.ToString();
            links.Children.Add(Btn(kind+"   "+value,()=>Jump(16,kind)));
        }
        links.Children.Add(Btn("Уникальные инциденты   "+stats?.S("Уникальных инцидентов"),()=>Jump(16),true));
        body.Children.Add(Card(Label("История эксплуатации",22,"#FFFFFF",true),links,
            Label(stats==null?NA:TextOf(stats),14,muted),
            Label("Категории могут пересекаться. Старые события не подтверждают текущую поломку.",13,muted)));
        CoverageCards();
        body.Children.Add(Label("Итоги всех проверок",19));
    }
    void CoverageCards()
    {
        foreach(var row in Rows(History.Coverage))
            body.Children.Add(Card(new Expander{Foreground=B(row.S("Доступность")=="Доступен"?green:amber),
                Header=row.S("Журнал")+"   •   "+row.S("Период")+"   •   "+row.S("Доступность")+"   •   "+row.S("Обработано"),Content=Label(TextOf(row),14,muted)}));
    }
    async void HardwareHistory()
    {
        body.Children.Add(Label("Даты показывают момент обнаружения. Между разными конфигурациями точное время замены неизвестно.",14,muted));
        try
        {
            var snapshot=report;
            var saved=archive==null && IsLoaded?await Task.Run(()=>Configurations.Load(Configurations.Folder)):null;
            if(page!=17 || closed || report!=snapshot)return;
            var changes=saved==null?Rows(Configurations.Changes):Configurations.Log(saved);
            if(changes.Count>0)
            {
                var table=DataTable(changes.OrderByDescending(x=>x.S("Дата")).ToList(),["Дата","Раздел","Было","Стало","Конфигурация"]);
                var info=Label("Выберите строку, чтобы увидеть оба значения целиком.",14,muted);
                table.SelectionChanged+=(_,_)=>info.Text=table.SelectedItem is Row r?TextOf(r):"";
                body.Children.Add(Stack(table,info));
            }
            else body.Children.Add(Label("Изменений между доступными замерами пока нет."));
            if(saved!=null) foreach(var item in saved.AsEnumerable().Reverse())
            {
                var parts=new Row();var drivers=new Row();
                foreach(var field in item.Parts)(field.Key.StartsWith("Драйверы ")?drivers:parts)[field.Key]=field.Value;
                var exp=new Expander{Header=Label(item.Time.ToString("g")+"   •   "+item.Key,16,"#C4B5FD")};
                exp.Expanded+=(_,_)=>exp.Content??=Stack(Parameters(parts),new Expander{Header="Подробно о драйверах",Foreground=B(muted),Content=Parameters(drivers)});
                body.Children.Add(Card(exp));
            }
            else if(snapshot!=null) foreach(var b in snapshot.Data.Where(b=>b.Title is "Конфигурации" or "Ошибка записи истории" or Configurations.Current || b.Title==Configurations.Changes && b.Error!=null)) BlockView(b);
        }
        catch(Exception ex){if(page==17)body.Children.Add(Label("Не удалось прочитать историю • "+Audit.Error(ex),14,amber));}
    }
    void ComparePage()
    {
        if(report==null) { body.Children.Add(Label("Сначала выполните диагностику."));return; }
        var copy=report;
        var view=new StackPanel();
        void Render()
        {
            view.Children.Clear();
            var diff=copy.Data.Find(x=>x.Title==Configurations.Comparison);
            view.Children.Add(Label(diff==null?"Нет предыдущего замера. Выберите локальный JSON.":diff.Rows.Count==0?"Различий по доступным данным нет.":"Различия по доступным данным",17));
            if(diff?.Rows.Count>0)
            {
                var table=DataTable(diff.Rows,["Раздел","Было","Стало","Вывод","Ранее","Дата"]);
                var info=Label("",14,muted);
                table.SelectionChanged+=(_,_)=>info.Text=table.SelectedItem is Row r?TextOf(r):"";
                view.Children.Add(Stack(table,info));
            }
        }
        async void Choose()
        {
            var dialog=new OpenFileDialog{Filter="XPC JSON|*.json", InitialDirectory=Configurations.Folder};
            if(dialog.ShowDialog(this)!=true)return;
            try
            {
                var comparison=await Task.Run(()=>
                {
                    var previous=Configurations.Import(dialog.FileName);
                    if(previous.Time>=copy.Time)throw new InvalidDataException("Выберите более ранний отчёт.");
                    return Configurations.Compare(previous,Configurations.Capture(copy.Data,copy.Time));
                });
                if(copy!=report || closed)return;
                report=copy=copy with {Data=[..copy.Data.Where(b=>b.Title!=Configurations.Comparison),new(Configurations.Comparison,comparison)]};
                Render();
            }
            catch(Exception e){Notice("Не удалось выполнить сравнение",e is InvalidDataException?e.Message:"Проверьте формат отчёта XPC и доступ к файлу.","Закрыть");}
        }
        body.Children.Add(Card(Label("Сравнивайте отчёты одного ПК за сопоставимые периоды. Отсутствие повторений не подтверждает устранение проблемы."+(archive==null?" Сравнение войдёт в следующую копию отчёта.":" Исходный JSON не изменяется."),14,muted),
            Line(Btn("Выбрать предыдущий JSON",Choose,true),Btn(archive==null?"Сохранить копию":"Скопировать исходный JSON",Save)),view));
        Render();
    }
    void IncidentPage()
    {
        var all=Rows(Insights.Timeline);
        var filter=selectedKind; selectedKind=null;
        ComboBox Pick(string field,string title)=>Choice([title,..all.Select(x=>x.S(field)).Distinct().Order()],0);
        var kind=Choice(["Все категории",..all.Select(x=>x.S("Событие")).Append("Некорректное выключение").Concat(filter==null?[]:[filter]).Distinct().Order()],0);
        if(filter!=null) kind.SelectedItem=filter;
        var level=Pick("Статус","Все уровни");
        var config=Pick("Конфигурация","Все конфигурации");
        var state=Pick("Актуальность","Любая актуальность");
        var scale=Choice(Trends.Scales,1);
        var search=Input("Поиск по коду",40);search.Width=172;
        var items=DataTable([],["Дата","Событие","Код","Актуальность","Повторений","Статус","Конфигурация","Инцидент"]);
        items.Height=320;
        var detail=Label("Выберите инцидент, чтобы увидеть исходные события.",14,muted);
        items.SelectionChanged+=(_,_)=>{
            if(items.SelectedItem is not Row r)return;
            var related=Rows("System").Concat(Rows("Application")).Concat(Rows("BSOD")).Where(x=>x.S("Инцидент")==r.S("Инцидент"));
            detail.Text=TextOf(r)+"\n\n"+string.Join("\n\n",related.Take(25).Select(TextOf));
        };
        var chart=new Canvas{Height=158,Background=B(bg)};
        var viewport=new ScrollViewer{Content=chart,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var summary=Label("",14,muted);
        var changes=Rows(Configurations.Changes);
        void Draw()
        {
            bool Ok(Row r,string field,ComboBox c)=>c.SelectedIndex==0 || r.S(field)==(string)c.SelectedItem;
            var list=all.Where(r=>Includes(r,kind.SelectedIndex==0?null:(string)kind.SelectedItem) && Ok(r,"Статус",level) && Ok(r,"Конфигурация",config) && Ok(r,"Актуальность",state)
                && (r.S("Код")+" "+r.S("Связанные события")+" "+r.S("Название")).Contains(search.Text,StringComparison.OrdinalIgnoreCase)).ToList();
            items.ItemsSource=list;
            if(scale.SelectedIndex==0 && CollectionViewSource.GetDefaultView(list) is ListCollectionView days)
            {
                days.GroupDescriptions.Add(new PropertyGroupDescription("[Дата]",new DayConverter()));
                if(items.GroupStyle.Count==0)
                {
                    var template=new DataTemplate();
                    var heading=new FrameworkElementFactory(typeof(TextBlock));
                    heading.SetBinding(TextBlock.TextProperty,new Binding("Name"));heading.SetValue(TextBlock.ForegroundProperty,B("#B9AEFF"));
                    template.VisualTree=heading;items.GroupStyle.Add(new GroupStyle{HeaderTemplate=template});
                    VirtualizingPanel.SetIsVirtualizingWhenGrouping(items,true);
                }
            }
            chart.Children.Clear(); detail.Text="Выберите строку для просмотра подробностей.";
            var buckets=Trends.Buckets(list,scale.SelectedIndex);
            summary.Text=$"Записей в таблице • {list.Count}. Столбцы показывают инциденты без служебных записей.";
            if(buckets.Count==0){chart.Width=double.NaN;return;}
            int Index(string s)=>Trends.Index(DateTime.Parse(s),scale.SelectedIndex);
            int start=Index(buckets.First().S("Начало")),end=Index(buckets.Last().S("Начало"));
            double width=Math.Max(Math.Max(540,viewport.ActualWidth-24),4.0*(end-start+1));
            chart.Width=width+18;
            double X(string s)=>8+(Index(s)-start)*width/(end-start+1);
            double max=buckets.MaxN("Инцидентов")??1;
            void Bar(double left,double w,double height,string color,string text)
            {
                var shape=new Border{Background=B(color),Height=height,Width=w,ToolTip=text};
                Canvas.SetLeft(shape,left);Canvas.SetBottom(shape,24);chart.Children.Add(shape);
            }
            foreach(var bucket in buckets)
                Bar(X(bucket.S("Начало")),Math.Clamp(width/(end-start+1)*.84,1,44),Math.Max(2,118*bucket.N("Инцидентов").Value/max),bucket.S("Частота")=="—"?accent:amber,TextOf(bucket));
            foreach(var change in changes.Where(x=>DateTime.TryParse(x.S("Дата"),out _)))
                if(Index(change.S("Дата"))>=start && Index(change.S("Дата"))<=end) Bar(X(change.S("Дата")),2,130,green,TextOf(change));
            var left=Label(buckets.First().S("Начало"),12); Canvas.SetLeft(left,8); Canvas.SetBottom(left,0);chart.Children.Add(left);
            var right=Label(buckets.Last().S("Начало"),12);Canvas.SetRight(right,8);Canvas.SetBottom(right,0);chart.Children.Add(right);
            summary.Text+=$" Пик • {max} за период с {buckets.MaxBy(x=>x.N("Инцидентов")).S("Начало")}. Повышенная частота • {buckets.Count(x=>x.S("Частота")!="—")} периодов.";
        }
        foreach(var picker in new[]{kind,level,config,state,scale})picker.SelectionChanged+=(_,_)=>Draw();
        search.TextChanged+=(_,_)=>Draw();viewport.SizeChanged+=(_,_)=>Draw();
        body.Children.Add(Card(Line(scale,kind,level,config,state,Label("Код",14),search),summary,viewport,
            Label("Оранжевый • от трёх инцидентов и минимум вдвое выше среднего. Зелёный • изменение конфигурации. Интервалы без записей не доказывают отсутствие сбоев.",13,muted),items,detail));
        if(changes.Count>0) BlockView(new(Configurations.Changes,changes));
        CoverageCards(); Draw();
    }
}
