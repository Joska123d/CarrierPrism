using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// Vectors are drawn in device-independent units. There is no bitmap of a dialog
// and no raster background scaled to the current monitor.
internal sealed class Spectrum : FrameworkElement
{
    internal bool TextOnly { get; init; }
    static Color C(string value)=>(Color)ColorConverter.ConvertFromString("#"+value);
    static Pen Line(string value,double w)=>new(new SolidColorBrush(C(value)),w);
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w=ActualWidth,h=ActualHeight;
        if(w<=1||h<=1)return;
        var shape=new RectangleGeometry(new Rect(0,0,w,h),21,21);
        if(Palette.Contrast)
        {
            dc.DrawGeometry(Palette.Brush("Surface"),new Pen(Palette.Brush("Ink"),1),shape);
            return;
        }
        dc.PushClip(shape);
        var bg=new LinearGradientBrush(new GradientStopCollection{
            new(C("16235F"),0),new(C("25388D"),.43),new(C("3D58CF"),.73),new(C("557AF3"),1)},14);
        dc.DrawRectangle(bg,null,new Rect(0,0,w,h));
        var haze=new RadialGradientBrush(C("A142C2FF"),C("003AB8FF"));
        dc.DrawEllipse(haze,null,new Point(.85*w,.8*h),w*.42,h*.98);
        dc.DrawEllipse(new RadialGradientBrush(C("AB7450FF"),C("005D56EC")),null,new Point(.74*w,-.08*h),w*.54,h*.84);
        double mid=w*.78,top=h*.51;
        for(int i=1;i<10;i++)
        {
            double r=h*(.12+i*.114);
            dc.DrawEllipse(null,Line(i%3==0?"235FCDFD":"24C6DAFF",1),new Point(mid,top),r,r);
        }
        for(int i=0;i<17;i++)
        {
            var path=new StreamGeometry();
            using(var g=path.Open())
            {
                double d=i/17d;
                g.BeginFigure(new Point(.30*w,h*1.22+i*6),false,false);
                g.BezierTo(new Point(.62*w,h*(.45+d*.08)),new Point(.67*w,h*(1.72-d*1.1)),
                    new Point(w*1.07,h*(.51-.42*d)),true,true);
            }
            dc.DrawGeometry(null,Line(i==0?"57CBF7FF":"2496ECFF",i==0?1.6:.9),path);
        }
        // In the text-only layout the copy spans the light side of the
        // illustration. Fade the highlights there to preserve contrast.
        if(w<520||TextOnly)
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0,10,23,84),Color.FromArgb(158,10,23,84),0d),
                null,new Rect(0,0,w,h));
        dc.Pop();
    }
}

