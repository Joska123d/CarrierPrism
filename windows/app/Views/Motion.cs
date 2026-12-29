using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Runtime.CompilerServices;

namespace CarrierSelector;

// One animation owns one visual property. Its base value is always the destination.
// Interruptions start at the actual displayed value, even on a quick reversal.
public static partial class Motion
{
    internal const int Hover=148, Leave=184, Press=86, Release=178, Switch=204, Travel=244;
    static readonly IEasingFunction Ease=Curve(new QuadraticEase{EasingMode=EasingMode.EaseOut});
    static readonly IEasingFunction Soft=Curve(new SineEase{EasingMode=EasingMode.EaseInOut});
    static readonly IEasingFunction Glide=Curve(new CubicEase{EasingMode=EasingMode.EaseOut});
    static IEasingFunction Curve(EasingFunctionBase easing){easing.Freeze();return easing;}
    readonly record struct Key(IAnimatable Object,DependencyProperty Property);
    sealed record Transition(AnimationClock Clock,Action? Finished,long Deadline);
    static readonly Dictionary<Key,Transition> active=[];
    internal static int Count=>active.Count;

    // WPF can stop producing frames while a window is obscured. Normal clocks
    // own their completion. One shared dispatcher timer bounds the lifetime of
    // unfinished transitions; no rendering hook, worker thread or idle polling.
    static readonly System.Windows.Threading.DispatcherTimer deadlineTimer=CreateDeadlineTimer();
    static long earliest;
    static System.Windows.Threading.DispatcherTimer CreateDeadlineTimer()
    {
        var timer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background);
        timer.Tick+=(_,_)=>Expire();
        return timer;
    }
    static void Arm(long expires)
    {
        if(deadlineTimer.IsEnabled&&earliest<=expires)return;
        earliest=expires;
        deadlineTimer.Interval=TimeSpan.FromMilliseconds(Math.Max(1,expires-Environment.TickCount64));
        deadlineTimer.Start();
    }
    static void Clear(Key key)
    {
        if(!active.Remove(key))return;
        if(active.Count==0)deadlineTimer.Stop();
        key.Object.ApplyAnimationClock(key.Property,null);
    }
    static void Complete(Key key,AnimationClock clock)
    {
        // A gesture or a completion callback can supersede an earlier clock.
        if(!active.TryGetValue(key,out var current)||!ReferenceEquals(current.Clock,clock))return;
        Clear(key);
        current.Finished?.Invoke();
    }
    static void Expire()
    {
        deadlineTimer.Stop();
        long now=Environment.TickCount64;
        foreach(var (key,item) in active.ToArray())
            if(item.Deadline<=now)Complete(key,item.Clock);
        if(active.Count>0)Arm(active.Values.Min(x=>x.Deadline));
    }
    static void Run(Key key,AnimationTimeline timeline,Action? finished=null)
    {
        timeline.FillBehavior=FillBehavior.Stop;
        var clock=timeline.CreateClock();
        long expires=Environment.TickCount64+(long)Math.Ceiling(timeline.Duration.TimeSpan.TotalMilliseconds)+48;
        active[key]=new(clock,finished,expires);
        clock.Completed+=(_,_)=>Complete(key,clock);
        key.Object.ApplyAnimationClock(key.Property,clock,HandoffBehavior.SnapshotAndReplace);
        if(active.TryGetValue(key,out var current)&&ReferenceEquals(current.Clock,clock))Arm(expires);
    }

    internal static void FinishAll()
    {
        foreach(var (key,item) in active.ToArray())Complete(key,item.Clock);
    }
    internal static void To<T>(T target,DependencyProperty property,double end,int ms,
             double? from=null,Action? finished=null,bool soft=false)
             where T:DependencyObject,IAnimatable
    {
        var key=new Key(target,property);
        bool animate=Palette.Animate&&ms>0;
        var basis=(double)target.GetAnimationBaseValue(property);
        if(animate&&from==null&&finished==null&&basis==end&&active.ContainsKey(key))return;
        double start=from??(double)target.GetValue(property);
        // These are dedicated visual-layer properties, never the source binding.
        // SetCurrentValue would be discarded when a WPF animation clock is removed.
        if(basis!=end)target.SetValue(property,end);
        if(!animate||Math.Abs(end-start)<.0001)
        {
            Clear(key);finished?.Invoke();return;
        }
        var ease=soft?Soft:ms>=Travel?Glide:Ease;
        Run(key,new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(ms)){EasingFunction=ease},finished);
    }

    internal static SolidColorBrush Blend(Color from,Color to,int ms)
    {
        // Transparent and Clear have different RGB channels. Interpolate only
        // alpha at that endpoint to avoid a grey flash on either background.
        if(from.A==0)from=Color.FromArgb(0,to.R,to.G,to.B);
        if(to.A==0)to=Color.FromArgb(0,from.R,from.G,from.B);
        var brush=new SolidColorBrush(to);
        if(from==to||!Palette.Animate||ms<=0){brush.Freeze();return brush;}
        var key=new Key(brush,SolidColorBrush.ColorProperty);
        Run(key,new ColorAnimation(from,to,TimeSpan.FromMilliseconds(ms)){EasingFunction=Ease},
            ()=>{if(brush.CanFreeze)brush.Freeze();});
        return brush;
    }

    // Template layers can animate a selection, hover, check mark or focus ring
    // without modifying the control, its hit area, layout slot, or its bindings.
    public static readonly DependencyProperty LevelProperty=DependencyProperty.RegisterAttached(
        "Level",typeof(double),typeof(Motion),new PropertyMetadata(1d,LevelChanged));
    public static double GetLevel(DependencyObject obj)=>(double)obj.GetValue(LevelProperty);
    public static void SetLevel(DependencyObject obj,double value)=>obj.SetValue(LevelProperty,value);
    static void LevelChanged(DependencyObject obj,DependencyPropertyChangedEventArgs e)
    {
        if(obj is not FrameworkElement el)return;
        double next=(double)e.NewValue;
        int ms=el.IsLoaded&&el.IsVisible?(next>=el.Opacity?Hover:Leave):0;
        To(el,UIElement.OpacityProperty,next,ms);
    }
    public static readonly DependencyProperty AngleProperty=DependencyProperty.RegisterAttached(
        "Angle",typeof(double),typeof(Motion),new PropertyMetadata(0d,AngleChanged));
    public static double GetAngle(DependencyObject obj)=>(double)obj.GetValue(AngleProperty);
    public static void SetAngle(DependencyObject obj,double value)=>obj.SetValue(AngleProperty,value);
    static void AngleChanged(DependencyObject obj,DependencyPropertyChangedEventArgs e)
    {
        if(obj is not FrameworkElement el)return;
        if(el.RenderTransform is not RotateTransform rotation||rotation.IsFrozen)
        {
            rotation=new RotateTransform();
            el.RenderTransformOrigin=new Point(.5,.5);
            el.RenderTransform=rotation;
        }
        To(rotation,RotateTransform.AngleProperty,(double)e.NewValue,el.IsVisible?Switch:0);
    }
    public static readonly DependencyProperty FillProperty=DependencyProperty.RegisterAttached(
        "Fill",typeof(Brush),typeof(Motion),new PropertyMetadata(null,BrushChanged));
    public static Brush? GetFill(DependencyObject obj)=>(Brush?)obj.GetValue(FillProperty);
    public static void SetFill(DependencyObject obj,Brush? value)=>obj.SetValue(FillProperty,value);
    public static readonly DependencyProperty EdgeProperty=DependencyProperty.RegisterAttached(
        "Edge",typeof(Brush),typeof(Motion),new PropertyMetadata(null,BrushChanged));
    public static Brush? GetEdge(DependencyObject obj)=>(Brush?)obj.GetValue(EdgeProperty);
    public static void SetEdge(DependencyObject obj,Brush? value)=>obj.SetValue(EdgeProperty,value);
    static void BrushChanged(DependencyObject obj,DependencyPropertyChangedEventArgs e)
    {
        if(obj is not Border b)return;
        var dp=e.Property==FillProperty?Border.BackgroundProperty:Border.BorderBrushProperty;
        Brush? to=(Brush?)e.NewValue;
        if(Palette.Animate&&!Palette.Switching&&b.IsLoaded&&b.IsVisible&&to is SolidColorBrush {IsFrozen:true} next&&
           b.GetValue(dp) is SolidColorBrush old&&old.Color!=next.Color)
            to=Blend(old.Color,next.Color,next.Color.A==0?Leave:Hover);
        b.SetValue(dp,to);
    }

    static TranslateTransform Offset(UIElement view)
    {
        if(view.RenderTransform is TranslateTransform t&&!t.IsFrozen)return t;
        var shift=new TranslateTransform();
        view.RenderTransform=shift;
        return shift;
    }
    internal static void Fade(UIElement view,bool move=true,bool enter=true,int ms=205)
    {
        var key=new Key(view,UIElement.OpacityProperty);
        // Rapid changes of a selection must not repeatedly blank its details.
        // A surface should be legible from the first frame. Avoid a full
        // blank flash when stepping through pages with the keyboard.
        var start=enter?.26:.79;
        if(active.ContainsKey(key))start=Math.Max(start,view.Opacity);
        To(view,UIElement.OpacityProperty,1,ms,start);
        if(!move)return;
        var slide=Offset(view);
        To(slide,TranslateTransform.YProperty,0,ms+40,
            active.ContainsKey(new(slide,TranslateTransform.YProperty))?slide.Y:enter?6:2.5);
    }
    internal static void Pan(FrameworkElement view,double offset)
    {
        var slide=Offset(view);
        To(slide,TranslateTransform.XProperty,0,Travel,Math.Clamp(slide.X+offset,-180,180));
    }
    internal static void IconChange(Vector glyph,string symbol,bool turn)
    {
        if(glyph.Symbol==symbol)return;
        glyph.Symbol=symbol;
        if(!glyph.IsVisible||!Palette.Animate)return;
        glyph.RenderTransformOrigin=new Point(.5,.5);
        if(turn)
        {
            var rotate=new RotateTransform();
            glyph.RenderTransform=rotate;
            To(rotate,RotateTransform.AngleProperty,0,Travel,symbol=="sun"?-52:52);
        }
        To(glyph,UIElement.OpacityProperty,1,Release,.38);
    }

    // Detaching an infinite animation alone may leave the time manager
    // scheduling frames until the next GC. Stop the root clock explicitly.
    internal static void Repeat(Animatable target,DependencyProperty property,
        ref AnimationClock? loop,DoubleAnimation? animation=null)
    {
        if(loop is {} old)
        {
            loop=null;
            old.Controller?.Remove();
            target.ApplyAnimationClock(property,null);
        }
        if(animation==null)return;
        animation.RepeatBehavior=RepeatBehavior.Forever;
        loop=animation.CreateClock();
        target.ApplyAnimationClock(property,loop,HandoffBehavior.SnapshotAndReplace);
    }

    // A repeating clock only exists while its icon is on screen and active.
    sealed class Spinner
    {
        readonly UIElement icon;
        readonly RotateTransform rotation=new();
        AnimationClock? loop;
        bool spinning;
        internal bool Requested;
        internal Spinner(UIElement icon)
        {
            this.icon=icon;
            icon.IsVisibleChanged+=(_,_)=>Update();
        }
        internal void Update()
        {
            bool run=Requested&&icon.IsVisible&&Palette.Animate;
            if(run==spinning)return;
            spinning=run;
            if(!run)
            {
                var old=rotation.Angle%360;
                Repeat(rotation,RotateTransform.AngleProperty,ref loop);
                if(Palette.Animate&&icon.IsVisible&&old>1)
                    To(rotation,RotateTransform.AngleProperty,0,Release,old>180?old-360:old,
                        ()=>{if(!spinning)icon.RenderTransform=Transform.Identity;});
                else icon.RenderTransform=Transform.Identity;
                return;
            }
            double start=rotation.Angle;
            Clear(new(rotation,RotateTransform.AngleProperty));
            icon.RenderTransformOrigin=new Point(.5,.5);
            icon.RenderTransform=rotation;
            Repeat(rotation,RotateTransform.AngleProperty,ref loop,
                new DoubleAnimation(start,start+360,TimeSpan.FromMilliseconds(1120)));
        }
    }
    static readonly ConditionalWeakTable<UIElement,Spinner> spinners=[];
    internal static void Spin(UIElement view,bool start)
    {
        if(!start&&!spinners.TryGetValue(view,out _))return;
        var spinner=spinners.GetValue(view,static el=>new Spinner(el));
        spinner.Requested=start;
        spinner.Update();
    }
    internal static void PreferenceChanged()
    {
        if(!Palette.Animate)FinishAll();
        foreach(var pair in spinners)pair.Value.Update();
    }
}
