using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls;

namespace CarrierSelector;

// Resource tokens are shared by all surfaces, including transient panels.
internal static class Palette
{
    internal static bool Dark {get; private set;}
    internal static bool Animate {get;private set;}
    internal static bool Compact {get; private set;}
    internal static bool SystemDark()
    {
        try{return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme",1) is 0;}
        catch(Exception){return false;}
    }
    public static SolidColorBrush Brush(string key)=>(SolidColorBrush)Application.Current.FindResource(key);
    public static Color Color(string key)=>Brush(key).Color;
    public static void Apply(Preferences p)
    {
        bool high=SystemParameters.HighContrast;
        Dark=high?SystemColors.WindowColor.R<128:p.Theme=="dark" || p.Theme=="system" && SystemDark();
        Compact=p.Compact;
        Animate=!high && p.Animations && SystemParameters.ClientAreaAnimation;
        var app=Application.Current.Resources;
        void Set(string key,string day,string night,Color? contrast=null)
        {
            var c=high && contrast.HasValue?contrast.Value:(Color)ColorConverter.ConvertFromString("#"+(Dark?night:day));
            if(app[key] is SolidColorBrush active&&active.Color==c)return;
            var brush=new SolidColorBrush(c);brush.Freeze();
            app[key]=brush;
        }
        var bg=SystemColors.WindowColor;
        var fg=SystemColors.WindowTextColor;
        var hi=SystemColors.HighlightColor;
        var ht=SystemColors.HighlightTextColor;
        Set("Page","F5F7FB","17191F",bg);
        Set("Rail","EEF2F9","13151B",bg);
        Set("Surface","FFFFFF","22252E",bg);
        Set("Raised","FFFFFF","292C36",bg);
        Set("Field","F4F6FA","1C1F27",bg);
        Set("Subtle","F8F9FC","1D2028",bg);
        Set("Stroke","E2E6EF","323642",fg);
        Set("Divider","EBEEF5","303441",fg);
        Set("Frame","D4DAE7","414651",fg);
        Set("Ink","141C30","F2F4FE",fg);
        Set("Secondary","414C65","CED4E3",fg);
        Set("Muted","5C6882","A1ABC0",fg);
        Set("Tertiary","687691","99A3B9",fg);
        Set("Icon","53617D","B3BDD2",fg);
        Set("Accent","3559DF","8BA6FF",fg);
        Set("AccentInk","2F50D2","9AB2FF",fg);
        Set("Action","365BE5","476BE8",hi);
        Set("OverAction","284CD3","5476EF",hi);
        Set("ActionText","FFFFFF","FFFFFF",ht);
        Set("Tint","E9EFFF","293554",bg);
        Set("Hint","F3F6FF","202A41",bg);
        Set("NavPick","DBE5FF","293658",bg);
        Set("NavHover","E5EAF4","212531",bg);
        Set("Hover","F1F4FA","2D3240",bg);
        Set("Pressed","E6EAF3","353B4A",hi);
        Set("Good","0B7857","59D6AA",fg);
        Set("GoodTint","E0F7EF","143C36",bg);
        Set("Danger","C33246","FF8697",fg);
        Set("DangerTint","FFF0F1","47242D",bg);
        Set("Warning","996112","F3C16A",fg);
        Set("WarningTint","FFF5DF","41351F",bg);
        Set("International","187390","66D7E8",fg);
        Set("InternationalTint","E2F5FB","193747",bg);
        Set("Purple","7048C5","BFABFF",fg);
        Set("PurpleTint","EFEAFE","3A3054",bg);
        Set("Scroll","ABB5C8","606A80",fg);
        Set("ScrollOver","7A88A4","93A1BA",fg);
        Set("Clear","00000000","00000000");
        Set("White","FFFFFF","FFFFFF");
        Set("Shadow","162447","090B11");
        Set("Night","151B35","141B35");
        Set("Hero","344ED2","344ED2");
        void Use(string key,object value){if(!Equals(app[key],value))app[key]=value;}
        Use("RowHeight",p.Compact?44d:53d);
        Use("NavHeight",p.Compact?38d:43d);
        Use("PopupEffect",Animate?System.Windows.Controls.Primitives.PopupAnimation.Fade:System.Windows.Controls.Primitives.PopupAnimation.None);
        Use("MotionDuration",new Duration(TimeSpan.FromMilliseconds(Animate?125:0)));
        if(!app.Contains("Typeface"))app["Typeface"]=new FontFamily("Segoe UI Variable Text, Segoe UI, Arial");
        if(!app.Contains("DisplayFace"))app["DisplayFace"]=new FontFamily("Segoe UI Variable Display, Segoe UI, Arial");
    }
}
internal static class Motion
{
    public static void Fade(UIElement view,bool move=true,bool enter=true,int ms=205)
    {
        view.BeginAnimation(UIElement.OpacityProperty,null);
        if(!Palette.Animate)return;
        var ease = new CubicEase{EasingMode=EasingMode.EaseOut};
        var fade=new DoubleAnimation(enter?0:.58,1,TimeSpan.FromMilliseconds(ms)){EasingFunction=ease,FillBehavior=FillBehavior.Stop};
        view.BeginAnimation(UIElement.OpacityProperty,fade);
        if(!move)return;
        var offset=new TranslateTransform();
        view.RenderTransform=offset;
        offset.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(enter?9:4,0,TimeSpan.FromMilliseconds(ms+45)){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
    }
    public static void Pan(FrameworkElement view,double offset)
    {
        if(!Palette.Animate)return;
        var pan=new TranslateTransform();
        view.RenderTransform=pan;
        pan.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(offset,0,TimeSpan.FromMilliseconds(211)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    public static void Spin(UIElement view,bool start)
    {
        if(view.RenderTransform is RotateTransform rt)rt.BeginAnimation(RotateTransform.AngleProperty,null);
        if(!start||!Palette.Animate){view.RenderTransform=Transform.Identity;return;}
        view.RenderTransformOrigin=new Point(.5,.5);
        var spin=new RotateTransform();
        view.RenderTransform=spin;
        var anim=new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(1150)){RepeatBehavior=RepeatBehavior.Forever};
        spin.BeginAnimation(RotateTransform.AngleProperty,anim);
    }
}
