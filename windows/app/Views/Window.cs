using System.Windows;
using System.Windows.Shell;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.ComponentModel;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal enum Section { Profiles, Downloads, Storage, Recovery, Guide, Journal, Settings, About, Releases, Library, Wizard }

internal sealed partial class ShellWindow : Window
{
    internal static readonly Dictionary<Section,(string Label,string Title,string Icon)> Sections=new()
    {
        [Section.Wizard]=("Мастер","Подбор профиля","wizard"),
        [Section.Profiles]=("Профили","Профили SIM","sim"),
        [Section.Downloads]=("Загрузки","Загрузка пакетов","download"),
        [Section.Releases]=("Выпуски ОС","Выпуски iOS и iPadOS","release"),
        [Section.Storage]=("Хранилище","Хранилище","storage"),
        [Section.Recovery]=("Восстановление","Управление привязками","restore"),
        [Section.Library]=("Гид по профилям","Гид по профилям","book"),
        [Section.Guide]=("APN и MMS","APN и MMS","globe"),
        [Section.Journal]=("Журнал","Журнал операций","journal"),
        [Section.Settings]=("Настройки","Настройки","settings"),
        [Section.About]=("О программе","О программе","info")
    };
    readonly IAdapter bridge;
    Task<Initialization>? firstRun;
    readonly bool filesOnly,softwareOnly;
    bool LocalOnly=>LockedOffline||Network.Local;
    bool LockedOffline=>bridge is AdapterClient{LockedOffline:true};
    readonly Border windowEdge=new();
    readonly Grid stage=new(), frame=Rows(48,-1), region=Cols(234,-1), main=Rows(0,0,-1,0), host=new();
    readonly Dictionary<Section,UIElement> pages=[];
    readonly Dictionary<Section,ActionButton> nav=[];
    readonly Dictionary<Section,TextBlock> navLabels=[];
    readonly StackPanel primaryNav=Stack(),secondaryNav=Stack(),commands=Line();
    readonly Border dim=new(){Background=new SolidColorBrush(Color.FromArgb(78,10,17,36))};
    readonly Border rail=new();
    readonly ActionButton glossaryCommand;
    readonly Border sectionIcon=Box("wizard","AccentInk","Tint",39,21);
    readonly Border commandGroup;
    readonly TranslateTransform drawerShift=new();
    bool drawerClosing;
    readonly TextBlock pageHeading=Text("",27,"Ink",true), brand=Natural("CarrierPrism",15,"Ink",true);
    readonly TextBlock navTitle=Text("РАБОТА",11,"Muted",true),navTools=Text("ИНСТРУМЕНТЫ",11,"Muted",true);
    readonly TextBlock deviceTitle=Text("Устройство",14,"Ink",true,true),deviceStatus=Natural("Поиск…",12,"Muted",true);
    readonly TextBlock deviceOs=Text("",12.2,"Muted");
    readonly ActionButton deviceBox=Btn("Сведения об устройстве");
    readonly Border deviceLamp=Card(null,0,"Scroll",4,null);
    readonly Image phonePicture=new(){Width=45,Height=78,Stretch=Stretch.Uniform};
    readonly Border phonePlaceholder=Box("device","Accent","Tint",40,24);
    readonly Grid deviceLine=Cols(49,-1),headingGrid=Cols(-1,0),sidebar=Rows(0,-1,0);
    readonly ProgressStrip strip=new();
    readonly Sheet sheet;
    readonly ActionButton refresh,menu,windowMax,railToggle;
    readonly HashSet<string> favorites=new(StringComparer.OrdinalIgnoreCase);
    readonly DispatcherTimer watch=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly DispatcherTimer settingsSave=new(){Interval=TimeSpan.FromMilliseconds(450)};
    readonly DispatcherTimer pickerSettled=new(){Interval=TimeSpan.FromMilliseconds(160)};
    readonly CatalogPane profiles,downloads;
    readonly StackPanel identityTitle;
    readonly Grid topbar;
    readonly ActionButton quickTheme;
    readonly Dictionary<Section,FrameworkElement> pageButtons=[];
    Preferences preferences=new();
    PhoneModel[] models=[];
    Initialization? init;
    CatalogData? connected;
    string slot="kOne";
    readonly Dictionary<string,string> plan=[];
    Section current=Section.Profiles;
    bool closed,closing,ready,busy,writing,probing,narrow,collapsed,manualRail,allowClosing,pocket,drawer;
    string lastUsb="",lastState="";
    string deviceInfo="";
    string fallbackDevice="Нет подключения";
    bool canRetry;
    CancellationTokenSource? activeCancel;
    long turn;
    PanelLayout? orient;
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);

    public ShellWindow(IAdapter adapter,bool noUsb,Task<Initialization>? coldStart=null,bool software=false)
    {
        bridge=adapter;filesOnly=noUsb;firstRun=coldStart;softwareOnly=software;
        Network=(adapter as AdapterClient)?.Network??new NetworkMode();
        Title=LocalOnly?"CarrierPrism · Автономный режим":"CarrierPrism";
        Icon=Brand().Source;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var screen=SystemParameters.WorkArea;
        Width=Math.Max(680,Math.Min(1400,screen.Width-72));
        Height=Math.Max(490,Math.Min(898,screen.Height-66));
        MinWidth=Math.Min(480,Math.Max(430,screen.Width-32));
        MinHeight=Math.Min(550,Math.Max(425,screen.Height-42));
        if(screen.Width<1060||screen.Height<680)WindowState=WindowState.Maximized;
        UseLayoutRounding=true;SnapsToDevicePixels=true;
        this.Paint(FontFamilyProperty,"Typeface").Paint(ForegroundProperty,"Ink").Paint(BackgroundProperty,"Rail");
        FontSize=14;
        Language=System.Windows.Markup.XmlLanguage.GetLanguage("ru-RU");
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this,TextRenderingMode.Auto);
        WindowChrome.SetWindowChrome(this,new WindowChrome
        {
            CaptionHeight=46, ResizeBorderThickness=new Thickness(6), GlassFrameThickness=new Thickness(0),
            CornerRadius=new CornerRadius(0), UseAeroCaptionButtons=false
        });
        stage.Paint(Panel.BackgroundProperty,"Rail");
        windowEdge.Child=stage;
        windowEdge.Paint(Border.BorderBrushProperty,"Frame");
        Content=windowEdge;
        stage.Put(frame);
        topbar=frame.Put(Cols(0,0,-1,0,0));
        topbar.Paint(Panel.BackgroundProperty,"Rail");
        identityTitle=topbar.Put(Line(Brand(28),brand.Pad(10)).Pad(18,0,14));
        railToggle=topbar.Put(Icon("menu","Свернуть меню",ToggleRail,18),1);
        // The glossary is global. Reserve space beside the connection status
        // instead of squeezing the page title or the model picker.
        glossaryCommand=topbar.Put(GlossaryShortcut().Pad(0,0,6),2);
        glossaryCommand.HorizontalAlignment=HorizontalAlignment.Right;
        WindowChrome.SetIsHitTestVisibleInChrome(glossaryCommand,true);
        MakeNetworkBadge();
        WindowChrome.SetIsHitTestVisibleInChrome(railToggle,true);
        var sys=topbar.Put(Line(),4);sys.VerticalAlignment=VerticalAlignment.Stretch;
        quickTheme=sys.Put(Btn("",QuickTheme,style:"ThemeCaption").Pad(0,0,2));
        quickTheme.Content=Glyph("moon",17);
        WindowChrome.SetIsHitTestVisibleInChrome(sys,true);
        ActionButton Caption(string glyph,string label,Action action,string style="Caption")
        {
            var b=Btn("",action,style:style).NameAs(label);
            var shape=Glyph(glyph,16);
            shape.Weight=1.6;
            b.Content=shape;
            WindowChrome.SetIsHitTestVisibleInChrome(b,true);
            b.Hint(label);sys.Put(b);return b;
        }
        Caption("winMin","Свернуть",()=>SystemCommands.MinimizeWindow(this));
        windowMax=Caption("winMax","Развернуть",ToggleWindow);
        Caption("winClose","Закрыть",Close,"CloseCaption");
        frame.Put(region,0,1);
        rail.Paint(Border.BackgroundProperty,"RailFade");
        rail.Child=sidebar;
        rail.RenderTransform=drawerShift;
        region.Put(dim.Show(false),0,0,2);Panel.SetZIndex(dim,2);
        dim.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;HideDrawer();};
        region.Put(rail);Panel.SetZIndex(rail,3);
        var back=Card(main,0,"Page",0,null);
        back.BorderThickness=new Thickness(1,1,0,0);back.Paint(Border.BorderBrushProperty,"Stroke");
        back.CornerRadius=new CornerRadius(19,0,0,0);
        region.Put(back,1);
        main.Margin=new Thickness(26,0,26,0);
        main.Put(headingGrid.Pad(0,13,0,15));
        headingGrid.MinHeight=42;
        // The title retains the flexible column. Commands must never steal the
        // small window's last few characters or change focus as it resizes.
        var titleLine=headingGrid.Put(Cols(0,-1));
        titleLine.Put(sectionIcon.Pad(0,0,12));
        titleLine.Put(pageHeading,1);
        commandGroup=headingGrid.Put(Card(commands,0,"Clear",12,null),1);
        commandGroup.HorizontalAlignment=HorizontalAlignment.Right;
        refresh=Icon("refresh","Обновить устройство   ·   F5",()=>_ = RefreshExplicit(),18);
        menu=Btn("Обновить",()=>_ = RefreshExplicit(),"refresh","Basic").Hint("Обновить устройство   ·   F5");
        main.Put(ProgramNotice(),0,1);
        main.Put(host,0,2);
        main.Put(strip,0,3);
        strip.Cancel+=CancelNow;
        strip.Details+=()=>Navigate(Section.Journal);

        sidebar.Put(deviceBox.Pad(13,10,13,17));
        deviceBox.Content=deviceLine;
        deviceBox.Radius=new CornerRadius(16);
        deviceBox.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        deviceBox.FontWeight=FontWeights.Normal;
        deviceBox.Padding=new Thickness(10,9,10,9);
        void HighlightDevice()=>deviceBox.Paint(Control.BorderBrushProperty,
            deviceBox.IsKeyboardFocused?"Accent":deviceBox.IsMouseOver?"Scroll":"Stroke");
        HighlightDevice();
        deviceBox.MouseEnter+=(_,_)=>HighlightDevice();
        deviceBox.MouseLeave+=(_,_)=>HighlightDevice();
        deviceBox.IsKeyboardFocusedChanged+=(_,_)=>HighlightDevice();
        deviceLine.Put(phonePicture.Center().Show(false));
        RenderOptions.SetBitmapScalingMode(phonePicture,BitmapScalingMode.HighQuality);
        deviceLine.Put(phonePlaceholder.Center());
        deviceLamp.Width=deviceLamp.Height=7;
        deviceLine.Put(Stack(deviceTitle,deviceOs.Pad(0,4),Line(deviceLamp.Pad(0,1,6),deviceStatus).Pad(0,5)).Pad(10),1).VerticalAlignment=VerticalAlignment.Center;
        var scroll=sidebar.Put(Scroll(primaryNav),0,1);
        scroll.Margin=new Thickness(12,0,12,0);
        var bottom=sidebar.Put(secondaryNav.Pad(12,8,12,14),0,2);
        primaryNav.Put(navTitle.Pad(14,3,0,7));
        foreach(var entry in Sections)
        {
            Section page=entry.Key;
            var (label,_,icon)=entry.Value;
            if(page==Section.Library)primaryNav.Put(navTools.Pad(14,21,0,7));
            var area=page is Section.Settings or Section.About?bottom:primaryNav;
            var button=Btn(label,()=>Navigate(page),style:"Navigation").Pad(0,1,0,2);
            var pair=Cols(23,-1);
            pair.Put(Glyph(icon,20.5).Center());
            navLabels[page]=pair.Put(Text(label,14).Pad(11),1);
            navLabels[page].ClearValue(TextBlock.ForegroundProperty);
            navLabels[page].ClearValue(TextBlock.FontWeightProperty);
            if(page==Section.Releases)
            {
                releaseDot.Width=releaseDot.Height=8;
                releaseDot.VerticalAlignment=VerticalAlignment.Top;
                releaseDot.HorizontalAlignment=HorizontalAlignment.Right;
                pair.Put(releaseDot.Show(false).Pad(0,0,0,0));
            }
            button.Content=pair;
            nav[page]=area.Put(button);
            button.Show(!NeedsDeviceWindow(page));
        }
        sidebar.SizeChanged+=(_,_)=>FitNavigation();
        deviceBox.SizeChanged+=(_,_)=>FitNavigation();
        navTitle.SizeChanged+=(_,_)=>FitNavigation();
        navTools.SizeChanged+=(_,_)=>FitNavigation();
        sheet=stage.Put(new Sheet(frame));
        deviceBox.Click+=(_,_)=>{
            if(!deviceBox.IsEnabled||!deviceBox.IsVisible||sheet.Active||writing||closing)return;
            HideDrawer();DeviceDetails();
        };
        pickerSettled.Tick+=(_,_)=>{pickerSettled.Stop();_=OpenPendingCatalog();};
        sheet.IsVisibleChanged+=(_,_)=>{if(!sheet.Active&&pendingCatalog!=null)RefreshWhenIdle();};
        profiles=new CatalogPane(favorites);
        downloads=new CatalogPane(favorites,true,LocalOnly);
        BuildPages();
        foreach(var page in pages.Values)host.Put(page.Show(false));
        watch.Tick+=async (_,_)=>await Detect();
        settingsSave.Tick+=async (_,_)=>await FlushSettings();
        StateChanged+=(_,_)=>WindowStateChanged();
        DpiChanged+=(_,e)=>{EndThemeTransition();UpdateInsets(e.NewDpi);};
        SizeChanged+=(_,_)=>{EndThemeTransition();LayoutShell();};
        SourceInitialized+=(_,_)=>{SystemTheme();WindowStateChanged();EnableSnapLayouts();};
        Loaded+=async (_,_)=>{
            Navigate(LockedOffline?Section.Storage:Section.Wizard,true);
            LayoutShell();
            SystemEvents.UserPreferenceChanged+=SystemChanged;
            SystemParameters.StaticPropertyChanged+=ParametersChanged;
            await Initialize();
        };
        Closing+=WindowClosing;
        Closed+=(_,_)=>{
            closed=true;networkClock.Stop();EndThemeTransition();releaseClock.Stop();watch.Stop();settingsSave.Stop();pickerSettled.Stop();SystemEvents.UserPreferenceChanged-=SystemChanged;
            SystemParameters.StaticPropertyChanged-=ParametersChanged;
        };
        PreviewKeyDown+=Keys;
    }
    void UpdateInsets(DpiScale dpi)
    {
        bool max=WindowState==WindowState.Maximized;
        windowEdge.BorderThickness=new Thickness(!max&&!WindowsDesktop.Current.ModernFrame?1:0);
        stage.Margin=max?WindowsDesktop.Current.MaximizedInsets(dpi):new Thickness(0);
    }
    // Keep active devices, retries and trust decisions responsive. An
    // unattended, empty window need not wake the USB service every 2 s.
    void RefreshWatchInterval()
    {
        if(!watch.IsEnabled||closing||closed)return;
        bool quiet=WindowState==WindowState.Minimized&&lastState=="empty"&&!Connected&&!canRetry&&!trustPaused;
        var interval=TimeSpan.FromSeconds(quiet?12:2);
        if(watch.Interval!=interval)watch.Interval=interval;
    }
    void WindowStateChanged()
    {
        EndThemeTransition();
        // A minimized WPF window may keep IsVisible=true. Suspend visual
        // clocks only, not the transfer itself, its elapsed time or polling.
        Palette.SuspendVisuals(WindowState==WindowState.Minimized);
        strip.MotionChanged();
        bool max=WindowState==WindowState.Maximized;
        UpdateInsets(VisualTreeHelper.GetDpi(this));
        ResetCaption();
        if(WindowState!=WindowState.Minimized)
            Motion.IconChange((Vector)windowMax.Content,max?"winBack":"winMax",false);
        windowMax.NameAs(max?"Восстановить":"Развернуть").Hint(max?"Восстановить":"Развернуть");
        bool wake=WindowState!=WindowState.Minimized&&watch.IsEnabled&&watch.Interval.TotalSeconds>2;
        RefreshWatchInterval();
        if(wake)Dispatcher.InvokeAsync(()=>
        {
            if(watch.IsEnabled&&WindowState!=WindowState.Minimized&&lastState=="empty")_=Detect();
        });
    }
    void ToggleWindow()
    {
        if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void SystemChanged(object? s,UserPreferenceChangedEventArgs e)
    {
        if(!closed)Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>{if(!closed)ApplyPalette();});
    }
    void ParametersChanged(object? s,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is "HighContrast" or "ClientAreaAnimation" && !closed)
            Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>{if(!closed)ApplyPalette();});
    }
    void SystemTheme()
    {
        // The custom client area stays themed even when DWM decorations are unavailable.
        var win=new WindowInteropHelper(this).Handle;
        if(WindowsDesktop.Current.ModernFrame&&win!=0)
        {
            try
            {
                bool custom=WindowsDesktop.Current.UseDwmColors(SystemParameters.HighContrast);
                int dark=custom&&Palette.Dark?1:0,corners=custom?2:0;
                var c=Palette.Color("Frame");
                int border=custom?c.R|(c.G<<8)|(c.B<<16):-1;
                DwmSetWindowAttribute(win,20,ref dark,sizeof(int));
                DwmSetWindowAttribute(win,33,ref corners,sizeof(int));
                DwmSetWindowAttribute(win,34,ref border,sizeof(int));
            }
            catch(DllNotFoundException){}
            catch(EntryPointNotFoundException){}
        }
        Motion.IconChange((Vector)quickTheme.Content,Palette.Dark?"sun":"moon",true);
        var themeLabel=Palette.Dark?"Включить светлую тему":"Включить тёмную тему";
        quickTheme.Hint(themeLabel).NameAs(themeLabel);
    }
    void HideDrawer()
    {
        if(!drawer)return;
        drawer=false;
        drawerClosing=pocket&&Palette.Animate&&rail.IsVisible;
        LayoutShell();
        railToggle.Focus();
        if(!drawerClosing)return;
        // Keep the backdrop in place during the exit so that a second click
        // cannot reach a command behind the moving menu. Focus returns now.
        Motion.To(dim,OpacityProperty,0,Motion.Release);
        Motion.To(drawerShift,TranslateTransform.XProperty,-232,Motion.Release,finished:()=>
        {
            if(!drawerClosing||drawer)return;
            drawerClosing=false;
            LayoutShell();
        },soft:true);
    }
    void ToggleRail()
    {
        if(pocket)
        {
            if(drawer){HideDrawer();return;}
            bool reverse=drawerClosing;
            drawerClosing=false;
            drawer=true;LayoutShell();
            Motion.To(drawerShift,TranslateTransform.XProperty,0,Motion.Travel,reverse?null:-232);
            Motion.To(dim,OpacityProperty,1,Motion.Switch,reverse?null:0);
            nav[current].Focus();
            return;
        }
        bool before=collapsed;
        manualRail=!manualRail;LayoutShell();
        if(before!=collapsed)
        {
            Motion.Pan(main,collapsed?56:-39);
            Motion.Fade(rail,false,false,170);
        }
    }
    readonly record struct RailLayout(bool Hidden,bool Narrow,bool ShortTitle,bool SlimMargin,bool Spacious,
        bool Small,bool ToggleEnabled,bool Open,bool Closing);
    RailLayout? railLayout;
    bool alignmentPending;
    void LayoutShell()
    {
        var w=ActualWidth;var h=ActualHeight;
        narrow=w<1170;pocket=w<720;
        // The tinted category badge is decorative and only occupies space on
        // wide windows where all toolbar text already fits.
        sectionIcon.Show(w>=1200&&h>=725&&!Palette.Contrast);
        networkName.Show(w>=656);
        networkGlyph.Show(w<656);
        brand.Show(w>=455);
        if(!pocket)drawer=drawerClosing=false;
        bool overlay=drawer||drawerClosing;
        bool small=h<725;
        collapsed=!overlay&&(narrow!=manualRail || w<946);
        var next=new RailLayout(pocket,collapsed,w<610,w<940,w>=1350,small,w>=946||pocket,drawer,drawerClosing);
        if(railLayout!=next)
        {
            ArrangeFrame(w,small,overlay);
            railLayout=next;
        }
        // A resize should not remove and re-insert a focused toolbar action.
        glossaryCommand.Show(w>=760);
        bool wantText=w>=970;
        if(!filesOnly&&current is (Section.Wizard or Section.Profiles or Section.Recovery)&&commands.Children.Contains(menu)!=wantText)
            UpdateCommands();
        ArrangePage();
        if(alignmentPending)return;
        alignmentPending=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>
        {
            alignmentPending=false;
            if(!closed)FitNavigation();
        });
    }
    // Fit the eleven navigation entries when there is room for usable
    // hit targets. Extremely short windows retain the scrolling sidebar.
    // The calculation only uses dimensions independent of item height.
    void FitNavigation()
    {
        if(!sidebar.IsVisible||sidebar.ActualHeight<=0)return;
        double budget=sidebar.ActualHeight-deviceBox.DesiredSize.Height-
            navTitle.DesiredSize.Height-navTools.DesiredSize.Height-
            secondaryNav.Margin.Top-secondaryNav.Margin.Bottom;
        int count=0;
        foreach(var b in nav.Values)
        {
            if(b.Visibility!=Visibility.Visible)continue;
            budget-=b.Margin.Top+b.Margin.Bottom;
            count++;
        }
        if(count==0)return;
        double normal=preferences.Compact?38:43;
        double h=Math.Clamp(Math.Floor(budget/count-1),36,normal);
        if(!Equals(sidebar.Resources["NavHeight"],h))
            sidebar.Resources["NavHeight"]=h;
    }

    void ArrangeFrame(double w,bool small,bool overlay)
    {
        if(!overlay)
        {
            Motion.To(drawerShift,TranslateTransform.XProperty,0,0);
            Motion.To(dim,OpacityProperty,0,0);
        }
        region.ColumnDefinitions[0].Width=new GridLength(pocket?0:collapsed?74:232);
        Grid.SetColumnSpan(rail,overlay?2:1);
        rail.Width=overlay?232:double.NaN;
        rail.HorizontalAlignment=overlay?HorizontalAlignment.Left:HorizontalAlignment.Stretch;
        rail.Show(!pocket||overlay);dim.Show(overlay);
        rail.IsEnabled=!drawerClosing;
        main.IsEnabled=!drawer;
        if(main.Parent is Border surface)surface.ClipToBounds=true;
        main.Margin=new Thickness(w<940?14:w>=1350?30:23,0,w<940?14:w>=1350?30:23,0);
        headingGrid.Margin=new Thickness(0,small?7:16,0,small?9:17);
        pageHeading.FontSize=small?23:28;headingGrid.MinHeight=small?36:40;
        frame.RowDefinitions[0].Height=new GridLength(small?42:48);
        railToggle.IsEnabled=w>=946||pocket;
        var hint=pocket?drawer?"Закрыть меню":"Открыть меню":collapsed?"Развернуть меню":"Свернуть меню";
        railToggle.Hint(hint).NameAs(hint);
        railToggle.Show(railToggle.IsEnabled);
        pageHeading.Text=ShortTitle(current);
        navTitle.Show(!collapsed&&!small);navTools.Show(!collapsed&&!small);
        foreach(var (key,button) in nav)
        {
            button.HorizontalContentAlignment=collapsed?HorizontalAlignment.Center:HorizontalAlignment.Stretch;
            button.Padding=collapsed?new Thickness(1):new Thickness(12,3,8,3);
            navLabels[key].Show(!collapsed);
            if(collapsed)button.Hint(Sections[key].Label);else button.ToolTip=null;
        }
        deviceBox.Margin=new Thickness(collapsed?9:13,small?5:12,collapsed?9:13,small?9:18);
        deviceBox.Padding=collapsed?new Thickness(2,7,2,7):new Thickness(10,small?6:11,10,small?6:11);
        deviceLine.Children[2].Show(!collapsed);
        deviceLine.ColumnDefinitions[0].Width=new GridLength(collapsed?49:48);
        phonePicture.Height=collapsed?64:small?65:80;
    }
    string ShortTitle(Section page)=>ActualWidth<610?page switch
    {
        Section.Wizard=>"Мастер",Section.Library=>"Гид",Section.Downloads=>"Загрузки",Section.Recovery=>"Привязки",Section.Journal=>"Журнал",
        _=>Sections[page].Title
    }:Sections[page].Title;
    bool NeedsDeviceWindow(Section page)=>LockedOffline&&page is Section.Wizard or Section.Profiles or Section.Recovery;
    internal void Navigate(Section page,bool initial=false)
    {
        if(sheet.Active)return;
        if(NeedsDeviceWindow(page))return;
        HideDrawer();
        bool switched=current!=page||initial;
        if(!switched)return;
        if(current==Section.Settings&&page!=Section.Settings)backToReleases.Show(false);
        // A preview belongs to this visit, even if the user returns to the
        // same screen before the worker has finished. Never interrupt a write.
        if(current==Section.Recovery&&page!=Section.Recovery&&!writing&&
           operation is "updates" or "rollback" or "return_files")CancelNow();
        if(current==Section.Storage&&page!=Section.Storage)LeaveStorage();
        EndThemeTransition();
        current=page;
        var (ink,fill)=page switch
        {
            Section.Storage or Section.Library or Section.Guide=>("Purple","PurpleTint"),
            Section.Downloads or Section.Releases=>("International","InternationalTint"),
            Section.Recovery or Section.Journal=>("Good","GoodTint"),
            _=>("AccentInk","Tint")
        };
        sectionIcon.Paint(Border.BackgroundProperty,fill);
        sectionIcon.Child=Glyph(Sections[page].Icon,21,ink).Center();
        foreach(var (id,value) in nav)
        {
            OnOff(value,id==page,"NavPick");
            value.Paint(Control.BorderBrushProperty,id==page?"NavEdge":"Clear");
            AutomationProperties.SetItemStatus(value,id==page?"Открыто":"");
        }
        // Page jumps (including Ctrl+J and links from other pages) can
        // select an item outside the short sidebar. Reveal once on selection.
        // Leave subsequent manual scrolling alone and do not move focus.
        var target=nav[page];
        if(!initial&&target.IsVisible&&target.Parent==primaryNav)
            target.BringIntoView();
        pageHeading.Text=ShortTitle(page);
        foreach(var (id,panel) in pages)panel.Show(id==page);
        UpdateCommands();
        ArrangePage();
        if(!initial)
        {
            Motion.Fade(pages[page]);
            Motion.Fade(headingGrid,false,false,Motion.Release);
        }
        storageDeferred=page==Section.Storage&&(busy||!ready);
        if(page==Section.Storage&&!storageDeferred)_=LoadStorage();
        if(page!=Section.Journal)archiveDeferred=false;
        if(page==Section.Downloads)
        {
            TryRefreshVersions();
            if(pendingCatalog!=null)_=OpenPendingCatalog();
        }
        if(page==Section.Wizard)ShowSetup();
        if(page==Section.Guide)SuggestOperator();
        if(page==Section.Library)BookOpened();
        if(page==Section.Releases)ReleasesOpened();
        if(page==Section.Settings)UpdateSettingsView();
        if(page==Section.Journal)JournalOpened();
    }
    void UpdateCommands()
    {
        commands.Children.Clear();
        commandGroup.Show(pageButtons.ContainsKey(current)||
            !filesOnly&&current is (Section.Profiles or Section.Wizard or Section.Recovery or Section.Downloads));
        if(pageButtons.TryGetValue(current,out var control))commands.Put(control);
        if(current is Section.Profiles or Section.Recovery or Section.Wizard)
        {
            menu.IsEnabled=refresh.IsEnabled=ready&&!busy&&!filesOnly;
            if(!filesOnly)commands.Put(ActualWidth<970?refresh:menu);
        }
        if(current==Section.Downloads&&!filesOnly)
        {
            refresh.IsEnabled=ready&&!busy;
            commands.Put(refresh);
        }
    }
    void Keys(object sender,KeyEventArgs e)=>ProcessKey(e,Keyboard.Modifiers);
    void ProcessKey(KeyEventArgs e,ModifierKeys modifiers)
    {
        if(sheet.Active||e.Handled||e.IsRepeat||modifiers is not (ModifierKeys.None or ModifierKeys.Control))return;
        if(modifiers!=ModifierKeys.None&&e.Key is Key.Escape or Key.F5 or Key.F6)return;
        if(e.Key==Key.F1&&modifiers==ModifierKeys.Control)
        {e.Handled=true;ShowFaq();return;}
        if(e.Key==Key.F1&&modifiers==ModifierKeys.None)
        {e.Handled=true;KeyReference();return;}
        if(drawer&&e.Key==Key.Escape){HideDrawer();e.Handled=true;return;}
        if(e.Key==Key.F6&&railToggle.IsEnabled){ToggleRail();e.Handled=true;return;}
        var ctrl=modifiers==ModifierKeys.Control;
        if(ctrl&&e.Key==Key.M&&current is Section.Downloads or Section.Releases)
        {
            e.Handled=true;
            HideDrawer();
            LookupModel(current==Section.Downloads?iphone:releasePhone);
            return;
        }
        if(ctrl&&e.Key==Key.F)
        {
            e.Handled=true;
            HideDrawer();
            if(current==Section.Journal){findLog.Focus();findLog.SelectAll();}
            else if(current==Section.Library)BookFocus();
            else if(current==Section.Storage)FindStorage();
            else if(current==Section.Guide)FocusNetworkSearch();
            else if(current==Section.Releases){if(releaseQuery.IsVisible){releaseQuery.Focus();releaseQuery.SelectAll();}else releasePhone.Focus();}
            else if(current==Section.Profiles&&Connected)profiles.FocusSearch();
            else {Navigate(Section.Downloads);downloads.FocusSearch();}
        }
        else if(ctrl&&OpenShortcut(e.Key))e.Handled=true;
        else if(e.Key==Key.F5){e.Handled=true;if(current==Section.Library)BookOpened(true);else if(current==Section.Storage)_=LoadStorage();else if(current==Section.Releases)_=CheckReleases();else if(current==Section.Downloads)_=OpenCatalog(false);else _=RefreshExplicit();}
        else if(e.Key==Key.Escape&&current==Section.Settings&&backToReleases.IsVisible)
        {e.Handled=true;LeaveReleasePreferences();}
        else if(e.Key==Key.Escape&&current==Section.Wizard&&setupStep>0){e.Handled=true;SetupBack();}
        else if(e.Key==Key.Escape&&current==Section.Library&&BookTight&&bookHasDetails&&!bookSource.IsDropDownOpen)
        {e.Handled=true;BookBackToList();}
        else if(e.Key==Key.Escape&&current==Section.Guide&&guideBack.IsVisible)
        {e.Handled=true;ReturnToNetworks();}
        else if(e.Key==Key.Escape&&Keyboard.FocusedElement is TextBox {IsReadOnly:false,Text.Length:>0} search&&
            (search==profiles.QueryBox||search==downloads.QueryBox||search==bookQuery||search==searchApn||
             search==releaseQuery||search==storageInput||search==findLog))
        {e.Handled=true;search.Clear();}
    }
}
