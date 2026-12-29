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

public static partial class Motion
{
    // Only the test target can pause a clock. Production never manipulates
    // input or render frequency to compensate for an occluded render surface.
    internal static async Task TestPausedClocks(Func<int,Task> wait)
    {
        Lab.Require(Palette.Animate,"animations on, simulated stall");
        FinishAll();
        var b=new Border{Opacity=0};
        var key=new Key(b,UIElement.OpacityProperty);
        int replaced=0,done=0,followup=0;
        long firstEnd=0,lastEnd=0;
        var ended=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        To(b,UIElement.OpacityProperty,.6,Hover,finished:()=>replaced++);
        var prior=active[key].Clock;
        // Move to an actual intermediate value without yielding before the
        // replacement. Under load a 26 ms delay could outlive the transition.
        prior.Controller!.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(26),
            System.Windows.Media.Animation.TimeSeekOrigin.BeginTime);
        prior.Controller.Pause();
        Lab.Require(b.Opacity is >0 and <.6,"first clock reached mid-transition");
        To(b,UIElement.OpacityProperty,1,Release,finished:()=>
        {
            done++;
            firstEnd=timer.ElapsedMilliseconds;
            To(b,UIElement.OpacityProperty,.75,Leave,finished:()=>
            {
                followup++;
                lastEnd=timer.ElapsedMilliseconds;
                ended.TrySetResult();
            });
            active[key].Clock.Controller!.Pause();
        });
        var next=active[key].Clock;
        next.Controller!.Pause();
        Lab.Require(!ReferenceEquals(prior,next)&&replaced==0&&done==0,"superseded clock has no callback");
        await Task.WhenAny(ended.Task,Task.Delay(2000));
        Lab.Log($"STALLED {timer.ElapsedMilliseconds}ms first={firstEnd} last={lastEnd} replaced={replaced} end={done} chained={followup} opacity={b.Opacity:F3} retained={active.ContainsKey(key)}");
        Lab.Require(replaced==0&&done==1&&followup==1&&b.Opacity==.75&&!active.ContainsKey(key),
            "paused clock and chained transition release their targets exactly once");
        Lab.Require(firstEnd>=Release&&lastEnd-firstEnd>=Leave&&lastEnd<2000,
            "neither paused animation finishes early or depends on a new gesture");
        prior.Controller!.Resume();
        next.Controller!.Resume();
        var group=Enumerable.Range(0,512).Select(i=>new Border {Opacity=0}).ToArray();
        int n=0;
        foreach(var item in group)
        {
            To(item,UIElement.OpacityProperty,.5,Switch,finished:()=>n++);
            active[new Key(item,UIElement.OpacityProperty)].Clock.Controller!.Pause();
        }
        await wait(620);
        Lab.Require(n==group.Length&&group.All(x=>x.Opacity==.5)&&done==1&&followup==1&&replaced==0,
            "512 paused targets reach their destination, no late callbacks");
        int cut=0;
        To(b,UIElement.OpacityProperty,.25,Travel,finished:()=>cut++);
        active[key].Clock.Controller!.Pause();
        FinishAll();FinishAll();
        await wait(470);
        Lab.Require(cut==1&&b.Opacity==.25&&Count==0&&!deadlineTimer.IsEnabled,"synchronous motion cancellation leaves no owner or pending callback");
    }
}

