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
    internal bool preview,latest,networkDown,partialIndex,diskUnavailable;
    internal CatalogData? overrideDisk,overridePhone;
    internal int reads,readAttempts;
    internal TaskCompletionSource<DeviceProbe>? holdProbe;
    internal int newsCalls;
    internal bool staleHistory;
    internal ReleaseDiff? samplePair;
    internal bool unavailableCatalog;
    internal int saveAttempts,discoveryCalls;
    internal TaskCompletionSource? holdInventory;
    internal bool unavailableInventory;
    internal DiskSet[]? testInventory;
    internal DeviceResult? storageReply;
    internal int storageWrites;
    internal List<bool> suggestionsRequested=[];
    internal int historyCalls;
    internal ReleaseDiff Pair(JsonElement input)
    {
        historyCalls++;
        if(samplePair!=null)return samplePair;
        if(networkDown)throw new AdapterException("network","Сервер не ответил.");
        var source=input.GetProperty("baseline").Deserialize<Firmware>(JsonFormat.Options)!;
        var dest=input.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        return new(staleHistory?source:dest,source,680,679,true,
            [new("TMobile_de","72.1","73.0","newer"),new("New","", "73.0","added")],[],FilesCompared:678);
    }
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
        return partialIndex?current with{Ready=false,Summary=null,Warning="Каталог системы не получен. Встроенные профили доступны в разделе «Комплект».",
                           Rows=current.Rows.Where(r=>r.State=="included").ToArray()}:current;
    }
    internal AppRelease appRelease=new("ready",SupportReport.AppVersion);
    internal int appChecks;
    internal int saveSettingsAttempts;
    internal Exception? settingsProblem;
    internal TaskCompletionSource? holdReleaseCatalog;
    internal CatalogData? alternateRelease;
    internal TaskCompletionSource<bool>? holdProgramLookup;
    AppRelease ApplicationRelease(){appChecks++;return appRelease;}
    internal string lastMethod="",answer="";
    public Task Answer(long id,string nonce,bool approved){answer=approved?"yes":"no";return Task.CompletedTask;}
    public async Task<T> Call<T>(string method,object? args=null,IProgress<Notification>? stream=null,CancellationToken cancel=default)
    {
        if(method=="news"&&Environment.GetEnvironmentVariable("TEST_MODE")=="earlybuilds")
        {
            earlyOutput=stream;
            var input=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
            askedEarly=input.TryGetProperty("earlyList",out var opt)&&opt.GetBoolean();
        }
        if(method=="probe")discoveryCalls++;
        if(method=="settings")
        {
            saveSettingsAttempts++;
            if(settingsProblem!=null)throw settingsProblem;
        }
        if(method=="read")readAttempts++;
        if(method=="delete")storageWrites++;
        if(method=="probe"&&holdProbe is {} pendingProbe)return (T)(object)await pendingProbe.Task.WaitAsync(cancel);
        if(method is "download" or "originals")saveAttempts++;
        if(method=="changes"&&JsonSerializer.SerializeToElement(args,JsonFormat.Options).TryGetProperty("autoPackages",out var planned))
            suggestionsRequested.Add(planned.GetBoolean());
        lastMethod=method;
        if(method is "disk" or "catalog")
        {
            if(method=="disk")diskCalls++;else onlineCalls++;
            if(method=="catalog"&&holdReleaseCatalog is {} wait)await wait.Task.WaitAsync(cancel);
            if(method=="disk"&&holdColdDisk!=null)
            {
                await holdColdDisk.Task;
                if(lateLocal is {} late){lateLocal=null;return (T)(object)late;}
            }
        }
        await Task.Delay(12,cancel);
        if(method=="app_release"&&holdProgramLookup!=null)
            await holdProgramLookup.Task.WaitAsync(cancel);
        if(method is "updates" or "rollback" or "return_files"&&previewGate!=null)
            await previewGate.Task;
        if(method=="inventory")
        {
            if(holdInventory!=null)await holdInventory.Task.WaitAsync(cancel);
            if(unavailableInventory)throw new AdapterException("access","Не удалось прочитать список файлов.");
        }
        if(method=="download"&&pauseUserQueue is {} pending)
        {
            queueInFlight=true;
            await pending.Task;
            queueInFlight=false;
        }
        if(method is "download" or "originals"&&ProtocolLab&&transferPause is {} hold)
            await hold.Task.WaitAsync(cancel);
        object obj=method switch
        {
            "bind" when Environment.GetEnvironmentVariable("TEST_MODE")=="planreview"=>DeclineLabPlan(args),
            "compare_original" when checkFiles!=null=>await checkFiles(),
            "app_release"=>ApplicationRelease(),
            "hello"=>Hello(args),
            "probe"=>new DeviceProbe(found?1:0,found?"one":"empty",found?Read<CatalogData>("device").Session:""),
            "bind" or "apply" when testPrompt!=null=>await PromptDemo(stream!),
            "reset" when testPrompt is {KindName:"RESET"} && Environment.GetEnvironmentVariable("TEST_MODE")=="intentui"
                =>await PromptDemo(stream!),
            "updates" or "rollback" when planSample!=null=>planSample,
            "settings"=>args!,
            "news" when ProtocolLab=>FutureFeed(args),
            "changes" when JsonSerializer.SerializeToElement(args,JsonFormat.Options) is {} u&&u.TryGetProperty("history",out _)=>Pair(u),
            "changes" when ProtocolLab=>FutureCompare(args),
            "originals" when ProtocolLab=>SimulateArchive(args),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE") is "resume" or "queuecontinue" or
                "splitbatch" or "reviewchanges" or "staleresult" or "queuereview"=>SimulateStop(args),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE")=="referencenote"=>SimulateReference(args),
            "download" when ProtocolLab=>SimulateRetry(args),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE")=="interruption"=>SimulateInterruption(args),
            "archive_import" when testImport!=null=>testImport,
            "archive_import" when ProtocolLab=>SimulateImport(args),
            "inventory" when testInventory!=null=>testInventory,
            "delete" when storageReply!=null=>storageReply,
            "inventory" when ProtocolLab=>ReferenceInventory(),
            "inventory" when FlowTest=>Array.Empty<DiskSet>(),
            "inventory"=>Read<DiskSet[]>("sets"),
            "download" when Environment.GetEnvironmentVariable("TEST_MODE") is "wizard" or "handbook"=>SetupDownload(args),
            "read" when pairingFault is not null=>throw pairingFault,
            "read" when !found=>throw new AdapterException("disconnected","Нет подключения"),
            "read" when locked=>throw new AdapterException("locked","iPhone заблокирован. Разблокируйте его, не отключая кабель."),
            "read" when Environment.GetEnvironmentVariable("TEST_MODE")=="perfasync"=>await Task.Run(PhoneRead,cancel),
            "bind" when Environment.GetEnvironmentVariable("TEST_MODE")=="reconnect"=>await FakeReconnect(stream,cancel),
            "bind" when Environment.GetEnvironmentVariable("TEST_MODE")=="cancelplan"=>new DeviceResult("cancelled","Отменено до записи."),
            "reset" or "restore" when Environment.GetEnvironmentVariable("TEST_MODE")=="resetadvice"=>await FakeReconnect(stream,cancel),
            "read" when Environment.GetEnvironmentVariable("TEST_MODE") is "reconnect" or "resetadvice"=>FollowUpRead(),
            "read"=>overridePhone??PhoneRead(),
            "news" when pendingVersionReply!=null=>await VersionReply(args,cancel),
            "news" when FlowTest=>await FlowNews(args),
            "news"=>Bulletin(args),
            "changes" when FlowTest=>await FlowDiff(args),
            "changes" when unavailableCatalog=>throw new AdapterException("network","Каталог недоступен."),
            "changes" when samplePair!=null=>samplePair,
            "changes" when FinalRelease=>Read<ReleaseDiff>("../livepubnews/diff"),
            "changes" when preview=>Read<ReleaseDiff>("../firstnews315/diff"),
            "changes"=>new ReleaseDiff(Read<CatalogData>("disk").Target!,Read<CatalogData>("disk").Target!,679,679,true,[],[],FilesUnknown:679),
            "disk" when diskUnavailable=>throw new AdapterException("cancelled","Проверка прервана."),
            "catalog" when alternateRelease!=null=>alternateRelease,
            "disk" when overrideDisk!=null=>overrideDisk,
            "disk" when localReply!=null=>localReply,
            "catalog" or "disk" when latest&&FinalRelease=>Read<CatalogData>("../livepubnews/latest-catalog"),
            "catalog" or "disk" when latest=>Read<CatalogData>("../firstnews315/latest-catalog"),
            "catalog" or "disk"=>Read<CatalogData>("disk"),
            "journal"=>sampleHistory??throw new AdapterException("access","Архив не прочитан."),
            "return_files"=>returnSample??throw new AdapterException("access","Проверка не удалась."),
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
        if(Environment.GetEnvironmentVariable("TEST_MODE") is not ("usbbench" or "usbguard" or "usbupdate" or "usbpad" or "usbpadx" or "usbpad5"))throw new InvalidOperationException("No real USB in tests");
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
    // Live integration tests only. A single firmware range can take longer
    // than a UI test on a slow link. A changing byte count or status may
    // extend the inactivity deadline, never the overall budget. Do not copy
    // text, headers, links, device IDs or profile keys to the receipt.
    static Notification? fileProgress;
    internal static void FileProgress(Notification n)
    {
        if(n.Type=="progress")Volatile.Write(ref fileProgress,n);
    }
    internal static async Task WaitForFile(Func<bool> done,int quietMs,int maxSeconds)
    {
        var clock=Stopwatch.StartNew();
        var last=Volatile.Read(ref fileProgress);
        long changed=0,report=30000;
        int moves=0;
        string Stamp()=> $"elapsed={clock.ElapsedMilliseconds}ms changes={moves} bytes={last?.Bytes??0} quiet={clock.ElapsedMilliseconds-changed}ms";
        while(!done())
        {
            await Task.Delay(150);
            var current=Volatile.Read(ref fileProgress);
            if(current!=null&&(current.Bytes,current.Done,current.Total,current.Phase,current.Label)!=
                (last?.Bytes,last?.Done,last?.Total,last?.Phase,last?.Label))
            {
                last=current;
                changed=clock.ElapsedMilliseconds;
                moves++;
            }
            if(clock.ElapsedMilliseconds>=report)
            {
                Log("NETWORK "+Stamp());
                report=clock.ElapsedMilliseconds+30000;
            }
            if(clock.ElapsedMilliseconds>=maxSeconds*1000L||
               (!done()&&clock.ElapsedMilliseconds-changed>=quietMs))
                throw new TimeoutException("Live transfer "+Stamp());
        }
        Log("NETWORK complete "+Stamp());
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
            if(mode=="adapterlife")
            {
                AdapterLife.Check().GetAwaiter().GetResult();
                Log("PASS "+mode);
                return 0;
            }
            Preferences? initial=null;
            if(mode=="actualfirstlaunch")
            {
                initial=Startup.InitialAppearance();
                RenderOptions.ProcessRenderMode=Startup.DrawingMode(initial);
            }
            else if(mode is not ("perf" or "perfgpu" or "motiongpu" or "perftrace" or "perftracesolo"))RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            if(mode.StartsWith("perf"))Usage("base");
            var app=Program.StartApp(initial);
            if(mode.StartsWith("perf"))Usage("WPF");
            var listener=new TextWriterTraceListener(Path.Combine(dir,"trace.log"));
            PresentationTraceSources.DataBindingSource.Switch.Level=SourceLevels.Warning;
            PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
            app.DispatcherUnhandledException+=(_,e)=>{Log("Dispatcher error "+e.Exception);e.Handled=true;app.Shutdown(12);};
            var demo=new Demo(dir);
            if(mode.StartsWith("perf")||mode is "releaseflow" or "releaseproof" or "contrast")demo.found=false;
            IAdapter io=mode is "usbbench" or "usbguard" or "usbupdate" or "usbpad" or "usbpadx" or "usbpad5"?new AdapterClient(false):mode.StartsWith("actual")?new AdapterClient(true,mode is "actualoffline" or "actualofflinepair"):demo;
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
                    await io.DisposeAsync();
                    listener.Flush();listener.Close();
                    Log("PASS "+mode);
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
        if(mode=="networkmodes"){await TestNetworkMode(Pause,Shot,Theme,Resize);return;}
        if(mode=="programwatch"){await ProgramWatchTests(fake,Pause,Shot,Theme,Resize);return;}
        if(mode is "cpucontrol" or "cpulegacy" or "cpuscalar"){await CpuPaths(mode,Pause,Shot);return;}
        if(mode is "actualprojectweb" or "actualprojectoffline"){await ProjectApi(mode,Pause,Shot);return;}
        if(mode is "actualprefbad" or "actualprefnew"){await TestLoadProblem(mode,Pause,Shot,Theme,Resize);return;}
        if(mode=="actualprefretry"){await TestPreferenceRetry(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="actualprefs"){await TestPreferenceExchange();return;}
        if(mode=="settingsexternal"){await SettingsExternal(fake,Pause,Shot,Resize,Click);return;}
         if(mode is "uxmodel" or "uxbuild" or "uxnames" or "uxreturn" or "uxscreen" or "uxsearch" or "uxdensity" or "uxmotion" or "uxvacant")

         {await UxChecks(mode,folder,fake,Pause,Shot,Theme,Resize,Click);return;}

        if(mode=="snapshotv2"){await SnapshotHistoryChecks(folder,fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="snapshot"){await SnapshotChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="recordview"){await ReturnRecordChecks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="returnwire"){ReturnWire(folder);return;}
        if(mode=="returnparser"){ReturnWire(folder,replay:false);return;}
        if(mode=="readscope"){CheckReadScope();return;}
        if(mode=="backtodisk"){await BackToDisk(fake,Wait,Pause,Shot);return;}
        if(mode=="localmarkers"){LocalMarkers();return;}
        if(mode=="actualcachebank"){await CacheBank(Wait,Pause,Shot);return;}
        if(mode=="cachesession"){await CacheSession(fake,Wait,Pause);return;}
        if(mode=="cachenotice"){await CacheNotice(fake,Wait,Pause,Shot);return;}
        if(mode=="cancelledreply"){await CancelledReply(fake,Wait,Pause);return;}
        if(mode=="cachedpick"){await CachedPick(fake,Wait,Pause,Shot);return;}
        if(mode=="returnfiles"){await ReturnFileChecks(fake,Wait,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="returnshift"){await ReturnShifts(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="historyfacts"){await HistoryChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="referencenote"){await ReferenceChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="issuepages"){await TransferPages(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="issuehistory"){await TransferHistory(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="profilenote"){await ProfileNote(Pause,Shot,Theme,Resize);return;}
        if(mode=="incomingrisk"){await IncomingRisk(Pause,Shot,Theme,Resize);return;}
        if(mode=="filealerts"){FileAlerts();return;}
        if(mode=="fileanswers"){await CheckOriginalAnswers(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="filereadback"){await CheckFileReadback(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="archivereplies"){await CheckArchiveReplies(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="starcap"){await FavoriteCapacity(Pause,Shot);return;}
        if(mode=="plancache"){await CheckPlanCache(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="planreview"){await CheckStalePlan(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="modelgoals"){await WizardDeviceChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="airsecond"){await AirSecond(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="cancelplan"){await CancelPlan(fake,Pause,Shot);return;}
        if(mode=="recheckplan"){await CancelPlan(fake,Pause,Shot,recheck:true);return;}
        if(mode=="retireddetails"){await RetiredDetails(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="comparecontext"){await ComparisonContext(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="guidelines"){await GuideLines(fake,Pause,Shot,Theme,Resize,Click);await GuideUserH(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="retiredrows"){await RetiredRows(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="filterscope"){await FilterChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="filtertoggle"){await FilterToggleChecks(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="proberace"){await ProbeRace(fake,Pause);return;}
        if(mode=="idlewatch"){await IdleWatch(fake,Pause,Wait);return;}
        if(mode=="retiredfooter"){await RetiredFooter(fake,Pause,Click);return;}
        if(mode=="serviceowner"){await ServiceOwner(fake,Pause,Click);return;}
        if(mode=="supportowner"){await SupportOwnership(fake,Pause,Click);return;}
        if(mode=="unicodecopy"){await UnicodeCopy(Pause,Click);return;}
        if(mode=="serviceui"){await ServiceChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="comparegaps"){await ComparisonGaps(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="triogaps"){await TrioGaps(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="trio"){await TrioChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="triomodes"){TrioModes();return;}
        if(mode=="originnote"){Specific5036H();OriginNote();return;}
        if(mode=="journalspace"){await JournalSpace(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="journaldata"){await ArchiveConsistency(fake,Pause,Click);return;}
        if(mode=="journalcount"){await JournalChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="trustresponse"){await PairingChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="regionlabels"){await RegionLabels(Pause,Shot,Theme,Resize);return;}
        if(mode=="navreveal"){await NavReveal(Pause,Shot,Theme,Resize);return;}
        if(mode=="captionline"){await TitleLine(Pause,Shot,Theme,Resize);return;}
        if(mode=="navfit"){await NavigationFit(Pause,Shot,Theme,Resize);return;}
        if(mode=="themetiles"){await ThemeTiles(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="contrast"){await ContrastChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="contrastfilter"){await FilterContrast(Pause,Shot,Resize,Click);return;}
        if(mode=="downloadbar"){await DownloadBarChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="bands"){await WidthBandChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="confirmwire"){CheckPromptFrames(folder);return;}
        if(mode=="promptparser"){CheckPromptFrames(folder,false);return;}
        if(mode=="intentui"){await CheckIntent(fake,Wait,Pause,Shot);return;}
        if(mode=="servicepairs"){await PairNotices(fake,Wait,Pause,Shot,Theme,Resize);return;}
        if(mode=="plancases"){await CheckProposals(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="rollbackui"){await CheckRollbackNotice(fake,Wait,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="typedwire"){TypedWire(fake,folder);return;}
        if(mode=="transferwire"){await TransferFrames(folder);return;}
        if(mode=="framecost"){FrameCost(fake,folder);return;}
        if(mode=="frameburst"){FrameBurst();return;}
        if(mode=="catalogcost"){CatalogCost(fake,folder);return;}
        if(mode=="validationcost"){CatalogValidationCost(fake);return;}
        if(mode=="totalscost"){CatalogTotals(fake);return;}
        if(mode=="versionshare"){CatalogVersionSharing(fake);return;}
        if(mode=="projection"){CatalogProjection(fake);return;}
        if(mode=="normalization"){CatalogNormalization(fake);return;}
        if(mode=="orderreplay")
        {
            CatalogOrderReplay(fake);
            var phone=fake.PhoneRead();
            var rotated=phone with{Rows=[..phone.Rows.Skip(1),phone.Rows[0]]};
            fake.overridePhone=rotated;
            await RefreshExplicit();await Pause();
            Lab.Require(SamePhoneView(rotated),"the reordered device and downloads agree");
            var prior=simButtons["kOne"].Content;
            await RefreshExplicit();await Pause();
            Lab.Require(ReferenceEquals(prior,simButtons["kOne"].Content),"settled read kept SIM button");
            fake.overridePhone=null;
            await RefreshExplicit();await Pause();
            Lab.Require(SamePhoneView(phone),"original order works again");
            return;
        }
        if(mode=="shellcost"){await ShellCost(Pause,Theme,Resize);return;}
        if(mode=="commands"){await ShortcutChecks(Pause,Theme,Resize);return;}
        if(mode=="resultfocus"){await ResultFocus(Pause,Theme,Resize);return;}
        if(mode=="aboutpaths"){await AboutPaths(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="aboutkeys"){await AboutKeys(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="locale"){await LocaleChecks(Pause,Shot,Resize,Click,folder);return;}
        if(mode=="dialogs"){NativeDialogChecks(folder);return;}
        if(mode=="faq"){await FaqChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="glossary"){await GlossaryChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="shortcuts"){await ShortcutReference(Pause,Shot,Theme,Resize);return;}
        if(mode=="cataloglife"){await CatalogLifetimes(fake,Pause,Theme);return;}
        if(mode=="idleviews"){await IdleViews(fake,Pause,Theme);return;}
        if(mode=="idleloops"){await IdleLoops(Pause,Theme);return;}
        if(mode=="soak"){await DesktopLifetime(fake,Pause,Wait,Theme,Resize,Click,Shot);return;}
        if(mode=="wheellife"){await WheelLifetimes(Pause,Theme);return;}
        if(mode=="spinnerlife"){await IndicatorLifetimes(Pause,Theme);return;}
        if(mode=="minimized"){await MinimizedWork(Pause,Theme);return;}
        if(mode=="sheetlifetimes"){await SheetLifetimes(Pause,Theme);return;}
        if(mode=="sheetpaging"){await SheetPaging(Pause,Shot,Theme,Resize);return;}
        if(mode=="rowactions"){await RowActionChecks(Pause,Resize,Click);return;}
        if(mode=="rowcontrast"){await RowContrast(Pause,Shot,Theme,Resize);return;}
        if(mode=="wheelburst"){await WheelBurst(Pause,Theme,Resize);return;}
        if(mode=="framegap"){await MissedFrames(Pause,Theme,Resize);return;}
        if(mode=="detailwheel"){await DetailWheel(Pause,Shot,Theme,Resize);return;}
        if(mode is "scalecompact" or "scalewide" or "scaletiny" or "scalemedium")
        {await ScaleChecks(folder,mode,Pause,Theme,Resize);return;}
        if(mode=="shortdownloads"){await ShortDownloadChecks(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="headwarning"){await HeaderWarnings(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="welcomecheck"){await WelcomeChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="reception"){await ReceptionTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="livewatch")
        {
            // A repeated message cannot buy more time. Real movement can,
            // but the absolute deadline must still win in the last case.
            int ticks=0;
            bool Report(bool changing,int limit)
            {
                Lab.FileProgress(new Notification{Type="progress",Phase="download",
                    Bytes=changing?++ticks:10,Label="QA same status"});
                return ticks>=limit;
            }
            await Lab.WaitForFile(()=>Report(true,20),1050,9);
            Lab.Require(ticks>=20,"progress across multiple inactivity windows");
            foreach(bool advances in new[]{false,true})
            {
                var timed=Stopwatch.StartNew();
                ticks=0;
                bool expired=false;
                try{await Lab.WaitForFile(()=>Report(advances,int.MaxValue),advances?8000:430,advances?1:6);}
                catch(TimeoutException ex)when(ex.Message.StartsWith("Live transfer ")){expired=true;}
                Lab.Require(expired&&timed.ElapsedMilliseconds>=(advances?1000:430)&&timed.ElapsedMilliseconds<5800,
                    (advances?"wall":"idle")+" limit reached, "+timed.ElapsedMilliseconds+"ms");
            }
            return;
        }
        if(mode=="radio"){await NetworkChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="nrcalc"){CheckRadioNumbers();return;}
        if(mode=="nrvariants"){CheckRadioVariants();return;}
        if(mode=="padvariants"){CheckTabletVariants();return;}
        if(mode=="padradio"){await TabletRadio(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="actualpadpicker"){await TabletPicker(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="actualmodelsize"){await ModelFieldStability(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="modelradio"){await ModelLookup(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="pickersearch"){await PickerSearchChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode is "modelpicker" or "actualmodelpicker"){await VariantPicker(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="channelmodel"){await ChannelVariant(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="nrpanel"){await ChannelPanel(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="nrorigin"){await ChannelOrigin(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="nrinput"){CheckRadioInput();return;}
        if(mode=="review"){await ReviewChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="archiveedges"){await ArchiveLayoutTests(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizardfresh"){await FreshWizard(fake,Pause,Click);return;}
        if(mode=="wizardowner"){await WizardOwnership(fake,Pause,Click);return;}
        if(mode=="wizard"){await WizardTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizardkeys"){await WizardKeys(Pause,Shot,Theme,Resize,Click);return;}
        if(mode is "wizardwelcome" or "actualwizardwelcome"){await WizardWelcome(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizardcolumns"){await WizardColumns(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizarddiff"){await WizardDiff(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="reviewfacts"){CheckReviewFacts();return;}
        if(mode=="wizardsources"){WizardSources();return;}
        if(mode=="regionplan"){await RegionPlan(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="regionrank"){await RegionRanking(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="regionpanel"){await RegionPanel(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="regionlogic"){CheckRegions();return;}
        if(mode=="bothgoals"){await BothGoals(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="catalogwishes"){await CatalogWishes(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizardresize"){await WizardResize(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizardsteps"){await WizardSteps(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wishlayout"){await WishLayout(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wishes"){await WishTests(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wishdecision"){await WishDecision(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizardexcluded"){await WizardExcluded(fake,Pause,Shot,Theme,Resize,Click);return;}
        Navigate(Section.Profiles);await Pause();
        if(mode=="eventfile"){CheckEventFile(folder);return;}
        if(mode=="eventdigest"){await DigestCheck(Pause);return;}
        if(mode=="reportboundaries"){CheckReportBoundaries();return;}
        if(mode=="support"){await SupportTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="reconnect"){await ReconnectTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="resetadvice"){await ResetAdvice(demo:fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="interruption"){await InterruptedDownload(fake,Pause,Shot,Theme,Resize);return;}
        Lab.Log("Ready "+strip.Message+" · "+deviceTitle.Text+" · "+SelectedTarget+" · "+string.Join(",",totals.Select(t=>t.Text))+" · DPI "+VisualTreeHelper.GetDpi(stage).DpiScaleX);
        if(mode is "perf" or "perfasync" or "perfgpu" or "perfparts" or "perfsmall"
            or "perfsolo" or "perftrace" or "perftracesoft" or "perftracesolo")
        {
            Lab.Usage("ready");
            await Pause(1100);Lab.Usage("settled");
            // Only here, to distinguish retained managed objects from render surfaces.
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();await Pause(250);Lab.Usage("after test-only GC");
            fake.found=true;await Detect();await Pause(500);Lab.Usage("profiles");
            Navigate(Section.Downloads);await Pause(600);Lab.Usage("downloads");
            for(int i=0;i<5;i++){Navigate(Section.Profiles);await Pause(85);Navigate(Section.Downloads);await Pause(75);}
            await Pause(370);Lab.Usage("10 transitions");
            if(mode.StartsWith("perftrace")){await InputTimeline(folder,mode,Pause);return;}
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
        if(mode=="themeperf"){await ThemeCost(folder,Pause,Theme,Resize);return;}
        if(mode=="themeread"){await ReadableTransition(Pause,Shot,Theme,Resize);return;}
        if(mode=="clockpause"){Theme("light",true);await Pause(310);await Motion.TestPausedClocks(Pause);return;}
        if(mode is "motiongpu" or "motionsoft"){await TestTransitions(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="handbook"){await HandbookTests(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="builtdetails"){BuiltInFacts();return;}
        if(mode=="evidenceall"){CheckFieldEvidence();return;}
        if(mode=="actualarchiverows"||mode=="actualarchiveall"){ArchiveEvidence(mode=="actualarchiveall",folder);return;}
        if(mode=="actualarchiveviews"){await ArchiveScreen(Pause,Shot,Theme,Resize);return;}
        if(mode=="guidefields"){ExportOfflineReadings(folder);return;}
        if(mode=="netbook"){await TestMarket(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="evidencecards"){await SourcesOnScreen(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="testtabs"){await TestTabs(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="wizardmessages"){await WizardMessages(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="smspanel"){await SmsPanel(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="scopepanel"){await ScopePanels(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="scopedetails"){await ScopeDetails(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="scopesearch"){await ScopeSearch(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="scopelinks"){await ScopeLinks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="scopetab"){await ScopeTab(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="scopetyping"){ScopeTyping();return;}
        if(mode=="scopeunread"){await ScopeUnread(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="advicescope"){CheckAdviceScope();return;}
        if(mode=="smsfit"){await SmsFit(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="smsshare"){CheckSmsSummary();return;}
        if(mode=="smslogic"){CheckSmsConditions();return;}
        if(mode=="calllogic"){CallLogic();return;}
        if(mode=="callevidence"){CheckVoiceEvidence();return;}
        if(mode=="ltepanel"){await LtePanel(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="ltecontext"){await VoiceConsistency(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="callroute"){await CallRoute(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="callwalk"){await CallWalk(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="callpanel"){await CallPanel(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="callfit"){await CallViewports(Pause,Shot,Theme,Resize);return;}
        if(mode=="callshare"){await CallShare(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="callpriority"){CallPriority();return;}
        if(mode=="linepolicy"){await LinePolicy(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="guidetyping"){await GuideTyping(Pause);return;}
        if(mode=="guideevidence"){await GuideEvidence(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="guidesources"){GuideSources();return;}
        if(mode=="snapshotaction"){await SnapshotAction(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="detachedcatalog"){await DetachedCatalog(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="neighborrefresh"){await NeighborRefresh(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="guidematched"){await GuideMatched(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="voiceexamples"){VoiceExamplesCheck();return;}
        if(mode=="voicerules"){await VoiceRules(Pause,Shot,Theme,Resize);return;}
        if(mode=="dualsource"){await DualSource(fake,Pause);return;}
        if(mode=="operatorscope"){await OperatorScope(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="postlabels"){await PostLabels(Pause,Shot,Resize);return;}
        if(mode=="searchreturn"){await SearchReturn(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="visiblenetworks"){await VisibleNetworks(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="accesstoguide"){await AccessToGuide(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="apnphonebook"){await DetachedPhoneHelp(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="apnsources"){await ApnSources(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="apncopyarea"){await ApnCopies(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="apnarea"){await ApnConditions(fake,Pause,Shot);return;}
        if(mode=="apnfacts"){AccessChecks();return;}
        if(mode=="planaccess"){await PlanAccessView(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="incomingplan"){await IncomingPlan(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="apntablet"){TabletPairs();return;}
        if(mode=="tabletaccess"){await TabletHelp(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="tabletbook"){await BookAccessChecks(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="accessswap"){await AccessSwap(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="apncompact"){await CompactAccess(Pause,Shot,Resize,Click);return;}
        if(mode=="apnsearch"){await SearchAccess(Pause,Shot,Resize);return;}
        if(mode=="apncard"){await AccessCards(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="apngoal"){await AccessGoals(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="apnscope"){await AccessScope(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="priorarrival"){await VerifyPriorArrival(fake,Pause);return;}
        if(mode=="crossselection"){await VerifyCrossSelector(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="watchcoverage"){await VerifyWatchCoverage(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="watchdetail"){await WatchTests(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="releaseflow"){await ReleaseFlowTests(fake,Pause,Shot,Click);return;}
        if(mode=="feedcontext"){await FeedContext(fake,Pause);return;}
        if(mode=="unsavedfeed"){await UnsavedFeed(fake,Pause,Shot);return;}
        if(mode=="basisshift"){await BasisShift(fake,Pause);return;}
        if(mode=="releasehint"){await ReleaseHint(Pause,Shot,Resize);return;}
        if(mode=="matchcatalog"){await MatchCatalog(Pause,Shot,Theme,Resize);return;}
        if(mode=="pairintegrity"){await PairIntegrity(fake,Pause);return;}
        if(mode=="proofstate"){await ProofState(fake,Pause,Shot);return;}
        if(mode=="autosafety"){await AutoSafety(fake,Pause);return;}
        if(mode=="partretry"){await PartialRetry(fake,Pause);return;}
        if(mode=="releaseproof"){await ProtocolUi(fake,Wait,Shot,Theme,Resize);return;}
        if(mode=="actualstopweb"){await StopVersionTests(Pause,Shot,Click);return;}
        if(mode=="actualdiscovery"){await DiscoveryTests(Wait,Shot,Theme);return;}
        if(mode is "actualhistory" or "actualofflinepair"){await HistoricalCatalogs(Pause,Shot,Theme,Resize);return;}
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
            var counts=models.Select(m=>ModelReview.For(m)).OfType<ModelReview>().ToArray();
            Lab.Require(counts.Length==31&&counts.Count(m=>m.InList)==9&&counts.Count(m=>m.Build=="24B91034")==1,
                "31 inspected iPhones, nine in the common device list, one alternative software build");
            Lab.Require(ModelReview.For(new PhoneModel("iPhone20,1","V53AP","iPhone 17 Pro"))==null&&
                ModelReview.For(new PhoneModel("iPhone19,3","V64SAP","iPhone 18 Pro Max"))==null,
                "do not infer hardware from a display name, model prefix or another regional variant");
            var added=CompatibilityRange("iPhone18,1",[new IosChoice("next","29.1","T","stable"),
                new IosChoice("preview","30.1","X","beta"),new IosChoice("alt","29.1","V","release")]);
            Lab.Require(added.First?.Builds=="23A341, 23A345"&&added.Last?.Builds=="T, V",
                "keep both built-in launch builds after an incomplete live refresh");
            Compatibility();await Pause(210);
            var choice=Descendant<ComboBox>(sheet)!;
            Lab.Require(choice!=null&&choice.Items.Count==65&&choice.IsEnabled,"picker populated");
            // Read the bundled data independently of the picker and its
            // release cache. A new public release must advance every target,
            // including devices on a different maintenance branch.
            using var embedded=typeof(BuiltInReleases).Assembly.GetManifestResourceStream("CarrierSelector.Builds.json")!;
            using var fixture=System.Text.Json.JsonDocument.Parse(embedded);
            Lab.Require(fixture.RootElement.EnumerateObject().Select(x=>x.Name).Order()
                .SequenceEqual(models.Select(m=>m.Product).Order()),"all and only supported models in the embedded source");
            foreach(var m in models)
            {
                choice!.SelectedItem=m;
                UpdateLayout();
                var (first,last)=PublicBounds(releases[m.Product]);
                Lab.Require(ReferenceEquals(choice.SelectedItem,m)&&first!=null&&last!=null,"stable range "+m.Product);
                var releasesForModel=fixture.RootElement.GetProperty(m.Product).EnumerateArray()
                    .Where(x=>x.GetProperty("channel").GetString() is "stable" or "public" or "release")
                    .Select(x=>(Version:Version.Parse(x.GetProperty("version").GetString()!),
                        Date:x.GetProperty("released").GetString()!,Build:x.GetProperty("build").GetString()!))
                    .Where(x=>x.Version.Major>=18).ToArray();
                var os=m.Product.StartsWith("iPad",StringComparison.Ordinal)?"iPadOS":"iOS";
                var rendered=RenderedItems<TextBlock>(sheet).Select(x=>x.Text).ToArray();
                void CheckEdge(CatalogueVersion actual,Version expected,string edge)
                {
                    var builds=string.Join(", ",releasesForModel.Where(x=>x.Version==expected)
                        .OrderBy(x=>x.Date,StringComparer.Ordinal).ThenBy(x=>x.Build,StringComparer.Ordinal)
                        .Select(x=>x.Build).Distinct());
                    var line=$"{os} {expected} ({builds})";
                    Lab.Require(actual.Version==expected.ToString()&&actual.Builds==builds&&
                        rendered.Count(x=>x==line)==1,edge+" "+m.Product+" "+line);
                }
                CheckEdge(first!,releasesForModel.Min(x=>x.Version)!,"FIRST");
                CheckEdge(last!,releasesForModel.Max(x=>x.Version)!,"LAST");
                Lab.Require(CompatibilityRange(m.Product,[])==(first,last)&&
                    CompatibilityRange(m.Product,[new IosChoice("beta","30.7","A","beta")])==(first,last),
                    "offline fallback keeps the known stable range "+m.Product);
                var study=ModelReview.For(m);
                Lab.Require((study==null)==m.Tablet&&ModelReview.For(m with{Hardware="not-a-board"})==null&&
                    RenderedItems<ActionButton>(sheet).Count(b=>System.Windows.Automation.AutomationProperties.GetName(b)
                        =="Четыре оператора России")== (m.Tablet?0:1),"show the correct board "+m.Product);
                if(study!=null)
                {
                    bool listed=m.Product.StartsWith("iPhone13,",StringComparison.Ordinal)||
                        m.Product is "iPhone14,2" or "iPhone14,3" or "iPhone14,4" or "iPhone14,5" or "iPhone14,6";
                    Lab.Require(study.InList==listed&&study.Files.Contains(listed?"7 файлов":"4 файла")&&
                        study.Build==(m.Product=="iPhone19,4"?"24B91034":"24B156"),"exact hardware group "+m.Product);
                }
                if(m.Product is "iPad17,2" or "iPad17,4")
                    Lab.Require(first!.Version=="26.0.1"&&first.Builds.Contains("23A8464")&&first.Builds.Contains("23A8466"),"both iPad builds");
                if(m.Product=="iPhone18,1")
                {
                    Lab.Require(first!.Version=="26.0"&&first.Builds=="23A341, 23A345","iPhone 17 Pro both launch builds");
                    await Shot("support-phone");
                }
            }
            choice!.SelectedItem=models.First(m=>m.Product=="iPhone18,1");
            UpdateLayout();
            ActionButton VoiceEvidenceButton(string label)=>RenderedItems<ActionButton>(sheet).Single(b=>
                System.Windows.Automation.AutomationProperties.GetName(b)==label);
            void ExpectReview(PhoneModel? m)
            {
                UpdateLayout();
                var words=RenderedItems<TextBlock>(sheet).Select(x=>x.Text).ToArray();
                var sample=m==null?null:ModelReview.For(m);
                Lab.Require(words.Contains(ModelReview.Common)==(sample!=null)&&
                    (sample==null||new[]{m!.Label+" · "+sample.Title,sample.Files,sample.List,ModelReview.Scope}.All(w=>words.Contains(w))),
                    "exact physical-device scope on switch "+m?.Product);
            }
            ExpectReview(null);
            Click(VoiceEvidenceButton("Четыре оператора России"));await Shot("support-comparison");
            ExpectReview(choice.SelectedItem as PhoneModel);
            foreach(string product in new[]{"iPhone14,2","iPhone19,4","iPhone19,3","iPhone19,7","iPhone14,6"})
            {
                choice.SelectedItem=models.Single(m=>m.Product==product);
                ExpectReview((PhoneModel)choice.SelectedItem);
            }
            Theme("dark");Resize(765,564);await Pause(180);
            Click(VoiceEvidenceButton("Свернуть сравнение"));ExpectReview(null);
            Click(VoiceEvidenceButton("Четыре оператора России"));await Pause(330);
            await Shot("support-comparison-small");
            ExpectReview((PhoneModel)choice.SelectedItem);
            var warning=RenderedItems<TextBlock>(sheet).Single(x=>x.Text==ModelReview.Scope);
            var area=Ui.Parent<ScrollViewer>(warning)!;
            var lower=warning.TranslatePoint(new Point(0,warning.ActualHeight),area).Y;
            Lab.Require(lower>0&&lower<=area.ViewportHeight+1,"show complete scope after narrow reveal "+lower+"/"+area.ViewportHeight);
            choice.SelectedItem=models.First(m=>m.Product=="iPad7,12");
            ExpectReview(null);
            Theme("dark");Resize(970,700);
            await Shot("support-ipad");
            Resize(765,564);await Shot("support-small");
            sheet.Dismiss();await Pause(245);
            Lab.Require(!sheet.Active&&SelectedTarget==original&&WatchModel==savedWatch&&savedBuilds.SequenceEqual(pickedBuilds),
                "inspect without changing the model, selected firmware or saved builds");
            return;
        }
        if(mode=="pickerlayout"){await PickerLayoutTests(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="bookwidth"){await BookWidth(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="simwidth"){await SimWidth(Pause,Shot,Theme,Resize);return;}
        if(mode=="rowalign"){await RowAlign(Pause,Shot,Theme,Resize);return;}
        if(mode=="guidekey"){await PinnedGuide(Pause,Shot,Theme,Resize);return;}
        if(mode=="guidepages"){await PageGuide(Pause,Theme,Resize,Click);return;}
        if(mode=="actions"){await ActionLayoutTests(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="earlybuilds"){await EarlyBuilds(fake,Pause,Shot);return;}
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
            if(mode=="actualoffline"){await OfflineSession(Shot);return;}
            if(mode=="actualremove"){await ProfileRemovalChecks(Pause,Shot,Theme,Resize,Click);return;}
            if(mode=="actualclear"){await CacheRemovalChecks(folder,Pause,Shot);return;}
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
                int[] numbers=[679,1,2,678,0];
                var figures=totals.Select(t=>int.Parse(t.Text)).ToArray();
                Lab.Require(figures.SequenceEqual(numbers),"exact 679 / 1 / 2 / 678 / 0");
                Lab.Require(numbers[0]==numbers[1]+numbers[3]+numbers[4],"Apple counts add up independently of included copies");
                for(int i=0;i<4;i++)
                {
                    Click((ActionButton)bins.Children[i]);
                    await Pause(120);
                    Lab.Require(downloads.Model.View.Count==numbers[i],"counter view "+i+" contains "+numbers[i]);
                }
                downloads.Filter(ProfileFilter.Saved);
                await Pause(110);
                var names=downloads.Model.View.Cast<ProfileRow>().Select(v=>v.Name+" "+v.Version).Order().ToArray();
                Lab.Require(names.SequenceEqual(new[]{"1and1_de 73.0"}),"downloaded Apple file only");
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
                    var stop=Stopwatch.StartNew();
                    CancelNow();
                    await Wait(()=>!busy,120000);await Pause(200);
                    Lab.Require(!second.Queued&&later.Count==0&&second.Marked&&second.CanFetch&&!first.Busy,"cancel clears entire queue");
                    Lab.Log($"STOP {stop.ElapsedMilliseconds}ms "+strip.Message);
                    Lab.Require(!strip.Message.Contains("не ответила на отмену")&&
                        !second.Available&&!third.Available&&plan.Count==0,
                        "cooperative stop while reading, queued packages not downloaded");
                    return;
                }
                await Lab.WaitForFile(()=>!busy&&later.Count==0,240000,8400);
                Lab.Require(first.Available&&second.Available&&!third.Available&&!first.Busy&&!second.Queued,"queue materialized two only");
                Lab.Require(downloads.Model.Saved==5&&totals[1].Text=="5"&&totals[2].Text=="2","queue totals");
                await Shot("queue-finished");
                return;
            }
            if(mode=="actualtransfer")
            {
                Select(downloads,"MTN_cy");await Pause();
                Click(getMarked);
                await Lab.WaitForFile(()=>!busy,190000,4200);
                await Pause(120);
                Lab.Require(downloads.Selected is {State:"saved",Name:"MTN_cy",Version:"73.0"}&&
                    downloads.Model.Saved==4&&downloads.Model.Included==2&&plan.Count==0,strip.Message);
                await Shot("one-from-ui");
                await OpenCatalog(true,true);
                Lab.Require(downloads.Model.Rows.Single(x=>x.Name=="MTN_cy"&&x.Version=="73.0").Available&&
                   downloads.Model.Rows.Single(x=>x.Name=="MTN_cy"&&x.Version=="72.0").Bundled&&
                   downloads.Model.Saved==4&&downloads.Model.Included==2,"two versions preserved after disk read");
                return;
            }
            if(mode=="actual")return;
            throw new ArgumentException("Unknown adapter test: "+mode);
        }
        if(mode is "usbpad" or "usbpadx" or "usbpad5"){await TabletUsbChecks(mode,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="usbupdate"){await CheckVirtualUpdate(Wait,Pause,Shot,Theme,Resize);return;}
        Lab.Require(Connected&&connected!.Lines.Count==2,"two virtual SIM, actual catalog");
        Lab.Require(HasIndex&&downloads.Model.Total==681,"downloads connected");
        Lab.Require(downloads.Model.Included==2&&downloads.Model.Saved==(mode is "usbbench" or "usbguard"?4:9),"saved and included separate");
        Lab.Require(downloads.Model.Rows.Count(r=>r.Region.International)==30,"30 international names");
        Lab.Require(downloads.Model.Rows.All(r=>r.Country!="Без региона"),"all regions");
        if(mode is "releases" or "autonews" or "stable273"){await ReleaseChecks(fake,Pause,Shot,Theme,Resize,mode=="autonews");return;}
        if(mode=="identity"){await IdentityChecks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="hostlogo"){HostLogoChecks();return;}
        if(mode=="evidenceflow"){EvidenceFlow(fake);return;}
        if(mode=="boardview"){await BoardView(fake,Pause,Shot,Resize);return;}
        if(mode=="speechview"){SpeechView(fake);return;}
        if(mode=="bookshare"){BookShare();return;}
        if(mode=="boardpair"){BoardPair();return;}
        if(mode=="voicepair"){await VoicePair(Pause,Shot,Resize);return;}
        if(mode=="sheetfocus"){await SheetFocus(Pause,Shot,Theme,Resize);return;}
        if(mode=="keys"){await KeyboardChecks(Pause,Shot);return;}
        if(mode=="softwarecheck"){await GraphicChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="projectnames"){await ProjectNames(fake,Pause,Shot,Resize,Click);return;}
        if(mode=="noticetitles"){await NoticeTitles(Pause,Shot,Theme,Resize);return;}
        if(mode=="licensesearch"){await LicenseSearch(Pause,Shot,Theme,Resize);return;}
        if(mode=="releaseviewport"){await ReleaseViewport(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="zipviewport"){await ZipViewport(fake,folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="projectcheck"){await AppReleaseChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="archivehistory"){await CheckStoredArchives();return;}
        if(mode=="archivestory"){await LocalArchiveStory(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="releaseprefs"){await ReleasePreferences(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="devicetarget"){await DeviceTarget(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="settingrows"){await SettingRows(Pause,Shot,Theme,Resize);return;}
        if(mode=="recoverytoggle"){await RecoveryToggle(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="recoveryshape"){await RecoveryShape(Pause,Shot,Theme,Resize);return;}
        if(mode=="storageintent"){await StorageIntent(Pause);return;}
        if(mode=="storageaccess"){await StorageAccess(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="storagefind"){await StorageFind(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="storagefirst"){await StorageFirst(Pause,Shot,Theme,Resize);return;}
        if(mode=="storagechecks"){await StorageChecks(Pause,Shot,Theme,Resize);return;}
        if(mode=="storageinvalid"){await StorageInvalid(fake,Pause,Wait,Shot);return;}
        if(mode=="storagereadback"){await StorageReadback(fake,Pause,Wait,Shot);return;}
        if(mode=="storagestatus"){await StorageMessages(fake,Pause,Wait,Shot,Theme);return;}
        if(mode=="compareprofiles"){await ComparisonChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="marksummary"){await MarkSummary(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="filterlabel"){await FilterLabel(Pause,Shot,Theme,Resize);return;}
        if(mode=="downloadstats"){await DownloadStats(Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="downloadstable"){await DownloadStable(Pause,Shot,Theme,Resize);return;}
        if(mode=="downloadmixed"){await DownloadMixed(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="downloadscope"){await DownloadScope(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="queryrace"){await QuickQueryActions(fake,Pause,Click);return;}
        if(mode=="beforesearch"){await SearchBeforeCatalog(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="catalogchecks"){CatalogChecks(fake);return;}
        if(mode=="detailfacts"){await DetailFreshness(Pause);return;}
        if(mode=="virtualpanels"){await VirtualPanels(folder,Pause,Resize,Theme);return;}
        if(mode=="bulkpicks"){BulkPicks(fake,folder);return;}
        if(mode=="deletescope"){await DeleteScope(fake,Pause);return;}
        if(mode=="phonecounts"){await PhoneCountChecks(fake);return;}
        if(mode=="diskcounts"){await InventoryChecks(fake);return;}
        if(mode=="profilezip"){await ProfileArchiveChecks(fake,Pause);return;}
        if(mode=="reviewchanges"){await ReviewChangeChecks(fake,Pause);return;}
        if(mode=="splitbatch"){await SplitBatchChecks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="queuecontinue"){await QueueContinue(fake,Pause,Shot);return;}
        if(mode=="releasejump"){await ReleaseJumpChecks(fake,Pause,Shot);return;}
        if(mode=="stalelink"){await StaleReleaseActions(fake,Pause);return;}
        if(mode=="releasevariants"){await ReleaseVariants(fake,Pause,Shot);return;}
        if(mode=="staleresult"){await TransferContextChecks(fake,Pause);return;}
        if(mode=="queuereview"){await QueueReviewChecks(fake,Pause,Shot);return;}
        if(mode=="resume"){await ResumeChecks(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="rangeui"){await RealRanges(folder,Pause,Shot,Theme,Resize);return;}
        if(mode=="assignmentreport"){AssignmentReportChecks();return;}
        if(mode=="assignments"){await AssignmentChecks(fake,Pause,Shot,Theme,Resize,Click);return;}
        if(mode=="prismdesign"){await PrismAppearance(fake,Pause,Shot,Theme,Resize);return;}
        if(mode=="strip"){await ProgressChecks(Pause);return;}
        if(mode=="progressburst"){ProgressBurst();return;}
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
        if(mode=="disklink")
        {
            Lab.Require(HasIndex&&Connected&&downloads.Model.Saved>0,"same firmware already in memory");
            var target=downloads.Model.Target!;
            downloads.Reset();downloads.QueryBox.Text="Tele2_ru";await Pause(180);
            Navigate(Section.Storage);await Wait(()=>!busy&&sets.Length!=0);
            fake.diskUnavailable=true;
            await OpenStoredProfiles(target);await Pause(180);
            Lab.Require(!downloads.SelectingCached&&downloads.QueryBox.Text=="Tele2_ru"&&
                strip.Message.Contains("прервана"),"cancelled read cannot select stale cached rows");
            Navigate(Section.Storage);await Wait(()=>!busy);
            fake.diskUnavailable=false;
            await OpenStoredProfiles(target);await Pause(180);
            Lab.Require(downloads.SelectingCached&&downloads.QueryBox.Text==""&&
                downloads.Model.View.Count==downloads.Model.Saved,"success shows current saved files");
            return;
        }
        if(mode=="partial")
        {
            Lab.Require(Connected&&CanChange&&profiles.Model.Total==681&&downloads.Model.Total==681,"full catalog initially");
            profiles.Reset();Select(profiles,"MobiCom_mn");Place(profiles.Selected!);
            Lab.Require(plan.Count==1,"one unsent choice");
            fake.partialIndex=true;
            await RefreshExplicit();await Pause();
            Lab.Require(Connected&&profiles.Model.Total==2&&profiles.Model.Included==2&&profiles.Model.View.IsEmpty&&!CanChange&&missingIndex.IsVisible,"2 embedded only, change blocked");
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
            int attempts=fake.readAttempts;
            foreach(bool silent in new[]{false,true})
            {
                await OpenCatalog(true,silent);await Pause(80);
                Lab.Log($"local quiet={silent} reads={fake.reads-before} attempts={fake.readAttempts-attempts} total={profiles.Model.Total} device={CanChange} cache={downloads.Model.Total}");
                Lab.Require(Connected&&!CanChange&&missingIndex.Visibility==Visibility.Visible&&profiles.Model.Total==2&&
                    downloads.Model.Total==681&&fake.readAttempts==attempts&&fake.reads==before&&plan.Count==0,
                    "checking local files must not re-read USB or grant phone access, quiet="+silent);
            }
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
                if(profiles.Model.View.Count!=(j==0?1:679))throw new Exception("wrong results");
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
                await DownloadActionsAtScale((int)(scale*100),scale,Pause,Shot);
                Navigate(Section.Settings);await Shot("settings-"+pct,scale);
            }
            return;
        }
        if(mode is "usbbench" or "usbguard")
        {
            Resize(1400,864);await Pause(180);
            var generic=downloads.Model.Rows.Single(x=>ConfirmationCheck.General(x.Name));
            Lab.Require(!generic.Data.Eligible&&profiles.Model.Rows.All(p=>p.Key!=generic.Key)&&profiles.Model.Total==680,
                "Unknown is for download only, no install choice");
            Lab.Require(connected!.DownloadOnly.Length==1&&connected.ForDownloads().Rows.Length==681,
                "device and downloads reuse one scan");
            Lab.Require(strip.Message.Contains("Для выбора 678 из 679"),"two scopes explained");
            foreach(var bad in new[]{generic.Data with{Key=connected.Rows[0].Key},
                generic.Data with{Name="Tele2_ru",Eligible=true},generic.Data with{Source="app"},
                generic.Data with{Recommended=["kOne"]}})
                Lab.Require((connected with{DownloadOnly=[bad]}).ForDownloads().Rows.Length==680,
                    "mixed or actionable supplemental row rejected");
            CurrentPhone();
            Lab.Require(HasIndex&&downloads.Model.Total==681&&connected.Rows.Length==680,
                "reselection never shrinks the catalog or changes choices");
            double dpi=VisualTreeHelper.GetDpi(stage).DpiScaleX;
            Lab.Require(connected is {Ready:true}&&connected.Lines.Count==2&&CanChange,
                "virtual pair ready · "+strip.Message);
            Navigate(Section.Profiles);
            await Pause(160);
            Lab.Require(dpi>0&&stage.ActualHeight>400&&stage.ActualWidth>470,"usable virtual device layout");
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
                if(mode=="usbguard"&&allow)
                {
                    Lab.Require(sheet.Active&&!sheet.Critical&&sheet.Title=="Установка остановлена","readable partial result");
                    Lab.Require(strip.Message.Contains("SIM 2")&&strip.Message.Contains("возврат")&&strip.Message.Contains("другой SIM"),
                        "partial return reason retained in UI");
                    Lab.Require(plan.Count==0&&adapterUncertain&&deviceProblem?.Text.Contains("сверка обеих линий")==true,
                        "stale plan discarded and privacy-safe category");
                    await Shot("partial-large",dpi);
                    Resize(508,630);await Pause(250);await Shot("partial-small",1);
                }
                if(sheet.Active)sheet.Dismiss();
            }
            Select(profiles,"MobiCom_mn");await Pause();
            Click(primaryAction);ChooseSim("kTwo");Click(primaryAction);
            Lab.Require(plan.Count==2,"two lines in plan");
            var beforeDecline=connected!;
            Click(planButton);await Pause();
            Lab.Require(sheet.Active&&!sheet.Critical,"preflight");
            sheet.ChooseForLab();
            await Decision("confirmation",false);
            foreach(var key in Slots)
            {
                var prior=beforeDecline.Lines[key];var current=connected!.Lines[key];
                var comparable=prior with{Original=current.Original,BaselineState=current.BaselineState};
                Lab.Log($"After denial {Ui.Slot(key)} {prior.BaselineState} to {current.BaselineState}, snapshot agrees {current.Original==prior.Now}, other fields agree {SameLineReading(comparable,current)}, same device {SameDeviceContext(beforeDecline,connected)}");
            }
            Lab.Log($"After cancel {connected?.Lines["kOne"].Profile} plan={plan.Count}, valid view identity={connected?.Context.Length>0}");
            Lab.Require(connected!.Lines["kOne"].Profile=="Tele2_ru"&&plan.Count==2,"real denial preserved selections with unchanged session");
            Theme("dark");
            Click(planButton);sheet.ChooseForLab();
            await Decision("bind-second",true);
            if(mode=="usbguard")return;
            Theme("light");
            Lab.Require(connected!.Lines.Values.All(x=>x.Profile=="MobiCom_mn"),"bound on virtual pair");
            Navigate(Section.Recovery);await Shot("recovery");
            chosenLines["kOne"].IsChecked=true;chosenLines["kTwo"].IsChecked=true;
            async Task Inventory(string mark)
            {
                var previous=connected;
                var selection=chosenLines.Values.Select(x=>x.IsChecked).ToArray();
                Click(checkReturns);
                await Wait(()=>!busy&&(sheet.Active||!CanChange));
                await Pause(130);
                Lab.Log("inventory "+strip.Message);
                Lab.Require(sheet.Active&&!sheet.Critical&&sheet.Title=="Файлы для возврата","real worker inspection");
                var labels=BookVisual<TextBlock>(sheet).Select(x=>x.Text).ToArray();
                await Shot(mark,dpi);
                Lab.Require(new[]{"Tele2_ru","MegaFon_ru"}.All(p=>labels.Count(x=>x.StartsWith(p)&&x.Contains("подпись"))==1),
                    "both signed rollback copies checked");
                Lab.Require(ReferenceEquals(connected,previous)&&selection.SequenceEqual(chosenLines.Values.Select(x=>x.IsChecked)),
                    "inventory preserves live session and exact selection");
                sheet.Dismiss();await Pause(180);
            }
            await Inventory("prepared");
            Click(repairs["restore"]);await Decision("restore",true);
            Lab.Require(connected!.Lines["kOne"].Profile=="Tele2_ru"&&connected!.Lines["kTwo"].Profile=="MegaFon_ru","restored virtual pair");
            await Shot("restored");
            await Inventory("after-return");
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
        else if(mode=="scroll")await ScrollTests(Shot,Pause,fake);
        else throw new ArgumentException("Unknown desktop test: "+mode);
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
