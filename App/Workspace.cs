using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
partial class Dashboard
{
    static string Counts(Report r)=>$"Выполнено {r.Checks.Count(x=>x.Completed)} из {r.Checks.Count}   •   Норма {r.Checks.Count(x=>x.Level==Status.Норма)}   •   Предупреждения {r.Checks.Count(x=>x.Level==Status.Внимание)}   •   Критические {r.Checks.Count(x=>x.Level==Status.Серьёзно)}\nИстория {r.Checks.Count(x=>x.Level==Status.История)}   •   Информация {r.Checks.Count(x=>x.Level==Status.Информация)}   •   Пропущено {r.Checks.Count(x=>x.Level is Status.Пропущено or Status.Разрешение)}   •   Недоступно {r.Checks.Count(x=>x.Level is Status.Недоступно or Status.НеПоддерживается)}";
    void HomePage()
    {
        if(archive==null)Overview();
        else body.Children.Add(Card(Label(report.Mode,18),Label(report.Comment,14,muted),Line(Btn("Оборудование",()=>ShowPage(1)),Btn("Экспорт исходного JSON",Save))));
        var actions=Line();
        if(archive==null&&!busy)actions.Children.Add(Btn("Начать диагностику",()=>ShowPage(3),true));
        actions.Children.Add(Btn(archive==null?"Мониторинг":"Датчики отчёта",()=>ShowPage(2)));
        actions.Children.Add(Btn("Ошибки Windows",()=>ShowPage(25)));
        actions.Children.Add(Btn("Открыть отчёт",()=>ReadArchive()));
        actions.Children.Add(Btn("Справочник BSOD",()=>ShowPage(19)));
        body.Children.Add(actions);
        if(busy)return;
        if(report==null)
        {
            lastLabel=Label(LastText(),15,muted);
            body.Children.Add(Card(Label("Последняя диагностика",19),lastLabel,Line(Btn("Открыть последний",()=>{if(lastArchive!=null)ViewArchive(lastArchive);else ShowPage(7);}))));
            return;
        }
        var more=Btn("Ещё  ⌄",()=>{});
        var popup=DarkMenu(more);
        void ActionItem(string title,Action action){var item=new MenuItem{Header=title};item.Click+=(_,_)=>action();popup.Items.Add(item);}
        ActionItem("Скопировать сводку",()=>CopyText(Export.Brief(report)));
        ActionItem("Сохранить копию",Save);ActionItem("Открыть историю",()=>ShowPage(17));
        more.ContextMenu=popup;more.Click+=(_,_)=>popup.IsOpen=true;
        body.Children.Add(Card(Label($"Диагностика   •   {report.Time:g}",19),Label(Counts(report),15,muted),
            Line(Btn("Все результаты",()=>ShowPage(24),true),Btn("Рекомендации",()=>ShowPage(14)),Btn("BSOD   "+Rows("BSOD").Count,()=>Jump(16,"BSOD")),more)));
    }
    void RoutePage(int index)
    {
        if(index==0){HomePage();return;}
        if(index==19){Book();return;}
        if(index==7){ArchiveList();return;}
        if(index==17){HardwareHistory();return;}
        if(index==18){if(report==null)body.Children.Add(Line(Btn("Открыть более новый JSON",()=>ReadArchive()),Btn("Выбрать в архиве",()=>ShowPage(7))));else ComparePage();return;}
        if(archive!=null && (index is 3 or 2 || nav.Group==8))
        {
            if(index==2)body.Children.Add(Label(report.HardwareDiagnostics.CountsText(),14,muted));
            if(index==2&&report.HardwareDiagnostics.Sensors.Length>0)BlockView(new("Снимок датчиков",report.HardwareDiagnostics.Sensors.Select(c=>new Row{["Датчик"]=c.Name,["Показание"]=Val(c.Value),["Качество"]=c.QualityStatus,["Исходное"]=Val(c.RawValue),["Тип"]=c.SensorType,["Источник"]=c.Source,["Причина"]=c.Reason}).ToList()));
            if(index==2)foreach(var b in report.Data.Where(b=>b.Title is "Датчики" or "Аппаратный мониторинг" or "Нет показаний" or "Вентиляторы"))BlockView(b);
            body.Children.Add(Label("В режиме просмотра доступны только сохранённые результаты. Для работы с этим ПК закройте отчёт.",15,muted));return;
        }
        if(nav.Group==8){Settings(index);return;}
        if(index==2){Monitoring();return;}
        if(index==3){if(!busy)LaunchForm();return;}
        if(index is 14 or 24)
        {
            if(report==null){if(!busy)body.Children.Add(Card(Label(LastText()),Line(Btn("Настроить проверку",()=>ShowPage(3)),Btn("Открыть архив",()=>ShowPage(7)))));return;}
            if(index==24)Findings();
            else
            {
                body.Children.Add(Line(Btn("Копировать рекомендации",()=>CopyText(string.Join("\n\n",Rows(Insights.Advice).Select(TextOf)))),Btn("Связанные проверки",()=>ShowPage(24))));
                SupportPage(14);
            }
            return;
        }
        int key=SectionData.Key(index);
        if(archive==null)
        {
            if(!cache.ContainsKey(key)&&(report==null||key is 9 or 15 or 6))
            {
                if(busy){body.Children.Add(Label("Сведения появятся после завершения проверки."));return;}
                if(IsLoaded)LoadSection(key);else body.Children.Add(Label("Ожидание запуска"));return;
            }
            string when=cache.TryGetValue(key,out var data)?$"Локальный снимок   •   {data.FirstOrDefault()?.CollectedAt:g}":$"Данные проверки   •   {report?.Time:g}";
            var line=Line(Label(when,13,muted));
            if(!busy)line.Children.Add(Btn("Обновить",()=>{cache.Remove(key);sections.Clear();ShowPageWithRefresh(key);}));
            body.Children.Add(line);
        }
        if(key==25)
        {
            foreach(var b in VisibleData.Where(b=>b.Error!=null&&b.Title is "System" or "Application" or "BSOD"))body.Children.Add(Label(b.Title+" • "+Export.Empty(b),14,amber));
            if(index==16)IncidentPage();
            else if(index==10)StorageOrCrash(10);
            else if(index==25)ErrorSummary();
            else EventsPage();
            return;
        }
        if(index==1)
        {
            var blocks=VisibleData.Where(b=>SectionData.Titles[1].Contains(b.Title)).ToList();
            body.Children.Add(Line(Btn("Скопировать конфигурацию",()=>CopyText(string.Join("\n\n",blocks.Select(b=>b.Title+"\n"+string.Join("\n",b.Rows.Select(TextOf))))),true)));
        }
        if(index==13)MemoryPage();
        if(index==15&&Rows(Applications.Title).Count>0)
            body.Children.Add(Label("Показатели группируются по приложениям. Память — приватные страницы, ввод и вывод включают сеть, файлы и устройства.",14,muted));
        if(index==11)StorageOrCrash(11);
        if(index==9&&report!=null&&archive==null&&cache.ContainsKey(9))
        {
            var source=report.Data.Find(b=>b.Title==Sources.Title);
            if(source!=null)BlockView(source with {Title="Источники полной диагностики"});
        }
        if(index==6&&report!=null&&archive==null&&cache.ContainsKey(6))
        {
            var network=report.Data.Find(b=>b.Title=="Проверка сети");
            if(network!=null)BlockView(network with {Title="Результаты диагностики сети от "+report.Time.ToString("g")});
        }
        if(index==6&&archive==null)body.Children.Add(Line(Btn("Настроить проверку связи",()=>{mode.SelectedIndex=4;ShowPage(3);})));
        foreach(var name in SectionData.Titles[key])
        {
            var block=VisibleData.Find(x=>x.Title==name);
            if(block==null || index==11&&name=="Накопители")continue;
            BlockView(block);
        }
        if(!VisibleData.Any(b=>SectionData.Titles[key].Contains(b.Title)))body.Children.Add(Label("В этом снимке нет данных раздела.",15,muted));
    }
    void ShowPageWithRefresh(int key)
    {
        if(report==null)ShowPage(page);
        else{renderId++;body.Children.Clear();Shell(page);LoadSection(key,true);}
    }
    static DataGrid Parameters(Row row)
    {
        var grid=Table();grid.MaxHeight=385;
        foreach(var (name,field,width) in new[]{("Параметр","Key",2),("Значение","Value",3)})
            grid.Columns.Add(new DataGridTextColumn{Header=name,Binding=new Binding(field),Width=new DataGridLength(width,DataGridLengthUnitType.Star)});
        grid.SizeChanged+=(_,_)=>{
            double w=Math.Max(360,grid.ActualWidth-22);
            grid.Columns[0].Width=Math.Clamp(w*.34,140,365);
            grid.Columns[1].Width=w-grid.Columns[0].Width.Value;
        };
        grid.SelectionUnit=DataGridSelectionUnit.Cell;
        grid.ItemsSource=row.ToArray();return grid;
    }
    void BlockView(Block block)
    {
        var rows=block.Rows;
        if(rows.Count==0)
        {
            body.Children.Add(Card(Label(block.Title,16),Label(block.Error==null?"Нет записей в источнике":Export.Empty(block),14,muted)));return;
        }
        var content=new StackPanel();
        var search=Input("Поиск по параметрам",128);search.Width=220;
        var list=Table();list.Height=Math.Clamp(rows.Count*38+60,125,330);
        var details=new StackPanel();
        Row selected=rows[0];
        void Select(Row r)
        {
            selected=r;details.Children.Clear();if(r==null)return;
            details.Children.Add(Parameters(r));
            details.Children.Add(Line(Btn("Копировать параметры",()=>CopyText(TextOf(r)))));
        }
        if(rows.Count>1)
        {
            foreach(var key in rows.Take(12).SelectMany(r=>r.Keys).Distinct().Take(10))
            {
                var field=key;
                list.Columns.Add(new DataGridTextColumn{Header=key,Width=165,Binding=new Binding{Converter=new FieldConverter(field)},CanUserSort=true});
            }
            list.Sorting+=(_,e)=>{
                e.Handled=true;var key=e.Column.Header.ToString();
                bool asc=e.Column.SortDirection!=System.ComponentModel.ListSortDirection.Ascending;
                e.Column.SortDirection=asc?System.ComponentModel.ListSortDirection.Ascending:System.ComponentModel.ListSortDirection.Descending;
                if(CollectionViewSource.GetDefaultView(list.ItemsSource) is ListCollectionView view)
                    view.CustomSort=Comparer<Row>.Create((a,b)=>(asc?1:-1)*(a.N(key) is double x && b.N(key) is double y?x.CompareTo(y):StringComparer.OrdinalIgnoreCase.Compare(a.S(key),b.S(key))));
            };
            var filter=Choice(["Все устройства","Есть код ошибки","Нет драйвера"],0);
            void Filter()
            {
                list.ItemsSource=rows.Where(r=>(page!=5||filter.SelectedIndex==0||filter.SelectedIndex==1&&r.N("Код")>0||filter.SelectedIndex==2&&r.N("Код")==28)&&
                    r.Any(p=>p.Key.Contains(search.Text,StringComparison.OrdinalIgnoreCase)||p.Value?.Contains(search.Text,StringComparison.OrdinalIgnoreCase)==true)).ToList();
                list.SelectedIndex=list.Items.Count>0?0:-1;
            }
            list.SelectionChanged+=(_,_)=>Select(list.SelectedItem as Row);
            filter.SelectionChanged+=(_,_)=>Filter();search.TextChanged+=(_,_)=>Filter();
            var tools=Line(Label("Поиск",13,muted),search);if(page==5)tools.Children.Add(filter);
            content.Children.Add(tools);content.Children.Add(list);Filter();
        }
        else Select(selected);
        content.Children.Add(details);
        var exp=new Expander{Header=Label($"{block.Title}   ·   {rows.Count}",16,"#D6D1FF",true),IsExpanded=body.Children.Count<6,Content=content};
        body.Children.Add(Card(exp));
    }
    sealed class FieldConverter(string key):IValueConverter
    {
        public object Convert(object value,Type type,object param,CultureInfo culture)=>value is Row r?r.S(key):"";
        public object ConvertBack(object value,Type type,object param,CultureInfo culture)=>throw new NotSupportedException();
    }
    void ErrorSummary()
    {
        body.Children.Add(Label($"Период • {(EventDays==0?History.All:EventDays+" дней")}   •   связанные события объединены. Прошлые сбои не подтверждают текущую проблему.",14,muted));
        var all=Rows(Insights.Timeline);
        var g=GridFor(235,3);
        foreach(var kind in new[]{"BSOD","WHEA","Видеодрайвер","Дисковая подсистема","Некорректное выключение","Сбой приложения","Сбой игры"})
        {
            var relevant=all.Where(r=>Includes(r,kind)&&!Incidents.Info(r)).ToList();
            var source=VisibleData.Find(b=>b.Title==(kind.StartsWith("Сбой")?"Application":"System"));
            var n=relevant.Count==0&&(source==null||source.Error!=null||!VisibleData.Any(b=>b.Title==Insights.Timeline))?"—":relevant.Count.ToString();
            g.Children.Add(Card(Label(kind,15),Label(n,27,"#B9AEFF",true),Label("Возможно актуальны   "+(n=="—"?"—":relevant.Count(r=>r.S("Актуальность") is Incidents.Active or Incidents.Possible).ToString()),13,muted),Label("Последнее   "+(relevant.Select(x=>DateTime.TryParse(x.S("Дата"),out var date)?(DateTime?)date:null).Max()?.ToString("g")??"—"),13,muted),Line(Btn("В хронологии",()=>Jump(16,kind)))));
        }
        body.Children.Add(g);CoverageCards();
    }
    void Findings()
    {
        var r=report;
        string SourceOf(Finding f)
        {
            if (f.Id is "HEALTH" or "SMART" && f.Completed)
            {
                var known = new[]{"Windows Storage","MSStorageDriver_FailurePredictStatus","NVMe SMART"}.Where(f.Description.Contains);
                if (known.Any()) return string.Join(" / ", known);
            }
            string key=f.Id switch {
                "NET"=>"Проверка сети","PAGE"=>"Подкачка","DIMM" or "MIX"=>"Память","SPACE"=>"Тома",
                "HEALTH"=>"Накопители","PNP" or "DRV"=>"Устройства","PROC"=>"RAM • топ 10","RAM"=>"Windows",
                "LOG-Сбой игры" or "LOG-Сбой приложения"=>"Application","LOG-BSOD"=>"BSOD",
                _ when f.Id.StartsWith("LOG-")=>"System",_ when f.Id.StartsWith("TEMP-")=>"Датчики",_=>f.Id};
            var source=r.SourcesUsed.FirstOrDefault(x=>x.S("Раздел")==key)?.S("Использован источник");
            return r.Data.Any(b=>b.Title==key)?key+(source!=null&&source!=NA?"   •   "+source:""):"Фактический источник не указан в снимке";
        }
        var filter=Choice(["Все статусы",..r.Checks.Select(x=>x.State).Distinct()],0);
        var results=new StackPanel();
        body.Children.Add(Card(Label(Counts(r)),Line(filter,Btn("Рекомендации",()=>ShowPage(14)),Btn("Сохранить",Save))));
        body.Children.Add(results);
        void DrawChecks()
        {
            results.Children.Clear();
            foreach(var f in r.Checks.Where(x=>filter.SelectedIndex==0||x.State==filter.SelectedItem?.ToString()).OrderByDescending(x=>x.Level))
            {
                int target=f.Id switch{"DRV" or "PNP"=>5,"SPACE" or "SMART" or "HEALTH"=>11,"RAM"=>13,"NET"=>6,"LOG-BSOD"=>10,_ when f.Id.StartsWith("LOG")=>16,_ when f.Id.StartsWith("TEMP")=>2,_=>1};
                var facts=Stack(Label(f.Description,14),Label("Возможные причины • "+f.Causes,14,muted),Label(f.Advice,14),
                    Label("Источник • "+SourceOf(f)+"   /   "+f.Id,13,muted),Line(Btn("Перейти • "+pages[target],()=>Jump(target)),Btn("Связанные события",()=>Jump(16,f.Id.StartsWith("LOG-")?f.Id[4..]:null))));
                if(f.Id=="LOG-BSOD")foreach(var code in Rows("BSOD").Select(x=>x.S("BugCheck")).Where(x=>x!=NA).Distinct().Take(10))
                    facts.Children.Add(Line(Btn("Статья • "+code,()=>OpenCode(code))));
                results.Children.Add(Card(Label(f.State,13,Tone(f.Level),true),Label(f.Title+"   •   "+f.Value,16),
                    new Expander{Header="Подробности",Foreground=B(muted),Content=facts}));
            }
        }
        filter.SelectionChanged+=(_,_)=>DrawChecks();DrawChecks();
    }
    void Search()
    {
        var box=Input("Поиск по разделам и данным",120);
        var list=new ListBox{Height=356,Background=B(bg),Foreground=Brushes.White,BorderThickness=new(0)};
        var popup=Popup("Поиск",box,list);
        var entries=new List<(string,Action)>();
        void Add(string text,Action go){entries.Add((text,go));list.Items.Add(text.Length>98?text[..98]+"…":text);}
        void Go(){if(list.SelectedIndex<0)return;var action=entries[list.SelectedIndex].Item2;popup.Close();action();}
        int generation=0;
        async void Find()
        {
            var q=box.Text.Trim();int id=++generation;
            entries.Clear();list.Items.Clear();
            foreach(var (i,group) in NavigationModel.Groups.Index())
                foreach(var (j,tab) in group.Tabs.Index())
                {
                    var title=group.Name+"   /   "+tab;
                    if(title.Contains(q,StringComparison.OrdinalIgnoreCase))Add(title,()=>{if(i==2)nav.MonitorTab=j;ShowPage(group.Routes[i==2?0:j]);});
                }
            if(q.Length>0)
            {
                foreach(var (label,dest) in new (string,int)[]{
                    ("Масштаб, компактность и боковое меню",27),("Запуск и права администратора",8),
                    ("Автоматические обновления, журнал и тестовые версии",31),("Датчики и отладка PawnIO",12),
                    ("Графики и запись CSV",2),("Автозагрузка и имена процессов",29),("Экспорт HTML JSON ZIP",30),
                    ("Версия, лицензии и Tsukuyomi",32)})
                    if(label.Contains(q,StringComparison.OrdinalIgnoreCase))Add(label,()=>ShowPage(dest));
                foreach(var a in Library.Search(q).Take(12))Add(a.Hex+"   "+a.name,()=>OpenCode(a.Hex));
                if(report!=null)foreach(var f in report.Checks.Where(x=>(x.Title+" "+x.Value+" "+x.Description).Contains(q,StringComparison.OrdinalIgnoreCase)).Take(10))
                    Add(f.Title+"   "+f.Value,()=>{ShowPage(24);Notice(f.Title,f.Description+"\n"+f.Advice,"Закрыть");});
                var blocks=archive!=null?report.Data:preview.Concat(report?.Data??[]).Concat(cache.Values.SelectMany(v=>v)).DistinctBy(x=>x.Rows).ToList();
                await Task.Delay(150);if(id!=generation||!popup.IsVisible)return;
                var hits=await Task.Run(()=>blocks.SelectMany(b=>b.Rows.Where(r=>r.Any(p=>p.Key.Contains(q,StringComparison.OrdinalIgnoreCase)||p.Value?.Contains(q,StringComparison.OrdinalIgnoreCase)==true)).Take(5).Select(r=>(b,r))).Take(45).ToArray());
                if(id!=generation||!popup.IsVisible)return;
                foreach(var (b,r) in hits)
                    Add(b.Title+"   •   "+string.Join("  ",r.Values.Take(3)),()=>{
                        int dest=b.Title switch{"System"=>4,"Application"=>26,"BSOD"=>10,Insights.Timeline=>16,_=>SectionData.Titles.FirstOrDefault(x=>x.Value.Contains(b.Title)).Key};
                        ShowPage(dest);Popup(b.Title,Parameters(r),Line(Btn("Копировать",()=>CopyText(TextOf(r))))).ShowDialog();
                    });
            }
            if(list.Items.Count>0)list.SelectedIndex=0;
        }
        box.TextChanged+=(_,_)=>Find();list.MouseDoubleClick+=(_,_)=>Go();
        popup.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)popup.Close();if(e.Key==Key.Enter){e.Handled=true;Go();}if(e.Key==Key.Down&&box.IsFocused)list.Focus();};
        popup.Loaded+=(_,_)=>{box.Focus();Find();};popup.ShowDialog();
    }
}