internal sealed partial class ShellWindow
{
    async Task DetailWheel(Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);resize(1265,639);theme("light",true,false);
        Navigate(Section.Profiles);profiles.Reset();await wait(300);
        var rows=profiles.Model.Rows.Where(x=>x.Available&&x.Data.Features.Count>2).Take(2).ToArray();
        profiles.Select(rows[0]);await wait(185);
        var sc=(ScrollViewer)inspectorBody.Parent;
        void Wheel()=>sc.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120)
            {RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=sc});
        Lab.Require(sc.ScrollableHeight>80&&Palette.Animate,"scrollable inspector");
        Wheel();await wait(40);
        profiles.Select(rows[1]);await wait(300);
        Lab.Log($"New panel offset {sc.VerticalOffset:F1}");
        Lab.Require(!SmoothScroll.Running(sc)&&sc.VerticalOffset<1,"previous motion cannot move the next profile");
        sc.ScrollToVerticalOffset(69);await wait(100);
        var body=inspectorBody.Child;
        RenderDetail();await wait(90);
        Lab.Require(ReferenceEquals(inspectorBody.Child,body)&&Math.Abs(sc.VerticalOffset-69)<1,"unchanged panel retained");
        Wheel();ChooseSim(slot=="kOne"?"kTwo":"kOne");await wait(280);
        Lab.Require(!SmoothScroll.Running(sc)&&sc.VerticalOffset<1,"new SIM begins at top");
        Lab.Require(AtStage(inspectorBody).Right-AtStage(inspectorBody.Child as FrameworkElement??inspectorBody).Right>=8,"separation from scrollbar");
        await shot("inspector",1);
    }

    async Task WheelBurst(Func<int,Task> wait,Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);resize(1130,735);Navigate(Section.Downloads);
        foreach(bool animate in new[]{false,true})
        {
            theme("light",animate,false);await wait(250);
            var sc=downloads.Viewport!;
            sc.ScrollToVerticalOffset(3400);await wait(140);
            double step=Math.Min(sc.ViewportHeight,SystemParameters.WheelScrollLines<0?sc.ViewportHeight:SystemParameters.WheelScrollLines*31.0);
            void Wheel(int delta)=>sc.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
                {RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=sc});
            double top=sc.VerticalOffset;
            for(int i=0;i<15;i++)Wheel(-30);
            await wait(340);
            Lab.Log($"Burst {animate} distance {sc.VerticalOffset-top:F2} expected {step*3.75:F2}");
            Lab.Require(Math.Abs(sc.VerticalOffset-top-3.75*step)<1.1&&!SmoothScroll.Running(sc),"same turn wheel distance");
            // Precision touchpads can send opposite deltas before WPF has
            // committed the first offset. Preserve the net gesture in both modes.
            top=sc.VerticalOffset;
            Wheel(120);Wheel(-120);await wait(320);
            Lab.Require(Math.Abs(sc.VerticalOffset-top)<1.1&&!SmoothScroll.Running(sc),
                "equal unpainted impulses cancel, animation "+animate);
            foreach(var sign in new[]{1,-1})
            {
                top=sc.VerticalOffset;
                Wheel(-120*sign);Wheel(30*sign);Wheel(30*sign);await wait(310);
                Lab.Require(Math.Abs(sc.VerticalOffset-top-.5*step*sign)<1.1&&!SmoothScroll.Running(sc),
                    $"partial reverse preserves remainder {animate} / {sign}");
                top=sc.VerticalOffset;
                Wheel(-60*sign);Wheel(120*sign);await wait(310);
                Lab.Require(Math.Abs(sc.VerticalOffset-top+.5*step*sign)<1.1&&!SmoothScroll.Running(sc),
                    $"reverse beyond zero {animate} / {sign}");
            }
            if(!animate)
            {
                Wheel(-120);SmoothScroll.Cancel(sc);sc.ScrollToVerticalOffset(1711);await wait(160);
                Wheel(120);await wait(190);
                Lab.Require(Math.Abs(sc.VerticalOffset-1711+step)<1.1,"direct scroll clears prior target");
            }
            sc.ScrollToTop();await wait(160);Wheel(120);Wheel(-60);await wait(270);
            Lab.Require(Math.Abs(sc.VerticalOffset-.5*step)<1.1,"reverse at upper bound");
        }
    }

    async Task MissedFrames(Func<int,Task> wait,Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);resize(1130,735);Navigate(Section.Downloads);
        theme("light",true,false);await wait(340);
        var view=downloads.Viewport!;
        double step=Math.Min(view.ViewportHeight,SystemParameters.WheelScrollLines<0?view.ViewportHeight:SystemParameters.WheelScrollLines*31.0);
        Lab.Require(Palette.Animate&&step>0,"animated test environment");
        void Set(double y){SmoothScroll.Cancel(view);view.ScrollToVerticalOffset(y);UpdateLayout();}
        double lastSample=0,velocity=0,peak=0,acceleration=0;
        foreach(int sample in Enumerable.Range(1,1000))
        {
            double progress=SmoothScroll.Fraction(sample/1000d);
            double speed=(progress-lastSample)*1000;
            peak=Math.Max(peak,speed);
            acceleration=Math.Max(acceleration,Math.Abs(speed-velocity));
            if(progress<lastSample||progress>1.00001)throw new InvalidOperationException("wheel direction");
            velocity=speed;lastSample=progress;
        }
        Lab.Require(SmoothScroll.Fraction(-1)==0&&lastSample==1&&SmoothScroll.Fraction(2)==1&&
            peak is >1 and <1.4 && velocity<.001 && acceleration<.016,
            "smooth start and stop with bounded peak velocity");
        Lab.Log($"CURVE peak={peak:F4}, max change per thousandth={acceleration:F5}");
        foreach(int delta in new[]{-120,120,-60,60})
        foreach(int delay in new[]{0,24,44,59,114,207,235,1500})
        {
            Set(2400);
            double start=view.VerticalOffset;
            view.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
                {RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=view});
            long first=SmoothScroll.GestureStamp(view);
            double PointAt(int ms)
            {
                SmoothScroll.SampleAt(view,first+ms*System.Diagnostics.Stopwatch.Frequency/1000);
                UpdateLayout();
                return (view.VerticalOffset-start)/(-step*delta/120d);
            }
            double a=PointAt(18);
            double b=PointAt(34+delay);
            if(delay is 24 or 44 or 59 or 114 or 207 or 235)
                Lab.Require(SmoothScroll.Running(view)&&b>a&&b-a<.68,$"gap {delta} {delay}, progress {a:F3} to {b:F3}");
            else if(delay==1500)
                Lab.Require(!SmoothScroll.Running(view),"do not replay a stale gesture");
            else
                Lab.Require(b>a&&b<.5,"normal timeline stays gradual");
            var last=b;
            foreach(int frame in new[]{50,76,108,149,201,298})
            {
                double f=PointAt(frame+delay);
                if(f+.001<last||f>1.025)throw new Exception("reverse on catch-up");
                last=f;
            }
            Lab.Require(Math.Abs(1-last)<.025&&!SmoothScroll.Running(view),"exact finish "+delta+" after "+delay);
        }
    }

    static void SaveImage(BitmapSource bitmap,string file)
    {
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(file);
        encoder.Save(stream);
    }

    // Tests exercise our own template and event handlers in an isolated window.
    // No OS preference is changed, and there is no device transport in this test.
    async Task ThemeCost(string folder,Func<int,Task> wait,Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        resize(1160,748);Navigate(Section.Settings);theme("light",true,false);await wait(400);
        var costs=new List<(double Ms,long Bytes)>();
        var saved=stage.Children.Count;
        var clock=new System.Diagnostics.Stopwatch();
        for(int i=0;i<16;i++)
        {
            long start=GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            QuickTheme();
            clock.Stop();
            long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
            Lab.Log($"ThemeCost {i}: {clock.Elapsed.TotalMilliseconds:F3} ms · {allocated} B");
            if(i>=2)costs.Add((clock.Elapsed.TotalMilliseconds,allocated));
            if(i==2)
            {
                await wait(95);
                Lab.Require(themeCover!=null&&themeScale is {ScaleX:>0 and <1},"live spatial mask for inspection");
                var bmp=new RenderTargetBitmap(1160,748,96,96,PixelFormats.Pbgra32);
                bmp.Render(stage);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                using var f=File.Create(Path.Combine(folder,"between.png"));encoder.Save(f);
            }
            await wait(330);
            Lab.Require(stage.Children.Count==saved&&themeCover==null&&themeScale==null&&
                Palette.Dark==(i%2==0),"palette released "+i);
        }
        Lab.Log($"ThemeMean {costs.Average(x=>x.Ms):F3} ms · {costs.Average(x=>x.Bytes):F0} B");
    }

    async Task ReadableTransition(Func<int,Task> wait,Func<string,double,Task> shot,
                                  Action<string,bool,bool> theme,Action<double,double> resize)
    {
        static double Y(Color c)
        {
            double V(double b)=>b<=.04045?b/12.92:Math.Pow((b+.055)/1.055,2.4);
            return .2126*V(c.R/255d)+.7152*V(c.G/255d)+.0722*V(c.B/255d);
        }
        static double Contrast(string a,string b)
        {
            double lo=Y(Palette.Brush(a).Color),hi=Y(Palette.Brush(b).Color);
            return (Math.Max(lo,hi)+.05)/(Math.Min(lo,hi)+.05);
        }
        SetReleaseOptions(false,false);
        resize(1160,748);
        Navigate(Section.Settings);theme("light",true,false);await wait(400);
        var frames=new List<(double Text,double Primary,double Secondary)>();
        void Sample(object? sender,EventArgs e)=>frames.Add((Contrast("Ink","Page"),
            Contrast("ActionText","Action"),Contrast("Muted","Surface")));
        CompositionTarget.Rendering+=Sample;
        try
        {
            for(int i=0;i<4;i++)
            {
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                QuickTheme();
                Lab.Log($"Theme input {elapsed.Elapsed.TotalMilliseconds:F2} ms");
                if(i==2){await wait(73);await shot("transition",1);}
                await wait(365);
            }
        }
        finally{CompositionTarget.Rendering-=Sample;}
        Lab.Log($"Theme frames {frames.Count}, minima {frames.Min(x=>x.Text):F2}, {frames.Min(x=>x.Primary):F2}, {frames.Min(x=>x.Secondary):F2}, dim {frames.Count(x=>x.Text<4.5||x.Primary<4.5||x.Secondary<4.5)}");
        Lab.Require(frames.Count>=8&&frames.All(x=>x.Text>=4.5&&x.Primary>=4.5&&x.Secondary>=4.5),"foreground remains readable during theme change");
    }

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
                var hoverTime=System.Diagnostics.Stopwatch.StartNew();
                var ticks=new List<long>();
                void SampleLevel(object? sender,EventArgs args)
                {
                    ticks.Add(hoverTime.ElapsedMilliseconds);
                    levels.Add(wash.Opacity);
                }
                // Do not infer dropped visual states from an occluded desk
                // which delivered no frame between the start and the end.
                // Keep every real observation, including the final colour and
                // geometry. A gesture that had no sampling opportunity can be
                // observed again; the test still requires an actual inner frame.
                for(int trial=0;trial<5;trial++)
                {
                    ticks.Clear();levels.Clear();hoverTime.Restart();
                    CompositionTarget.Rendering+=SampleLevel;
                    try{b.NonClientHover(true);await wait(245);}
                    finally{CompositionTarget.Rendering-=SampleLevel;}
                    Lab.Log($"HOVER {name} tier={RenderCapability.Tier>>16} elapsed={hoverTime.ElapsedMilliseconds} end={wash.Opacity:F5} base={wash.GetAnimationBaseValue(OpacityProperty)} frames={string.Join("|",levels.Select((v,i)=>$"{ticks[i]}={v:F3}"))}");
                    Lab.Require(Math.Abs(wash.Opacity-.62)<.001&&bounds==AtStage(b)&&
                        levels.Zip(levels.Skip(1)).All(x=>x.Second+.001>=x.First),"stable final hover "+name);
                    if(levels.Any(v=>v>0&&v<.62)||trial==4||ticks.Any(t=>t>=16&&t<Motion.Hover-8))break;
                    Lab.Log($"NO INTERMEDIATE RENDER {name} trial={trial+1}");
                    b.NonClientHover(false);
                    await wait(260);
                    Lab.Require(wash.Opacity==0&&AtStage(b)==bounds,"settled before resampling "+name);
                }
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

        // The intermediate frame is spatial. Text and background never cross
        // mid-grey together. Repeated clicks must not leave the old cover.
        var old=Palette.Brush("Rail").Color;
        QuickTheme();
        await wait(60);
        for(int i=0;i<8&&themeScale?.ScaleX==0;i++)await wait(11);
        var middle=Palette.Brush("Rail").Color;
        var end=Palette.Color("Rail");
        Lab.Log($"PALETTE {old} -> {middle} -> {end}");
        Lab.Require(old!=end&&middle==end&&themeScale is {ScaleX:>0 and <1}&&
            themeCover is {IsHitTestVisible:false},"intermediate spatial theme frame");
        for(int i=0;i<6;i++){QuickTheme();await wait(42);}
        await wait(420);
        Lab.Require(!Palette.Dark&&Palette.Brush("Rail").Color==end&&Palette.Brush("Rail").IsFrozen&&themeCover==null,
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
            var indicator=(Border)item.Template.FindName("Frame",item);
            if(!indicator.IsVisible||!Equals(item.Background,FindResource("NavPlate")))return double.PositiveInfinity;
            var mark=indicator.TranslatePoint(new Point(0,indicator.ActualHeight/2),region);
            return (mark-item.TranslatePoint(new Point(0,item.ActualHeight/2),region)).Length;
        }
        Lab.Require(drawer&&Gap()<1&&drawerShift.X==0,"selection background follows the drawer");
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

    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLinkW(string file,string existing,IntPtr security);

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
        var old=File.ReadAllBytes(path);
        var link=path+".testlink";
        const string fields="\"theme\":\"dark\",\"memory_saver\":true,\"compact_rows\":true,\"motion_enabled\":false";
        bool expected(bool valid)
        {
            var p=Startup.InitialAppearance();
            return p.Theme==(valid?"dark":"system")&&p.Conserve==valid&&p.Compact==valid&&p.Animations!=valid;
        }
        try
        {
            foreach(var schema in new[]{"","0","1","2","3","-1","null","true","2.0","\"2\""})
            {
                var meta=schema==""?"":"\"settings_schema\":"+schema+",";
                File.WriteAllText(path,"{"+meta+fields+"}",System.Text.Encoding.UTF8);
                Lab.Require(expected(schema is "" or "0" or "1" or "2"),"consistent first frame schema "+schema);
            }
            foreach(var key in new[]{"\"theme\":\"light\"","\"more\":{\"x\":1,\"\\u0078\":2}","\"more\":\"\\uD800\"","\"other\":1e999"})
            {
                File.WriteAllText(path,"{\"settings_schema\":2,"+key+","+fields+"}");
                Lab.Require(expected(false),"ignore invalid appearance data "+key);
            }
            // Match the exact startup decision against our isolated service.
            // No writes via the adapter. Each file must be byte-identical afterwards.
            await using var parser=new AdapterClient(true);
            int tested=0,accepted=0,discordant=0;
            async Task Compare(string raw,bool valid)
            {
                tested++;
                var body=System.Text.Encoding.UTF8.GetBytes(raw);
                File.WriteAllBytes(path,body);
                var actual=await parser.Call<Initialization>("hello");
                var prefs=actual.Settings;
                if((string.IsNullOrEmpty(actual.Warning)!=valid)||prefs.Animations==valid||
                   prefs.Theme!=(valid?"dark":"system")||prefs.Conserve!=valid||prefs.Compact!=valid||
                   (!valid&&(prefs.AutoCheck||prefs.AutoPackages)))
                    throw new Exception($"settings worker disagrees with specification {tested}");
                if(!File.ReadAllBytes(path).SequenceEqual(body))throw new Exception("introduction rewrote edited file");
                if(!expected(valid))discordant++;
                if(valid)accepted++;
            }
            const string textStart="{"+fields+",\"extension\":";
            foreach(int n in new[]{1,31,34,35,36,64,126,127,128,129,160})
                await Compare(textStart+new string('[',n)+"true"+new string(']',n)+"}",n<128);
            foreach(int n in new[]{308,309,400,4299,4300,4301,4400})
                foreach(string sign in new[]{"","-"})
                    await Compare(textStart+sign+new string('9',n)+"}",n<=4300);
            foreach(var value in new[]{"1e999","-1e400","42.0e500","1.75e308","1e-500",
                                       "\"\\udc00\"","{\"active\":1,\"\\u0061ctive\":0}"})
                await Compare(textStart+value+"}",value is "1.75e308" or "1e-500");
            string prefix=textStart+"\"";
            foreach(int delta in new[]{-1,0,1})
                await Compare(prefix+new string('a',2097152-prefix.Length-2+delta)+"\"}",delta<1);
            Lab.Log($"SETTINGS tested={tested} valid={accepted} mismatches={discordant}");
            Lab.Require(discordant==0,"first frame and worker agree on settings boundaries");
            File.WriteAllText(path,"{\"settings_schema\":2,"+fields+"}");
            Lab.Require(CreateHardLinkW(link,path,IntPtr.Zero),"test file link created");
            Lab.Require(expected(false),"ignore multiply linked settings");
            File.Delete(link);
            Lab.Require(expected(true),"unchanged settings usable after second link removed");
        }
        finally
        {
            if(File.Exists(link))File.Delete(link);
            File.WriteAllBytes(path,old);
        }
    }
}
#endif
