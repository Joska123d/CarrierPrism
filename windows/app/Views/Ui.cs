using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.IO;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace CarrierSelector;

public enum ButtonFace { Normal, Caption, Close }

public sealed class ActionButton:Button
{
    // Detached buttons can still receive a queued automation event. A
    // retired command cannot close or complete a newer dialog.
    internal bool Retired {get;set;}
    static ActionButton()=>EventManager.RegisterClassHandler(typeof(ActionButton),ClickEvent,
        new RoutedEventHandler((sender,e)=>{if(sender is ActionButton {Retired:true})e.Handled=true;}));

    public static readonly DependencyProperty HotBrushProperty=DependencyProperty.Register(nameof(HotBrush),typeof(Brush),typeof(ActionButton));
    public static readonly DependencyProperty RadiusProperty=DependencyProperty.Register(nameof(Radius),typeof(CornerRadius),typeof(ActionButton),new PropertyMetadata(new CornerRadius(8)));
    public static readonly DependencyProperty FaceProperty=DependencyProperty.Register(nameof(Face),typeof(ButtonFace),typeof(ActionButton));
    public static readonly DependencyProperty ChoiceIndicatorProperty=DependencyProperty.Register(nameof(ChoiceIndicator),typeof(bool),typeof(ActionButton));
    public bool ChoiceIndicator {get=>(bool)GetValue(ChoiceIndicatorProperty);set=>SetValue(ChoiceIndicatorProperty,value);}
    public Brush HotBrush {get=>(Brush)GetValue(HotBrushProperty);set=>SetValue(HotBrushProperty,value);}
    public CornerRadius Radius {get=>(CornerRadius)GetValue(RadiusProperty);set=>SetValue(RadiusProperty,value);}
    public ButtonFace Face {get=>(ButtonFace)GetValue(FaceProperty);set=>SetValue(FaceProperty,value);}

    Border? wash;
    FrameworkElement? inner;
    bool nativeHot,nativeDown;
    internal void NonClientHover(bool active,bool down=false)
    {
        if(nativeHot==active&&nativeDown==down)return;
        nativeHot=active;
        nativeDown=active&&down;
        Respond();
    }
    public ActionButton()
    {
        IsEnabledChanged+=(_,_)=>{if(!IsEnabled)nativeHot=nativeDown=false;Respond();};
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)nativeHot=nativeDown=false;Respond(false);};
    }
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        wash=GetTemplateChild("Wash") as Border;
        inner=GetTemplateChild("Inner") as FrameworkElement;
        Respond(false);
    }
    protected override void OnMouseEnter(MouseEventArgs e){base.OnMouseEnter(e);Respond();}
    protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);Respond();}
    protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsPressedChanged(e);Respond();
    }
    void Respond(bool transition=true)
    {
        if(wash==null||inner==null)return;
        bool active=IsEnabled&&IsVisible;
        bool pressed=active&&(IsPressed||nativeDown);
        bool over=active&&(nativeHot||IsMouseOver);
        bool animate=transition&&Palette.Animate&&IsVisible&&IsLoaded;
        bool caption=Face!=ButtonFace.Normal;
        bool contrast=Palette.Contrast;
        int ms=!animate?0:pressed?Motion.Press:over?Motion.Hover:Motion.Leave;
        // The entire hit target stays fixed. Only transparent pixels inside the
        // title bar change. In particular no scaling is applied to window glyphs.
        double strength=Face switch
        {
            ButtonFace.Caption when !contrast=>pressed?1:over?.62:0,
            ButtonFace.Close when !contrast=>pressed?.84:over?1:0,
            _=>over||pressed?1:0
        };
        Motion.To(wash,OpacityProperty,strength,ms);
        // Keep label contrast on small, coloured actions. A pointer press
        // already changes the surface, and may also move the content.
        Motion.To(inner,OpacityProperty,pressed&&caption&&!contrast?.88:1,
            !animate?0:pressed?Motion.Press:Motion.Release);
        if(caption)
        {
            if(Face==ButtonFace.Close||contrast)
            {
                if(over||pressed)this.Ink("CloseInk");else ClearValue(ForegroundProperty);
            }
            return;
        }
        // Limit the depression to about one DIP per side, even on large cards.
        if(!pressed&&inner.RenderTransform is not ScaleTransform)return;
        if(inner.RenderTransform is not ScaleTransform scale||scale.IsFrozen)
        {
            inner.RenderTransformOrigin=new Point(.5,.5);
            inner.RenderTransform=scale=new ScaleTransform();
        }
        double size=Math.Max(1,Math.Max(inner.ActualWidth,inner.ActualHeight));
        double end=pressed&&animate&&size<340?1-Math.Min(.046,1.9/size):1;
        ms=!animate?0:pressed?Motion.Press:Motion.Release;
        Motion.To(scale,ScaleTransform.ScaleXProperty,end,ms);
        Motion.To(scale,ScaleTransform.ScaleYProperty,end,ms);
    }
}
// WPF can round a Border's total size and its child's slot in different
// directions. A fractional inset can then clip the last device pixel of the
// child. Align each inset before both passes, keeping the original DIP value
// as the source for the next monitor.
internal sealed class CardBorder : Border
{
    static CardBorder()
    {
        PaddingProperty.OverrideMetadata(typeof(CardBorder),
            new FrameworkPropertyMetadata(new Thickness(0), FrameworkPropertyMetadataOptions.AffectsMeasure,
                null, AlignPadding));
    }

