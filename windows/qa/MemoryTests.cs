#if QA
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task MinimizedWork(Func<int,Task> wait,Action<string,bool,bool> theme)
    {
        SetReleaseOptions(false,false);
        theme("light",true,false);Navigate(Section.About);await wait(320);
        var icon=Glyph("refresh",22);
        sheet.ShowContent("Проверка работы в фоне",icon,[Btn("Закрыть",sheet.Dismiss)]);
        Motion.Spin(icon,true);
        bool Running()=>icon.RenderTransform is RotateTransform{HasAnimatedProperties:true};
        strip.Begin("Проверяем пакеты",true);
        await wait(270);
        bool moving=Palette.Animate;
        Lab.Require(strip.VisualTimer&&strip.Sweeping==moving&&Running()==moving,"visible work started");
        WindowState=WindowState.Minimized;await wait(320);
        Lab.Require(!strip.VisualTimer&&!strip.Sweeping&&!Running()&&Motion.Count==0,"minimized visual work stopped");
        WindowState=WindowState.Normal;await wait(200);
        Lab.Require(strip.VisualTimer&&strip.Sweeping==moving&&Running()==moving,"resume current activity");
        WindowState=WindowState.Minimized;await wait(90);
        strip.SetProgress(.64);Motion.Spin(icon,false);
        theme("dark",true,false);await wait(140);
        Lab.Require(!strip.VisualTimer&&!strip.Sweeping&&!Running()&&Motion.Count==0,"background progress and palette changes");
        WindowState=WindowState.Normal;await wait(210);
        Lab.Require(strip.VisualTimer&&!strip.Sweeping&&Math.Abs(strip.Fraction-.64)<.001&&!Running(),
            "restore progress at most recent value");
        Lab.Require(Palette.Animate==moving&&Application.Current.TryFindResource("PopupEffect")
            is PopupAnimation effect&&effect==(moving?PopupAnimation.Fade:PopupAnimation.None),
            "restored menu motion follows preference even after background palette change");
        WindowState=WindowState.Minimized;await wait(120);
        strip.Idle("Готово");theme("light",false,false);
        WindowState=WindowState.Normal;await wait(200);
        Lab.Require(!strip.VisualTimer&&!strip.Sweeping&&!Running()&&!Palette.Animate&&strip.Message=="Готово",
            "completed in background, no restarted timer or motion");
        sheet.Dismiss();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Retained(IEnumerable<WeakReference> tracked)=>tracked.Count(r=>r.IsAlive);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetGuiResources(nint process,uint kind);

    // Repeat actual WPF navigation, popups and transitions in one process. The
    // device and firmware feed are fixtures. Do not retain events or controls.
    async Task DesktopLifetime(Demo demo,Func<int,Task> wait,Func<Func<bool>,int,Task> until,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click,
        Func<string,double,Task> shot)
    {
        int minutes=int.Parse(Environment.GetEnvironmentVariable("CS_QA_SOAK_MINUTES")??"0");
        if(minutes is <0 or >120)throw new InvalidOperationException("Bad test duration");
        SetReleaseOptions(false,false);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        using var proc=System.Diagnostics.Process.GetCurrentProcess();
        var order=Enum.GetValues<Section>();
        var observed=new List<WeakReference>();
        var bodies=new List<WeakReference>();
        var actions=new List<WeakReference>();
        int round=0,visited=0,menus=0,windows=0;
        bool Idle()=>!busy&&!probing;
        void Sample(string mark)
        {
            proc.Refresh();
            Lab.Log(FormattableString.Invariant(
                $"SOAK {mark} {round} {clock.Elapsed.TotalSeconds:F2} {visited} {menus} {windows} {proc.PrivateMemorySize64} {proc.WorkingSet64} {GC.GetTotalMemory(false)} {GC.GetTotalAllocatedBytes()} {proc.HandleCount} {proc.Threads.Count} {GetGuiResources(proc.Handle,0)} {GetGuiResources(proc.Handle,1)} {GC.CollectionCount(2)} {proc.TotalProcessorTime.TotalSeconds:F2}"));
            if(proc.PrivateMemorySize64>1024L*1024*1024||proc.HandleCount>6000||
               GetGuiResources(proc.Handle,0)>5000||GetGuiResources(proc.Handle,1)>5000)
                throw new InvalidOperationException("Resource growth during repeated navigation");
        }
        async Task Flyout(CatalogPane pane)
        {
            var before=pane.Model.Filter;
            click(pane.LabFilter);
            await wait(97);
            Lab.Require(pane.FilterMenuOpen&&pane.LabMenu!.Child.IsVisible,"visible filter menu");
            observed.Add(new WeakReference(pane.LabMenu!));
            click(pane.LabFilter);
            await wait(48);
            Lab.Require(!pane.FilterMenuOpen&&pane.Model.Filter==before,"same filter after second press");
            menus++;
        }
        async Task Visit(Section id)
        {
            Navigate(id);
            await wait(100);
            await until(Idle,6000);
            if(current!=id||!pages[id].IsVisible||!main.IsEnabled||sheet.Active)
                throw new InvalidOperationException("Cannot navigate to "+id);
            visited++;
            if(id==Section.Downloads)
            {
                await Flyout(downloads);
                downloads.Filter(ProfileFilter.Global);
                await wait(70);
                downloads.Reset();
            }
            if(id!=Section.Profiles)return;
            ChooseSim(round%2==0?"kOne":"kTwo");
            profiles.Reset();
            await wait(95);
            await Flyout(profiles);
            var row=profiles.Model.Rows.Single(x=>x.Name=="MobiCom_mn"&&x.Version=="73.0");
            profiles.Select(row);
            if(round%2==0)ViewProfile(profiles,row);else Compare(profiles,row);
            await wait(210);
            Lab.Require(sheet.Active,"open details or comparison");
            sheet.TrackLabContent(bodies,actions);
            sheet.Dismiss();
            await wait(225);
            Lab.Require(!sheet.Active&&profiles.Selected==row,"retain profile selection");
        }
        await CollectUnused(wait);
        Sample("start");
        do
        {
            var (width,height)=((round/2)%4) switch{0=>(1340,846),1=>(932,645),2=>(515,626),_=>(1150,770)};
            resize(width,height);
            theme(round%2==0?"light":"dark",round%5!=4,round%3==2);
            await wait(175);
            foreach(var id in order)await Visit(id);
            if(round%4==3)
            {
                WindowState=WindowState.Minimized;
                await wait(420);
                WindowState=WindowState.Normal;
                await wait(295);
                windows++;
                Lab.Require(current==order[^1]&&!sheet.Active&&main.IsEnabled,"return after minimize");
            }
            if(round%8==7)
            {
                demo.found=false;await Detect();await until(Idle,6000);
                Lab.Require(!Connected,"disconnect between passes");
                demo.found=true;await Detect();await until(Idle,6000);
                Lab.Require(Connected,"return after disconnect");
            }
            round++;
            if(round is 1 or 6)await shot("tour-"+round,1);
            Sample("pass");
        }while(round<8||clock.Elapsed<TimeSpan.FromMinutes(minutes));
        Navigate(Section.About);
        await CollectUnused(wait);
        Sample("end");
        int kept=Retained(observed);
        Lab.Log($"SOAK MENUS tracked={observed.Count} retained={kept}");
        int keptBodies=Retained(bodies),keptActions=Retained(actions);
        Lab.Log($"LIFETIME bodies={bodies.Count} actions={actions.Count} heldBodies={keptBodies} heldActions={keptActions}");
        Lab.Require(kept==0&&observed.Count==menus,"all dismissed popups collectible, including the last pass");
        Lab.Require(keptBodies==0&&bodies.Count==round&&keptActions==0&&actions.Count>=round,
            "every dismissed preview, comparison and footer can be collected");
        Lab.Require(visited==order.Length*round&&menus==2*round&&windows==round/4,"all controls exercised");
        Lab.Require(demo.saveAttempts==0&&plan.Count==0&&Connected,"no downloads, changes or pending actions");
    }

    async Task CollectUnused(Func<int,Task> wait)
    {
        await wait(420);
        for(int pass=0;pass<3;pass++)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            await wait(70);
        }
    }

    async Task IdleLoops(Func<int,Task> wait,Action<string,bool,bool> theme)
    {
        theme("light",true,false);
        var icon=Glyph("refresh",22);
        sheet.ShowContent("Проверка простоя",icon,[Btn("Закрыть",sheet.Dismiss)]);
        await CollectUnused(wait);
        async Task<int> Sample(string phase)
        {
            int count=0,render=0;
            void Finished(object? _,DispatcherHookEventArgs e)
            {
                count++;
                if(e.Operation.Priority==DispatcherPriority.Render)render++;
            }
            int gc=GC.CollectionCount(0);
            Dispatcher.Hooks.OperationCompleted+=Finished;
            try{await Task.Delay(840);}
            finally{Dispatcher.Hooks.OperationCompleted-=Finished;}
            Lab.Log($"LOOP {phase} events {count} render {render} gc {GC.CollectionCount(0)-gc}");
            return render;
        }
        int baseline=await Sample("idle");
        Motion.Spin(icon,true);await wait(220);
        int spin=await Sample("spinning");
        Motion.Spin(icon,false);await wait(480);
        int after=await Sample("stopped");
        await CollectUnused(wait);
        int clean=await Sample("collected");
        sheet.Dismiss();await wait(420);
        strip.Begin("Проверка",true);await wait(420);
        int bar=await Sample("rail");
        strip.Idle("Готово");await wait(480);
        int done=await Sample("finished");
        await CollectUnused(wait);
        int end=await Sample("released");
        Lab.Require(after<=Math.Max(12,baseline+10)&&done<=Math.Max(12,clean+10)&&end<=baseline+10,
            "stopped repeat indicators do not need a GC to stop rendering");
    }

    // Measure settled sections without subscribing to CompositionTarget.Rendering.
    // Listening for frames would itself wake up a dormant WPF composition loop.
    async Task IdleViews(Demo demo,Func<int,Task> wait,Action<string,bool,bool> theme)
    {
        SetReleaseOptions(false,false);
        using var self=System.Diagnostics.Process.GetCurrentProcess();
        int menuReads=demo.readAttempts;
        var thread=Dispatcher;
        foreach(bool animations in new[]{true,false})
        {
            theme(animations?"light":"dark",animations,!animations);
            foreach(var section in Enum.GetValues<Section>())
            {
                Navigate(section);
                await wait(920);
                Lab.Require(current==section&&!busy&&!probing&&!sheet.Active,"settled "+section);
                int updates=0,render=0;
                void Observe(object? _,DispatcherHookEventArgs e)
                {
                    updates++;
                    if(e.Operation.Priority==DispatcherPriority.Render)render++;
                }
                long bytes=GC.GetAllocatedBytesForCurrentThread();
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                var cpu=self.TotalProcessorTime;
                thread.Hooks.OperationCompleted+=Observe;
                try{await Task.Delay(1640);}
                finally{thread.Hooks.OperationCompleted-=Observe;}
                long delta=GC.GetAllocatedBytesForCurrentThread()-bytes;
                var ms=(self.TotalProcessorTime-cpu).TotalMilliseconds;
                Lab.Log(FormattableString.Invariant(
                    $"QUIET {section} {animations} {elapsed.ElapsedMilliseconds} {ms:F2} {updates} {render} {delta} {Motion.Count} {strip.VisualTimer}"));
                Lab.Require(Motion.Count==0&&!strip.VisualTimer&&!strip.Sweeping,"no visual jobs "+section);
            }
        }
        Lab.Require(menuReads==demo.readAttempts&&demo.saveAttempts==0&&plan.Count==0,
            "idle pages never initiate transfers or read the phone");
    }

    async Task CatalogLifetimes(Demo demo,Func<int,Task> wait,Action<string,bool,bool> theme)
    {
        SetReleaseOptions(false,false);
        Navigate(Section.Downloads);theme("light",true,false);await wait(320);
        var feed=demo.PhoneRead();
        var secondary=feed with{Target=feed.Target! with{Version="27.3",Build="24C69"}};
        List<WeakReference[]> batches=[];
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Change(int i)
        {
            var data=i%2==0?secondary:feed;
            downloads.Accept(data);
            UpdateLayout();
            var model=downloads.Model;
            if(model.Marked.Count!=0||model.View.Count!=data.Rows.Count(r=>r.Source=="apple")||!model.Target!.Same(data.Target))
                throw new InvalidOperationException("old selection after switching catalogue");
            var chosen=model.Rows.First(x=>x.CanFetch);
            downloads.Select(chosen);
            chosen.Marked=true;
            if(i%3==0)downloads.Filter(ProfileFilter.Pending);
            downloads.Accept(data);
            if(downloads.Selected!=chosen||!chosen.Marked)throw new InvalidOperationException("lost matching selection");
            if(i%4==0)downloads.Viewport?.ScrollToBottom();
            batches.Add(model.Rows.Select(x=>new WeakReference(x)).ToArray());
            UpdateLayout();
        }
        for(int i=0;i<24;i++)
        {
            Change(i);await wait(20);
            if(i==11||i==23)
            {
                await CollectUnused(wait);
                var counts=batches.Select(Retained).ToArray();
                Lab.Log($"HEAP catalog {string.Join(',',counts)}");
                Lab.Require(counts[^1]==feed.Rows.Length&&counts.SkipLast(1).All(v=>v==0),
                    "old catalogues released "+(i+1));
                if(i==11)theme("dark",false,true);
            }
        }
    }

    async Task WheelLifetimes(Func<int,Task> wait,Action<string,bool,bool> theme)
    {
        Navigate(Section.About);theme("dark",true,false);await wait(320);
        var host=new WrapPanel();
        sheet.ShowContent("Проверка прокрутки",host,[Btn("Закрыть",sheet.Dismiss)]);await wait(230);
        var tracked=new List<WeakReference>();
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Load()
        {
            for(int i=0;i<20;i++)
            {
                var viewer=Scroll(new Border{Height=2200,Width=20});
                viewer.Width=60;viewer.Height=100;
                host.Children.Add(viewer);
                tracked.Add(new(viewer));
            }
            UpdateLayout();
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        int Active()=>host.Children.Cast<ScrollViewer>().Count(SmoothScroll.Running);
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Wheel()
        {
            foreach(ScrollViewer sc in host.Children)
            {
                for(int i=0;i<3;i++)
                    sc.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-30)
                        {RoutedEvent=Mouse.PreviewMouseWheelEvent,Source=sc});
                if(sc.ScrollableHeight<=0)throw new InvalidOperationException("test viewport is empty");
            }
        }
        for(int batch=0;batch<6;batch++)
        {
            if(batch==4){theme("light",false,false);await wait(110);}
            Load();Wheel();
            int expected=Palette.Animate&&SystemParameters.WheelScrollLines!=0?20:0;
            Lab.Require(Active()==expected,"scroll subscribers "+expected);
            if(batch==1)
            {
                host.Visibility=Visibility.Hidden;
                Lab.Require(Active()==0,"hiding cancels pending wheel frame");
            }
            if(batch==2||batch==5)
            {
                foreach(ScrollViewer viewer in host.Children)SmoothScroll.Cancel(viewer);
                Lab.Require(Active()==0,"explicit scroll cancel");
            }
            if(batch==3){await wait(325);Lab.Require(Active()==0,"wheel finished naturally");}
            host.Children.Clear();host.Visibility=Visibility.Visible;UpdateLayout();await wait(45);
        }
        sheet.Dismiss();await CollectUnused(wait);
        Lab.Log($"HEAP scrollers {Retained(tracked)}/{tracked.Count}");
        Lab.Require(Retained(tracked)==0,"static events and dispatcher timers released");
    }

    async Task IndicatorLifetimes(Func<int,Task> wait,Action<string,bool,bool> theme)
    {
        Navigate(Section.About);theme("dark",true,false);await wait(340);
        bool canMove=Palette.Animate;
        var tracked=new List<WeakReference>();
        var mount=new WrapPanel();
        sheet.ShowContent("Проверка",mount,[Btn("Закрыть",sheet.Dismiss)]);await wait(200);
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Fill()
        {
            for(int i=0;i<32;i++)
            {
                var icon=Glyph("refresh",20);
                Motion.Spin(icon,false);Motion.Spin(icon,true);
                if(icon.RenderTransform is RotateTransform)throw new InvalidOperationException("hidden indicator running");
                mount.Children.Add(icon);
                tracked.Add(new(icon));
            }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        int CountRotating()=>mount.Children.Cast<UIElement>().Count(x=>x.RenderTransform is RotateTransform{HasAnimatedProperties:true});
        [MethodImpl(MethodImplOptions.NoInlining)]
        void RapidStop(bool restart)
        {
            foreach(UIElement x in mount.Children)
            {
                Motion.Spin(x,false);Motion.Spin(x,restart);
            }
        }
        int expected=canMove?32:0;
        for(int batch=0;batch<4;batch++)
        {
            Fill();UpdateLayout();await wait(95);
            Lab.Require(CountRotating()==expected,"visible indicators "+expected);
            RapidStop(true);await wait(45);
            Lab.Require(CountRotating()==expected,"restart during deceleration");
            mount.Visibility=Visibility.Collapsed;
            Lab.Require(CountRotating()==0,"no hidden clocks");
            mount.Visibility=Visibility.Visible;await wait(95);
            Lab.Require(CountRotating()==expected,"visible indicators resume");
            if(batch==1)
            {
                theme("light",false,false);await wait(30);
                Lab.Require(CountRotating()==0,"stop active spins on reduced motion");
                theme("dark",true,false);await wait(70);
                Lab.Require(CountRotating()==expected,"resume only requested indicators");
            }
            if(batch==2||batch==3)RapidStop(false);
            if(batch==3){await wait(280);Lab.Require(CountRotating()==0,"release deliberate stop");}
            mount.Children.Clear();UpdateLayout();await wait(64);
        }
        sheet.Dismiss();await CollectUnused(wait);
        Lab.Log($"HEAP spinner {Retained(tracked)}/{tracked.Count} clocks {Motion.Count}");
        Lab.Require(Motion.Count==0&&Retained(tracked)==0,"indicator references collectible");
    }

    async Task SheetLifetimes(Func<int,Task> wait,Action<string,bool,bool> theme)
    {
        Navigate(Section.About);await wait(110);
        var records=new Dictionary<string,List<WeakReference>>();
        int cancelled=0;
        [MethodImpl(MethodImplOptions.NoInlining)]
        void Open(int i)
        {
            var input=new TextBox{Text="Test "+i};
            var label=Body("Проверить "+i);
            var panel=Stack(input,label);
            var action=Btn("Закрыть",sheet.Dismiss);
            var hint=Body("Справка "+i);
            sheet.ShowContent("Пример",panel,[action],cancel:()=>{cancelled++;input.Clear();},
                critical:i%5==0,focus:action,query:input,note:hint);
            UpdateLayout();
            foreach(var item in new FrameworkElement[]{input,panel,action,hint})
            {
                string key=item.GetType().Name;
                if(!records.ContainsKey(key))records[key]=[];
                records[key].Add(new(item));
            }
        }
        int n=0;
        foreach(bool animations in new[]{false,true})
        {
            theme(animations?"dark":"light",animations,false);
            await wait(300);
            for(int i=0;i<42;i++)
            {
                Open(++n);
                if(i%3==0)await wait(18);
                if(i%2==0)sheet.Dismiss();
                if(i%7==3)UpdateGuide();
            }
            sheet.Dismiss();UpdateGuide();await wait(30);sheet.Dismiss();
            await CollectUnused(wait);
            Lab.Require(cancelled==n&&!sheet.Active&&!sheet.IsVisible&&Motion.Count==0,
                "all sheets released once "+n);
            foreach(var (kind,list) in records)Lab.Log($"HEAP sheets {n} {kind} {Retained(list)}/{list.Count}");
        }
        Lab.Require(records.All(x=>Retained(x.Value)==0),"discarded sheet controls collectible");
    }
}
#endif
