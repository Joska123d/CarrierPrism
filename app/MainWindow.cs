using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Threading;

namespace CarrierPrism;

public sealed partial class MainWindow:Window
{
    readonly Bitmap brand;
    bool en,dark;
    int generation;
    int page;
    ProfileCursor guide=new();
    ProfileCursor? archive;
    bool onlyCatalogs;
    string terms="",models="",versions="",term="VoWiFi",model="iPhone18,1";
    string T(string ru,string us)=>en?us:ru;
    static IBrush ColorOf(string value)=>new SolidColorBrush(Color.Parse(value));
    IBrush CanvasColor=>ColorOf(dark?"#10141E":"#F3F5FA");
    IBrush Ink=>ColorOf(dark?"#F4F6FE":"#141C37");
    IBrush Muted=>ColorOf(dark?"#A9B6CF":"#51617E");
    IBrush Surface=>ColorOf(dark?"#1A2131":"#FFFFFF");
    IBrush Tint=>ColorOf(dark?"#263358":"#E9EFFF");
    IBrush Accent=>ColorOf(dark?"#ABC1FF":"#284AC2");
    IBrush Stroke=>ColorOf(dark?"#303C51":"#DFE5F0");
    IBrush Green=>ColorOf(dark?"#66E0C8":"#087463");
    public MainWindow():this(ReferenceStore.DefaultFolder){}
    internal MainWindow(string folder)
    {
        store=new ReferenceStore(folder);
        Opened+=(_,_)=>{if(File.Exists(store.StatePath))_=ReloadReference();};
        Title="CarrierPrism Cross  ·  8.14.1";
        Width=1140;Height=764;MinWidth=890;MinHeight=570;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        using var s=Library.Resource("Brand.png");
        brand=new Bitmap(s);
        Icon=new WindowIcon(brand);
        Closed+=(_,_)=>{brand.Dispose();closed=true;StopFeed();};
        FontSize=14;
        en=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName!="ru";
        dark=ActualThemeVariant==ThemeVariant.Dark;
        guide.Selection=Library.VisibleProfiles(Library.Book.Snapshots[0],"=Tele2_ru",false).FirstOrDefault();
        Build();
        KeyDown+=(_,e)=>{
            if(e.Key==Key.F1&&(e.KeyModifiers==KeyModifiers.None||e.KeyModifiers==KeyModifiers.Control))
            {Navigate(6,en,dark);e.Handled=true;return;}
            if(e.Key==Key.Escape&&page==6&&e.KeyModifiers==KeyModifiers.None)
            {Navigate(beforeHelp,en,dark);e.Handled=true;return;}
            if(e.Key==Key.Escape&&page==5&&e.KeyModifiers==KeyModifiers.None)
            {Navigate(1,en,dark);e.Handled=true;return;}
            if(e.Key==Key.F&&e.KeyModifiers==(OperatingSystem.IsMacOS()?KeyModifiers.Meta:KeyModifiers.Control)&&query is not null)
            {query.Focus();query.SelectAll();e.Handled=true;}
        };
    }