    static object AlignPadding(DependencyObject owner, object value)
    {
        var p = (Thickness)value;
        var dpi = VisualTreeHelper.GetDpi((CardBorder)owner);
        static double Align(double inset, double scale) => Math.Round(inset * scale) / scale;
        return new Thickness(Align(p.Left, dpi.DpiScaleX), Align(p.Top, dpi.DpiScaleY),
                             Align(p.Right, dpi.DpiScaleX), Align(p.Bottom, dpi.DpiScaleY));
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        CoerceValue(PaddingProperty);
    }
}

internal static class Ui
{
    public static readonly GridLength Auto=GridLength.Auto;
    public static readonly GridLength Star=new(1,GridUnitType.Star);
    public static readonly Thickness Zero=new(0);
    public static Style Style(string key)=>(Style)Application.Current.FindResource(key);
    public static T Paint<T>(this T element,DependencyProperty property,string resource) where T:FrameworkElement
    {element.SetResourceReference(property,resource);return element;}
    public static T Ink<T>(this T element,string name) where T:Control=>element.Paint(Control.ForegroundProperty,name);
    public static TextBlock Ink(this TextBlock b,string color)=>b.Paint(TextBlock.ForegroundProperty,color);
    public static Vector Ink(this Vector v,string color)=>v.Paint(Vector.ForegroundProperty,color);
    public static T Pad<T>(this T e,double l,double t=0,double r=0,double b=0) where T:FrameworkElement
    {e.Margin=new Thickness(l,t,r,b);return e;}
    public static T Center<T>(this T e) where T:FrameworkElement
    {e.HorizontalAlignment=HorizontalAlignment.Center;e.VerticalAlignment=VerticalAlignment.Center;return e;}
    public static T Show<T>(this T e,bool show) where T:UIElement
    {var v=show?Visibility.Visible:Visibility.Collapsed;if(e.Visibility!=v)e.Visibility=v;return e;}
    public static T NameAs<T>(this T e,string name) where T:FrameworkElement
    {AutomationProperties.SetName(e,name);return e;}
    public static T Hint<T>(this T e,string text) where T:FrameworkElement
    {
        if(e.ToolTip is TextBlock old&&old.Text==text)return e;
        e.ToolTip=string.IsNullOrEmpty(text)?null:new TextBlock
        {
            Text=text,MaxWidth=334,TextWrapping=TextWrapping.Wrap,LineHeight=19,
            FontSize=13,FontWeight=FontWeights.Normal
        }.Ink("Ink");
        ToolTipService.SetInitialShowDelay(e,460);ToolTipService.SetShowDuration(e,18000);
        ToolTipService.SetShowOnDisabled(e,true);
        AutomationProperties.SetHelpText(e,text);return e;
    }
    public static GridLength Size(double v)=>v==0?Auto:v<0?new GridLength(-v,GridUnitType.Star):new GridLength(v);
    public static Grid Cols(params double[] sizes)
    {var g=new Grid();foreach(var s in sizes)g.ColumnDefinitions.Add(new ColumnDefinition{Width=Size(s)});return g;}
    public static Grid Rows(params double[] sizes)
    {var g=new Grid();foreach(var s in sizes)g.RowDefinitions.Add(new RowDefinition{Height=Size(s)});return g;}
    public static T Put<T>(this Panel p,T e,int col=0,int row=0,int cols=1,int rows=1) where T:UIElement
    {
        Grid.SetColumn(e,col);Grid.SetRow(e,row);
        if(cols!=1)Grid.SetColumnSpan(e,cols);if(rows!=1)Grid.SetRowSpan(e,rows);
        p.Children.Add(e);return e;
    }
    public static StackPanel Stack(params UIElement[] list)
    {var s=new StackPanel();foreach(var e in list)s.Children.Add(e);return s;}
    public static StackPanel Line(params UIElement[] list)
    {var s=Stack(list);s.Orientation=Orientation.Horizontal;s.VerticalAlignment=VerticalAlignment.Center;return s;}
    public static TextBlock Text(string text="",double size=14,string tone="Ink",bool strong=false,bool wrap=false)
    {
        var t=new TextBlock{Text=text,FontSize=size,VerticalAlignment=VerticalAlignment.Center,
            FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap,
            TextTrimming=wrap?TextTrimming.None:TextTrimming.CharacterEllipsis};
        t.Ink(tone);
        if(size>=19)t.Paint(TextBlock.FontFamilyProperty,"DisplayFace");
        return t;
    }
    // A natural-width label inside an Auto column or horizontal stack has
    // already been measured at its text width. Pixel rounding can take away
    // a fraction of a DIP. Do not lose several characters to an ellipsis.
    public static TextBlock Natural(string text,double size,string tone,bool strong=false)
    {
        var t=Text(text,size,tone,strong);
        t.TextTrimming=TextTrimming.None;
        return t;
    }

