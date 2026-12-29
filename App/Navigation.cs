using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Data;

record Section(string Name,string Icon,int[] Routes,string[] Tabs);
sealed class NavigationModel
{
    internal static readonly Section[] Groups=[
        new("Обзор","\uE80F",[0],["Обзор"]),
        new("Оборудование","\uE950",[1,20,21,13,22,11,23],["Сводка","Процессор","Видеокарта","Оперативная память","Материнская плата","Накопители","Мониторы"]),
        new("Мониторинг","\uE9D9",[2],["Общий","CPU","GPU","RAM","Накопители","Вентиляторы","Все датчики"]),
        new("Система","\uE770",[9,15,5,6],["Windows","Приложения","Драйверы","Сеть"]),
        new("Диагностика","\uE9F9",[3,24,14],["Запуск проверки","Результаты","Рекомендации"]),
        new("Ошибки и BSOD","\uE7BA",[25,10,4,26,16],["Сводка","Синие экраны","Системные ошибки","Сбои приложений","Хронология"]),
        new("Справочник","\uE82D",[19],["Справочник BSOD"]),
        new("История и отчёты","\uE8B7",[17,7,18],["Конфигурации","Сохранённые отчёты","Сравнение"]),
        new("Настройки","\uE713",[8,27,28,29,30,31,12,32],["Общие","Внешний вид","Мониторинг","Диагностика","Отчёты","Обновления","Дополнительно","О программе"])];
    internal int Group {get;private set;}
    readonly int[] tabs=new int[Groups.Length];
    public int Tab=>tabs[Group];
    public int MonitorTab {get=>tabs[2];set=>tabs[2]=value;}
    public int Route(int i)=>Groups[i].Routes[i==2?0:tabs[i]];
    public void Visit(int page)
    {
        Group=Array.FindIndex(Groups,x=>x.Routes.Contains(page));
        if(Group!=2)tabs[Group]=Array.IndexOf(Groups[Group].Routes,page);
    }
}
partial class Dashboard
{
    readonly NavigationModel nav=new();
    StackPanel fullFooter, slimFooter;
    Button modeToggle;
    TextBlock logo, subtitle;
    readonly TextBlock watchStatus=Label("",12,muted);
    static void CopyText(string text){try{Clipboard.SetText(text);}catch{MessageBox.Show("Буфер обмена занят.");}}
    void CollapseMenu(){prefs.Compact=!prefs.Compact;SaveOptions();ShowPage(page);}
    void Shell(int index)
    {
        nav.Visit(index);
        bool small=prefs.Compact;
        sidebar.Width=small?80:243;
        sidebar.Padding=new(small?9:15,12,9,10);
        fullFooter.Visibility=logo.Visibility=subtitle.Visibility=small?Visibility.Collapsed:Visibility.Visible;
        slimFooter.Visibility=small?Visibility.Visible:Visibility.Collapsed;
        modeToggle.Content="Простой режим";
        foreach(var (i,s) in NavigationModel.Groups.Index())
        {
            if(!small && i is 0 or 4 or 8)
            {
                var h=Label(i==0?"КОМПЬЮТЕР":i==4?"ДИАГНОСТИКА":"УПРАВЛЕНИЕ",11,muted,true);
                h.Margin=new(10,8,0,3);menu.Children.Add(h);
            }
            var b=Btn("",()=>ShowPage(nav.Route(i)));
            var glyph=Label(s.Icon,17,i==nav.Group?"#C9BBFF":muted);glyph.FontFamily=new("Segoe MDL2 Assets");
            glyph.Margin=new(1,2,small?0:12,2);
            b.Content=small?glyph:Line(glyph,Label(s.Name,14,i==nav.Group?"#F4F2FF":"#C5C9DB",i==nav.Group));
            b.HorizontalContentAlignment=small?HorizontalAlignment.Center:HorizontalAlignment.Left;
            b.Padding=new(10,prefs.Dense?2:5,5,prefs.Dense?2:5);b.Margin=new(0,1,4,2);
            b.Background=i==nav.Group?B("#332955"):Brushes.Transparent;
            b.ToolTip=s.Name;System.Windows.Automation.AutomationProperties.SetName(b,s.Name);menu.Children.Add(b);
        }
        var group=NavigationModel.Groups[nav.Group];
        var header=new DockPanel{Margin=new(0,3,8,16)};
        var search=Btn("Поиск    Ctrl+K",Search);DockPanel.SetDock(search,Dock.Right);header.Children.Add(search);
        header.Children.Add(Label(group.Name,28,"#F1F2F7",true));body.Children.Add(header);
        if(archive!=null)body.Children.Add(Card(Line(Label($"{archive.Kind}   •   {report.Time:g}   •   XPC {archive.Version}",15,amber,true),Btn("Вернуться к текущему ПК",ExitArchive))));
        if(group.Tabs.Length<2)return;
        var tabs=Line();
        foreach(var (j,name) in group.Tabs.Index())
        {
            var b=Btn(name,()=>{if(nav.Group==2){nav.MonitorTab=j;focus=null;ShowPage(2);}else ShowPage(group.Routes[j]);});
            b.Padding=new(12,9,12,9); b.FontSize=14;
            b.Background=j==nav.Tab?B("#40346F"):B("#1B1D2A");
            b.Foreground=B(j==nav.Tab?"#F3F0FF":"#B4B9D0");
            if(j==nav.Tab){b.BorderThickness=new(0,0,0,2);b.BorderBrush=B("#A68BFF");}
            tabs.Children.Add(b);
        }
        tabs.Margin=new(0,0,0,10);body.Children.Add(tabs);
    }
    void Settings(int i)
    {
        void Add(params UIElement[] elements)=>body.Children.Add(Card(elements));
        if(i==8)
        {
            var home=Choice(NavigationModel.Groups.Select(x=>x.Name).ToArray(),Math.Clamp(prefs.Home,0,8));
            home.SelectionChanged+=(_,_)=>{prefs.Home=home.SelectedIndex;SaveOptions();};
            Add(Label("Стартовый раздел экспертного режима",18),Line(home));
            Add(Label("Права приложения",18),Analysis.Admin?Label("Запущено от имени администратора",15,green):Line(Btn("Перезапустить от имени администратора",Restart)));
        }
        if(i==27)
        {
            var scale=Choice(["90 %","100 %","110 %","125 %","150 %"],Math.Clamp(prefs.Scale,0,4));
            var density=Tick("Компактные отступы",prefs.Dense);
            void Apply(){SaveOptions();ResizeRoot();ShowPage(page);}
            scale.SelectionChanged+=(_,_)=>{prefs.Scale=scale.SelectedIndex;Apply();};
            density.Click+=(_,_)=>{prefs.Dense=density.IsChecked==true;Apply();};
            Add(Label("Масштаб интерфейса",18),Line(scale,Btn(prefs.Compact?"Развернуть меню":"Свернуть меню",CollapseMenu)),density,
                Line(Btn("Сбросить настройки интерфейса",()=>{
                    prefs.Dense=prefs.Compact=false;prefs.Scale=prefs.ChartSize=1;prefs.Home=0;
                    layout=Sensors.Keys.ToList();hidden.Clear();SaveCharts();Apply();
                })));
        }
        if(i==28){body.Children.Add(DriverCard());Add(Label("Графики",18),Line(Btn("Настроить графики",()=>ShowPage(2))));}
        if(i==29)Add(Label("Состав следующей диагностики",18),startup,processNames,Line(Btn("Параметры проверки",()=>ShowPage(3))));
        if(i==30)Add(Label("Форматы при сохранении",19),Line(html,json,zip),Label("Локальные копии HTML, JSON и ZIP сохраняются автоматически. Проверьте содержимое перед отправкой.",14,muted),Line(Btn("Открыть архив",()=>ShowPage(7))));
        if(i==31)body.Children.Add(UpdateCard());
        if(i==12)DebugPage();
        if(i==32)Add(Label("XPC Diagnostic   •   "+Core.Version,21,"#B9AEFF",true),Label("Автор и разработчик   •   "+Core.Author),Label(Core.Copyright,14,muted),
            Line(Btn("GitHub   ↗",()=>Open("https://github.com/"+Release.Repo)),Btn("Лицензии компонентов",Licenses)));
    }
    void ResizeRoot()
    {
        if(Content is not Viewbox {Child:DockPanel root})return;
        var scale=new[]{.9,1,1.1,1.25,1.5}[Math.Clamp(prefs.Scale,0,4)];
        double w=Math.Max(840,(ActualWidth-18)/scale);
        root.Width=w;root.Height=Math.Max(540,(ActualHeight-42)*w/Math.Max(1,ActualWidth-18));
        scroll.Padding=prefs.Dense?new(14,8,4,8):new(24,18,10,16);
    }
}
