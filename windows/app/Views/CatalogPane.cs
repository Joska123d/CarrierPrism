using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Diagnostics;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// One native, recycled list for the lifetime of each workspace. A snapshot of the top
// item is only needed when the filter actually changes the set of visible identities.
internal sealed class CatalogPane : Border
{
    readonly bool downloads;
    public CatalogModel Model {get;}
    public ListBox List {get;}
    public TextBox QueryBox {get;}
    public ProfileRow? Selected=>List.SelectedItem as ProfileRow;
    public ScrollViewer? Viewport=>Descendant<ScrollViewer>(List);
    public event Action<ProfileRow?>? Selection;
    public event Action<ProfileRow>? Details,Download,Favorite;
    public event Action? RemoveRequested;
    public event Action? PickChanged;
    public event Action? EmptyClick;
    readonly TextBlock counter=Text("",12.5,"Muted");
    readonly TextBlock heading=Natural("Каталог",18,"Ink",true);
    readonly StackPanel identity=Line();
    readonly TextBlock emptyTitle=Text("",16,"Secondary",true,true);
    readonly TextBlock emptyHint=Body("");
    readonly Border search;
    readonly StackPanel filters;
    readonly Grid noMatch;
    readonly CheckBox markAll;
    readonly ActionButton more, reset;
    readonly Dictionary<ProfileFilter,ActionButton> tabs=[];
    readonly Dictionary<OrderByProfile,ActionButton> headings=[];
    readonly DispatcherTimer debounce;
    readonly Grid head,top,bar;
    bool compactHeader;
    readonly StackPanel emptyPanel;
    bool changing;
    int epoch;
    string emptyAction="Выбрать прошивку";
    string guide="Подключите устройство или выберите модель в разделе «Загрузки».";
    string title="Каталог ещё не загружен";
    Popup? filterMenu;
    internal bool FilterMenuOpen=>filterMenu?.IsOpen==true;
#if QA
    internal Popup? LabMenu=>filterMenu;
    internal ActionButton LabFilter=>more;
    internal string LabCounter=>counter.Text;
    internal string LabEmptyText=>emptyTitle.Text+" "+emptyHint.Text;
    internal ActionButton LabEmpty=>reset;
    internal CheckBox LabAll=>markAll;
    internal ActionButton LabHead(OrderByProfile x)=>headings[x];
    internal ActionButton LabTab(ProfileFilter x)=>tabs[x];
#endif
    static readonly (ProfileFilter filter,string name)[] choices=[
      (ProfileFilter.All,"Все"),(ProfileFilter.Suggested,"Рекомендуемые"),(ProfileFilter.Saved,"На компьютере"),
      (ProfileFilter.Starred,"Избранное"),(ProfileFilter.Global,"Международные"),
      (ProfileFilter.Marked,"Отмеченные"),(ProfileFilter.Pending,"Не скачаны"),(ProfileFilter.Included,"Комплект"),(ProfileFilter.Problems,"Ошибки"),(ProfileFilter.Cached,"Скачанные"),(ProfileFilter.Remote,"Осталось")];