    public static TextBlock Body(string text,double size=13.5,string tone="Muted")
    {
        var t=Text(text,size,tone,false,true);t.LineHeight=Math.Round(size*1.48);return t;
    }
    public static Vector Glyph(string symbol,double size=18,string? tone=null)
    {
        var v=new Vector{Symbol=symbol,Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center,Focusable=false,IsHitTestVisible=false};
        if(tone!=null)v.Ink(tone);return v;
    }
    public static Border Card(UIElement? child=null,double pad=0,string bg="Surface",double radius=15,string? stroke="Stroke")
    {
        var c=new CardBorder{Child=child,Padding=new Thickness(pad),CornerRadius=new CornerRadius(radius),BorderThickness=stroke==null?Zero:new Thickness(1)};
        c.Paint(Border.BackgroundProperty,bg);if(stroke!=null)c.Paint(Border.BorderBrushProperty,stroke);return c;
    }
    public static Border Box(string icon,string ink="Accent",string back="Tint",double size=38,double glyph=20)
    {var b=Card(Glyph(icon,glyph,ink).Center(),0,back,size*.29,null);b.Width=size;b.Height=size;b.VerticalAlignment=VerticalAlignment.Center;return b;}
    public static Border Pill(string value,string color="AccentInk",string bg="Tint",string icon="")
    {
        var text=icon.Length==0?Text(value,12,color,true):Natural(value,12,color,true);
        var b=Card(icon.Length==0?text:Line(Glyph(icon,14,color).Pad(0,0,5),text),0,bg,7,null);
        b.HorizontalAlignment=HorizontalAlignment.Left;b.VerticalAlignment=VerticalAlignment.Center;b.Padding=new Thickness(9,4,9,4);return b;
    }
    public static Border Divider(double margin=0)=>new Border{Height=1,Margin=new Thickness(0,margin,0,margin)}.Paint(Border.BackgroundProperty,"Divider");
    public static ActionButton Btn(string label,Action? action=null,string icon="",string style="Basic",double size=17)
    {
        var button=new ActionButton{Style=Style(style)}.NameAs(label);
        button.Content=icon.Length==0?label:Line(Glyph(icon,size).Pad(0,0,8),new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
        if(action!=null)button.Click+=(_,_)=>action();
        return button;
    }
    public static ActionButton Icon(string icon,string title,Action? action=null,double size=18)
    {
        var b=Btn(title,action,style:"IconButton").Hint(title);
        b.Content=Glyph(icon,size);return b;
    }
    public static void SetButton(ActionButton b,string label,string icon="")
    {
        if(icon==""&&Equals(b.Content,label))return;
        if(icon!=""&&b.Content is StackPanel parts&&parts.Children.Count==2&&
           parts.Children[0] is Vector symbol&&parts.Children[1] is TextBlock title)
        {
            if(symbol.Symbol!=icon)symbol.Symbol=icon;
            if(title.Text!=label)title.Text=label;
            b.NameAs(label);return;
        }
        b.Content=icon.Length==0?label:Line(Glyph(icon,17).Pad(0,0,8),new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center});
        b.NameAs(label);
    }
    public static void OnOff(ActionButton button,bool active,string yes="Tint",string normal="Clear")
    {
        bool navigation=yes=="NavPick";
        button.Paint(Control.BackgroundProperty,active?(navigation?"NavPlate":yes):normal);
        button.Paint(Control.ForegroundProperty,active?"AccentInk":"Secondary");
        button.Paint(ActionButton.HotBrushProperty,navigation?(active?"NavHot":"NavHover"):(active?"NavPick":"Hover"));
        // Navigation already has a moving rail. Other choices need a shape even
        // when Windows assigns the same system color to several surfaces.
        button.ChoiceIndicator=active&&!navigation;
        if(!navigation)AutomationProperties.SetItemStatus(button,active?"Выбрано":"");
        button.FontWeight=navigation?(active?FontWeights.SemiBold:FontWeights.Normal):FontWeights.Medium;
    }
    public static ScrollViewer Scroll(UIElement view,bool reserve=false)
    {
        var scroll=new ScrollViewer{Content=view,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=reserve?ScrollBarVisibility.Visible:ScrollBarVisibility.Auto,Focusable=false,
            PanningMode=PanningMode.VerticalOnly};
        SmoothScroll.Install(scroll);
        return scroll;
    }
    public static T? Descendant<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T child)return child;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            if(Descendant<T>(VisualTreeHelper.GetChild(root,i)) is { } item)return item;
        return null;
    }
    public static T? Parent<T>(DependencyObject? child) where T:DependencyObject
    {
        while(child!=null)
        {
            if(child is T found)return found;
            child=child is Visual?VisualTreeHelper.GetParent(child):LogicalTreeHelper.GetParent(child);
        }
        return null;
    }
    public static Border Search(string hint,out TextBox input,Action<string> changed)
    {
        var host=Cols(34,-1,33);
        host.Put(Glyph("search",18,"Muted").Center());
        var ghost=host.Put(Text(hint,13.5,"Tertiary"),1);
        ghost.IsHitTestVisible=false;
        var box=host.Put(new TextBox{Name="SearchBox",VerticalContentAlignment=VerticalAlignment.Center}.NameAs(hint),1);
        var clear=host.Put(Icon("close","Очистить поиск",()=>{box.Clear();box.Focus();},14).Show(false),2);
        // Keep the trailing slot reserved, whether the query is empty or not.
        // Tab can reach the clear action; return focus before hiding its owner.
        clear.Width=30;clear.Height=30;
        var cue=new Border{VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(7,0,7,-1),
            IsHitTestVisible=false,CornerRadius=new CornerRadius(1)};
        host.Children.Add(cue);Grid.SetColumnSpan(cue,3);
        var frame=Card(host,0,"Field",9,"Stroke");
        frame.Height=38;
        object? briefHint=null;
        frame.SizeChanged+=(_,_)=>{
            bool narrow=frame.ActualWidth<206;
            ghost.Text=narrow?"Поиск":hint;
            if(narrow&&box.ToolTip==null)briefHint=box.Hint(hint).ToolTip;
            if(!narrow&&briefHint!=null)
            {
                if(ReferenceEquals(box.ToolTip,briefHint))box.Hint("");
                briefHint=null;
            }
        };
        frame.PreviewMouseLeftButtonDown+=(_,e)=>{if(Parent<ActionButton>(e.OriginalSource as DependencyObject)==null)box.Focus();};
        box.TextChanged+=(_,_)=>{
            bool filled=box.Text.Length!=0;
            if(!filled&&clear.IsKeyboardFocused)box.Focus();
            ghost.Show(!filled);
            clear.Show(filled);
            changed(box.Text);
        };
        void SearchFocus()
        {
            bool active=frame.IsKeyboardFocusWithin,hover=frame.IsEnabled&&frame.IsMouseOver;
            frame.Paint(Motion.EdgeProperty,active?"Accent":hover?"Scroll":"Stroke");
            frame.Paint(Motion.FillProperty,active||hover?"Surface":"Field");
            cue.Height=active?2:1;
            cue.Paint(Motion.FillProperty,active?"Accent":"Scroll");
        }
        SearchFocus();
        frame.IsKeyboardFocusWithinChanged+=(_,_)=>SearchFocus();
        frame.MouseEnter+=(_,_)=>SearchFocus();
        frame.MouseLeave+=(_,_)=>SearchFocus();
        frame.IsEnabledChanged+=(_,_)=>SearchFocus();
        input=box;
        return frame;
    }
    public static Image Brand(double size=31)
    {
        var b=new BitmapImage(new Uri("pack://application:,,,/Assets/Brand.png"));
        var image=new Image{Source=b,Width=size,Height=size,Stretch=Stretch.Uniform};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
    static readonly Dictionary<string,BitmapSource> images=[];
    public static BitmapSource? PhoneImage(string product)
    {
        if(!Regex.IsMatch(product,@"^iPhone\d{1,3},\d{1,3}$"))return null;
        if(images.TryGetValue(product,out var img))return img;
        try
        {
            using var s=typeof(Ui).Assembly.GetManifestResourceStream("CarrierSelector.front."+product.Replace(',','_'));
            if(s==null)return null;
            var image=new BitmapImage();image.BeginInit();image.StreamSource=s;image.CacheOption=BitmapCacheOption.OnLoad;
            image.EndInit();image.Freeze();
            return images[product]=image;
        }
        catch(Exception ex) when(ex is IOException or NotSupportedException or UnauthorizedAccessException or FormatException){return null;}
    }
    public static string Files(int n)=> n%100 is 11 or 12 or 13 or 14?"пакетов":(n%10) switch{1=>"пакет", 2 or 3 or 4=>"пакета",_=>"пакетов"};
    public static string SizeString(long bytes)=>bytes>=1000000?$"{bytes/1e6:0.0} МБ":bytes>=1000?$"{bytes/1e3:0.0} КБ":$"{bytes} Б";
    public static string Clock(TimeSpan t)=>t.TotalHours>=1?$"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}":$"{(int)t.TotalMinutes}:{t.Seconds:00}";
    public static string Slot(string slot)=>slot=="kOne"?"SIM 1":"SIM 2";
    public static string ModelName(string product,PhoneModel[] phones)=>phones.FirstOrDefault(x=>x.Product==product)?.Label??(product.StartsWith("iPad",StringComparison.Ordinal)?"iPad":"iPhone");
}

