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
        Set("Page","F5F6FA","10121B",bg);
        Set("Rail","FFFFFF","161926",bg);
        Set("RailMiddle","FAFAFF","181C2B",bg);
        Set("RailBase","F2F2FB","171C2D",bg);
        Set("NavText","FFFFFF","FFFFFF",ht);
        Set("NavInk","39435D","D0D6E8",fg);
        Set("SelectedEdge","C6C1FD","656390",fg);
        Set("FieldEdge","CFD5E4","414C67",fg);
        Set("SwitchRail","E4E7F1","363F56",bg);
        Set("NavPlate","4945BD","45429D",hi);
        Set("NavEdge","403DAE","7775DE",fg);
        Set("NavHot","37349D","5450AD",hi);
        Set("Surface","FFFFFF","1A1E2C",bg);
        Set("Raised","FFFFFF","22273A",bg);
        Set("Field","FCFDFF","151927",bg);
        Set("Subtle","F8F9FD","191D2B",bg);
        Set("Stroke","E0E3EF","33394E",fg);
        Set("Divider","E8EAF2","303548",fg);
        Set("Frame","C6CBDB","4E576E",fg);
        Set("Ink","181B32","F7F7FE",fg);
        Set("Secondary","38425B","D4D8EC",fg);
        Set("Muted","54607A","BCC5DD",fg);
        Set("Tertiary","58657F","ADB8D4",fg);
        Set("Icon","485779","BCC6E4",fg);
        Set("Accent","5145CD","ACA7FF",fg);
        Set("AccentInk","4338B4","C3BEFF",fg);
        Set("Action","4F43C6","B2ADFF",hi);
        Set("OverAction","4033AA","C7C4FF",hi);
        Set("ActionText","FFFFFF","181344",ht);
        Set("Tint","EEEDFF","302F55",bg);
        Set("Hint","F6F5FF","24263F",bg);
        Set("NavPick","E1DEFF","393864",bg);
        Set("NavHover","F0F1FC","292D43",bg);
        Set("Hover","F1F3FB","2B3045",bg);
        // Keep a visible seam between a filled button and the keyboard ring.
        Set("Focus","3B2DA4","D0CAFF",fg);
        Set("FocusGap","FFFFFF","101723",bg);
        Set("DisabledFill","ECEEF5","282C3D",bg);
        Set("DisabledInk","60687E","A9B1C7",SystemParameters.HighContrast?SystemColors.GrayTextColor:fg);
        Set("FlagEdge","260B1A38","40E4EAFF",fg);
        Set("Pressed","E6EAF3","353B4A",hi);
        // These are alpha layers over the title bar, not opaque substitutes for it.
        Set("CaptionWash","170E1938","26DEE8FF",hi);
        Set("CloseWash","C42B1C","C42B1C",hi);
        Set("Alert","BD3040","BD3040",hi);
        Set("OverAlert","A51D31","A51D31",hi);
        Set("CloseInk","FFFFFF","FFFFFF",ht);
        Set("Good","00705F","61E6C7",fg);
        Set("GoodTint","DFF7F0","103E38",bg);
        Set("Danger","B72F4B","FFA2B1",fg);
        Set("DangerTint","FFF0F3","47232E",bg);
        Set("Warning","87500D","FFD391",fg);
        Set("WarningTint","FFF4DF","423323",bg);
        Set("International","036680","7FDFF1",fg);
        Set("InternationalTint","DFF5FD","163746",bg);
        Set("Purple","7D3BB0","E0AFFF",fg);
        Set("PurpleTint","F6EBFF","3F2B51",bg);
        Set("Scroll","7784A3","929FBF",fg);
        Set("ScrollOver","546389","C6CDE5",fg);
        Set("Clear","00000000","00000000");
        Set("White","FFFFFF","FFFFFF",fg);
        Set("HeroHover","E6EFFF","E6EFFF",fg);
        Set("HeroActionHot","20FFFFFF","20FFFFFF",bg);
        Set("Shadow","162447","090B11");
        Set("Night","1C194B","111332",bg);
        Set("Hero","4636B5","4B3FC1",bg);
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
