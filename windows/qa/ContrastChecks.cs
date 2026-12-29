#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task RowContrast(Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);resize(1260,810);
        theme("light",false,false);Navigate(Section.Profiles);await wait(300);
        var target=profiles.Model.Rows.First(x=>x.Data.Recommended.Contains("kOne"));
        profiles.Reset();profiles.QueryBox.Text=target.Name;await wait(220);
        var original=connected!;
        var one=original.Lines["kOne"];
        var two=original.Lines["kTwo"] with{Profile=target.Name,Version=target.Version};
        target.Rank(original with{Lines=new(){["kOne"]=one,["kTwo"]=two}});
        target.ForSlot("kOne",one,target.Key,target.Favorite);await wait(140);
        T Part<T>(string name)where T:FrameworkElement=>
            RenderedItems<T>(profiles.List).Single(b=>b.Name==name&&b.DataContext==target);
        bool ColorOf(Brush brush,string key)=>brush is SolidColorBrush c&&c.Color==Palette.Color(key);
        var badge=Part<TextBlock>("badgeText");
        Lab.Require(target.OtherLine&&target.InPlan&&target.Recommended&&badge.Text=="В плане","overlapping roles");
        await shot("plan",1);
        Lab.Require(ColorOf(badge.Foreground,"AccentInk")&&ColorOf(Part<Border>("badge").Background,"Tint")&&
            Part<Border>("badge").ToolTip?.ToString()==target.Description,"plan appearance wins");
        Lab.Require(ColorOf(Part<Vector>("crown").Foreground,"Warning"),"recommended star contrast");
        var favorite=Part<ActionButton>("star");
        var download=Part<ActionButton>("get");
        Lab.Require(favorite.Opacity==1&&favorite.ActualWidth>=31&&favorite.ActualHeight>=31&&
            download.ActualHeight>=31&&AutomationProperties.GetName(download).Contains(target.Caption)&&
            AutomationProperties.GetHelpText(download)==target.ToolTipText&&ToolTipService.GetShowOnDisabled(download),
            "row actions remain discoverable, named and readable before hover");
        target.ForSlot("kOne",one,null,target.Favorite);await wait(100);
        Lab.Require(ColorOf(badge.Foreground,"Secondary")&&badge.Text=="SIM 2","other line restored");
        try
        {
            Palette.TestContrast=new(Colors.DarkBlue,Colors.LightYellow,Colors.White,Colors.Black);
            ApplyPalette();await wait(210);
            Lab.Require(ColorOf(Part<Vector>("crown").Foreground,"Warning")&&
                Palette.Color("Warning")==Colors.LightYellow,"custom Windows colors");
        }
        finally{Palette.TestContrast=null;ApplyPalette();}
    }

    async Task FilterContrast(Func<int,Task> wait,Func<string,double,Task> shot,
                              Action<double,double> resize,Action<ButtonBase> click)
    {
        SetReleaseOptions(false,false);
        resize(1240,805);Navigate(Section.Downloads);await wait(320);
        try
        {
            Palette.TestContrast=new(Colors.Black,Colors.White,Colors.Yellow,Colors.Black);
            ApplyPalette();await wait(120);
            var all=downloads.LabTab(ProfileFilter.All);
            var pending=downloads.LabTab(ProfileFilter.Pending);
            static bool Mark(ActionButton b)=>b.Template.FindName("Flag",b) is FrameworkElement f&&
                f.IsVisible&&f.Opacity>.99&&f.ActualHeight*VisualTreeHelper.GetDpi(f).DpiScaleY>=1.99&&!f.IsHitTestVisible;
            Lab.Require(all.IsVisible&&pending.IsVisible,"visible filters");
            click(all);await wait(100);
            double left=pending.TranslatePoint(new Point(),this).X;
            click(pending);await wait(110);await shot("pending",1);
            Lab.Require(!Mark(all)&&Mark(pending)&&AutomationProperties.GetItemStatus(pending)=="Выбрано"&&
                string.IsNullOrEmpty(AutomationProperties.GetItemStatus(all)),"filter marker or automation missing");
            Lab.Require(Math.Abs(left-pending.TranslatePoint(new Point(),this).X)<.5,"shift on select");
            var head=downloads.LabHead(OrderByProfile.Status);
            resize(599,690);await wait(110);click(head);await wait(90);
            string first=AutomationProperties.GetItemStatus(head);
            click(head);await wait(100);await shot("direction",1);
            Lab.Require(head.IsVisible&&AutomationProperties.GetName(head)=="Статус"&&first.Length>0&&
                first!=AutomationProperties.GetItemStatus(head),"compact sort direction");
            click(downloads.LabHead(OrderByProfile.Name));await wait(110);
            Lab.Require(string.IsNullOrEmpty(AutomationProperties.GetItemStatus(head)),"clear prior direction");
            resize(1240,800);await wait(120);
            click(all);await wait(120);
            Lab.Require(Mark(all)&&!Mark(pending),"restored selection");
        }
        finally{Palette.TestContrast=null;ApplyPalette();}
    }

    async Task ContrastChecks(Func<int,Task> wait,Func<string,double,Task> shot,
                              Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        resize(1160,748);Navigate(Section.Profiles);theme("dark",true,false);await wait(320);
        var schemes=new[]
        {
            new Palette.ContrastColors(Colors.Black,Colors.White,Colors.Yellow,Colors.Black),
            new Palette.ContrastColors(Colors.White,Colors.Black,Colors.DarkBlue,Colors.White),
            new Palette.ContrastColors(Color.FromRgb(148,5,50),Colors.White,Colors.Cyan,Colors.Black)
        };
        try
        {
            for(int i=0;i<schemes.Length;i++)
            {
                var test=schemes[i];
                Palette.TestContrast=test;
                Navigate(Section.Profiles);ApplyPalette();await wait(130);
                Lab.Require(Palette.Contrast&&!Palette.Animate&&Palette.Dark==(i!=1)&&!quickTheme.IsVisible&&
                    Palette.Color("White")==test.Ink&&Palette.Color("Night")==test.Page&&Palette.Color("Hero")==test.Page&&
                    Palette.Color("HeroHover")==test.Ink&&Palette.Color("Action")==test.Action&&Palette.Color("ActionText")==test.Label,
                    "paired system colors "+i);
                Lab.Require(Palette.Color("Focus")==test.Ink&&Palette.Color("FocusGap")==test.Page&&
                    Palette.Color("FlagEdge")==test.Ink,"focus edges follow Windows contrast "+i);
                Lab.Require(welcomeTitle.IsVisible&&welcomeHint.Opacity==1&&!welcomeArt.IsVisible,"visible contrast heading "+i);
                QuickTheme();
                Lab.Require(preferences.Theme=="dark"&&themeCover==null,"preserve saved theme "+i);
                await shot("welcome-"+i,1);
                Navigate(Section.Settings);await wait(60);
                Lab.Require(themes.Values.All(b=>!b.IsEnabled)&&themeCaption.Text.Contains("Windows"),"system takes priority "+i);
                Navigate(Section.Wizard);await shot("wizard-"+i,1);
            }
        }
        finally{Palette.TestContrast=null;ApplyPalette();}
        Navigate(Section.Profiles);await wait(230);
        Lab.Require(Palette.Dark&&!Palette.Contrast&&quickTheme.IsVisible&&welcomeArt.IsVisible&&
            Palette.Color("White")==Colors.White,"normal palette and art restored");
        await shot("restored",1);
    }
}
#endif