internal sealed class SmoothScroll
{
    static readonly ConditionalWeakTable<ScrollViewer,SmoothScroll> Instances=[];
    readonly ScrollViewer scroll;
    // Integrate overlapping wheel pulses instead of restarting a cubic ease
    // with an abrupt change of speed on every notch. Short, precise deltas
    // settle sooner than a wheel detent. A change of direction cancels the tail.
    readonly record struct Pulse(long Start,double Distance,double Seconds,bool Retimed=false)
    {
        // A short compositor stall should not spend the entire gesture in
        // one step. Recover once, leaving a bounded tail. After a long stall
        // or a second interruption, settle instead of replaying old input.
        public Pulse AfterGap(long last,long now)
        {
            long from=Math.Max(last,Start);
            long ticks=now-from;
            if(Retimed||ticks<Stopwatch.Frequency*40/1000||ticks>Stopwatch.Frequency*320/1000)return this;
            return this with{Start=Start+ticks-Stopwatch.Frequency*22/1000,Retimed=true};
        }

        public double Remaining(long now)
        {
            double t=Math.Clamp(Stopwatch.GetElapsedTime(Start,now).TotalSeconds/Seconds,0,1);
            // Integral of a continuous velocity curve. The flat middle keeps
            // multiple detents predictable. Both ends have zero velocity and
            // zero acceleration so a final sub-pixel correction is invisible.
            const double enter=.16,leave=.38,area=1-(enter+leave)/2;
            static double Ramp(double x)=>x*x*x*(1-.5*x);
            double remain=t<enter?1-enter*Ramp(t/enter)/area:
                t>1-leave?leave*Ramp((1-t)/leave)/area:(1-t-leave/2)/area;
            return Distance*remain;
        }
    }
    readonly List<Pulse> pulses=new(8);
    double goal;
    double? unpaintedOffset;
    bool offsetQueued;
    bool inProgress;
    TimeSpan previousPresentation=TimeSpan.MinValue;
    long lastArrange;
    long generation;
    DispatcherTimer? backupFrame;
    // Rendering can go quiet after a long measure pass on a busy dispatcher.
    // The timer is alive only for a wheel gesture, and skips work on regular frames.
    void FallbackFrame(object? sender,EventArgs e)
    {
        if(!inProgress||!scroll.IsVisible){Stop();return;}
        // Avoid two updates on the same tick. Keep the fallback within one
        // 60 Hz frame so a missed composition tick does not stall a gesture.
        if(lastArrange>0&&Stopwatch.GetElapsedTime(lastArrange).TotalMilliseconds<10)return;
        Paint(this,EventArgs.Empty);
    }
    static SmoothScroll For(ScrollViewer v)=>Instances.GetValue(v,x=>new SmoothScroll(x));
    public static void Install(ScrollViewer v)=>_=For(v);
    public static void Cancel(ScrollViewer v)=>For(v).Interrupt();
    public static long Epoch(ScrollViewer v)=>For(v).generation;
    public static bool Running(ScrollViewer v)=>For(v).inProgress;
    SmoothScroll(ScrollViewer v)
    {
        scroll=v;
        v.PreviewMouseWheel+=Wheel;
        v.PreviewMouseDown+=(_,_)=>Interrupt();
        v.PreviewKeyDown+=(_,_)=>Interrupt();
        v.Unloaded+=(_,_)=>Interrupt();
        v.IsVisibleChanged+=(_,_)=>{if(!v.IsVisible)Interrupt();};
    }
    void Wheel(object sender,MouseWheelEventArgs e)
    {
        if(e.Handled || (Keyboard.Modifiers & ModifierKeys.Control)!=0 ||scroll.ScrollableHeight<=0
           ||Ui.Parent<ScrollViewer>(e.OriginalSource as DependencyObject)!=scroll)return;
        int lines=SystemParameters.WheelScrollLines;
        if(lines==0){e.Handled=true;return;}
        double step=lines<0?scroll.ViewportHeight:Math.Min(scroll.ViewportHeight,lines*31.0);
        generation++;
        var current=scroll.VerticalOffset;
        double delta=-e.Delta/120d*step;
        double basis=inProgress?goal:unpaintedOffset??current;
        // A reversal should cancel the visible glide. Before a first frame
        // actually moved, its opposite deltas belong to the same gesture.
        // Use the pending destination for clamping, but animate the net
        // distance from the position still on screen.
        double origin=basis;
        if(inProgress&&pulses.Count>0&&delta*pulses[^1].Distance<0)
        {
            if(lastArrange!=0)basis=current;
            origin=current;
            Stop();
        }
        goal=Math.Clamp(basis+delta,0,scroll.ScrollableHeight);
        e.Handled=true;
        if(!Palette.Animate)
        {
            Stop();
            // ScrollViewer consumes commands during layout. Several high
            // resolution wheel events can precede its next VerticalOffset.
            unpaintedOffset=goal;
            scroll.ScrollToVerticalOffset(goal);
            if(!offsetQueued)
            {
                offsetQueued=true;
                scroll.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>
                {
                    offsetQueued=false;
                    unpaintedOffset=null;
                });
            }
            return;
        }
        if(goal==origin)return;
        long stamp=Stopwatch.GetTimestamp();
        // Detents and high-resolution trackpads share a physical target.
        double duration=Math.Abs((double)e.Delta)>=120?.184:.106;
        if(pulses.Count>0&&Stopwatch.GetElapsedTime(pulses[^1].Start,stamp).TotalMilliseconds<3)
            pulses[^1]=pulses[^1] with{Distance=pulses[^1].Distance+goal-origin};
        else pulses.Add(new Pulse(stamp,goal-origin,duration));
        BeginFrames();
    }
    // Called after expanding a section. Scroll only by the missing distance,
    // keeping its button in view. Navigation or fresh input cancels the request.
    internal static void RevealSection(FrameworkElement button,FrameworkElement panel)
    {
        if(Ui.Parent<ScrollViewer>(button) is not {} view||!button.IsVisible||
            view.CanContentScroll||Running(view))return;
        double before=view.VerticalOffset;
        long epoch=Epoch(view);
        view.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>
        {
            if(!panel.IsVisible||!button.IsVisible||Ui.Parent<ScrollViewer>(panel)!=view||
                Ui.Parent<ScrollViewer>(button)!=view||epoch!=Epoch(view)||
                Math.Abs(before-view.VerticalOffset)>1||Running(view))return;
            double top=button.TranslatePoint(new Point(),view).Y;
            if(top>=view.ViewportHeight||top+button.ActualHeight<=0)return;
            double bottom=panel.TranslatePoint(new Point(),view).Y+panel.ActualHeight;
            double delta=Math.Min(top-6,bottom-view.ViewportHeight+10);
            if(delta<=1)return;
            var state=For(view);
            double target=Math.Min(view.ScrollableHeight,view.VerticalOffset+delta);
            if(target-view.VerticalOffset<=1)return;
            state.Interrupt();
            if(!Palette.Animate){view.ScrollToVerticalOffset(target);return;}
            state.goal=target;
            state.pulses.Add(new Pulse(Stopwatch.GetTimestamp(),target-view.VerticalOffset,.195));
            state.BeginFrames();
        });
    }
    void BeginFrames()
    {
        if(!inProgress)
        {
            inProgress=true;
            CompositionTarget.Rendering+=Paint;
            if(backupFrame==null)
            {
                backupFrame=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(8)};
                backupFrame.Tick+=FallbackFrame;
            }
            backupFrame.Start();
        }
    }
    void Paint(object? s,EventArgs e)
    {
        // WPF can call Rendering repeatedly for a single composition timestamp.
        // Reissuing the same scroll command there creates a measure/render loop.
        if(e is RenderingEventArgs frame)
        {
            if(frame.RenderingTime==previousPresentation)return;
            previousPresentation=frame.RenderingTime;
        }
        PaintAt(Stopwatch.GetTimestamp());
    }
