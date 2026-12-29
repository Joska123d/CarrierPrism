using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace PrismCheck;

internal sealed class StartupWindow : Window
{
    readonly TextBlock file,headline,message,notice;
    readonly Border panel;
    readonly ScrollViewer viewport;
    readonly Button test,select,open,copy;
    readonly CheckBox withoutUsb,software,offline;
    readonly Brush ink,muted,blue,surface,subtle,good,attention;
    Finding current;
    string selected="";
    bool checking;
    static Brush Color(string value)=>(Brush)new BrushConverter().ConvertFromString(value);
    static bool Dark()
    {
        try{return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme",1) is 0;}
        catch(Exception){return false;}
    }

    [STAThread] public static int Main(string[] args)
    {
        try
        {
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            var app=new Application();
#if QA
            if(args.Length==2&&args[0]=="--qa")return Smoke.Run(args[1]);
#endif
            if(args.Length!=0)return 64;
            return app.Run(new StartupWindow(Dark()));
        }
        catch(Exception)
        {
            MessageBox.Show("Не удалось открыть проверку запуска. Проверьте доступность .NET Framework 4.8 в Windows.",
                "CarrierPrism",MessageBoxButton.OK,MessageBoxImage.Error);
            return 2;
        }
    }

    internal StartupWindow(bool dark)
    {
        Title="CarrierPrism · Проверка запуска";
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(665,SystemParameters.WorkArea.Width);
        Height=Math.Min(645,SystemParameters.WorkArea.Height);
        MinWidth=Math.Min(340,Width);MinHeight=Math.Min(350,Height);
        UseLayoutRounding=true;
        FontFamily=new FontFamily("Segoe UI");FontSize=14;
        bool hc=SystemParameters.HighContrast;
        Brush Pick(string light,string night,Brush highContrast)=>hc?highContrast:Color(dark?night:light);
        ink=Pick("#14233E","#EDF3FF",SystemColors.WindowTextBrush);
        muted=Pick("#495E7B","#B9C9E6",SystemColors.WindowTextBrush);
        surface=Pick("#FFFFFF","#192639",SystemColors.WindowBrush);
        subtle=Pick("#EBF1FF","#243754",SystemColors.WindowBrush);
        blue=Pick("#2450C9","#9CBAFF",SystemColors.WindowTextBrush);
        good=Pick("#007653","#56DBBF",SystemColors.WindowTextBrush);
        attention=Pick("#97500B","#FFCE88",SystemColors.WindowTextBrush);
        Background=Pick("#F2F5FB","#0F1929",SystemColors.WindowBrush);Foreground=ink;
        var body=new StackPanel{Margin=new Thickness(24,22,24,20)};
        Content=viewport=new ScrollViewer{Background=Background,Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        body.Children.Add(Label("CarrierPrism   ·   "+Pinned.Version,13,blue,true));
        body.Children.Add(Label("Проверка запуска",26,ink,true,5));
        body.Children.Add(Label("Проверка работает без интернета и подключения по USB.",14,muted,false,6));

        var choose=new StackPanel();
        body.Children.Add(Box(choose,surface,18));
        choose.Children.Add(Label("1. Укажите программу",16,ink,true));
        file=Label("Выберите CarrierPrism.exe из распакованного архива.",14,muted,false,5);
        choose.Children.Add(file);
        var actions=new WrapPanel();
        select=ActionButton("Выбрать EXE…",Choose);
        test=ActionButton("Проверить",()=>Run(true),true);test.IsEnabled=false;
        actions.Children.Add(select);actions.Children.Add(test);
        choose.Children.Add(actions);
        var result=new StackPanel();
        panel=Box(result,surface,12);
        body.Children.Add(panel);
        headline=Label("2. Результат проверки",16,ink,true);
        AutomationProperties.SetLiveSetting(headline,AutomationLiveSetting.Polite);
        result.Children.Add(headline);
        message=Label("Выберите файл. Сначала программа сверит контрольную сумму. Проверка запуска использует отдельную временную папку. Настройки Windows сохранятся.",14,muted,false,5);
        AutomationProperties.SetLiveSetting(message,AutomationLiveSetting.Polite);
        result.Children.Add(message);
        withoutUsb=new CheckBox{Content=Label("Без подключения по USB",14,ink),Foreground=ink,
            IsChecked=true,Margin=new Thickness(0,12,0,0),Visibility=Visibility.Collapsed};
        result.Children.Add(withoutUsb);
        offline=new CheckBox{Content=Label("Автономно, без сети и USB",14,ink),Foreground=ink,
            IsChecked=false,Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed,
            ToolTip="Работайте с файлами на компьютере. Загрузки, проверка обновлений и подключение устройства недоступны."};
        offline.Checked+=(_,_)=>{withoutUsb.IsChecked=true;withoutUsb.IsEnabled=false;};
        offline.Unchecked+=(_,_)=>withoutUsb.IsEnabled=true;
        result.Children.Add(offline);
        software=new CheckBox{Content=Label("Без графического ускорения",14,ink),Foreground=ink,
            IsChecked=false,Margin=new Thickness(0,8,0,0),Visibility=Visibility.Collapsed,
            ToolTip="Только для этого запуска. Помогает проверить проблемы с отрисовкой окна."};
        foreach(var option in new[]{withoutUsb,software,offline})
            AutomationProperties.SetName(option,((TextBlock)option.Content).Text);
        result.Children.Add(software);
        var extras=new WrapPanel();
        open=ActionButton("Открыть CarrierPrism",()=>Run(false),true);
        copy=ActionButton("Скопировать сводку",Copy);
        copy.IsEnabled=false;
        open.Visibility=Visibility.Collapsed;
        extras.Children.Add(open);extras.Children.Add(copy);
        result.Children.Add(extras);
        notice=Label("В сводке нет путей, имён пользователей и данных SIM.",13,muted,false,10);
        AutomationProperties.SetLiveSetting(notice,AutomationLiveSetting.Polite);
        body.Children.Add(notice);
        string nearby=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"CarrierPrism.exe");
        if(File.Exists(nearby))SetFile(nearby);

    }

    TextBlock Label(string text,double size,Brush inkColor,bool strong=false,double space=0)=>
        new(){Text=text,TextWrapping=TextWrapping.Wrap,FontSize=size,Foreground=inkColor,
            FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(0,space,0,0),LineHeight=Math.Round(size*1.41)};
    static Border Box(UIElement content,Brush background,double margin)=>
        new(){Background=background,CornerRadius=new CornerRadius(14),Padding=new Thickness(18,15,18,16),
            Margin=new Thickness(0,margin,0,0),Child=content};

    Button ActionButton(string name,Action action,bool primary=false)
    {
        var b=new Button{Content=name,FontSize=14,MinHeight=36,Padding=new Thickness(14,7,14,7),
            Margin=new Thickness(0,12,9,0),FontWeight=FontWeights.SemiBold};
        if(!SystemParameters.HighContrast)
        {
            // Inline template keeps the helper independent of resource DLLs.
            const string markup=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
                <Border x:Name='surface' Background='{TemplateBinding Background}' CornerRadius='8'
                    BorderBrush='Transparent' BorderThickness='1' Padding='{TemplateBinding Padding}'>
                    <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='Center' RecognizesAccessKey='True'/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='surface' Property='Opacity' Value='0.85'/></Trigger>
                    <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='surface' Property='BorderBrush' Value='#7096F9'/></Trigger>
                    <Trigger Property='IsPressed' Value='True'><Setter TargetName='surface' Property='Opacity' Value='0.72'/></Trigger>
                    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='surface' Property='Opacity' Value='0.54'/></Trigger>
                </ControlTemplate.Triggers></ControlTemplate>";
            b.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(markup);
            b.Background=primary?Color("#2D56D4"):subtle;b.Foreground=primary?Brushes.White:blue;
        }
        AutomationProperties.SetName(b,name);b.Click+=(_,_)=>action();return b;
    }
    void Choose()
    {
        var pick=new OpenFileDialog{Title="Выберите CarrierPrism.exe",FileName="CarrierPrism.exe",
            Filter="CarrierPrism (CarrierPrism.exe)|CarrierPrism.exe",CheckFileExists=true,Multiselect=false,RestoreDirectory=true};
        try
        {
            if(selected.Length>0)pick.InitialDirectory=Path.GetDirectoryName(selected);
            if(pick.ShowDialog(this)==true)SetFile(pick.FileName);
        }
        catch(Exception){notice.Text="Не удалось выбрать файл. Откройте папку с распакованной программой.";}
    }

    void ResetOptions()
    {
        offline.IsChecked=false;
        withoutUsb.IsChecked=true;
        software.IsChecked=false;
    }

    internal void SetFile(string path)
    {
        selected=path;
        file.Text=string.Equals(Path.GetFileName(path),"CarrierPrism.exe",StringComparison.OrdinalIgnoreCase)?
            "CarrierPrism.exe":"Выбран файл с другим именем";
        file.ToolTip="Чтобы увидеть папку, нажмите «Выбрать EXE…».";
        test.IsEnabled=true;copy.IsEnabled=false;current=null;
        ResetOptions();
        withoutUsb.Visibility=offline.Visibility=open.Visibility=software.Visibility=Visibility.Collapsed;
        headline.Text="2. Проверьте файл";headline.Foreground=ink;
        message.Text="Будет запущена только известная версия CarrierPrism. При проверке телефон не используется.";
        notice.Text="Путь скрыт. Чтобы проверить папку или выбрать другую копию, нажмите «Выбрать EXE…».";
        viewport.ScrollToTop();
    }

    // Request just the result area, after the new message and optional controls
    // have been measured. A tall panel must start at the headline, not its end.
    internal void RevealResult()
    {
        if(viewport.ViewportHeight<=0||viewport.ScrollableHeight<=0)return;
        var top=panel.TranslatePoint(new Point(),viewport).Y;
        if(top>=0&&top+panel.ActualHeight<=viewport.ViewportHeight)return;
        viewport.ScrollToVerticalOffset(Math.Max(0,viewport.VerticalOffset+top-8));
    }

    internal void Display(Finding result)
    {
        // Run captures the chosen options before showing Busy. Never carry
        // a previous launch's USB opt-in into the next verified program.
        if(!result.Good)ResetOptions();
        current=result;
        var code=result.Code;
        string label=result.Status switch
        {
            State.Ready=>"Готово",State.Started=>"Запуск",State.Busy=>"Проверяем…",
            State.Unknown or State.Replaced or State.WrongFile or State.Redirected or State.UnsupportedMode=>"Файл не запущен",
            _=>"Проверка не пройдена"
        };
        headline.Text=label+(result.Version!=""?" · "+result.Version:"")+
            (code!=""&&result.Exit!=0?" · "+code:"");
        headline.Foreground=result.Status==State.Busy?blue:result.Good||result.Status==State.Started?good:attention;
        message.Text=result.Description;
        withoutUsb.Visibility=open.Visibility=result.Good?Visibility.Visible:Visibility.Collapsed;
        offline.Visibility=result.Good&&Probe.SupportsOffline(result.Version)?Visibility.Visible:Visibility.Collapsed;
        if(result.Good&&offline.Visibility!=Visibility.Visible)offline.IsChecked=false;
        software.Visibility=result.Good&&Probe.SupportsSoftware(result.Version)?Visibility.Visible:Visibility.Collapsed;
        if(result.Good&&software.Visibility!=Visibility.Visible)software.IsChecked=false;
        copy.IsEnabled=result.Status!=State.Busy;
        notice.Text=!result.Good?"В сводке нет путей, имён пользователей и данных SIM.":
            Probe.SupportsOffline(result.Version)?"Для работы с устройством отключите автономный режим и снимите флажок «Без подключения по USB». Повторная проверка сбросит эти параметры.":
            "Чтобы подключить устройство, снимите флажок «Без подключения по USB». Повторная проверка вернёт флажок.";
    }

    async void Run(bool verify)
    {
        if(checking||(!verify&&current?.Good!=true))return;
        checking=true;
        select.IsEnabled=test.IsEnabled=false;
        bool noUsb=withoutUsb.IsChecked==true;
        bool localOnly=offline.IsChecked==true;
        bool cpu=software.IsChecked==true;
        var prior=verify?null:current.VerifiedHash;
        var target=selected;
        Display(new Finding(State.Busy));
        if(!verify)
        {
            headline.Text="Открываем CarrierPrism…";
            message.Text="Ещё раз проверяем файл перед запуском. Дождитесь открытия окна.";
        }
        try
        {
            var check=Task.Run(()=>Probe.Run(target,verify,noUsb,cpu,prior,localOnly));
            var result=verify&&await Task.WhenAny(check,Task.Delay(95000))!=check?
                new Finding(State.Waiting):await check;
            Display(result);
            await Dispatcher.InvokeAsync(ResolveLayout,System.Windows.Threading.DispatcherPriority.Loaded);
        }
        catch(Exception){Display(new Finding(State.Failed));}
        finally{checking=false;select.IsEnabled=true;test.IsEnabled=current?.Status!=State.Waiting;}
        void ResolveLayout(){if(IsLoaded)RevealResult();}
    }

    void Copy()
    {
        if(checking||current==null)return;
        try{Clipboard.SetText(current.Report);notice.Text="Сводка скопирована. Можно отправить её на 4PDA.";}
        catch(Exception){notice.Text="Буфер обмена занят. Повторите копирование.";}
    }
}
