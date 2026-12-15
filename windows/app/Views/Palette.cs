using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;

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
    public static Color Color(string key)=>(Color)Brush(key).GetAnimationBaseValue(SolidColorBrush.ColorProperty);
    public static void Apply(Preferences p,bool transition=false)
    {
        bool previous=Dark,wasMoving=Animate;
        bool high=SystemParameters.HighContrast;
        Dark=high?SystemColors.WindowColor.R<128:p.Theme=="dark" || p.Theme=="system" && SystemDark();
        Compact=p.Compact;
        Animate=!high && p.Animations && SystemParameters.ClientAreaAnimation;
        if(wasMoving!=Animate)Motion.PreferenceChanged();
        bool blend=transition&&previous!=Dark&&Animate&&wasMoving;
        var app=Application.Current.Resources;
        void Set(string key,string day,string night,Color? contrast=null)
        {
            var c=high && contrast.HasValue?contrast.Value:(Color)ColorConverter.ConvertFromString("#"+(Dark?night:day));
            var prior=app[key] as SolidColorBrush;
            if(prior!=null&&(Color)prior.GetAnimationBaseValue(SolidColorBrush.ColorProperty)==c)return;
            app[key]=Motion.Blend(prior?.Color??c,c,blend?205:0,true);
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
        // These are alpha layers over the title bar, not opaque substitutes for it.
        Set("CaptionWash","24000000","30FFFFFF",hi);
        Set("CloseWash","C42B1C","C42B1C",hi);
        Set("CloseInk","FFFFFF","FFFFFF",ht);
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
        if(!app.Contains("Typeface"))app["Typeface"]=new FontFamily(WindowsDesktop.Current.BodyFont);
        if(!app.Contains("DisplayFace"))app["DisplayFace"]=new FontFamily(WindowsDesktop.Current.TitleFont);
    }
}