internal sealed partial class ShellWindow
{
    readonly TextBlock welcomeTitle=Text("Подключите iPhone или iPad",31,"White",true,true);
    readonly TextBlock welcomeHint=Body("Разблокируйте устройство, подключите его по USB и подтвердите доверие к этому компьютеру. Подойдёт iPad с сотовым модулем.",15,"White");
    readonly StackPanel welcomeData=Stack();
    readonly Grid welcomeLayout=Cols(-1.22,-1),suggestions=Cols(-1,15,-1);
    readonly TextBlock welcomeNote=Body("",14,"Secondary");
    readonly Border infoNote=Card(null,16,"Surface",14,"Stroke");
    readonly List<(Border Card,Border Icon,TextBlock Heading,TextBlock Hint,ActionButton Go)> welcomeChoices=[];
    Viewbox welcomeArt=null!;
    FrameworkElement welcomeKicker=null!,welcomeActions=null!;
    readonly Border welcomeState=Box("phoneCable","White","Clear",45,27);
    UIElement welcome=null!;
    ActionButton welcomeRetry=null!;
    Grid Welcome()
    {
        var g=Rows(0,0,0);
        var hero=g.Put(new Grid());
        hero.Put(new Spectrum{IsHitTestVisible=false});
        hero.Put(welcomeLayout);
        var copy=welcomeLayout.Put(welcomeData.Pad(37,34,8,35));
        copy.VerticalAlignment=VerticalAlignment.Center;
        var key=copy.Put(Line(Glyph("shield",17,"White"),Text("ПРОФИЛИ ОПЕРАТОРОВ",11,"White",true).Pad(9)));
        key.Opacity=.81;welcomeKicker=key;
        copy.Put(welcomeTitle.Pad(0,17,0,7));
        copy.Put(welcomeHint);
        welcomeHint.Opacity=.9;welcomeHint.MaxWidth=440;welcomeHint.HorizontalAlignment=HorizontalAlignment.Left;
        var actions=copy.Put(Line().Pad(0,25));welcomeActions=actions;
        welcomeRetry=actions.Put(Btn("Проверить подключение",()=>{if(filesOnly)Navigate(Section.Downloads);else _=RefreshExplicit();},"refresh"));
        welcomeRetry.Paint(Control.BackgroundProperty,"White").Ink("Night");
        welcomeRetry.Paint(ActionButton.HotBrushProperty,"HeroHover");
        welcomeRetry.BorderThickness=Zero;
        var display=welcomeLayout.Put(new Viewbox{Stretch=Stretch.Uniform,MaxHeight=348,Margin=new Thickness(4,13,24,13)},1);
        welcomeArt=display;
        var art=new Canvas{Width=362,Height=302};
        display.Child=art;
        void Float(FrameworkElement node,double x,double y,double angle,double shadow=.24)
        {
            art.Children.Add(node);Canvas.SetLeft(node,x);Canvas.SetTop(node,y);
            node.RenderTransformOrigin=new Point(.5,.5);
            node.RenderTransform=new RotateTransform(angle);
            node.Effect=new DropShadowEffect{ShadowDepth=12,Direction=275,BlurRadius=24,Color=Color.FromRgb(8,15,51),Opacity=shadow};
        }
        var photo=PhoneImage("iPhone18,1");
        if(photo!=null)
        {
            var img=new Image{Source=photo,Stretch=Stretch.Uniform,Width=172,Height=273};
            RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
            Float(img,98,14,9,.42);
        }
        else Float(Box("device","White","Night",143,106),105,75,8);
        var signal=Card(Line(Glyph("signal",21,"White"),Text("5G",17,"White",true).Pad(9)),12,"Clear",16,null);
        signal.Background=new SolidColorBrush(Color.FromArgb(224,51,80,183));
        signal.BorderThickness=new Thickness(1);signal.BorderBrush=new SolidColorBrush(Color.FromArgb(90,255,255,255));
        Float(signal,229,70,7);
        var chip=Card(Stack(Glyph("sim",37,"Hero").Center(),Text("eSIM",14,"Night",true).Center().Pad(0,6)),17,"White",20,null);
        chip.Width=92;
        Float(chip,49,135,-11,.38);
        welcomeState.CornerRadius=new CornerRadius(24);
        Float(welcomeState,217,224,5);
        var panel=g.Put(suggestions.Pad(0,16),0,1);
        void Suggest(int col,string symbol,string title,string hint,string action,string tone,string back,Action use)
        {
            var c=Rows(0,0,-1,0);
            var card=panel.Put(Card(c,23),col);
            var icon=c.Put(Box(symbol,tone,back,40,22));
            icon.HorizontalAlignment=HorizontalAlignment.Left;
            var heading=c.Put(Text(title,18,"Ink",true,true).Pad(0,15,0,6),0,1);
            var text=c.Put(Body(hint,14),0,2);
            text.VerticalAlignment=VerticalAlignment.Top;
            var btn=c.Put(Btn(action,use,"arrow","QuietButton").Pad(0,13),0,3);
            welcomeChoices.Add((card,icon,heading,text,btn));
            btn.HorizontalAlignment=HorizontalAlignment.Left;btn.Ink(tone);
            btn.Padding=new Thickness(1,7,9,7);
        }
        Suggest(0,"cloud","Скачать без USB","Выберите модель и сборку. Можно сохранить один профиль, несколько или весь каталог.",
            "Выбрать прошивку","AccentInk","Tint",()=>Navigate(Section.Downloads));
        Suggest(2,"storage","Уже на компьютере","Проверьте сохранённые пакеты и освободите место, когда сборка больше не нужна.",
            "Открыть хранилище","Purple","PurpleTint",()=>Navigate(Section.Storage));
        var note=Cols(0,-1);
        note.Put(Glyph("info",20,"Accent").Pad(0,0,12));
        note.Put<FrameworkElement>(!filesOnly?Stack(welcomeNote,UsbHelpButton(DeviceDetails).Pad(0,8)):welcomeNote,1);
        infoNote.Child=note;
        g.Put(infoNote.Pad(0,16,0,8),0,2);
        var scroll=Scroll(g);
        var container=new Grid();container.Put(scroll);
        return container;
    }
    void ArrangeWelcome(double width,double height)
    {
        // Keep both primary actions in view in a short window. Only the
        // decorative illustration collapses on narrow screens.
        bool tiny=height<650,low=height<805,narrow=width<700,plain=width<515||Palette.Contrast;
        bool snug=low||narrow;
        welcomeTitle.FontSize=tiny?22:snug?25:32;
        welcomeData.Margin=tiny?new Thickness(17,15,12,15):
            low?new Thickness(22,20,10,20):narrow?new Thickness(22,25,0,26):new Thickness(37,34,8,35);
        welcomeTitle.Margin=new Thickness(0,tiny?0:low?9:17,0,7);
        welcomeActions.Margin=new Thickness(0,tiny?11:low?15:25,0,0);
        welcomeKicker.Show(!tiny);
        welcomeKicker.Opacity=Palette.Contrast?1:.81;
        welcomeHint.Opacity=Palette.Contrast?1:.9;
        welcomeArt.MaxHeight=tiny?168:low?216:348;
        welcomeArt.Show(!plain);
        welcomeLayout.ColumnDefinitions[0].Width=Size(narrow?-1.6:-1.22);
        welcomeLayout.ColumnDefinitions[1].Width=Size(plain?0:-1);
        suggestions.Margin=new Thickness(0,snug?11:16,0,0);
        suggestions.ColumnDefinitions[1].Width=Size(plain?9:15);
        foreach(var (card,icon,heading,hint,button) in welcomeChoices)
        {
            card.Padding=new Thickness(plain?12:snug?15:23);
            icon.Show(!tiny&&!plain);
            heading.FontSize=plain?15:snug?16:18;
            heading.Margin=new Thickness(0,tiny||plain?0:snug?8:15,0,6);
            hint.FontSize=snug?13:14;
            hint.LineHeight=snug?19:21;
            button.Margin=new Thickness(0,snug?6:13,0,0);
        }
    }
    void RefreshWelcome()
    {
        bool paused=trustPaused&&(lastState=="one"||deviceProblem?.Prompt==UsbPrompt.Denied);
        bool issue=paused||lastState is "service" or "multiple" or "busy" or "error" or "one"||lastError!=""&&!ready;
        if(welcomeState.Child is Vector symbol)
        {
            string icon=filesOnly?"cloud":paused?"pause":deviceProblem?.Prompt switch
            {
                UsbPrompt.Pending=>"info",UsbPrompt.Unlock=>"lock",UsbPrompt.Pairing=>"link",
                _=>issue?"warning":"phoneCable"
            };
            if(icon!=symbol.Symbol||welcomeState.Background is not SolidColorBrush {Color.A:255})
            {
                symbol.Symbol=icon;
                var color=icon switch
                {
                    "pause" or "lock"=>Color.FromRgb(104,72,187),
                    "warning"=>Color.FromRgb(170,85,12),
                    _=>Color.FromRgb(3,119,124)
                };
                welcomeState.Background=new SolidColorBrush(color);
            }
        }
        welcomeTitle.Text=filesOnly?"Профили без USB":lastState=="multiple"?"Оставьте одно устройство":
            paused?"Чтение приостановлено":
            deviceProblem?.Prompt==UsbPrompt.Pending?"Запрос на устройстве":
            deviceProblem?.Prompt==UsbPrompt.Pairing?"Проверьте подключение":
            deviceProblem?.NeedsUnlock==true?"Разблокируйте устройство":!ready&&lastError!=""?"Проверьте комплект":"Подключите iPhone или iPad";
        welcomeHint.Text=filesOnly?"Скачивайте и сравнивайте профили операторов для своей модели и версии системы. Файлы останутся на этом компьютере.":
           paused?TrustPauseHint:
           deviceProblem?.Prompt==UsbPrompt.Pending&&canRetry?"На экране устройства появился запрос о доверии к компьютеру. Выберите ответ на устройстве. После отказа чтение остановится.":
           canRetry?"Оставьте кабель подключённым. Когда вы разблокируете устройство, приложение попробует прочитать данные ещё раз.":
           issue && deviceInfo!=""?deviceInfo:"Разблокируйте устройство, подключите его по USB и подтвердите доверие к этому компьютеру. Подойдёт iPad с сотовым модулем.";
        if(welcomeHint.Text.Length>260)welcomeHint.Text="Проверьте подключение. Подробности можно посмотреть в журнале.";
        welcomeNote.Text="Чтение сведений и скачивание пакетов безопасны для настроек SIM. Любое изменение на устройстве нужно подтвердить отдельно.";
        SetButton(welcomeRetry,filesOnly?"К загрузкам":issue?"Повторить":"Проверить подключение",filesOnly?"download":"refresh");
        welcomeRetry.IsEnabled=!busy&&!closing;
        welcome.Show(!Connected);
        profileBody.Show(Connected);
    }
}