#if QA
    internal static long GestureStamp(ScrollViewer viewer)=>For(viewer).pulses[0].Start;
    internal static void SampleAt(ScrollViewer viewer,long when)=>For(viewer).PaintAt(when);
    internal static double Fraction(double t)
    {
        long hz=Stopwatch.Frequency;
        return 1-new Pulse(hz,1,1).Remaining(hz+(long)Math.Round(t*hz));
    }
#endif
    void PaintAt(long now)
    {
        if(!inProgress)return;
        if(lastArrange>0&&Stopwatch.GetElapsedTime(lastArrange,now).TotalMilliseconds<3.6)return;
        double offset=goal;
        for(int i=pulses.Count-1;i>=0;i--)
        {
            var pulse=pulses[i].AfterGap(lastArrange,now);
            if(pulse.Start!=pulses[i].Start)pulses[i]=pulse;
            double left=pulse.Remaining(now);
            if(left==0)pulses.RemoveAt(i);
            else offset-=left;
        }
        bool done=pulses.Count==0||!Palette.Animate;
        var requested=Math.Clamp(done?goal:offset,0,scroll.ScrollableHeight);
        if(done)Stop();
        // Submit at most one command for this frame. Settle at the exact logical
        // destination to avoid accumulating rounding errors on scaled displays.
        double threshold=done?.001:Math.Min(.32,.44/VisualTreeHelper.GetDpi(scroll).DpiScaleY);
        if(Math.Abs(scroll.VerticalOffset-requested)<threshold)return;
        if(!done)lastArrange=now;
        scroll.ScrollToVerticalOffset(requested);
    }
    void Interrupt(){generation++;unpaintedOffset=null;Stop();}
    void Stop()
    {
        if(inProgress)CompositionTarget.Rendering-=Paint;
        backupFrame?.Stop();
        inProgress=false;pulses.Clear();lastArrange=0;previousPresentation=TimeSpan.MinValue;
    }
}
