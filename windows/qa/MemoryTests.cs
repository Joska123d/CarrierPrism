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
            if(observed.Count<128)observed.Add(new WeakReference(pane.LabMenu!));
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
        Lab.Require(kept==0,"dismissed popup references collectible");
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
            if(model.Marked.Count!=0||model.View.Count!=feed.Rows.Length||!model.Target!.Same(data.Target))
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
