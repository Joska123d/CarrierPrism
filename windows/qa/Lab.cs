#if QA
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// Included only with -p:Lab=true, never part of a shipping build.
internal sealed partial class Demo(string dir) : IAdapter
{
    internal string Root=>Path.Combine(Path.GetDirectoryName(dir)!,Environment.GetEnvironmentVariable("CS_FIXTURE")??"virtual2");
    internal T Read<T>(string name)=>JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(Root,name+".json")),JsonFormat.Options)!;
    internal bool found=true,locked,one;
    internal AdapterException? pairingFault;
    internal ArchiveLine[]? sampleHistory=[];
    internal bool preview,latest,networkDown,partialIndex;
    internal int reads,readAttempts;
    internal int newsCalls;
    bool FinalRelease=>Environment.GetEnvironmentVariable("TEST_MODE")=="stable273";
    internal ReleaseFeed Bulletin(object? args)
    {
        newsCalls++;
        if(networkDown)throw new AdapterException("network","Сервер не ответил.");
        var input=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        preview=input.GetProperty("preview").GetBoolean();
        if(FinalRelease)return Read<ReleaseFeed>("../livepubnews/stable");
        return Read<ReleaseFeed>("../firstnews315/"+(preview?"preview":"stable"));
    }
    internal CatalogData PhoneRead()
    {
        reads++;
        var current=Read<CatalogData>(one?"one":"device");
        return partialIndex?current with{Ready=false,Summary=null,Warning="Каталог iOS не получен. Показаны только встроенные пакеты.",
                           Rows=current.Rows.Where(r=>r.State=="included").ToArray()}:current;
    }
    internal AppRelease appRelease=new("ready",SupportReport.AppVersion);
    internal int appChecks;
    AppRelease ApplicationRelease(){appChecks++;return appRelease;}
    internal string lastMethod="",answer="";
    public Task Answer(long id,string nonce,bool approved){answer=approved?"yes":"no";return Task.CompletedTask;}
    public async Task<T> Call<T>(string method,object? args=null,IProgress<Notification>? stream=null,CancellationToken cancel=default)
    {
        if(method=="read")readAttempts++;
        lastMethod=method;
        await Task.Delay(12,cancel);
        object obj=method switch
        {
            "app_release"=>ApplicationRelease(),
            "hello"=>Hello(args),
            "probe"=>new DeviceProbe(found?1:0,found?"one":"empty",found?Read<CatalogData>("device").Session:""),
            "settings"=>args!,
            "news" when ProtocolLab=>FutureFeed(args),
            "changes" when ProtocolLab=>FutureCompare(args),
            "originals" when ProtocolLab=>SimulateArchive(args),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE") is "resume" or "splitbatch" or "reviewchanges"=>SimulateStop(args),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE")=="referencenote"=>SimulateReference(args),
            "download" when ProtocolLab=>SimulateRetry(args),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE")=="interruption"=>SimulateInterruption(args),
            "archive_import" when ProtocolLab=>SimulateImport(args),
            "inventory" when FlowTest||ProtocolLab=>Array.Empty<DiskSet>(),
            "inventory"=>Read<DiskSet[]>("sets"),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE") is "wizard" or "handbook"=>SetupDownload(args),
            "read" when pairingFault is not null=>throw pairingFault,
            "read" when !found=>throw new AdapterException("disconnected","Нет подключения"),
            "read" when locked=>throw new AdapterException("locked","iPhone заблокирован. Разблокируйте его, не отключая кабель."),
            "read" when Environment.GetEnvironmentVariable("TEST_MODE")=="perfasync"=>await Task.Run(PhoneRead,cancel),
            "bind" when Environment.GetEnvironmentVariable("TEST_MODE")=="reconnect"=>await FakeReconnect(stream,cancel),
            "read" when Environment.GetEnvironmentVariable("TEST_MODE")=="reconnect"=>FollowUpRead(),
            "read"=>PhoneRead(),
            "news" when pendingVersionReply!=null=>await VersionReply(args,cancel),
            "news" when FlowTest=>await FlowNews(args),
            "news"=>Bulletin(args),
            "changes" when FlowTest=>await FlowDiff(args),
            "changes" when FinalRelease=>Read<ReleaseDiff>("../livepubnews/diff"),
            "changes" when preview=>Read<ReleaseDiff>("../firstnews315/diff"),
            "changes"=>new ReleaseDiff(Read<CatalogData>("disk").Target!,Read<CatalogData>("disk").Target!,679,679,true,[],[]),
            "catalog" or "disk" when latest&&FinalRelease=>Read<CatalogData>("../livepubnews/latest-catalog"),
            "catalog" or "disk" when latest=>Read<CatalogData>("../firstnews315/latest-catalog"),
            "catalog" or "disk"=>Read<CatalogData>("disk"),
            "journal"=>sampleHistory??throw new AdapterException("access","Архив не прочитан."),
            _=>throw new InvalidOperationException("Unexpected lab call "+method)
        };
        return (T)obj;
    }
    public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
}
internal static class Lab
{
    static string path="";
    public static void UseVirtualTransport(ProcessStartInfo s)
    {
        if(Environment.GetEnvironmentVariable("TEST_MODE")!="usbbench")throw new InvalidOperationException("No real USB in tests");
        s.FileName=Environment.GetEnvironmentVariable("LAB_PYTHON")!;
        s.ArgumentList.Clear();s.ArgumentList.Add("-B");s.ArgumentList.Add("-u");
        s.ArgumentList.Add(Path.Combine(Environment.GetEnvironmentVariable("LAB_DIR")!,"qa","usbmock.py"));
        s.Environment["PATH"]=Environment.GetEnvironmentVariable("LAB_PATH");
        s.Environment["PYTHONUTF8"]="1";s.Environment["PYTHONIOENCODING"]="utf-8";
        s.Environment["USBMUXD_SOCKET_ADDRESS"]="127.0.0.1:0";
    }
    public static void Usage(string marker)
    {
        using var proc=Process.GetCurrentProcess();
        Log($"MEM {marker}  RSS {proc.WorkingSet64/1048576d:F1} MiB   Private {proc.PrivateMemorySize64/1048576d:F1} MiB   .NET {GC.GetTotalMemory(false)/1048576d:F1} MiB   allocated {GC.GetTotalAllocatedBytes()/1048576d:F1}  Tier {RenderCapability.Tier>>16}");
    }
    public static void Log(string line)=>File.AppendAllText(path,line+Environment.NewLine);
    public static void Require(bool good,string message)
    {
        if(!good)throw new Exception("Test failed "+message);
        Log("OK "+message);
    }
    public static int Run(string dir)
    {
        path=Path.Combine(dir,"lab.log");
        string mode=Environment.GetEnvironmentVariable("TEST_MODE")!;
        Log("START "+mode);
        try
        {
            Preferences? initial=null;
            if(mode=="actualfirstlaunch")
            {
                initial=Startup.InitialAppearance();
                RenderOptions.ProcessRenderMode=Startup.DrawingMode(initial);
            }
            else if(mode is not ("perf" or "perfgpu" or "motiongpu"))RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            if(mode.StartsWith("perf"))Usage("base");
            var app=Program.StartApp(initial);
            if(mode.StartsWith("perf"))Usage("WPF");
            var listener=new TextWriterTraceListener(Path.Combine(dir,"trace.log"));
            PresentationTraceSources.DataBindingSource.Switch.Level=SourceLevels.Warning;
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            app.DispatcherUnhandledException+=(_,e)=>{Log("Dispatcher error "+e.Exception);e.Handled=true;app.Shutdown(12);};
            var demo=new Demo(dir);
            if(mode.StartsWith("perf")||mode is "releaseflow" or "releaseproof")demo.found=false;
            IAdapter io=mode=="usbbench"?new AdapterClient(false):mode.StartsWith("actual")?new AdapterClient(true):demo;
            var shell=new ShellWindow(io,mode.StartsWith("actual"),software:mode=="softwarecheck"){WindowState=WindowState.Normal,Width=1390,Height=870,ShowInTaskbar=false};
            if(mode.StartsWith("perf"))
            {
                Usage("constructed");
                if(mode=="perfsmall"){shell.Width=890;shell.Height=630;}
            }
            shell.ContentRendered+=async (_,_)=>{
                try
                {
                    if(mode.StartsWith("perf"))Usage("rendered");
                    await shell.Tests(dir,mode,demo);
                    Log("PASS "+mode);
                    await io.DisposeAsync();
                    listener.Flush();listener.Close();
                    app.Shutdown(0);
                }
                catch(Exception e){Log("Unhandled "+e);listener.Flush();app.Shutdown(11);}
            };
            return app.Run(shell);
        }
        catch(Exception e){Log("Main "+e);return 13;}
    }
}

