using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

record Article(uint code,string name,string slug,int category,string summary)
{
    public string Hex => $"0x{code:X8}";
    public string Area => Library.Areas[category];
    public string Url => "https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/"+slug;
    public string Action => Library.Steps[category]+" Сверьте стек и четыре параметра в WinDbg с документацией для этой версии Windows.";
    public override string ToString() => Hex+"   "+name;
    public string Text()
    {
        Row r=new(); BugChecks.Describe(r,code,ulong.MaxValue);
        string extra = code switch {
            0x124=>"P1 = 0 обозначает машинное исключение, P1 = 4 указывает на PCI Express.",
            0x133=>"P1 = 0 означает задержку одной DPC или ISR, 1 — суммарное время.",
            0x9F=>"При P1 = 3 устройство задержало запрос питания.",
            0x1A=>"При P1 = 0x403 проверьте соответствие таблицы страниц и PFN.",
            0x119=>"Например, P1 = 2 означает сбой отправки команды драйвером.",
            _=>"Подтип и остальные поля уточняйте по документации для конкретного дампа."};
        return $"{this}   /   DEC {code}\n{summary}\n\nРаздел • {Area}. Это ориентир для поиска. Сам код не устанавливает неисправный компонент.\n\nВозможные причины\n{(r.S("Возможные причины")==NA?"Для этой записи нет подтверждённого перечня. Нужны данные дампа.":r.S("Возможные причины"))}\n\nПараметры Bug Check\n{BugChecks.Parameters(code)}\n{extra}\n\nДиагностика\n{Action}\n\nMicrosoft Learn   •   адаптация XPC   •   29.12.2026\n{Url}";
    }
}
static class Library
{
    internal static readonly string[] Areas=["Оперативная память","Процессор","Видеокарта","Накопители","Драйверы","Электропитание","Ядро Windows","Файловая система","Безопасность","Виртуализация","Прочие"];
    internal static readonly string[] Steps=["Сопоставьте дампы и результаты тестирования памяти. Проверьте драйверы, работавшие с указанной областью.","Сопоставьте события WHEA, температуру и версию прошивки.","Сравните события Display с историей драйвера и нагрузкой GPU.","Проверьте резервные копии, SMART и журнал диска.","Определите участвующий драйвер по стеку и сравните версии до и после сбоя.","Сопоставьте сбой со сном, пробуждением и событиями ACPI.","Проверьте контекст потока, недавние обновления и модули в стеке.","Сохраните важные файлы. Сверьте события тома и состояние носителя.","Проверьте системные журналы защиты и подписи модулей, сохраняя механизмы безопасности включёнными.","Проверьте журнал гипервизора, состояние виртуализации и прошивки.","Сопоставьте время сбоя с системным журналом и последними изменениями."];
    internal static readonly Article[] All=Read();
    internal static readonly Dictionary<uint,Article> ById=All.ToDictionary(a=>a.code);
    static Article[] Read()
    {
        using var s=typeof(Library).Assembly.GetManifestResourceStream("bugchecks.v1.json");
        return JsonSerializer.Deserialize<Article[]>(s);
    }
    internal static IEnumerable<Article> Search(string query)
    {
        var q=query.Trim();
        var hex=q.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?q[2..]:q;
        bool h=uint.TryParse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var id);
        bool d=uint.TryParse(q,out var dec);
        bool Exact(Article a)=>h&&id==a.code || d&&dec==a.code;
        return All.Where(a=>Exact(a)||($"{a} {a.code} {a.summary} {a.Area}").Contains(q,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(Exact);
    }
}
partial class Dashboard
{
    string bookSearch="";
    int bookArea;
    uint articleId=0x124;
    void OpenCode(string value)
    {
        articleId=Library.Search(value).FirstOrDefault()?.code??0;
        bookArea=0;bookSearch=value; Jump(19);
    }
    void Book()
    {
        var search=Input("HEX, DEC, название или симптом",96); search.Text=bookSearch;
        var filter=Choice(["Все категории","Избранное","Недавние",..Library.Areas],Math.Clamp(bookArea,0,13));
        var count=Label("",13,muted);
        var list=new ListBox{Height=410,Background=B(bg),Foreground=B("#C6CBDF"),BorderThickness=new(0),FontSize=13};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Auto);
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        var details=new StackPanel();
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(0.39,GridUnitType.Star)});
        grid.ColumnDefinitions.Add(new(){Width=new GridLength(0.61,GridUnitType.Star)});
        grid.Children.Add(Card(Label("Поиск по HEX, DEC или названию",14),search,filter,count,list));
        var right=Card(details);Grid.SetColumn(right,1);grid.Children.Add(right);body.Children.Add(grid);
        void Render()
        {
            details.Children.Clear();
            if(list.SelectedItem is not Article a){details.Children.Add(Label("Нет совпадений. Измените запрос или категорию."));return;}
            articleId=a.code;
            if(list.IsLoaded)prefs.Recent=[a.code,..(prefs.Recent??[]).Where(x=>x!=a.code).Take(14)];
            prefs.Stars??=[];
            bool star=prefs.Stars.Contains(a.code);
            var text=a.Text();
            details.Children.Add(Label(a.Hex+"   /   "+a.code,20,"#B9AEFF",true));
            details.Children.Add(Label(a.name,18,"#F1F2F7",true));
            details.Children.Add(Line(Btn(star?"★ Убрать":"☆ В избранное",()=>{if(star)prefs.Stars.Remove(a.code);else prefs.Stars.Add(a.code);SaveOptions();Refresh();}),
                Btn("Копировать",()=>CopyText(text)),Btn("Копировать действия",()=>CopyText(a.Action)),Btn("Microsoft Learn ↗",()=>Open(a.Url))));
            details.Children.Add(Label(text[(text.IndexOf('\n')+1)..text.LastIndexOf('\n')],14));
            details.Children.Add(Line(Btn("Лицензия CC BY 4.0 ↗",()=>Open("https://creativecommons.org/licenses/by/4.0/"))));
            var related=Line();
            foreach(var x in Library.All.Where(x=>x.category==a.category&&x.code!=a.code).OrderBy(x=>Math.Abs((long)x.code-a.code)).Take(3))
                related.Children.Add(Btn(x.Hex,()=>OpenCode(x.Hex)));
            details.Children.Add(Label("В той же категории",13,muted)); details.Children.Add(related);
        }
        void Refresh()
        {
            bookArea=filter.SelectedIndex; bookSearch=search.Text;
            var rows=Library.Search(bookSearch).Where(x=>bookArea switch{0=>true,1=>prefs.Stars?.Contains(x.code)==true,2=>prefs.Recent?.Contains(x.code)==true,_=>x.category==bookArea-3});
            if(bookArea==2)rows=rows.OrderBy(x=>prefs.Recent.IndexOf(x.code));
            var data=rows.ToList();list.ItemsSource=data;
            count.Text=$"Найдено {data.Count} из {Library.All.Length}";
            list.SelectedItem=data.Find(a=>a.code==articleId)??data.FirstOrDefault();
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);Render();
        }
        list.SelectionChanged+=(_,_)=>Render();search.TextChanged+=(_,_)=>Refresh();filter.SelectionChanged+=(_,_)=>Refresh();Refresh();
    }
}
