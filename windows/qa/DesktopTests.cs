#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Test the shell with the real, files-only adapter. No physical device or saved account.
    async Task DesktopChecks(Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var desktop=WindowsDesktop.Current;
        bool modern=desktop.Build>=22000;
        Lab.Log($"Host {Environment.OSVersion.Version.Build} · shell test {desktop.Build}");
        Lab.Require(filesOnly&&models.Length==65,"offline adapter, 31 iPhone + 34 iPad");
        Lab.Require((windowSource!=null)==modern,"only Windows 11 uses Snap Layouts");
        Lab.Require(new[]{17763,19041,19044,19045,21999}.All(n=>!new WindowsDesktop(n).ModernFrame)
                    &&new[]{22000,22631,26100}.All(n=>new WindowsDesktop(n).ModernFrame),"Windows build boundaries");
        Lab.Require(!desktop.UseDwmColors(true)&&desktop.UseDwmColors(false)==modern,"contrast and DWM policy");
        Lab.Require(!new WindowsDesktop(14392).PerMonitorMetrics&&new WindowsDesktop(14393).PerMonitorMetrics,"per-monitor metrics availability");
        var fonts=Application.Current.Resources;
        Lab.Require(((FontFamily)fonts["Typeface"]).Source==desktop.BodyFont&&
                    ((FontFamily)fonts["DisplayFace"]).Source==desktop.TitleFont&&
                    desktop.BodyFont.Contains("Variable")==modern,"font families for this system");
        foreach(double scale in new[]{1d,1.25,1.5,1.75,2d,2.5,3d})
        {
            var inset=WindowsDesktop.Insets(new DpiScale(scale,scale),(index,dpi)=>
            {
                if(dpi!=(uint)Math.Round(96*scale))throw new Exception("DPI mismatch");
                return index switch {32=>(int)(4*scale),33=>(int)(8*scale),92=>(int)(4*scale),_=>throw new Exception("metric")};
            });
            Lab.Require(inset==new Thickness(8,12,8,12),$"physical frame to DIP at {scale*100}%");
        }
        Lab.Require(WindowsDesktop.Insets(new DpiScale(1,1),(_,_)=>0)==new Thickness(8),"metrics fallback");
        void CheckHeader()
        {
            var buttons=RenderedItems<ActionButton>(topbar).Where(b=>b.Content is Vector v&&v.Symbol.StartsWith("win")).ToList();
            Lab.Require(buttons.Count==3&&buttons.All(b=>!string.IsNullOrEmpty(AutomationProperties.GetName(b))),"three labelled vector caption buttons");
            var rects=buttons.Prepend(quickTheme).Select(b=>AtStage(b)).OrderBy(r=>r.X).ToArray();
            Lab.Require(rects.All(r=>r.Width>=35&&r.Height>=34&&r.Top>=-0.1&&r.Right<=stage.ActualWidth+1&&Math.Abs(r.Y-rects[0].Y)<1)&&
                rects.Zip(rects.Skip(1)).All(p=>p.First.Right<=p.Second.Left+0.01),"caption hit areas aligned and separate");
        }
        foreach(var (w,h) in new[]{(1390d,870d),(1010d,700d),(500d,620d)})
        {
            resize(w,h);
            await wait(160);
            foreach(string scheme in new[]{"light","dark"})
            {
                theme(scheme,false,false);
                await wait(130);
                CheckHeader();
                Lab.Require(windowEdge.BorderThickness==new Thickness(modern?0:1),"frame border");
                Lab.Require(quickTheme.Content is Vector v&&v.Symbol==(Palette.Dark?"sun":"moon"),"theme updates without DWM");
                Navigate(Section.About);
                await wait(125);
                Lab.Require(RenderedItems<TextBlock>(pages[Section.About]).Any(t=>t.Text.Contains("Экспериментальная поддержка iPad")),"iPad disclosure");
                if(w is 1390 or 500)await shot($"about-{w}-{scheme}",1);
                Navigate(Section.Downloads);
                await wait(200);
                if(w==1010)await shot($"downloads-{scheme}",1);
            }
        }
        resize(1050,740);
        await wait(170);
        foreach(var target in new[]{WindowState.Maximized,WindowState.Normal})
        {
            windowMax.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,windowMax));
            await wait(450);
            bool max=target==WindowState.Maximized;
            Lab.Require(WindowState==target&&((Vector)windowMax.Content).Symbol==(max?"winBack":"winMax"),"maximize button "+target);
            Lab.Require(max?stage.Margin.Left>0&&stage.Margin.Top>0:stage.Margin==new Thickness(0),"frame insets "+target);
            CheckHeader();
        }
    }
}
#endif