internal sealed partial class ShellWindow
{
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern nint SendToTestWindow(nint hwnd,int message,nint param,nint point);
    internal async Task Tests(string folder,string mode,Demo fake)
    {
        var clock=Stopwatch.StartNew();
        async Task Pause(int ms=65)
        {
            await Task.Delay(ms);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            UpdateLayout();
        }
        async Task Wait(Func<bool> done,int ms=19000)
        {
            var start=clock.ElapsedMilliseconds;
            while(!done()&&clock.ElapsedMilliseconds-start<ms)await Pause(35);
            if(!done())throw new TimeoutException(lastError+" | "+strip.Message);
        }
        async Task Shot(string title,double scale=1)
        {
            await Pause(Palette.Animate?316:90);
            int w=(int)Math.Round(stage.ActualWidth*scale),h=(int)Math.Round(stage.ActualHeight*scale);
            var shot=new RenderTargetBitmap(w,h,96*scale,96*scale,PixelFormats.Pbgra32);
            shot.Render(stage);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(shot));
            using var f=File.OpenWrite(Path.Combine(folder,title+".png"));encoder.Save(f);
            Lab.Log($"Shot {title} ({w}x{h}) · {clock.ElapsedMilliseconds} ms");
        }
        void Theme(string theme,bool anim=false,bool dense=false)
        {
            preferences.Theme=theme;preferences.Animations=anim;preferences.Compact=dense;ApplyPalette();LayoutShell();
        }
        void Resize(double w,double h){WindowState=WindowState.Normal;Width=w;Height=h;}
        void Select(CatalogPane pane,string name,string release="73.0")
        {
            ProfileRow row=pane.Model.Rows.Single(r=>r.Name==name&&r.Version==release);
            pane.Select(row);
        }
        void Click(ButtonBase b){if(!b.IsEnabled)throw new InvalidOperationException("button disabled "+b.Content);b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,b));}
        await Wait(()=>ready&&!busy&&!probing,60000);
        watch.Stop();await Pause();
        if(mode=="snapshot"){await SnapshotChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="historyfacts"){await HistoryChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="referencenote"){await ReferenceChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="modelgoals"){await WizardDeviceChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="filterscope"){await FilterChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="serviceui"){await ServiceChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="trio"){await TrioChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="journalcount"){await JournalChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="trustresponse"){await PairingChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="welcomecheck"){await WelcomeChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="radio"){await NetworkChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="review"){await ReviewChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="archiveedges"){await ArchiveLayoutTests(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizard"){await WizardTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        Navigate(Section.Profiles);await Pause();
        if(mode=="support"){await SupportTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="reconnect"){await ReconnectTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="interruption"){await InterruptedDownload(fake,Pause,Shot,Theme,Resize);return;}
        Lab.Log("Ready "+strip.Message+" · "+deviceTitle.Text+" · "+SelectedTarget+" · "+string.Join(",",totals.Select(t=>t.Text))+" · DPI "+VisualTreeHelper.GetDpi(stage).DpiScaleX);
        if(mode.StartsWith("perf"))
        {
            Lab.Usage("ready");
            await Pause(1100);Lab.Usage("settled");
            // Only here, to distinguish retained managed objects from render surfaces.
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();await Pause(250);Lab.Usage("after test-only GC");
            fake.found=true;await Detect();await Pause(500);Lab.Usage("profiles");
            Navigate(Section.Downloads);await Pause(600);Lab.Usage("downloads");
            for(int i=0;i<5;i++){Navigate(Section.Profiles);await Pause(85);Navigate(Section.Downloads);await Pause(75);}
            await Pause(370);Lab.Usage("10 transitions");
            if(mode=="perfparts")
            {
                foreach(string step in new[]{"access","strip","read","download","phone","flash","refresh","all"})
                {
                    Lab.Log("PART "+step);
                    await MeasureFramePacing(Pause,step);
                }
                return;
            }
            await MeasureFramePacing(Pause);return;
        }
        if(mode=="actualfirstlaunch"){await FirstAppearance(Pause);return;}
        Theme("light");
        if(mode is "motiongpu" or "motionsoft"){await TestTransitions(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="handbook"){await HandbookTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="releaseflow"){await ReleaseFlowTests(fake,Pause,Shot,Click);return;}
        if(mode=="releaseproof"){await ProtocolUi(fake,Wait,Shot,Theme,Resize);return;}
        if(mode=="actualdiscovery"){await DiscoveryTests(Wait,Shot,Theme);return;}
        if(mode is "actualreleaseweb" or "actualreleaseoffline")
        {
            await FirstReleaseTests(mode=="actualreleaseweb",Wait,Shot);
            return;
        }
        if(mode=="actualdesktop"){await DesktopChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="actualcompat")
        {
            Lab.Require(Title=="CarrierPrism"&&models.Length==65&&filesOnly,"CarrierPrism, offline, 65 targets");
            Lab.Require(PublicBounds([new IosChoice("RC","27.5","x","rc"),new IosChoice("Beta","28.2","test","beta"),
                new IosChoice("Local","27.8","user","local"),new IosChoice("Bad","-","a","stable"),
                new IosChoice("Missing build","27.3","","public"),new IosChoice("Old","17.0","k","release")])==(null,null),
                "reject beta, RC, local, malformed, missing build and pre-18 records");
            var unsorted=PublicBounds([new IosChoice("new","27.10","B","stable"),new IosChoice("old","27.2","A","public"),
                new IosChoice("invalid","31.3 RC","C","release"),new IosChoice("local","19.1","X","local")]);
            Lab.Require(unsorted.First?.Builds=="A"&&unsorted.Last?.Builds=="B","numeric ordering, local channel excluded");
            Navigate(Section.About);await Pause(190);
            await Shot("about");
            var original=SelectedTarget;
            var savedWatch=WatchModel;
            var savedBuilds=pickedBuilds.ToArray();
            Compatibility();await Pause(210);
            var choice=Descendant<ComboBox>(sheet)!;
            Lab.Require(choice!=null&&choice.Items.Count==65&&choice.IsEnabled,"picker populated");
            foreach(var m in models)
            {
                choice!.SelectedItem=m;
                var (first,last)=PublicBounds(releases[m.Product]);
                Lab.Require(ReferenceEquals(choice.SelectedItem,m)&&first!=null&&last!=null,"stable range "+m.Product);
                if(m.Product is "iPad17,2" or "iPad17,4")
                    Lab.Require(first!.Version=="26.0.1"&&first.Builds.Contains("23A8464")&&first.Builds.Contains("23A8466"),"both iPad builds");
                if(m.Product=="iPhone18,1")
                {
                    Lab.Require(first!.Version=="26.0"&&first.Builds=="23A341, 23A345"&&last!.Builds=="24C69","iPhone 17 Pro both 26.0 builds, latest excluding RC");
                    await Shot("support-phone");
                }
            }
            choice!.SelectedItem=models.First(m=>m.Product=="iPad7,12");
            Theme("dark");Resize(970,700);
            await Shot("support-ipad");
            Resize(765,564);await Shot("support-small");
            sheet.Dismiss();await Pause(245);
            Lab.Require(!sheet.Active&&SelectedTarget==original&&WatchModel==savedWatch&&savedBuilds.SequenceEqual(pickedBuilds),
                "inspect without changing the model, selected firmware or saved builds");
            return;
        }
        if(mode=="pickerlayout"){await PickerLayoutTests(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="actions"){await ActionLayoutTests(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="versionpicker"){await PickerTests(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="actualtablet"){await TabletTests(Pause,Shot,Theme,Resize);return;}
        if(mode=="actualversions"){await CachedPickerTests(Pause,Shot,Theme,Resize);return;}
        if(mode is "actualclean" or "actualcleanweb"){await FirstPickerTests(mode=="actualcleanweb",Pause,Shot);return;}
        if(mode.StartsWith("actual"))
        {
            Lab.Require(pendingCatalog!=null&&!HasIndex&&!busy,"lightweight startup, disk verification deferred");
            await Shot("offline");
            var beforeOpen=clock.ElapsedMilliseconds;
            Navigate(Section.Downloads);
            Lab.Require(busy&&operation=="disk","open saved catalog on demand");
              if(mode=="actualpickerchange")
              {
                  Lab.Require(iphone.IsEnabled&&ios.IsEnabled&&ios.Items.Count>=73&&!openFirmware.IsEnabled,
                              "saved folder check does not block the firmware fields");
                  await Wait(()=>outlineVisible||!busy,75000);
                  Lab.Require(outlineVisible&&!HasIndex&&busy,"large saved folder is being inspected");
                  var model=models.Single(x=>x.Product=="iPhone19,7");
                  iphone.SelectedItem=model;
                  var other=ios.Items.Cast<IosChoice>().First(x=>x.Channel=="rc");
                  ios.SelectedItem=other;
                  await Wait(()=>!busy&&automaticCatalog==null,45000);await Pause(200);
                  Lab.Require(SelectedTarget?.Product==model.Product&&SelectedTarget.Build==other.Build&&
                              !outlineVisible&&!HasIndex&&downloads.Model.Total==0&&openFirmware.IsEnabled&&
                              !getAll.IsEnabled&&!sheet.Active&&strip.Message.Contains(other.Build),
                              "late disk answer discarded, subsequent choice and status intact");
                  await Shot("switched");return;
              }
              if(mode=="actualpreviewstop")
            {
                await Wait(()=>outlineVisible||!busy,75000);
                Lab.Require(outlineVisible&&!HasIndex,"outline before stop");
                CancelNow();
                await Wait(()=>!busy,45000);await Pause(200);
                Lab.Require(!outlineVisible&&!HasIndex&&downloads.Model.Total==0&&verifyDisk.IsEnabled&&!getAll.IsEnabled,
                    "cancelled outline discarded, retry available");
                await Shot("cancelled");return;
            }
            if(mode=="actualmotion")
            {
                await Wait(()=>outlineVisible||!busy,75000);
                Lab.Require(outlineVisible&&!HasIndex&&downloads.Model.Total==681&&!getDetails.IsEnabled&&
                        downloads.Model.Rows.All(x=>!x.CanMark&&!x.CanFetch&&!x.Available&&!x.Data.Eligible),"searchable outline cannot be used for writes");
                Lab.Log($"Searchable in {clock.ElapsedMilliseconds-beforeOpen} ms");
                downloads.QueryBox.Text="MobiCom";await Pause(190);
                Lab.Require(downloads.Model.View.Count==1,"search while verifying cache");
                await Shot("checking");
            }
            await Wait(()=>!busy,150000);
            Lab.Log($"Opened on demand in {clock.ElapsedMilliseconds-beforeOpen} ms");
            await Shot("downloadstart");
            Lab.Require(filesOnly&&!Connected,"no device");
            Lab.Require(HasIndex&&downloads.Model.Total==681,"real files-only startup");
            if(mode=="actualmotion")
            {
                Lab.Require(downloads.Model.Saved==679&&downloads.Model.Included==2,"all real files present");
                Lab.Require(!outlineVisible&&downloads.Model.View.Count==1&&downloads.Model.Rows.All(x=>x.State!="checking"),
                            "search kept during promotion and all statuses verified");
                downloads.Reset();await Pause(200);
                Theme("light",true);await Pause(400);
                await CheckPacingDuringDisk(Pause);
                await Shot("full-cache");
                return;
            }
            if(mode=="actualguide")
            {
                Lab.Require(downloads.Model.Saved==679&&downloads.Model.Included==2,"all actual 24B156 packages present");
                Lab.Require(downloads.Model.Rows.All(r=>r.Data.Features.Count==31),"all 681 packages have 31 values");
                var package=downloads.Model.Rows.Single(r=>r.Name=="MobiCom_mn"&&r.Version=="73.0");
                BookForFile(downloads,package);await Pause(125);
                Lab.Require(bookActive.Pane==downloads&&current==Section.Library&&bookKey=="MobiCom_mn@73.0","actual downloaded package opened in guide");
                var refset=Handbook.Examples.Snapshots[0];
                Lab.Require(BookSet.Files.All(f=>refset.Find(f.Id) is {} expected&&expected.Values.SequenceEqual(f.Values)),"local cache matches all offline examples in same build");
                await Shot("realfile");
                BookForOperator("mtsby");await Shot("actualby");
                BookForOperator("t2");await Shot("actualt2");
                BookCompare(BookSet.Find("Tele2_ru")!,BookSet.Find("MTN_cy")!);await Shot("actualcompare");sheet.Dismiss();
                Theme("dark",true);Resize(1280,846);await Pause(300);
                BookTab(true);await Pause(150);
                BookFilterDialog();await Pause(90);
                var select=BookVisual<CheckBox>(sheet).ToArray();
                foreach(int i in new[]{0,5,10,11})select[i].IsChecked=true;
                await Shot("actualfilter");
                Click(BookVisual<ActionButton>(sheet).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Показать"));
                await Pause(220);
                Lab.Require(bookRows.Count==20,"20 exact matches for Wi-Fi, EVS and both APN flags");
                await Shot("actualmatches");BookClearFilter();
                BookForOperator("mega");await Shot("actualmega");
                Lab.Require(!Connected&&plan.Count==0&&downloads.Model.Total==681&&downloads.Model.Saved==679&&!busy,"no change to device state, cache or plan");
                return;
            }
            if(mode=="actualcounts")
            {
                int[] numbers=[681,1,2,678,0];
                var figures=totals.Select(t=>int.Parse(t.Text)).ToArray();
                Lab.Require(figures.SequenceEqual(numbers),"exact 681 / 1 / 2 / 678 / 0");
                Lab.Require(numbers[0]==numbers.Skip(1).Sum(),"visible counts add up");
                for(int i=0;i<4;i++)
                {
                    Click((ActionButton)bins.Children[i]);
                    await Pause(120);
                    Lab.Require(downloads.Model.View.Count==numbers[i],"counter view "+i+" contains "+numbers[i]);
                }
                downloads.Filter(ProfileFilter.Saved);
                await Pause(110);
                var names=downloads.Model.View.Cast<ProfileRow>().Select(v=>v.Name+" "+v.Version).Order().ToArray();
                Lab.Require(names.SequenceEqual(new[]{"1and1_de 73.0","MTN_cy 72.0","Telia_dk 68.0"}.Order()),"three available and exact versions");
                await Shot("my-cache");return;
            }
            if(mode=="actualqueue"||mode=="actualstop")
            {
                ProfileRow Entry(string name)=>downloads.Model.Rows.Single(x=>x.Name==name&&x.Version=="73.0");
                var first=Entry("MTN_cy");var second=Entry("Vodafone_hu");var third=Entry("MTS_ru");
                Lab.Require(downloads.Model.Saved==3&&first.CanMark&&second.CanMark&&third.CanMark,"start with 3 saved");
                Select(downloads,first.Name);await Pause(125);
                var cell=(ListBoxItem)downloads.List.ItemContainerGenerator.ContainerFromItem(first);
                var button=(ActionButton)cell.ContentTemplate!.FindName("get",Descendant<ContentPresenter>(cell)!);
                Click(button);
                Lab.Require(busy&&first.Busy&&CanQueue(downloads),"row cloud started");
                Select(downloads,second.Name);Click(getMarked);
                Lab.Require(second.Queued&&later.Count==1&&!first.Queued,"second in queue");
                Select(downloads,third.Name);Click(getMarked);
                Lab.Require(third.Queued&&later.Count==2,"third in queue");
                Click(getMarked);
                Lab.Require(!third.Queued&&later.Count==1,"third removed only");
                Select(downloads,second.Name);
                await Shot("queue");
                if(mode=="actualstop")
                {
                    CancelNow();
                    await Wait(()=>!busy,120000);await Pause(200);
                    Lab.Require(!second.Queued&&later.Count==0&&second.Marked&&second.CanFetch&&!first.Busy,"cancel clears entire queue");
                    Lab.Log("STOP "+strip.Message);
                    return;
                }
                await Wait(()=>!busy&&later.Count==0,240000);
                Lab.Require(first.Available&&second.Available&&!third.Available&&!first.Busy&&!second.Queued,"queue materialized two only");
                Lab.Require(downloads.Model.Saved==5&&totals[1].Text=="5"&&totals[2].Text=="2","queue totals");
                await Shot("queue-finished");
            }
            if(mode=="actualtransfer")
            {
                Select(downloads,"MTN_cy");await Pause();
                Click(getMarked);
                await Wait(()=>!busy,190000);
                await Pause(120);
                Lab.Require(downloads.Selected is {State:"saved",Name:"MTN_cy"},strip.Message);
                await Shot("one-from-ui");
            }
            return;
        }
        Lab.Require(Connected&&connected!.Lines.Count==2,"two virtual SIM, actual catalog");
        Lab.Require(HasIndex&&downloads.Model.Total==681,"downloads connected");
        Lab.Require(downloads.Model.Included==2&&downloads.Model.Saved==9,"saved and included separate");
        Lab.Require(downloads.Model.Rows.Count(r=>r.Region.International)==30,"30 international names");
        Lab.Require(downloads.Model.Rows.All(r=>r.Country!="Без региона"),"all regions");
        if(mode is "releases" or "autonews" or "stable273"){await ReleaseChecks(fake,Pause,Shot,Theme,Resize,mode=="autonews");return;}
        if(mode=="identity"){await IdentityChecks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="keys"){await KeyboardChecks(Pause,Shot);return;}
        if(mode=="softwarecheck"){await GraphicChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="projectcheck"){await AppReleaseChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="storagechecks"){await StorageChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="compareprofiles"){await ComparisonChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="catalogchecks"){CatalogChecks(fake);return;}
        if(mode=="profilezip"){await ProfileArchiveChecks(fake,Pause);return;}
        if(mode=="reviewchanges"){await ReviewChangeChecks(fake,Pause);return;}
        if(mode=="splitbatch"){await SplitBatchChecks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="resume"){await ResumeChecks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="strip"){await ProgressChecks(Pause);return;}
        if(mode=="snap")
        {
            await Pause();
            if(!WindowsDesktop.Current.ModernFrame)
            {
                Lab.Require(windowSource==null&&windowMax.IsEnabled,"standard Windows 10 caption, no Windows 11 hook");
                foreach(var expected in new[]{WindowState.Maximized,WindowState.Normal})
                {
                    Click(windowMax);
                    await Pause(450);
                    Lab.Require(WindowState==expected&&((Vector)windowMax.Content).Symbol==
                        (expected==WindowState.Maximized?"winBack":"winMax"),"standard maximize and restore "+expected);
                }
                await Shot("standard-restored");
                return;
            }
            Lab.Require(windowSource!=null,"Windows 11 hook attached");
            nint point()
            {
                var coord=windowMax.PointToScreen(new Point(windowMax.ActualWidth/2,windowMax.ActualHeight/2));
                return unchecked((int)((ushort)(int)coord.X|((ushort)(int)coord.Y<<16)));
            }
            nint handle=windowSource!.Handle;
            nint test=SendToTestWindow(handle,HitTest,0,point());
            Lab.Log("Native hit "+test);
            Lab.Require(test==MaxButton,"native maximize hit target");
            foreach(var expected in new[]{WindowState.Maximized,WindowState.Normal})
            {
                var xy=point();
                SendToTestWindow(handle,NcMove,MaxButton,xy);
                SendToTestWindow(handle,NcPress,MaxButton,xy);
                SendToTestWindow(handle,NcRelease,MaxButton,xy);
                await Pause(450);
                Lab.Require(WindowState==expected,"test own maximize and restore "+expected);
            }
            await Shot("snap-restored");
            return;
        }
        if(mode=="narrow")
        {
            Resize(480,650);await Pause(180);
            Lab.Require(pocket&&railToggle.IsVisible&&!rail.IsVisible,"narrow rail");
            await Shot("n-main");
            ToggleRail();await Shot("n-menu");Navigate(Section.Downloads);
            Lab.Require(!drawer&&main.IsEnabled,"drawer closed");
            foreach(var s in new[]{Section.Downloads,Section.Storage,Section.Recovery,Section.Guide,Section.Journal,Section.Settings,Section.About})
            {
                Navigate(s);await Pause(156);await Shot("n-"+s.ToString().ToLowerInvariant());
            }
            Navigate(Section.Profiles);
            Select(profiles,"MobiCom_mn");await Pause();
            ViewProfile(profiles,profiles.Selected!);await Shot("n-actions");sheet.Dismiss();
            Compare(profiles,profiles.Selected!);await Shot("n-compare");sheet.Dismiss();
            Place(profiles.Selected!);ChooseSim("kTwo");Place(profiles.Selected!);
            ReviewPlan();await Shot("n-plan");sheet.Dismiss();
            Resize(480,550);Navigate(Section.Downloads);await Shot("n-tight");
            fake.found=false;await Detect();Navigate(Section.Profiles);
            await Shot("n-welcome");
            Resize(735,600);await Shot("n-wider");
            Resize(1204,830);await Pause();Lab.Require(!pocket&&rail.IsVisible&&main.IsEnabled,"wide restored");
            return;
        }
        if(mode=="unchanged")
        {
            Lab.Require(connected!=null,"USB data present");
            var source=fake.PhoneRead();
            Lab.Require(SamePhoneView(source),"identical data needs no UI rebuilding");
            var rows=source.Rows.ToArray();
            int ix=Array.FindIndex(rows,r=>r.Name=="Tele2_ru");
            rows[ix]=rows[ix] with{Version="74.0"};
            Lab.Require(!SamePhoneView(source with{Rows=rows}),"different version forces repaint");
            rows[ix]=source.Rows[ix] with{Features=new(){["test"]="test"}};
            Lab.Require(!SamePhoneView(source with{Rows=rows}),"different parameters force repaint");
            rows[ix]=source.Rows[ix] with{State="error"};
            Lab.Require(!SamePhoneView(source with{Rows=rows}),"different state forces repaint");
            var lines=new Dictionary<string,SimLine>(source.Lines);
            lines["kOne"]=lines["kOne"] with{Original="prior"};
            Lab.Require(!SamePhoneView(source with{Lines=lines}),"different history forces repaint");
            Lab.Require(!SamePhoneView(source with{Context="changed"}),"different session forces repaint");
            Lab.Require(!SamePhoneView(source with{Warning="warning"}),"different warning forces repaint");
            Lab.Require(!SamePhoneView(source with{Observation=new("test",false,"x")}),"observation forces repaint");
            Lab.Require(!SamePhoneView(source with{Summary=null}),"empty cache description forces repaint");
            var oldContent=simButtons["kOne"].Content;
            await RefreshExplicit();await Pause();
            Lab.Require(ReferenceEquals(oldContent,simButtons["kOne"].Content),"kept existing controls");
            return;
        }
        if(mode=="partial")
        {
            Lab.Require(Connected&&CanChange&&profiles.Model.Total==681&&downloads.Model.Total==681,"full catalog initially");
            profiles.Reset();Select(profiles,"MobiCom_mn");Place(profiles.Selected!);
            Lab.Require(plan.Count==1,"one unsent choice");
            fake.partialIndex=true;
            await RefreshExplicit();await Pause();
            Lab.Require(Connected&&profiles.Model.Total==2&&profiles.Model.Included==2&&!CanChange&&missingIndex.IsVisible,"2 embedded only, change blocked");
            Lab.Require(!planButton.IsEnabled&&plan.Count==0&&repairs.Values.All(x=>!x.IsEnabled),"no stale writes or prior plan");
            Lab.Require(downloads.Model.Total==681,"full previously checked catalog kept separately");
            await Shot("partial");
            Resize(620,650);await Pause(250);await Shot("partial-small");
            Resize(1390,870);
            int before=fake.reads;fake.partialIndex=false;
            Click(retryIndex);await Wait(()=>!busy&&fake.reads==before+1);
            Lab.Require(!missingIndex.IsVisible&&CanChange&&profiles.Model.Total==681&&plan.Count==0,"retry restores controls only after fresh read");
            fake.partialIndex=true;await RefreshExplicit();
            Lab.Require(!CanChange,"incomplete again");
            Navigate(Section.Downloads);await Pause();
            before=fake.reads;fake.partialIndex=false;
            await OpenCatalog(false);await Pause();
            Lab.Require(fake.reads==before+1&&CanChange&&profiles.Model.Total==681,"re-reading phone after matching catalog loaded");
            Navigate(Section.Profiles);await Shot("complete");
            return;
        }
        if(mode=="controls")
        {
            Lab.Require(ready&&!busy,"ready for controls");
            Navigate(Section.Settings);await Pause(110);
            compactCheck.IsChecked=true;motionCheck.IsChecked=false;conserveCheck.IsChecked=false;
            await FlushSettings();
            Lab.Require(preferences.Compact&&!preferences.Animations&&!preferences.Conserve,"settings toggles");
            compactCheck.IsChecked=false;conserveCheck.IsChecked=true;
            Navigate(Section.About);Licenses();await Pause();
            Lab.Require(sheet.Active,"open credits");
            var list=Descendant<ComboBox>(sheet)!;
            using(var zip=new System.IO.Compression.ZipArchive(typeof(ShellWindow).Assembly.GetManifestResourceStream("CarrierSelector.Transport")!))
                Lab.Require(zip.Entries.Count>100&&list.Items.Count==6+zip.Entries.Count,list.Items.Count+" license entries");
            list.SelectedIndex=list.Items.Count-1;await Pause(110);
            list.SelectedIndex=0;
            await Shot("licenses");sheet.Dismiss();
            Navigate(Section.Downloads);
            var mobi=downloads.Model.Rows.First(x=>x.Name=="MobiCom_mn");
            downloads.Select(mobi);
            ToggleFavorite(mobi);
            downloads.Filter(ProfileFilter.Starred);
            Lab.Require(downloads.Model.View.Count==1&&downloads.Selected==mobi,"joined favorites");
            ToggleFavorite(mobi);
            Lab.Require(downloads.Model.View.Count==0,"favorites removed");
            downloads.Filter(ProfileFilter.Included);
            Lab.Require(downloads.Model.View.Count==2,"included status");
            downloads.Filter(ProfileFilter.Cached);Lab.Require(downloads.Model.View.Count==9,"only checked, no included");
            downloads.Filter(ProfileFilter.Remote);Lab.Require(downloads.Model.View.Count==670,"remaining");
            downloads.Filter(ProfileFilter.Global);Lab.Require(downloads.Model.View.Count==30,"international filter");
            downloads.Reset();
            downloads.Model.MarkAll(true);
            Lab.Require(downloads.Model.Marked.Count==670,"select only pending");
            downloads.Model.UnmarkAll();
            downloads.QueryBox.Text="теле2";await Pause(140);
            Lab.Require(downloads.Model.View.Cast<ProfileRow>().Any(x=>x.Name=="Tele2_ru"),"operator alias");
            downloads.Reset();downloads.Select(mobi);
            var loading=OpenCatalog(true);
            Navigate(Section.Storage);await loading;await Pause(210);
            Lab.Require(!storageDeferred&&!busy&&sets.Length>0,"deferred storage loaded");
            Navigate(Section.Downloads);
            await Pause();
            Lab.Require(downloads.Model.Total==681&&downloads.Selected?.Name=="MobiCom_mn","same selection after inventory");
            Navigate(Section.Profiles);
            await Pause();
            var tap=profiles.Selected;
            Lab.Require(tap!=null&&profiles.Viewport!=null,"selector ready");
            var before=inspectorBody.Child;
            await RefreshExplicit();await Pause();
            Lab.Require(ReferenceEquals(before,inspectorBody.Child),"details do not jump on identical refresh");
            await Pause();
            return;
        }
        if(mode=="speednew")
        {
            Resize(1400,864);await Pause(200);
            profiles.Reset();await Pause();
            var times=new[]{new List<double>(),new List<double>()};
            for(int i=0;i<22;i++)
            for(int j=0;j<2;j++)
            {
                long start=Stopwatch.GetTimestamp();
                profiles.QueryBox.Text=j==0?"MobiCom_mn":"";
                profiles.Filter(ProfileFilter.All);
                UpdateLayout();
                var ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if(profiles.Model.View.Count!=(j==0?1:681))throw new Exception("wrong results");
                if(i>=2)times[j].Add(Math.Round(ms,3));
                await Pause(20);
            }
            File.WriteAllText(Path.Combine(folder,"measurements.json"),JsonSerializer.Serialize(times));
            Lab.Log($"20 samples, filter/reset {Percentile(times[0],.5)} and {Percentile(times[1],.5)} ms");
            return;
        }
        if(mode=="dpi")
        {
            foreach(var scale in new double[]{1,1.25,1.5,2})
            {
                Resize(Math.Min(1512,1920/scale),Math.Min(920,1100/scale));
                Theme(scale==1.25 || scale==2?"dark":"light");
                await Pause(100);
                Navigate(Section.Profiles);
                var pct=((int)(scale*100)).ToString();
                await Shot("sim-"+pct,scale);
                Lab.Require(profiles.Viewport!.ViewportHeight>85&&planButton.IsVisible,"usable profiles at "+pct);
                Navigate(Section.Downloads);
                await Shot("get-"+pct,scale);
                Lab.Require(downloads.Viewport!.ViewportHeight>85&&getMarked.IsVisible&&getAll.IsVisible,"usable downloads at "+pct);
                Navigate(Section.Settings);await Shot("settings-"+pct,scale);
            }
            return;
        }
        if(mode=="usbbench")
        {
            Resize(1400,864);await Pause(180);
            double dpi=VisualTreeHelper.GetDpi(stage).DpiScaleX;
            Lab.Require(Math.Round(stage.ActualWidth*dpi)==1750&&Math.Round(stage.ActualHeight*dpi)==1080,"matched legacy client size");
            foreach(string skin in new[]{"light","dark"})
            {
                Theme(skin);
                profiles.Filter(ProfileFilter.Suggested);
                Select(profiles,"MTN_cy");
                await Shot("after-"+skin+"-main",dpi);
                profiles.Reset();
                Select(profiles,"MobiCom_mn");await Pause();
                await Shot("after-"+skin+"-catalog",dpi);
            }
            Theme("light");
            async Task Decision(string name,bool allow)
            {
                await Wait(()=>sheet.Active);
                Lab.Log("challenge "+sheet.Title);
                Lab.Require(sheet.Critical,"worker requested a real challenge");
                await Shot(name,dpi);
                if(!allow)sheet.Dismiss();
                else sheet.ChooseForLab();
                await Wait(()=>!busy&&decision==""&&connected!=null||sheet.Active&&!sheet.Critical);
                await Pause(210);
                Lab.Log("reply "+strip.Message);
                if(sheet.Active)sheet.Dismiss();
            }
            Select(profiles,"MobiCom_mn");await Pause();
            Click(primaryAction);ChooseSim("kTwo");Click(primaryAction);
            Lab.Require(plan.Count==2,"two lines in plan");
            Click(planButton);await Pause();
            Lab.Require(sheet.Active&&!sheet.Critical,"preflight");
            sheet.ChooseForLab();
            await Decision("confirmation",false);
            Lab.Log($"After cancel {connected?.Lines["kOne"].Profile} plan={plan.Count}, valid view identity={connected?.Context.Length>0}");
            Lab.Require(connected!.Lines["kOne"].Profile=="Tele2_ru"&&plan.Count==2,"real denial preserved selections with unchanged session");
            Theme("dark");
            Click(planButton);sheet.ChooseForLab();
            await Decision("bind-second",true);
            Theme("light");
            Lab.Require(connected!.Lines.Values.All(x=>x.Profile=="MobiCom_mn"),"bound on virtual pair");
            Navigate(Section.Recovery);await Shot("recovery");
            chosenLines["kOne"].IsChecked=true;chosenLines["kTwo"].IsChecked=true;
            Click(repairs["restore"]);await Decision("restore",true);
            Lab.Require(connected!.Lines["kOne"].Profile=="Tele2_ru"&&connected!.Lines["kTwo"].Profile=="MegaFon_ru","restored virtual pair");
            await Shot("restored");
            Click(repairs["updates"]);
            await Wait(()=>sheet.Active);await Shot("updates");sheet.Dismiss();
            return;
        }
        if(mode=="screens")
        {
            await Shot("first");
            profiles.Reset();Select(profiles,"MobiCom_mn");await Pause();
            ToggleFavorite(profiles.Selected!);await Pause();
            await Shot("profiles");
            Place(profiles.Selected!);
            ChooseSim("kTwo");Place(profiles.Selected!);
            Lab.Require(plan.Count==2,"plan holds identical key for two lines");
            ReviewPlan();await Shot("plan");sheet.Dismiss();
            ChooseSim("kOne");
            Compare(profiles,profiles.Selected!);await Shot("compare");sheet.Dismiss();
            ViewProfile(profiles,profiles.Selected!);await Shot("detail");sheet.Dismiss();
            Theme("dark");
            await Shot("night");
            Navigate(Section.Downloads);await Shot("transfer");
            downloads.Filter(ProfileFilter.Global);await Shot("international");
            downloads.Reset();
            foreach(var p in downloads.Model.View.Cast<ProfileRow>().Where(k=>k.CanFetch).Take(3))p.Marked=true;
            downloads.Touch();SelectedCount();
            Theme("light");await Shot("check");
            foreach(var s in new[]{Section.Storage,Section.Recovery,Section.Guide,Section.Journal,Section.Settings,Section.About})
            {
                Navigate(s);await Pause(90);await Shot(s.ToString().ToLowerInvariant());
            }
            fake.found=false;await Detect();Navigate(Section.Profiles);
            await Shot("welcome");
            fake.found=true;fake.locked=true;await Detect();await Shot("locked");
            fake.locked=false;await RefreshExplicit();
            Lab.Require(!canRetry&&strip.Tone=="Good"&&Connected,"locked banner cleared");
            Resize(1040,663);await Shot("small");
            Navigate(Section.Downloads);await Shot("small-transfer");
            Resize(780,558);await Shot("tiny-transfer");
            Navigate(Section.Profiles);profiles.Reset();await Shot("tiny");
            Resize(1720,1000);Theme("dark");await Shot("wide");
            if(File.Exists(Path.Combine(fake.Root,"one.json")))
            {
                fake.one=true;await RefreshExplicit();
                await Shot("one");
            }
        }
        if(mode=="scroll")await ScrollTests(Shot,Pause,fake);
    }
    async Task ScrollTests(Func<string,double,Task> shot,Func<int,Task> pause,Demo dummy)
    {
        preferences.Animations=true;ApplyPalette();
        Navigate(Section.Downloads);await pause(380);
        var viewer=downloads.Viewport!;
        viewer.ScrollToVerticalOffset(8703);
        await pause(120);
        var first=viewer.VerticalOffset;
        Lab.Require(first>8600,"test viewport moved");
        List<double> samples=[];
        EventHandler check=(_,_)=>samples.Add(viewer.VerticalOffset);
        CompositionTarget.Rendering+=check;
        for(int i=0;i<8;i++){await RefreshExplicit();await pause(30);}
        await pause(300);
        CompositionTarget.Rendering-=check;
        Lab.Log($"Refresh, frames {samples.Count}, range {samples.Min():F2} to {samples.Max():F2}, start={first:F2} end={viewer.VerticalOffset:F2}");
        Lab.Require(samples.Max()-samples.Min()<.51&&Math.Abs(first-viewer.VerticalOffset)<.51,"pixel anchor held across 8 phone updates");
        var prior=downloads.Model.View;
        downloads.QueryBox.Text="монголия";await pause(175);
        Lab.Require(prior.Cast<ProfileRow>().Any(x=>x.Name=="MobiCom_mn"),"Russian search");
        downloads.Reset();
        await pause(110);
        strip.Begin("Проверяем пакеты",true);
        for(int i=0;i<=100;i++){strip.Report(new Notification{Phase="download",Label="MobiCom_mn",Done=i,Total=100,Bytes=i*20480});await Task.Delay(5);}
        await shot("progress",1);
        strip.Idle("Готово");
    }
}
#endif
