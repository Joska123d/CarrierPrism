using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;

namespace CarrierSelector;

// Resource tokens are shared by all surfaces, including transient panels.
internal static class Palette
{
    internal static bool Dark {get; private set;}
    static bool motionAllowed;
    internal static bool Suspended {get;private set;}
    internal static bool Animate=>motionAllowed&&!Suspended;
    internal static void SuspendVisuals(bool suspended)
    {
        if(Suspended==suspended)return;
        Suspended=suspended;
        Motion.PreferenceChanged();
    }
    internal static bool Compact {get; private set;}
    internal static bool SystemDark()
    {
        try{return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme",1) is 0;}
        catch(Exception){return false;}
    }
    public static SolidColorBrush Brush(string key)=>(SolidColorBrush)Application.Current.FindResource(key);
    public static Color Color(string key)=>(Color)Brush(key).GetAnimationBaseValue(SolidColorBrush.ColorProperty);
    internal static bool Switching {get;private set;}
    internal readonly record struct ContrastColors(Color Page,Color Ink,Color Action,Color Label);
#if QA
    internal static ContrastColors? TestContrast;
#endif
    static ContrastColors? SelectedContrast()
    {
#if QA
        if(TestContrast is {} test)return test;
#endif
        return SystemParameters.HighContrast?
            new(SystemColors.WindowColor,SystemColors.WindowTextColor,SystemColors.HighlightColor,SystemColors.HighlightTextColor):null;
    }
    internal static bool Contrast {get;private set;}
    static bool IsDark(Preferences p,ContrastColors? pair)=>pair is {} c?
        .2126*c.Page.ScR+.7152*c.Page.ScG+.0722*c.Page.ScB<.18:
        p.Theme=="dark" || p.Theme=="system" && SystemDark();
    internal static bool UseDark(Preferences p)=>IsDark(p,SelectedContrast());
    public static void Apply(Preferences p)
    {
        Switching=true;
        try{Install(p);}
        finally{Switching=false;}
    }
    static ResourceDictionary? colours;
    static void Install(Preferences p)
    {
        bool wasMoving=Animate;
        var pair=SelectedContrast();
        bool high=Contrast=pair.HasValue;
        Dark=IsDark(p,pair);
        Compact=p.Compact;
        motionAllowed=!high && p.Animations && SystemParameters.ClientAreaAnimation;
        if(wasMoving!=Animate)Motion.PreferenceChanged();
        var app=Application.Current.Resources;
        var palette=new ResourceDictionary();
        bool changed=false;
        void Set(string key,string day,string night,Color? contrast=null)
        {
            var c=high && contrast.HasValue?contrast.Value:(Color)ColorConverter.ConvertFromString("#"+(Dark?night:day));
            if(colours?[key] is SolidColorBrush prior&&prior.Color==c){palette[key]=prior;return;}
            var brush=new SolidColorBrush(c);brush.Freeze();
            palette[key]=brush;
            changed=true;
        }
        var bg=pair?.Page??default;
        var fg=pair?.Ink??default;
        var hi=pair?.Action??default;
        var ht=pair?.Label??default;
        Set("Page","F5F7FB","111520",bg);
        Set("Rail","EAF0FA","0C111C",bg);
        Set("RailMiddle","ECEFFA","141A2A",bg);
        Set("RailBase","E7F3F8","102030",bg);
        Set("NavPlate","FFFFFF","253858",bg);
        Set("NavEdge","CEDAF1","37496A",fg);
        Set("NavHot","F6FAFF","2D4264",bg);
        Set("Surface","FFFFFF","1A2232",bg);
        Set("Raised","FFFFFF","232D42",bg);
        Set("Field","F2F5FB","121927",bg);
        Set("Subtle","F8FAFE","171F2E",bg);
        Set("Stroke","DCE4F1","354158",fg);
        Set("Divider","E6ECF5","303B50",fg);
        Set("Frame","C8D3E5","4A5A72",fg);
        Set("Ink","121C32","F3F6FF",fg);
        Set("Secondary","36455F","D1DAEC",fg);
        Set("Muted","495C78","B3BFD4",fg);
        Set("Tertiary","52617C","A4B3CE",fg);
        Set("Icon","455978","BDCCE4",fg);
        Set("Accent","2C53D1","91B1FF",fg);
        Set("AccentInk","2045BB","ADC5FF",fg);
        Set("Action","2A51D5","9BBAFF",hi);
        Set("OverAction","1D3DBB","B4CCFF",hi);
        Set("ActionText","FFFFFF","0A1D44",ht);
        Set("Tint","E8EFFF","233756",bg);
        Set("Hint","F1F5FF","1F2D45",bg);
        Set("NavPick","DBE6FF","283D62",bg);
        Set("NavHover","DDE8FA","212E44",bg);
        Set("Hover","EDF2FB","2A364C",bg);
        // Keep a visible seam between a filled button and the keyboard ring.
        Set("Focus","143A9C","C7DCFF",fg);
        Set("FocusGap","FFFFFF","101723",bg);
        Set("DisabledFill","E9EEF6","273144",bg);
        Set("DisabledInk","555F72","ADB9CD",SystemParameters.HighContrast?SystemColors.GrayTextColor:fg);
        Set("FlagEdge","260B1A38","40E4EAFF",fg);
        Set("Pressed","E6EAF3","353B4A",hi);
        // These are alpha layers over the title bar, not opaque substitutes for it.
        Set("CaptionWash","24000000","30FFFFFF",hi);
        Set("CloseWash","C42B1C","C42B1C",hi);
        Set("Alert","BD3040","BD3040",hi);
        Set("OverAlert","A51D31","A51D31",hi);
        Set("CloseInk","FFFFFF","FFFFFF",ht);
        Set("Good","096E52","65DFB4",fg);
        Set("GoodTint","E0F7EF","143C36",bg);
        Set("Danger","B32440","FF97A8",fg);
        Set("DangerTint","FFF0F1","47242D",bg);
        Set("Warning","875212","F8C774",fg);
        Set("WarningTint","FFF5DF","41351F",bg);
        Set("International","126982","74DDEC",fg);
        Set("InternationalTint","E2F5FB","193747",bg);
        Set("Purple","7048C5","BFABFF",fg);
        Set("PurpleTint","EFEAFE","3A3054",bg);
        Set("Scroll","6F819E","8697B3",fg);
        Set("ScrollOver","445E83","BDCCE2",fg);
        Set("Clear","00000000","00000000");
        Set("White","FFFFFF","FFFFFF",fg);
        Set("HeroHover","E6EFFF","E6EFFF",fg);
        Set("HeroActionHot","20FFFFFF","20FFFFFF",bg);
        Set("Shadow","162447","090B11");
        Set("Night","151B35","141B35",bg);
        Set("Hero","344ED2","344ED2",bg);
        // Keep the upper edge continuous with the title bar. One immutable
        // brush for the entire rail, including redraws of the compact drawer.
        if(high)palette["RailFade"]=palette["Rail"];
        else if(!changed&&colours?["RailFade"] is LinearGradientBrush current)
            palette["RailFade"]=current;
        else
        {
            Color Read(string key)=>((SolidColorBrush)palette[key]).Color;
            var fade=new LinearGradientBrush(new GradientStopCollection
            {
                new(Read("Rail"),0),new(Read("RailMiddle"),.52),new(Read("RailBase"),1)
            },90);
            fade.Freeze();palette["RailFade"]=fade;
        }
        palette["SignalPanel"]=high?palette["Surface"]:
            !changed&&colours?["SignalPanel"] is DrawingBrush art?art:SignalArt.Lines(Dark);
        // The visual tree should observe the new set in a single notification.
        // Resolved brushes can be reused because they are immutable.
        if(changed||colours==null||!app.MergedDictionaries.Contains(colours))
        {
            int previous=colours==null?-1:app.MergedDictionaries.IndexOf(colours);
            if(previous<0)app.MergedDictionaries.Insert(0,palette);
            else app.MergedDictionaries[previous]=palette;
            colours=palette;
        }
        void Use(string key,object value){if(!Equals(app[key],value))app[key]=value;}
        Use("RowHeight",p.Compact?44d:53d);
        Use("NavHeight",p.Compact?38d:43d);
        // The palette can be rebuilt on a system theme change while the
        // window is minimized. Menus opened after restore need this setting.
        Use("PopupEffect",motionAllowed?System.Windows.Controls.Primitives.PopupAnimation.Fade:System.Windows.Controls.Primitives.PopupAnimation.None);
        if(!app.Contains("Typeface"))app["Typeface"]=new FontFamily(WindowsDesktop.Current.BodyFont);
        if(!app.Contains("DisplayFace"))app["DisplayFace"]=new FontFamily(WindowsDesktop.Current.TitleFont);
    }
}
