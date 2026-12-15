#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using System.Windows.Interop;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Tests exercise our own template and event handlers in an isolated window.
    // No OS preference is changed, and there is no device transport in this test.
    async Task TestTransitions(string folder,Func<int,Task> wait,Func<string,double,Task> shot,
                               Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        resize(1160,748);
        Navigate(Section.Settings);
        await wait(340);
        ActionButton ByIcon(string name)=>RenderedItems<ActionButton>(topbar).Single(
            b=>b.Content is Vector v&&v.Symbol==name);
        var min=ByIcon("winMin");
        var close=ByIcon("winClose");
        var heads=new[]{quickTheme,min,windowMax};
        static Border Surface(ActionButton b)=>(Border)b.Template.FindName("Wash",b);
        static void SaveImage(BitmapSource bitmap,string file)
        {
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream=File.Create(file);
            encoder.Save(stream);
        }
        // Render the live top bar, not a reconstruction from the colour resources.
        RenderTargetBitmap Capture(string name)
        {
            double dpi=2;
            var bmp=new RenderTargetBitmap((int)Math.Round(topbar.ActualWidth*dpi),(int)Math.Round(topbar.ActualHeight*dpi),
                96*dpi,96*dpi,PixelFormats.Pbgra32);
            bmp.Render(topbar);
            int w=440;
            SaveImage(new CroppedBitmap(bmp,new Int32Rect(bmp.PixelWidth-w,0,w,bmp.PixelHeight)),
                      Path.Combine(folder,name+".png"));
            return bmp;
        }
        Color Sample(RenderTargetBitmap bmp,ActionButton b)
        {
            Point spot=b.TranslatePoint(new Point(8,19),topbar);
            var pixel=new byte[4];
            bmp.CopyPixels(new Int32Rect((int)(spot.X*2),(int)(spot.Y*2),1,1),pixel,4,0);
            return Color.FromArgb(pixel[3],pixel[2],pixel[1],pixel[0]);
        }
        foreach(string scheme in new[]{"light","dark"})
        {
            theme(scheme,true,false);await wait(380);
            Lab.Require(Palette.Animate,"animations enabled for "+scheme);
            Lab.Require(AutomationProperties.GetName(quickTheme)==(scheme=="light"?"Включить тёмную тему":"Включить светлую тему"),"theme hint "+scheme);
            var idle=Capture(scheme+"-idle");
            foreach(var b in heads)
            {
                var bounds=AtStage(b);
                var wash=Surface(b);
                string name=scheme+"-"+((Vector)b.Content).Symbol;
                var baseColor=Sample(idle,b);
                Lab.Require(b.Face==ButtonFace.Caption&&wash.Background is SolidColorBrush {Color.A:>0 and <100}&&wash.Opacity==0,"translucent brush at rest "+name);
                var levels=new List<double>();
                void SampleLevel(object? sender,EventArgs args)=>levels.Add(wash.Opacity);
                CompositionTarget.Rendering+=SampleLevel;
                b.NonClientHover(true);
                await wait(245);
                CompositionTarget.Rendering-=SampleLevel;
                var hover=Capture(name);
                var color=Sample(hover,b);
                var gap=scheme=="light"?baseColor.R-color.R:color.R-baseColor.R;
                Lab.Log($"TINT {name} {baseColor} -> {color} gap={gap} samples={levels.Distinct().Count()}");
                Lab.Require(gap>=13&&gap<=39&&Math.Abs(wash.Opacity-.62)<.001,"hover visible within range "+name);
                Lab.Require(levels.Any(v=>v>0&&v<.62)&&levels.Zip(levels.Skip(1)).All(x=>x.Second+.001>=x.First),"smooth entry "+name);
                Lab.Require(heads.Where(n=>n!=b).All(n=>Sample(hover,n)==Sample(idle,n)),"no neighbour tinted "+name);
                var pressWatch=System.Diagnostics.Stopwatch.StartNew();
                b.NonClientHover(true,true);
                var pressSamples=new List<double>();
                while(pressWatch.ElapsedMilliseconds<550)
                {
                    await wait(16);pressSamples.Add(wash.Opacity);
                    if(wash.Opacity==1)break;
                }
                Lab.Log($"PRESS {name} {pressWatch.ElapsedMilliseconds}ms bounds={AtStage(b)==bounds} opacity={string.Join(",",pressSamples.Select(x=>x.ToString("F3")))}");
                Lab.Require(wash.Opacity==1&&bounds==AtStage(b),"press is brighter without layout change "+name);
                b.NonClientHover(false);
                await wait(47);
                for(int i=0;i<6&&wash.Opacity==1;i++)await wait(12);
                double between=wash.Opacity;
                b.NonClientHover(true);
                Lab.Require(Math.Abs(wash.Opacity-between)<.05,"interrupted hover resumes in place "+name);
                b.NonClientHover(false);
                await wait(260);
                Lab.Require(wash.Opacity==0&&AtStage(b)==bounds,"settled without growing "+name);
            }
            close.NonClientHover(true);await wait(220);
            Lab.Require(Sample(Capture(scheme+"-close"),close) is {R:>160,G:<80,B:<80},"red close retained");
            close.NonClientHover(false);await wait(245);
            await shot("settings-"+scheme,1);
            WindowState=WindowState.Maximized;await wait(420);
            windowMax.NonClientHover(true);await wait(240);
            Lab.Require(((Vector)windowMax.Content).Symbol=="winBack"&&Math.Abs(Surface(windowMax).Opacity-.62)<.001,
                "same treatment after maximize");
            Capture(scheme+"-restore");
            windowMax.NonClientHover(false);
            WindowState=WindowState.Normal;await wait(400);
        }

        // Repeated clicks should pick up the current colour and never snap back
        // to an older palette or leave a clock running.
        var old=Palette.Brush("Rail").Color;
        QuickTheme();
        await wait(65);
        for(int i=0;i<8&&old==Palette.Brush("Rail").Color;i++)await wait(11);
        var middle=Palette.Brush("Rail").Color;
        var end=Palette.Color("Rail");
        Lab.Log($"PALETTE {old} -> {middle} -> {end}");
        Lab.Require(old!=end&&middle!=old&&middle!=end,"intermediate theme colour");
        for(int i=0;i<6;i++){QuickTheme();await wait(42);}
        await wait(420);
        Lab.Require(!Palette.Dark&&Palette.Brush("Rail").Color==end&&Palette.Brush("Rail").IsFrozen,
                    "theme settles on last choice with immutable brushes");

        for(int i=0;i<7;i++)
        {
            Navigate(i%2==0?Section.Settings:Section.About);await wait(35);
        }
        await wait(350);
        Lab.Require(current==Section.Settings&&pages[current].Opacity==1&&pages.Count(p=>p.Value.IsVisible)==1,
                    "fast navigation ends on requested page");
        resize(620,740);await wait(250);
        ToggleRail();await wait(330);
        double Gap()
        {
            var item=nav[current];
            var mark=indicator.TranslatePoint(new Point(0,indicator.Height/2),region);
            return (mark-item.TranslatePoint(new Point(0,item.ActualHeight/2),region)).Length;
        }
        Lab.Require(drawer&&indicator.IsVisible&&Gap()<1&&drawerShift.X==0,"indicator follows the drawer");
        HideDrawer();await wait(48);
        var half=drawerShift.X;
        Lab.Require(drawerClosing&&!rail.IsEnabled&&main.IsEnabled&&dim.IsVisible&&half<0&&half> -232&&Gap()<1,
                    "menu exit is in motion and cannot accept a second tap");
        ToggleRail();
        Lab.Require(Math.Abs(drawerShift.X-half)<.05,"menu opens from the interrupted offset");
        await wait(330);
        Lab.Require(drawer&&rail.IsEnabled&&drawerShift.X==0&&Gap()<1,"menu reverses without a stale close");
        HideDrawer();await wait(240);
        Lab.Require(!drawer&&!drawerClosing&&!rail.IsVisible&&!dim.IsVisible&&main.IsEnabled,"drawer closed");
        ToggleRail();await wait(62);HideDrawer();resize(1160,748);await wait(330);
        Lab.Require(!drawer&&!drawerClosing&&rail.IsVisible&&rail.IsEnabled&&drawerShift.X==0&&!dim.IsVisible&&Gap()<1,
                    "resize cancels compact menu animation");
        sheet.Explain("Первое окно","Проверка");
        await wait(265);
        sheet.Dismiss();await wait(32);
        Lab.Require(!sheet.Active&&sheet.IsHitTestVisible&&!sheet.IsEnabled&&sheet.IsVisible,"inert backdrop blocks a second click");
        sheet.Explain("Второе окно","Проверка");
        await wait(370);
        Lab.Require(sheet.Active&&sheet.IsVisible&&sheet.IsEnabled&&sheet.Opacity==1&&sheet.Title=="Второе окно","old close cannot remove new dialog");
        sheet.Dismiss();await wait(230);
        Lab.Require(!sheet.Active&&!sheet.IsVisible&&frame.IsEnabled,"dialog exited, focus surface available");
        var decision=sheet.Decide("Проверка",Text("Отмена"),"Да",critical:true);
        sheet.Dismiss();
        Lab.Require(decision.IsCompleted&&!await decision&&!sheet.Active&&!sheet.IsVisible,"critical cancel remains synchronous");

        Navigate(Section.Downloads);await wait(350);
        var sc=downloads.Viewport!;
        sc.ScrollToVerticalOffset(3000);await wait(110);
        void Wheel(int delta)=>sc.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
            {RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=sc});
        double before=sc.VerticalOffset;
        for(int i=0;i<14;i++){Wheel(-30);await Task.Delay(14);}
        await wait(260);
        double speed=Math.Min(sc.ViewportHeight,SystemParameters.WheelScrollLines<0?sc.ViewportHeight:SystemParameters.WheelScrollLines*31.0);
        Lab.Require(!SmoothScroll.Running(sc)&&Math.Abs(sc.VerticalOffset-before-3.5*speed)<1.1,"precise wheel pulses preserve distance");
        Wheel(-120);await wait(52);double turnAt=sc.VerticalOffset;Wheel(120);await wait(255);
        Lab.Require(!SmoothScroll.Running(sc)&&Math.Abs(sc.VerticalOffset-turnAt+speed)<1.1,"direction reversal cancels previous tail");
        Wheel(120);await wait(43);SmoothScroll.Cancel(sc);sc.ScrollToVerticalOffset(1860);await wait(250);
        Lab.Require(!SmoothScroll.Running(sc)&&Math.Abs(sc.VerticalOffset-1860)<1,"drag interrupts wheel");
        Navigate(Section.Settings);await wait(310);
        quickTheme.NonClientHover(true);await wait(38);
        motionCheck.IsChecked=false;
        Lab.Require(!Palette.Animate&&Math.Abs(Surface(quickTheme).Opacity-.62)<.001,"motion disabled mid-hover");
        quickTheme.NonClientHover(false);QuickTheme();
        Lab.Require(Surface(quickTheme).Opacity==0&&Palette.Dark&&Palette.Brush("Page").IsFrozen,"reduced motion is immediate");
        Navigate(Section.About);
        Lab.Require(pages[current].Opacity==1,"reduced motion on navigation");
        resize(625,730);await wait(130);ToggleRail();HideDrawer();
        Lab.Require(!rail.IsVisible&&!dim.IsVisible&&!drawerClosing,"reduced motion on compact menu");
        resize(1160,748);
        theme("light",true,false);await wait(440);
        Lab.Require(Motion.Count==0,"all transient clocks released");
    }

    async Task FirstAppearance(Func<int,Task> wait)
    {
        var path=Path.Combine(AdapterFiles.LocalRoot,"gui-settings.json");
        Lab.Require(!File.Exists(path)&&!preferences.Conserve&&preferences.Animations,"fresh install motion defaults");
        Lab.Require(RenderOptions.ProcessRenderMode==RenderMode.Default,"automatic WPF renderer from the first frame");
        Navigate(Section.Settings);await wait(320);
        Lab.Require(conserveCheck.IsChecked==false&&motionCheck.IsChecked==true,"fresh switches match renderer");
        foreach(bool save in new[]{true,false})
        {
            conserveCheck.IsChecked=save;
            await FlushSettings();
            var prefs=Startup.InitialAppearance();
            Lab.Require(prefs.Conserve==save&&prefs.Animations&&Startup.DrawingMode(prefs)==(save?RenderMode.SoftwareOnly:RenderMode.Default),
                       "restart respects Memory Saver "+save);
        }
    }
}
#endif