    TextBlock Text(string text,double size=14,IBrush? color=null,bool bold=false)=>new(){
        Text=text,FontSize=size,Foreground=color??Ink,FontWeight=bold?FontWeight.SemiBold:FontWeight.Normal,
        TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
    static StackPanel Stack(double gap,params Control[] items)
    {
        var row=new StackPanel{Spacing=gap};
        foreach(var item in items)row.Children.Add(item);
        return row;
    }
    static StackPanel Line(double gap,params Control[] items)
    {
        var row=Stack(gap,items);row.Orientation=Orientation.Horizontal;row.VerticalAlignment=VerticalAlignment.Center;
        return row;
    }
    static Grid Row(string def,params Control[] items)
    {
        var grid=new Grid{ColumnDefinitions=new ColumnDefinitions(def)};
        for(int i=0;i<items.Length;i++){Grid.SetColumn(items[i],i);grid.Children.Add(items[i]);}
        return grid;
    }
    static Grid Column(string def,params Control[] items)
    {
        var grid=new Grid{RowDefinitions=new RowDefinitions(def)};
        for(int i=0;i<items.Length;i++){Grid.SetRow(items[i],i);grid.Children.Add(items[i]);}
        return grid;
    }
    Border Box(Control child,double pad=18,IBrush? fill=null)=>new(){
        Child=child,Background=fill??Surface,BorderBrush=fill is null?Stroke:fill,BorderThickness=new(1),
        CornerRadius=new(15),Padding=new(pad)};
    Button ActionButton(string caption,Action action,bool active=false,string? description=null)
    {
        var b=new Button{Content=caption.Contains('_')?new TextBlock{Text=caption,TextWrapping=TextWrapping.Wrap}:caption,Foreground=active?Accent:Ink,Background=active?Tint:Brushes.Transparent,
            BorderBrush=active?Tint:Stroke,BorderThickness=new(1),CornerRadius=new(9),
            Padding=new(13,9),FontSize=14,FontWeight=active?FontWeight.SemiBold:FontWeight.Normal,
            VerticalAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,
            MinHeight=37};
        if(description!=null){ToolTip.SetTip(b,description);AutomationProperties.SetName(b,description);}
        b.Click+=(_,_)=>action();return b;
    }
    static ScrollViewer Scroll(Control child)=>new(){Content=new Border{Child=child,Padding=new(0,0,13,0)},HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    TextBox Search(string value,string label,Action<string> changed)
    {
        var field=new TextBox{Text=value,PlaceholderText=label,CornerRadius=new(9),BorderThickness=new(1),
            BorderBrush=Stroke,Background=CanvasColor,Foreground=Ink,Padding=new(12,9),MinHeight=40,MaxLength=80,PlaceholderForeground=Muted};
        AutomationProperties.SetName(field,label);
        int owner=generation;
        field.TextChanged+=(_,_)=>{if(owner==generation&&field.Text!=value){value=field.Text??"";changed(value);}};
        return field;
    }
    TextBox? query;
    internal void Navigate(int tab,bool english,bool night)
    {
        if(writingPack)return;
        if(tab!=page)ExitTransfer();
        if(tab==6&&page!=6)beforeHelp=page;
        if(page==3&&tab!=3&&opening)++revision;
        page=tab;en=english;dark=night;Build();
    }
    void Build()
    {
        ++generation;
        RequestedThemeVariant=dark?ThemeVariant.Dark:ThemeVariant.Light;
        Background=CanvasColor;Foreground=Ink;
        Resources["SystemAccentColor"]=Color.Parse(dark?"#9BB8FF":"#3554DE");
        query=null;
        string[] labels=en?["Profiles","Devices & OS","Glossary","Recovery"]:["Профили","Устройства и ОС","Словарь","Возврат"];
        var logo=Line(10,new Image{Source=brand,Width=36,Height=36},Stack(0,Text("CarrierPrism",18,Ink,true),Text("Cross    /    8.14.1",11,Muted)));
        var navigation=Line(6);
        for(int i=0;i<labels.Length;i++)
        {
            int target=i;
            var button=ActionButton(labels[i],()=>Navigate(target,en,dark),target==page||page==4&&target==0||page==5&&target==1);
            if(target!=page)button.BorderBrush=Brushes.Transparent;
            navigation.Children.Add(button);
        }
        navigation.Children.Add(ActionButton("FAQ",()=>Navigate(6,en,dark),page==6,
            T("Частые вопросы · F1","Frequently asked questions · F1")));
        navigation.HorizontalAlignment=HorizontalAlignment.Center;
        var tools=Line(6,ActionButton(en?"RU":"EN",()=>Navigate(page,!en,dark),false,en?"Русский":"English"),
            ActionButton(dark?T("Светлая","Light"):T("Тёмная","Dark"),()=>Navigate(page,en,!dark)));
        var header=Row("Auto,*,Auto",logo,navigation,tools);
        header.Margin=new(0,0,0,20);
        var body=page switch{0=>ProfilesPage(guide),1=>DevicePage(),2=>GlossaryPage(),3=>RecoveryPage(),5 when archive!=null=>ProfilesPage(archive),6=>HelpPage(),_=>ReferencePage()};
        var foot=Row("*,Auto",Text(T("●   Локальные данные     /     Только чтение","●   Offline data     /     Read only"),12,Green,true),
            Text(page is 3 or 4?T("Без доступа к устройству","No device access"):T("Поиск","Search")+"    "+(OperatingSystem.IsMacOS()?"⌘ F":"Ctrl + F"),12,Muted));
        foot.Margin=new(3,14,3,0);
        var shell=Column("Auto,*,Auto",header,body,foot);shell.Margin=new(20,18,20,14);Content=shell;
    }

    string ProfileTitle(ProfileRow p)=>p.Name+"   "+p.Version+(p.Bundled?T("  ·  Из комплекта","  ·  Bundled"):"");
    static string Id(ProfileRow p)=>p.Name+"\n"+p.Version+"\n"+p.Bundled;
    ListBox Choices(string caption)
    {
        var list=new ListBox{Background=Brushes.Transparent,BorderThickness=new(0),FontSize=14,Padding=new(0)};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        list.ItemTemplate=new FuncDataTemplate<string>((title,_)=>new TextBlock{Text=title,
            TextWrapping=TextWrapping.Wrap,Margin=new(0,1,7,1),FontSize=14});
        list.Styles.Add(new Style(x=>x.OfType<ListBoxItem>()){
            Setters={new Setter(TemplatedControl.CornerRadiusProperty,new CornerRadius(8)),
                new Setter(TemplatedControl.PaddingProperty,new Thickness(11,7)),
                new Setter(Layoutable.MinHeightProperty,37d)}});
        list.Styles.Add(new Style(x=>x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>()){
            Setters={new Setter(ContentPresenter.BackgroundProperty,Tint),new Setter(ContentPresenter.CornerRadiusProperty,new CornerRadius(8))}});
        list.Styles.Add(new Style(x=>x.OfType<ListBoxItem>().Class(":selected")){
            Setters={new Setter(ForegroundProperty,Accent),new Setter(FontWeightProperty,FontWeight.SemiBold)}});
        list.SizeChanged+=(_,_)=>Dispatcher.UIThread.Post(()=>{
            if(list.IsLoaded&&list.SelectedIndex>=0)list.ScrollIntoView(list.SelectedIndex);
        },DispatcherPriority.Loaded);
        AutomationProperties.SetName(list,caption);
        return list;
    }
    static void Fill(ListBox list,string[] titles,int preferred)
    {
        list.ItemsSource=titles;
        if(titles.Length==0)return;
        list.SelectedIndex=Math.Clamp(preferred,0,titles.Length-1);
        list.ScrollIntoView(list.SelectedIndex);
    }
    Control Browser(string title,string hint,string filter,Action<string> search,ListBox choices,TextBlock count,ContentControl detail)
    {
        query=Search(filter,hint,search);
        var top=Stack(14,Row("*,Auto",Text(title,20,Ink,true),count),query);top.Margin=new(4,4,4,10);
        var left=Box(Column("Auto,*",top,choices),12);left.Margin=new(0,0,14,0);
        return Row("304,*",left,Box(detail));
    }
    Control None()=>Stack(8,Text(T("Совпадений нет","No matches"),20,Ink,true),
        Text(T("Проверь написание или сократи запрос.","Check the spelling or shorten the query."),15,Muted));
    Control ProfilesPage(ProfileCursor state)
    {
        bool browsing=state.Editions!=null;
        Sample Current()=>state.Current(catalogs);
        var titles=state.Editions?.Select(x=>x.Title)??catalogs.Select(x=>x.Title);
        var chooser=new ComboBox{ItemsSource=titles.Select(s=>Library.ModelName(s,en)).ToArray(),SelectedIndex=state.Index,
            MinHeight=40,CornerRadius=new(9),HorizontalAlignment=HorizontalAlignment.Stretch,BorderBrush=Stroke,Background=Surface};
        AutomationProperties.SetName(chooser,T("Каталог примеров","Reference catalog"));
        var summary=Text("",13,Muted);var detail=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        var list=Choices(T("Профили","Profiles"));
        ProfileRow[] rows=[];bool filling=false;
        var sourceGroup=Line(4);
        sourceGroup.Margin=new(9,0,0,0);
        int visibleCount=0;
        void RenderSources()
        {
            var files=Current().Files;
            int extras=files.Count(p=>p.Bundled),regular=files.Length-extras;
            if(regular==0)state.Bundled=extras>0;
            if(extras==0)state.Bundled=false;
            visibleCount=state.Bundled?extras:regular;
            sourceGroup.Children.Clear();
            sourceGroup.IsVisible=extras>0&&regular>0;
            if(!sourceGroup.IsVisible)return;
            void Tab(bool bundled,string text,int count)
            {
                bool active=bundled==state.Bundled;
                var tab=ActionButton(text+"  "+count,()=>{
                    if(bundled==state.Bundled)return;
                    state.Bundled=bundled;state.ResetComparison();
                    RenderSources();Filter(true);
                },active,bundled?T("Комплект · дополнительные профили","Bundled · additional profiles"):
                                    T("Из прошивки · выбранная сборка","Firmware · selected build"));
                tab.Padding=new(9,7);tab.FontSize=13;
                sourceGroup.Children.Add(tab);
            }
            Tab(false,T("Прошивка","Firmware"),regular);
            Tab(true,T("Комплект","Bundled"),extras);
        }
        void Render()
        {
            if(filling)return;
            if(list.SelectedIndex<0||list.SelectedIndex>=rows.Length)
            {
                detail.Content=rows.Length==0?None():Text(T("Выбери профиль и версию слева.","Select a profile and version on the left."),16,Muted);
                return;
            }
            var next=rows[list.SelectedIndex];
            if(state.Selection!=next&&(state.ComparingBuild!=null||state.PickingVersion))state.ResetComparison();
            state.NeedsChoice=false;state.Selection=next;
            detail.Content=state.PickingVersion?RevisionPicker(state,next,Render):ProfileTable(state,next,Render);
        }
        void Filter(bool nextCatalog=false)
        {
            var sample=Current();
            rows=Library.VisibleProfiles(sample,state.Query,state.Bundled);
            summary.Text=rows.Length+" / "+visibleCount;
            filling=true;
            int previous=Array.FindIndex(rows,p=>state.Selection!=null&&Id(p)==Id(state.Selection));
            if(previous<0&&state.Selection!=null&&state.Selection.Bundled==state.Bundled&&rows.Count(p=>p.Name==state.Selection.Name)==1)
                previous=Array.FindIndex(rows,p=>p.Name==state.Selection.Name);
            if(nextCatalog)state.NeedsChoice=state.Selection!=null&&previous<0;
            if(state.NeedsChoice)
            {
                list.ItemsSource=rows.Select(ProfileTitle).ToArray();
                list.SelectedIndex=-1;
            }
            else Fill(list,rows.Select(ProfileTitle).ToArray(),previous);
            filling=false;Render();
        }
        chooser.SelectionChanged+=(_,_)=>{
            if(chooser.SelectedIndex<0||state.Index==chooser.SelectedIndex)return;
            state.Index=chooser.SelectedIndex;state.ResetComparison();state.Bundled=false;RenderSources();Filter(true);
        };
        list.SelectionChanged+=(_,_)=>Render();
        var body=Browser(T("Профили","Profiles"),T("Имя, регион или код сети","Name, region or network code"),state.Query,s=>{state.Query=s;state.NeedsChoice=false;Filter();},list,summary,detail);
        var transfer=browsing?ActionButton(T("‹  К выпускам","‹  Back to releases"),()=>Navigate(1,en,dark)):
            ActionButton(T("Справочник…","Reference…"),()=>Navigate(4,en,dark),false,T("Перенос справочника","Reference transfer"));
        transfer.Margin=new(10,0,0,0);
        var title=Row("*,Auto,Auto",chooser,sourceGroup,transfer);
        string Caption()=>browsing?T("Архив прошивок · ","Firmware archive · ")+
            state.Editions![state.Index].Device.Hardware+" · "+Current().Target.Product:
            SourceBadge()+(Current().Files.All(p=>p.Bundled)?T(" · только комплект"," · bundled only"):"");
        var sourceStatus=Text(Caption(),12,Muted);
        chooser.SelectionChanged+=(_,_)=>sourceStatus.Text=Caption();
        Control intro=sourceStatus;
        if(!browsing)
        {
            var browse=ActionButton(T("Все каталоги","All catalogs")+"  ·  "+Library.Archive.CatalogCount+"   ›",()=>
            {
                model=Current().Target.Product;versions=models="";onlyCatalogs=true;
                releaseAnchor=Current().Target.Build;
                Navigate(1,en,dark);
            },true);
            browse.MinHeight=25;browse.Padding=new(8,3);browse.FontSize=12;
            browse.Margin=new(0,0,9,0);
            intro=Row("Auto,*",browse,sourceStatus);
        }
        var info=Row("*,Auto",intro,
            Text(T("     Доступность услуг зависит от сети и SIM.","     Services depend on the network and SIM."),13,Muted));
        title.Margin=new(2,0,2,7);info.Margin=new(2,0,2,12);RenderSources();Filter();return Column("Auto,Auto,*",title,info,body);
    }
    Control ProfileTable(ProfileCursor state,ProfileRow p,Action render)
    {
        var pin=ActionButton(state.Baseline==null?T("Сравнить с…","Compare with…"):T("Завершить","End comparison"),
            ()=>{if(state.Baseline==null)state.Baseline=p;else state.ResetComparison();render();},true);
        var actions=Line(6);
        if(state.Baseline==null&&!p.Bundled&&p.Notes!=null&&Library.Archive.For(state.Current(catalogs).Target.Product).Length>1)
            actions.Children.Add(ActionButton(T("Версии","Versions"),()=>{state.PickingVersion=true;render();},false,
                T("Сравнить этот профиль в разных сборках","Compare this profile across builds")));
        actions.Children.Add(pin);
        var title=Row("*,Auto",Stack(4,Text(ProfileTitle(p),20,Ink,true),Text(Library.Region(p,en),14,Muted)),actions);
        var top=Stack(13,title);var fields=Library.Compare(p,state.Baseline,state.Differences);
        var table=Stack(0);
        if(state.Baseline is {} b)
        {
            var toggle=new CheckBox{Content=T("Только отличия","Differences only"),IsChecked=state.Differences,FontSize=13};
            toggle.IsCheckedChanged+=(_,_)=>{state.Differences=toggle.IsChecked==true;render();};
            top.Children.Add(Row("*,Auto",Text(state.ComparingBuild==null&&Id(b)==Id(p)?T("Выбери второй профиль слева","Choose another profile on the left"):
                T("Различий","Differences")+"   "+Library.Compare(p,b,true).Length+" / 31",14,Muted),toggle));
        }
        string Value(ProfileRow file,int index)=>file.Notes?[index].Title(en)??Library.Value(file.Values[index],en);
        Control Record(string label,string first,string? second,bool head=false,bool differs=false,int index=-1)
        {
            var controls=new List<Control>();
            foreach(string s in second==null?new[]{label,first}:new[]{label,first,second})
            {
                var cell=Text(s,head?13:14,head?Accent:controls.Count==0?Muted:Ink,head||differs&&controls.Count>0);
                cell.Margin=new(6,0);
                var file=controls.Count==1?(state.Baseline??p):p;
                if(!head&&controls.Count>0&&file.Notes?[index] is FieldNote origin)
                {
                    if(origin.Kind=="Omitted")cell.Foreground=Muted;
                    var detail=origin.Origin(en);
                    if(index==26&&state.Baseline?.Notes?[index] is {} oldCenter&&p.Notes?[index] is {} newCenter&&
                        Library.DifferentCenter(oldCenter,newCenter))
                        detail+=T(" · разные настройки центра MMS"," · different MMS center settings");
                    var source=Text(detail,12,origin.Indirect?Accent:Muted);
                    source.Margin=new(6,0);
                    controls.Add(Stack(2,cell,source));
                }
                else controls.Add(cell);
            }
            return new Border{Child=Row(second==null?"*,*":"1.16*,*,*",controls.ToArray()),
                Background=head||differs?Tint:Brushes.Transparent,Padding=new(4,10),CornerRadius=new(6),
                BorderBrush=Stroke,BorderThickness=new(0,0,0,1)};
        }
        string left=state.Baseline!=null?ProfileTitle(state.Baseline):T("Значение","Value");
        string? right=state.Baseline!=null?ProfileTitle(p):null;
        if(state.ComparingBuild!=null&&state.Baseline!=null)
        {
            var current=Library.Archive.Match(state.Current(catalogs).Target)!;
            var earlier=Library.Archive.For(current.Product).Single(x=>x.Build==state.ComparingBuild);
            left=earlier.Release.Describe(earlier.Device.SystemName)+"\n"+state.Baseline.Version;
            right=current.Release.Describe(current.Device.SystemName)+"\n"+p.Version;
        }
        var headRow=Record(T("Параметр","Parameter"),left,right,true);
        headRow.Margin=new(0,0,13,0);top.Children.Add(headRow);
        bool tablet=state.Current(catalogs).Target.Product.StartsWith("iPad",StringComparison.Ordinal);
        int[] main=[30,7,8,9,10,20,22,14,15];
        if(tablet)fields=main.Intersect(fields).Concat(fields.Except(main)).ToArray();
        bool secondary=false;
        if(state.Baseline is {} other&&other.Notes==null)
        {
            int missing=Enumerable.Range(0,31).Count(i=>p.Values[i]=="Нет данных"&&other.Values[i]=="Нет данных");
            if(missing>0)
            {
                var note=Text(T($"У обоих профилей пропущено полей — {missing}. Сравниваются записи в файлах.",
                    $"Both profiles omit {missing} fields. Only recorded values are compared."),13,Muted);
                note.Margin=new(6,7,0,9);table.Children.Add(note);
            }
        }
        foreach(var i in fields)
        {
            if(tablet&&!main.Contains(i)&&!secondary)
            {
                table.Children.Add(Box(Text(T("Другие поля пакета. Эти записи не подтверждают поддержку звонков и SMS на iPad.",
                    "Other package fields. These entries do not establish call or SMS support on iPad."),13,Muted,true),12,CanvasColor));
                secondary=true;
            }
            string label=Library.Book.Fields[i];
            var line=Record(ProfileGlossary.Label(label,en),Value(state.Baseline??p,i),
                state.Baseline==null?null:Value(p,i),false,state.Baseline!=null&&Library.Differs(state.Baseline,p,i),i);
            var hints=ProfileGlossary.ForField(label);
            if(hints.Length>0){var tip=Text(string.Join("\n",hints.Select(x=>x.Explanation(en))),13);tip.MaxWidth=410;ToolTip.SetTip(line,tip);}
            table.Children.Add(line);
        }
        if(fields.Length==0)table.Children.Add(Text(T("В записях нет различий.","No differences in the recorded fields."),15,Muted));
        return Column("Auto,*",top,Scroll(table));
    }
}