    bool offline;
    internal void SetOffline(bool value)
    {
        if(offline==value)return;
        CloseFilters();
        offline=value;
        Model.SetOffline(value);
        if(offline&&Model.Filter==ProfileFilter.Marked)Filter(ProfileFilter.All);
        bands=-1;ArrangeColumns();Touch();
    }
    public CatalogPane(HashSet<string> favorites,bool files=false,bool offline=false)
    {
        this.offline=offline;
        downloads=files;
        Model=new CatalogModel(favorites,!files,offline);
        this.Paint(BackgroundProperty,"Surface").Paint(BorderBrushProperty,"Stroke");
        CornerRadius=new CornerRadius(16);BorderThickness=new Thickness(1);
        var layout=Rows(0,0,0,-1);
        Child=layout;
        top=layout.Put(Cols(0,-1,0,0).Pad(20,15,16,0));
        top.Put(identity);
        identity.Put(heading);
        identity.Put(counter);
        debounce=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(85)};
        debounce.Tick+=(_,_)=>{debounce.Stop();Filter(Model.Filter);};
        search=top.Put(Search("Профиль или регион",out var box,_=>{debounce.Stop();debounce.Start();}),2);
        QueryBox=box;
        void SearchHint()=>box.Hint(Locale.Choose(
            "Название, страна и версия в любом порядке, например MTN Кипр 73. Точное имя — =MTN_cy, страна — @CY.\nКод сети, например 250-20, ищет по справочнику России и Беларуси. Виртуального оператора ищите по названию. Свой пакет есть не у каждой сети.\nК результатам — стрелка вниз или Enter.",
            "Enter a name, country and version in any order, such as MTN Cyprus 73. Use =MTN_cy for an exact name or @CY for a country.\nNetwork codes such as 250-20 use the directory for Russia and Belarus. Search for virtual carriers by name. Not every network has a dedicated profile.\nPress Down or Enter for results."));
        SearchHint();
        box.Loaded+=(_,_)=>{Locale.Changed+=SearchHint;SearchHint();};
        box.Unloaded+=(_,_)=>Locale.Changed-=SearchHint;
        box.PreviewKeyDown+=EnterResults;
        bar=layout.Put(Cols(-1,0).Pad(13,10,14,7),0,1);
        filters=Line();
        var segments=bar.Put(Card(filters,3,"Page",12,null));
        segments.HorizontalAlignment=HorizontalAlignment.Left;
        segments.VerticalAlignment=VerticalAlignment.Center;
        foreach(var type in new[]{ProfileFilter.All,files?ProfileFilter.Pending:ProfileFilter.Suggested,ProfileFilter.Saved,ProfileFilter.Starred})
        {
            string label=choices.First(x=>x.filter==type).name;
            var tab=Btn(label,()=>Filter(type),style:"FilterButton").Pad(0,0,type==ProfileFilter.Starred?0:2);
            tab.Padding=new Thickness(10,5,10,5);
            filters.Put(tab);tabs[type]=tab;
        }
        more=bar.Put(Btn("Фильтры",SelectFilter,"filter","QuietButton",16),1);
        more.FontSize=13;
        more.IsVisibleChanged+=(_,_)=>{if(!more.IsVisible)CloseFilters();};
        more.IsEnabledChanged+=(_,_)=>{if(!more.IsEnabled)CloseFilters();};
        Unloaded+=(_,_)=>CloseFilters();
        head=layout.Put(Cols(0,-1.15,0,0,0,0).Pad(8,0,17),0,2);
        head.Height=35;
        head.ColumnDefinitions[0].SetResourceReference(ColumnDefinition.WidthProperty,"MarkColumn");
        head.ColumnDefinitions[2].SetResourceReference(ColumnDefinition.WidthProperty,"RegionColumn");
        head.ColumnDefinitions[3].SetResourceReference(ColumnDefinition.WidthProperty,"VersionColumn");
        head.ColumnDefinitions[4].SetResourceReference(ColumnDefinition.WidthProperty,"FavoriteColumn");
        head.ColumnDefinitions[5].SetResourceReference(ColumnDefinition.WidthProperty,"FetchColumn");
        markAll=head.Put(new CheckBox{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}.Pad(4)
                    .Hint("Отметить видимые пакеты для загрузки").NameAs("Выбрать видимые пакеты").Show(files));
        markAll.Click+=(_,_)=>{
            if(changing||CommitPendingSearch())return;
            Model.MarkAll(markAll.IsChecked==true);
            UpdateMarks(true);
        };
        void Heading(int col,string label,OrderByProfile order,int left=0)
        {
            var b=Btn(label,()=>Sort(order),style:"QuietButton");b.Tag=label;
            b.FontSize=12.5;b.Ink("Muted");b.FontWeight=FontWeights.SemiBold;
            b.HorizontalContentAlignment=col==5?HorizontalAlignment.Center:HorizontalAlignment.Left;
            b.Padding=new Thickness(left,3,0,3);
            b.MinWidth=0;b.ClipToBounds=true;
            headings[order]=head.Put(b,col);
        }
        Heading(1,"Профиль",OrderByProfile.Name,10);
        Heading(2,"Регион",OrderByProfile.Region,2);
        Heading(3,"Версия",OrderByProfile.Version,4);
        Heading(5,"Статус",OrderByProfile.Status);
        layout.Put(Divider().Pad(15,0,15),0,2).VerticalAlignment=VerticalAlignment.Bottom;
        List=layout.Put(new ListBox
        {
            Style=Style("FlatList"),ItemContainerStyle=Style("CatalogItem"),ItemsSource=Model.View,
            ItemTemplate=(DataTemplate)Application.Current.FindResource("ProfileTemplate"),
            SelectionMode=SelectionMode.Single,Margin=new Thickness(0,3,1,7)
        }.NameAs(files?"Профили для загрузки":"Каталог профилей"),0,3);
        // A collapsed page can be Loaded before its ItemsPresenter has built a viewer.
        // Reattach once its visual tree exists, including after a template or DPI change.
        void InstallWheel()
        {
            if(!List.IsVisible)return;
            List.ApplyTemplate();
            if(Viewport is {} v)SmoothScroll.Install(v);
        }
        List.Loaded+=(_,_)=>InstallWheel();
        List.IsVisibleChanged+=(_,_)=>InstallWheel();
        List.SizeChanged+=(_,_)=>InstallWheel();
        List.SelectionChanged+=(_,_)=>{if(!changing)Selection?.Invoke(Selected);};
        // Filter changes can recycle the pressed row before WPF sends Click.
        // Settle pending input before a checkbox changes its two-way binding.
        List.PreviewMouseDown+=(_,e)=>{
            if(e.ChangedButton==MouseButton.Left&&QueryBox.Text!=Model.Search&&
               Parent<ListBoxItem>(e.OriginalSource as DependencyObject)!=null&&CommitPendingSearch())
                e.Handled=true;
        };
        List.MouseDoubleClick+=(_,e)=>{
            if(Parent<ButtonBase>(e.OriginalSource as DependencyObject)==null &&
              Parent<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is ProfileRow row)
            {e.Handled=true;if(RowAvailable(row))Details?.Invoke(row);}
        };
        List.PreviewKeyDown+=(_,e)=>{
            if((e.Key is Key.Enter or Key.Space or Key.Delete)&&CommitPendingSearch())
            {e.Handled=true;return;}
            if(Selected is not {} row || Parent<ButtonBase>(e.OriginalSource as DependencyObject)!=null)return;
            if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None){e.Handled=true;if(!e.IsRepeat)Details?.Invoke(row);}
            if(files&&e.Key==Key.Delete&&Keyboard.Modifiers==ModifierKeys.None&&!e.IsRepeat&&row.CanRemove)
            {e.Handled=true;RemoveRequested?.Invoke();}
            if(files&&e.Key==Key.Space&&!e.IsRepeat)
            {
                if(SelectingCached&&row.CanRemove)row.RemoveMarked=!row.RemoveMarked;
                else if(row.CanMark)row.Marked=!row.Marked;
                else return;
                e.Handled=true;UpdateMarks(true);
            }
        };
        List.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler((_,e)=>{
            if(e.OriginalSource is not ButtonBase{DataContext:ProfileRow row} button)return;
            if((button.Tag is "get" or "star")&&!RowAvailable(row)){e.Handled=true;return;}
            switch(button.Tag as string)
            {
                case "star":e.Handled=true;Favorite?.Invoke(row);break;
                case "get":
                    e.Handled=true;List.SelectedItem=row;
                    if(row.CanFetch)Download?.Invoke(row);else Details?.Invoke(row);
                    break;
                case "marked":e.Handled=true;UpdateMarks(true);break;
            }
        }));
        noMatch=layout.Put(new Grid(),0,3);
        emptyPanel=noMatch.Put(Stack().Center());emptyPanel.MaxWidth=350;emptyPanel.Margin=new Thickness(18,6,18,6);
        emptyPanel.Put(Box("search","Muted","Field",46,22).Center().Pad(0,0,0,10));
        emptyPanel.Put(emptyTitle.Center());emptyTitle.TextAlignment=TextAlignment.Center;
        emptyPanel.Put(emptyHint.Center().Pad(0,5));emptyHint.TextAlignment=TextAlignment.Center;
        reset=emptyPanel.Put(Btn("Очистить фильтры",()=>{if(Model.Total==0)EmptyClick?.Invoke();else if(Model.Dynamic==0&&!Model.InKit){QueryBox.Clear();Filter(ProfileFilter.Included);}else Reset();},style:"SecondaryButton").Center().Pad(0,14));
        noMatch.SizeChanged+=(_,_)=>{emptyPanel.Children[0].Show(noMatch.ActualHeight>=200);emptyHint.Show(noMatch.ActualHeight>=125);};
        SizeChanged+=(_,_)=>ArrangeColumns();
        ArrangeColumns();Touch();
    }
    void CloseFilters(bool focus=false)
    {
        if(filterMenu is not {} active)return;
        filterMenu=null;
        active.IsOpen=false;
        PaintFilters();
        if(focus&&more.IsVisible&&more.IsEnabled)more.Focus();
    }
    private void SelectFilter()
    {
        if(FilterMenuOpen){CloseFilters(true);return;}
        if(Window.GetWindow(more) is not {} owner||!more.IsVisible)return;
        // StaysOpen=false dismisses on mouse-down *before* the anchor's Click,
        // which immediately reopens the menu. Treat the anchor and its flyout
        // as a single surface and let the normal Click event toggle it.
        var menu=new Popup{PlacementTarget=more,Placement=PlacementMode.Bottom,HorizontalOffset=-95,VerticalOffset=5,
            AllowsTransparency=true,StaysOpen=true,PopupAnimation=Palette.Animate?PopupAnimation.Fade:PopupAnimation.None};
        ActionButton? picker=null;
        var stack=Stack();
        var scroll=Scroll(stack);scroll.MaxHeight=Math.Max(220,Math.Min(420,SystemParameters.WorkArea.Height-95));
        var box=Card(scroll,6,"Raised",12,"Frame");box.Width=233;box.Margin=new Thickness(9);
        box.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=15,Opacity=.14,ShadowDepth=3,Color=Palette.Color("Shadow")};
        menu.Child=box;
        foreach(var item in choices)
        {
            if(downloads?item.filter==ProfileFilter.Suggested:item.filter==ProfileFilter.Marked)continue;
            if((offline||Model.Total==0)&&item.filter==ProfileFilter.Marked)continue;
            if(item.filter==ProfileFilter.Included&&Model.Portable==0)continue;
            var button=stack.Put(Btn(item.name,()=>{
                if(filterMenu!=menu)return;
                CloseFilters(true);Filter(item.filter);
            },style:"QuietButton"));
            var parts=Cols(-1,0);parts.Put(Text(item.name,13.5,"Secondary"));
            if(Model.Filter==item.filter)
            {
                parts.Put(Glyph("check",16,"Accent"),1);picker=button;
                button.Paint(Control.BackgroundProperty,"Tint");
            }
            button.Content=parts;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Padding=new Thickness(12,9,12,9);
        }
        KeyboardNavigation.SetTabNavigation(stack,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(stack,KeyboardNavigationMode.Cycle);
        void Dismiss(object? sender,EventArgs e){if(filterMenu==menu)CloseFilters();}
        void Outside(object sender,RoutedEventArgs e)
        {
            if(e.OriginalSource is DependencyObject source&&
               (Parent<ActionButton>(source)==more||Parent<ScrollViewer>(source)==scroll))return;
            Dismiss(sender,e);
        }
        void Escape(object sender,KeyEventArgs e)
        {
            if(filterMenu!=menu||e.Key!=Key.Escape)return;
            e.Handled=true;CloseFilters(true);
        }
        menu.PreviewKeyDown+=Escape;
        menu.Closed+=(_,_)=>{
            owner.PreviewMouseDown-=Outside;
            owner.PreviewMouseWheel-=Outside;
            owner.PreviewGotKeyboardFocus-=Outside;
            owner.PreviewKeyDown-=Escape;
            owner.Deactivated-=Dismiss;
            owner.LocationChanged-=Dismiss;
            owner.SizeChanged-=Dismiss;
            if(filterMenu==menu){filterMenu=null;PaintFilters();}
        };
        menu.Opened+=(_,_)=>{if(filterMenu==menu)picker?.Focus();};
        owner.PreviewMouseDown+=Outside;
        owner.PreviewMouseWheel+=Outside;
        owner.PreviewGotKeyboardFocus+=Outside;
        owner.PreviewKeyDown+=Escape;
        owner.Deactivated+=Dismiss;
        owner.LocationChanged+=Dismiss;
        owner.SizeChanged+=Dismiss;
        filterMenu=menu;
        menu.IsOpen=true;
        PaintFilters();
    }
    // Changing a resource on the panel invalidates the resource expressions
    // of every realized row. Update the action buttons through a property instead.
    public static readonly DependencyProperty CloudAvailableProperty=
        DependencyProperty.Register(nameof(CloudAvailable),typeof(bool),typeof(CatalogPane),new PropertyMetadata(false));
    public static readonly DependencyProperty SelectingCachedProperty=
        DependencyProperty.Register(nameof(SelectingCached),typeof(bool),typeof(CatalogPane),new PropertyMetadata(false));
    public bool SelectingCached=>(bool)GetValue(SelectingCachedProperty);
    public bool CloudAvailable
    {
        get=>(bool)GetValue(CloudAvailableProperty);
        set{if(value!=CloudAvailable)SetValue(CloudAvailableProperty,value);}
    }
    bool controlsHidden;
    internal void OnlyMessage(bool value)
    {
        if(controlsHidden==value)return;
        controlsHidden=value;
        top.Show(!value);bar.Show(!value&&!compactHeader);head.Show(!value);
    }
    public void CompactHeight(bool compact)
    {
        if(compactHeader==compact)return;
        compactHeader=compact;
        if(compact)
        {
            bar.Children.Remove(more);top.Put(more,3);
            more.Margin=new Thickness(9,0,0,0);
        }
        else
        {
            top.Children.Remove(more);bar.Put(more,1);
            more.Margin=Zero;
        }
        top.Margin=compact?new Thickness(17,9,12,3):new Thickness(20,15,16,0);
        bar.Show(!compact&&!controlsHidden);head.Height=compact?30:35;
        bands=-1;ArrangeColumns();
    }
    int bands=-1;
    bool showingKit;
    private void ArrangeColumns()
    {
        double w=ActualWidth>0?ActualWidth:720;
        int band=w>=960?7:w>=805?6:w>=710?5:w>=645?4:w>=560?3:w>=458?2:w>=350?1:0;
        if(bands==band&&showingKit==Model.InKit)return;
        bands=band;
        showingKit=Model.InKit;
        void Length(string key,double size)=>Resources[key]=Size(size);
        void Visible(string key,bool enabled)=>Resources[key]=enabled?Visibility.Visible:Visibility.Collapsed;
        bool showMarks=downloads&&!showingKit&&(!offline||SelectingCached);
        Resources["MarkColumn"]=new GridLength(showMarks?34:0);
        Visible("MarkVisibility",showMarks&&!offline);
        if(downloads)markAll.Show(showMarks);
        Resources["RegionColumn"]=band<1?new GridLength(0):Size(band>=6?-1.03:-.93);
        Resources["InternationalCaption"]=band<=1?"Несколько стран":"Международный";
        Resources["VersionColumn"]=new GridLength(band>=3?(band>=5?84:72):0);
        Visible("InlineVersion",band<3);
        Visible("VersionVisibility",band>=3);Visible("RegionVisibility",band>=1);
        Resources["FavoriteColumn"]=new GridLength(band>=3?36:0);
        Visible("StarVisibility",band>=3);
        bool showText=band>=(downloads?6:5);
        Length("FetchColumn",showText?133:44);
        Visible("StatusText",showText);Visible("BadgeVisibility",band>=4);
        headings[OrderByProfile.Status].Content=showText?"Статус":Glyph("cloud",17,"Muted");
        headings[OrderByProfile.Version].Show(band>=3);
        headings[OrderByProfile.Region].Show(band>=1);
        search.Width=band>=6?310:band>=4?269:band>=2?222:band==1?196:156;
        bool stretch=compactHeader&&band<3;
        // A compact window hides the filter tabs. Use two lines in the same
        // space so the scope and the result count stay visible without hover.
        bool stack=band==1||stretch&&band==2;
        identity.Orientation=stack?Orientation.Vertical:Orientation.Horizontal;
        identity.Width=stack?110:double.NaN;
        heading.FontSize=stack?12.5:18;
        counter.Margin=stack?Zero:new Thickness(10,2,0,0);
        heading.Show(band>=1);
        counter.Show(band>=1);
        top.ColumnDefinitions[1].Width=stretch?Auto:Star;
        top.ColumnDefinitions[2].Width=stretch?Star:Auto;
        if(stretch)search.Width=double.NaN;
        search.Margin=stretch?new Thickness(13,0,0,0):Zero;
        tabs[ProfileFilter.Starred].Show(band>=4);
        tabs[ProfileFilter.Saved].Show(band>=3);
        tabs[downloads?ProfileFilter.Pending:ProfileFilter.Suggested].Show(band>=1);
        PaintFilters();
        PaintSort();
    }
    void PaintFilters()
    {
        bool basic=tabs.TryGetValue(Model.Filter,out var tab);
        tabs[ProfileFilter.Starred].Show(bands>=4 && (basic||bands>=6));
        foreach(var pair in tabs)OnOff(pair.Value,pair.Key==Model.Filter,"Raised");
        bool extra=compactHeader?Model.Filter!=ProfileFilter.All:!basic||tab!.Visibility!=Visibility.Visible;
        var label=choices.First(x=>x.filter==Model.Filter).name;
        heading.Text=Model.InKit?"Комплект":identity.Orientation==Orientation.Vertical&&Model.Filter!=ProfileFilter.All?label:"Каталог";
        if(bands>=(compactHeader?4:extra?3:4))SetButton(more,extra?label:"Фильтры","filter");
        else {more.Content=Glyph("filter",18);more.NameAs(extra?"Фильтр · "+label:"Все фильтры");}
        more.Hint(FilterMenuOpen?"Скрыть фильтры":extra?"Фильтр · "+label:"Все фильтры");
        OnOff(more,extra||FilterMenuOpen);
    }
    void PaintSort()
    {
        foreach(var (order,button) in headings)
        {
            string caption=(string)button.Tag;
            bool sorted=order==Model.Sort;
            string direction=!sorted?"":Model.Descending?"По убыванию":"По возрастанию";
            AutomationProperties.SetItemStatus(button,direction);
            button.NameAs(caption);
            button.Hint(sorted?caption+" · "+direction:"Сортировать · "+caption);
            if(order==OrderByProfile.Status && bands<(downloads?6:5))
            {button.Content=Glyph(sorted?(Model.Descending?"down":"up"):"cloud",17,sorted?"Accent":"Muted");continue;}
            button.Content=order==Model.Sort ? Line(new TextBlock{Text=caption,VerticalAlignment=VerticalAlignment.Center},
               Glyph(Model.Descending?"down":"up",14).Pad(4)):caption;
            button.Ink(order==Model.Sort?"AccentInk":"Muted");
        }
    }
    void Sort(OrderByProfile field)
    {
        changing=true;
        var previous=Selected;
        try{Model.Order(field);if(previous!=null&&Model.View.Contains(previous))List.SelectedItem=previous;}
        finally{changing=false;}
        Top();PaintSort();Selection?.Invoke(Selected);
    }
    public void Top()
    {
        epoch++;
        if(Viewport is {} v){SmoothScroll.Cancel(v);v.ScrollToTop();}
    }
    public void FocusSearch(){QueryBox.Focus();QueryBox.SelectAll();}
    void EnterResults(object sender,KeyEventArgs e)
    {
        if(e.Key is not (Key.Down or Key.Enter)||Keyboard.Modifiers!=ModifierKeys.None)return;
        e.Handled=true;
        if(e.IsRepeat||!QueryBox.IsKeyboardFocused)return;
        // A fast Enter can arrive before the scheduled search. Never move
        // focus to an old row, and never invoke its primary action.
        if(debounce.IsEnabled)Filter(Model.Filter);
        if(List.Items.Count==0)return;
        if(Selected==null)List.SelectedIndex=0;
        if(Selected is not {} requested)return;
        string query=QueryBox.Text;
        List.ScrollIntoView(requested);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>
        {
            if(!QueryBox.IsKeyboardFocused||!IsVisible||Selected!=requested||QueryBox.Text!=query)return;
            if(List.ItemContainerGenerator.ContainerFromItem(requested) is ListBoxItem {IsVisible:true} row)row.Focus();
        });
    }
    public void Reset(){QueryBox.Clear();Filter(ProfileFilter.All);}
    bool RowAvailable(ProfileRow row)
    {
        CommitPendingSearch();
        return ReferenceEquals(Model.Row(row.Key),row)&&Model.View.Contains(row);
    }
    // Never use the first hit of a new query as consent to act on it.
    // The row targeted before applying the search must still be selected.
    internal ProfileRow? CommandRow()
    {
        var requested=Selected;
        return requested!=null&&RowAvailable(requested)&&ReferenceEquals(requested,Selected)
            ?requested:null;
    }
    internal bool CommitPendingSearch()
    {
        if(QueryBox.Text==Model.Search)return false;
        Filter(Model.Filter);
        return true;
    }
    public void Filter(ProfileFilter filter)
    {
        debounce.Stop();bool changed=false;
        changing=true;
        try
        {
            changed=Model.Query(QueryBox.Text,filter);
            if(changed)List.SelectedItem=Model.View.Cast<ProfileRow>().FirstOrDefault();
        }
        finally{changing=false;}
        if(changed)Top();
        Touch();
        if(changed)Selection?.Invoke(Selected);
    }
    public void Touch()
    {
        int n=Model.View.Count;bool any=Model.Total>0;
        bool checking=downloads&&any&&n==0&&Model.Rows.Any(r=>r.State=="checking");
        int scope=Model.ScopeTotal;
        bool onlyKit=any&&!Model.InKit&&Model.Dynamic==0&&!checking;
        counter.Text=!any||checking||onlyKit?"":n!=scope?$"{n} из {scope}":scope.ToString();
        noMatch.Show(n==0);
        bool noPicks=any&&Model.Filter==ProfileFilter.Marked&&!Model.Rows.Any(r=>r.Marked&&r.CanFetch);
        bool noSaved=downloads&&any&&Model.Filter==ProfileFilter.Cached&&Model.Saved==0;
        bool prepared=downloads&&!any&&(!string.IsNullOrWhiteSpace(QueryBox.Text)||Model.Filter!=ProfileFilter.All);
        emptyTitle.Text=onlyKit?"Каталог прошивки недоступен":checking?"Проверяем файлы на компьютере":noSaved?"Нет скачанных профилей":noPicks?"Нет отмеченных пакетов":any?"Совпадений нет":title;
        emptyHint.Text=onlyKit?"Можно просмотреть встроенные профили. Для изменений нужен каталог этой сборки.":checking?"Результаты поиска обновятся после проверки.":
            prepared?guide+" Поиск и фильтры применятся при открытии каталога.":noSaved?"Откройте весь каталог, чтобы скачать профили для этой сборки.":noPicks?"Вернитесь в каталог и отметьте нужные строки.":any?"Проверьте название, страну и выбранный фильтр.":guide;
        SetButton(reset,onlyKit?"Открыть комплект":checking?"Сбросить фильтры":noSaved?"Все профили":any?"Сбросить фильтры":emptyAction);
        reset.Show(any||!string.IsNullOrEmpty(emptyAction));
        UpdateMarks(false);PaintFilters();
    }
    public void Empty(string head,string sub,string action="")
    {title=head;guide=sub;emptyAction=action;Touch();}
    void UpdateMarks(bool notify)
    {
        if(!downloads)return;
        bool removal=Model.Filter==ProfileFilter.Cached;
        if(removal!=SelectingCached)
        {
            SetValue(SelectingCachedProperty,removal);
            if(offline){bands=-1;ArrangeColumns();}
            string title=removal?"Выбрать видимые копии для удаления с ПК":"Выбрать видимые пакеты для загрузки";
            markAll.NameAs(title).Hint(title);
        }
        // Bundled rows have no download or removal checkboxes, even online.
        if(showingKit!=Model.InKit)ArrangeColumns();
        int eligible=0,sum=0;
        foreach(ProfileRow row in Model.View)
        {
            if(removal?!row.CanRemove:!row.CanMark)continue;
            eligible++;
            if(removal?row.RemoveMarked:row.Marked)sum++;
        }
        markAll.IsEnabled=eligible>0;
        markAll.IsChecked=sum==0?false:sum==eligible?true:null;
        if(notify)
        {
            RefreshMarked();
            PickChanged?.Invoke();
        }
    }
    public void RefreshMarked()
    {
        if(Model.Filter==ProfileFilter.Marked)Sync(Model.View.Refresh,notify:false);
    }
    public void Sync(Action commit, bool reset=false, string? preferred=null,bool notify=true)
    {
        var before=Selected?.Key;
        var index=List.SelectedIndex;
        var viewer=Viewport;
        double offset=viewer?.VerticalOffset??0;
        double rowHeight=(double)Application.Current.FindResource("RowHeight");
        // Rounding at 125/150 percent may make the actual container a fraction of a DIP shorter.
        if(Descendant<ListBoxItem>(List) is {ActualHeight:>0} realised)rowHeight=realised.ActualHeight;
        int first=Math.Clamp((int)(offset/rowHeight),0,Math.Max(0,Model.View.Count-1));
        string? anchor=Model.View.Count>0?((ProfileRow)Model.View.GetItemAt(first)).Key:null;
        var rev=++epoch;
        var gesture=viewer==null?0:SmoothScroll.Epoch(viewer);
        var moving=viewer!=null && SmoothScroll.Running(viewer);
        bool unchanged;
        changing=true;
        try
        {
            commit();
            ProfileRow? select=Model.Row(reset?preferred:before??preferred);
            if(select==null||!Model.View.Contains(select))
            {
                select=Model.View.Count==0?null:(ProfileRow)Model.View.GetItemAt(reset?0:Math.Clamp(index,0,Model.View.Count-1));
            }
            unchanged=ReferenceEquals(select,List.SelectedItem);
            if(!unchanged)List.SelectedItem=select;
        }
        finally{changing=false;}
        Touch();
        if(reset)
        {
            if(viewer!=null){SmoothScroll.Cancel(viewer);viewer.ScrollToTop();}
            if(preferred!=null && Selected is { } row)List.ScrollIntoView(row);
        }
        else if(viewer!=null&&!moving&&offset>0)
        {
            // No ScrollIntoView on a passive update. Preserve a pixel anchor even if a
            // newly matching row has been inserted above this viewport.
            double desired=offset;
            if(Model.Row(anchor) is { } entry && Model.View.IndexOf(entry) is int next && next>=0)
                desired=Math.Max(0,offset+(next-first)*rowHeight);
            void Restore()
            {
                if(rev!=epoch||gesture!=SmoothScroll.Epoch(viewer)||SmoothScroll.Running(viewer))return;
                var position=Math.Clamp(desired,0,viewer.ScrollableHeight);
                if(Math.Abs(viewer.VerticalOffset-position)>.5)viewer.ScrollToVerticalOffset(position);
            }
            if(!unchanged || desired!=offset)Restore();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,(Action)Restore);
        }
        if(notify)Selection?.Invoke(Selected);
    }
    // Clearing a failed read releases the rows. A request to view bundled
    // files belongs only to that precise model, board, version and build.
    Firmware? kitRetry;
    internal bool OtherKitRetry(Firmware? target)=>Model.InKit&&kitRetry!=null&&!kitRetry.Same(target);
    public void ClearCatalog(bool retry=false)
    {
        kitRetry=retry&&Model.InKit?Model.Target??kitRetry:null;
        Sync(()=>
        {
            Model.Clear();
            if(!retry)QueryBox.Clear();
            debounce.Stop();
            Model.Query(QueryBox.Text,retry&&Model.Filter!=ProfileFilter.Marked?Model.Filter:ProfileFilter.All);
        },true);
    }
    public void Accept(CatalogData feed, string? preferred=null)
    {
        bool preserve=Model.Target?.Same(feed.Target)==true;
        // A download search can precede both the preview and the final reply.
        // Consume even the text still waiting on the input timer. Never carry
        // marks across targets or turn a query into a download.
        bool prepared=downloads&&Model.Target==null&&Model.Total==0&&
            (!Model.InKit||kitRetry?.Same(feed.Target)==true);
        Sync(()=>
        {
            Model.Update(feed);
            kitRetry=null;
            if(Model.InKit&&Model.Portable==0)Model.Query(QueryBox.Text,ProfileFilter.All);
            if(prepared)
            {
                debounce.Stop();
                Model.Query(QueryBox.Text,Model.Filter==ProfileFilter.Marked?ProfileFilter.All:Model.Filter);
            }
            else if(!preserve){QueryBox.Clear();debounce.Stop();Model.Query("",ProfileFilter.All);}
        },!preserve,preferred);
    }
    public void Select(ProfileRow r,bool reveal=true)
    {
        if(!ReferenceEquals(r,Model.Row(r.Key)))return;
        if(!Model.View.Contains(r))
        {
            // Going to a named file from the opposite source should retain the name,
            // not a version term from the preceding source.
            bool switching=Model.InKit!=(r.Data.Source=="app");
            if(switching&&!string.IsNullOrWhiteSpace(QueryBox.Text))QueryBox.Text="="+r.Name;
            else QueryBox.Clear();
            Filter(r.Data.Source=="app"?ProfileFilter.Included:ProfileFilter.All);
            if(!Model.View.Contains(r)&&QueryBox.Text!="")
            {
                QueryBox.Clear();
                Filter(Model.Filter);
            }
        }
        if(!Model.View.Contains(r))return;
        List.SelectedItem=r;
        if(reveal)List.ScrollIntoView(r);
    }
}
