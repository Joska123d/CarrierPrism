#if QA
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;

internal sealed partial class AdapterClient
{
    internal System.Diagnostics.Process? LabFileReader()
    {
        lock(lifetime)
            return filesOnly&&process is {HasExited:false} child?
                System.Diagnostics.Process.GetProcessById(child.Id):null;
    }
}

internal sealed partial class Demo
{
    internal TaskCompletionSource<ReleaseFeed>? pendingVersionReply;
    internal IProgress<Notification>? earlyOutput;
    internal bool askedEarly;
    internal bool askedSizes;
    internal int directoryCalls;
    internal static readonly IosChoice PhoneBuild=new("27.2.1","27.2.1","24B156","stable");
    internal static readonly IosChoice Previous=new("27.2","27.2","24B119","stable");
    internal static readonly IosChoice Candidate=new("27.2 RC","27.2","24B115","rc");
    internal static readonly IosChoice Beta=new("27.2 beta","27.2","24B5084k","beta");
    internal static readonly IosChoice Replacement=new("27.2.1","27.2.1","24B157","stable");
    internal static readonly IosChoice Future=new("29.3","29.3","26C518","stable");
    Initialization Hello(object? args)
    {
        var init=Read<Initialization>("hello");
        if((ProtocolLab||Environment.GetEnvironmentVariable("TEST_MODE")=="pickerlayout")&&!init.Models.Any(m=>m.Product=="iPad13,2"))
            return init with{Models=[..init.Models,new PhoneModel("iPad13,2","J308AP","iPad Air 4")]};
        if(Environment.GetEnvironmentVariable("TEST_MODE")!="versionpicker")return init;
        Lab.Require(JsonSerializer.SerializeToElement(args,JsonFormat.Options).GetProperty("includeVersions").GetBoolean(),
                    "cache requested at initial handshake");
        init.Settings.AutoCheck=true;
        var data=init.Models.Select((m,i)=>(m.Product,i)).ToDictionary(x=>x.Product,x=>
            x.Product=="iPhone18,1"?new[]{PhoneBuild,Previous,Candidate,Beta}:
            new[]{new IosChoice("26.4","26.4","23D"+(x.i+100),"stable"),Previous});
        return init with{VersionLists=data};
    }
    internal TaskCompletionSource<ReleaseFeed> Hold()
    {
        pendingVersionReply=new(TaskCreationOptions.RunContinuationsAsynchronously);
        return pendingVersionReply;
    }
    async Task<ReleaseFeed> VersionReply(object? args,CancellationToken cancel)
    {
        directoryCalls++;
        var json=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        askedSizes=json.TryGetProperty("historySizes",out var sizes)&&
            BuiltInReleases.All.All(p=>sizes.TryGetProperty(p.Key,out var n)&&n.GetInt32()==p.Value.Length);
        Lab.Require(json.GetProperty("allModels").GetBoolean()&&json.GetProperty("force").GetBoolean(),
                    "one forced metadata read for the whole model directory");
        return await pendingVersionReply!.Task.WaitAsync(cancel);
    }
}

internal sealed partial class ShellWindow
{
    async Task UntilPicker(Func<bool> done,Func<int,Task> wait)
    {
        for(int i=0;i<500&&!done();i++)await wait(30);
        Lab.Require(done(),"version picker settled");
    }
    async Task EarlyBuilds(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        Navigate(Section.Downloads);
        var main=models.Single(m=>m.Product=="iPhone18,1");
        var other=models.First(m=>m.Product!=main.Product);
        var old=SelectedTarget;
        var mark=downloads.Model.Rows.First(x=>x.CanMark);
        mark.Marked=true;downloads.Select(mark);SelectedCount();
        downloads.QueryBox.Text=mark.Name;await wait(190);
        var initial=ios.Items.Count;
        var saved=ios.ItemsSource;
        var alternate=Demo.Future with{Build="26C519"};
        Notification Row(IosChoice row,IosChoice test)
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new {type="progress",phase="versions",id=19,
                  stableBuilds=new Dictionary<string,IosChoice>{{main.Product,row},{other.Product,test}}},JsonFormat.Options);
            return WorkerFrames.Parse<ReleaseFeed>(bytes,19);
        }
        var hold=demo.Hold();
        var refresh=Versions();
        await UntilPicker(()=>demo.directoryCalls==1,wait);
        Lab.Require(demo.askedEarly&&demo.earlyOutput!=null,"ask for release list before slow archive response");
        var stream=demo.earlyOutput!;
        foreach(var invalid in new[]{alternate with{Label="invalid"},Demo.Beta,alternate with{Channel="local"},
                alternate with{Build="path\\file"},alternate with{Released="0000-00-00"},null!})
        {
            stream.Report(Row(Demo.Future,invalid));await wait(40);
            Lab.Require(ios.Items.Count==initial&&ReferenceEquals(saved,ios.ItemsSource)&&
                       !releases[main.Product].Contains(Demo.Future),"malformed early table is ignored as one unit");
        }
        ios.IsDropDownOpen=true;await wait(110);
        stream.Report(Row(Demo.Future,alternate));await wait(170);
        Lab.Require(pendingChoices&&ReferenceEquals(saved,ios.ItemsSource),"defer early list under pointer");
        ios.IsDropDownOpen=false;
        await UntilPicker(()=>!pendingChoices,wait);
        Lab.Require(ios.Items.Contains(Demo.Future)&&ios.Items.Count==initial+1&&releases[other.Product].Contains(alternate)&&
             old==SelectedTarget&&HasIndex&&mark.Marked&&mark==downloads.Selected&&downloads.QueryBox.Text==mark.Name&&
             !refresh.IsCompleted&&ListingVersions&&getMarked.IsEnabled&&demo.saveAttempts==0&&feed==null,
             "new stable is selectable without waiting for history, preserving catalog and target");
        await shot("early",1);
        var received=ios.ItemsSource;
        stream.Report(Row(Demo.Future,alternate));await wait(90);
        Lab.Require(ReferenceEquals(received,ios.ItemsSource),"duplicate report does not rebind the picker");
        ios.SelectedItem=Demo.Future;
        var final=Demo.Future with{Released="2027-01-02"};
        hold.SetResult(new ReleaseFeed(main.Product,main.Hardware,final,[final,Demo.PhoneBuild],true,false,
            "","","live","live",true,null));
        await refresh;await wait(110);
        Lab.Require(ios.Items.Count==2&&ios.SelectedItem as IosChoice==final&&
            newlyFound.Contains((main.Product,final.Build))&&demo.saveAttempts==0,"final adds date and keeps explicit choice without autoload");
        stream.Report(Row(Demo.Replacement,Demo.Previous));await wait(120);
        Lab.Require(!ios.Items.Contains(Demo.Replacement)&&ios.SelectedItem as IosChoice==final,"late progress ignored");
        var held=demo.Hold();var refresh2=Versions();
        await UntilPicker(()=>demo.directoryCalls==2,wait);
        var second=demo.earlyOutput!;
        Lab.Require(loadVersions.IsEnabled&&loadVersions.Content is Vector{Symbol:"close"},
                    "manual lookup can be stopped");
        var beforeWidth=loadVersions.ActualWidth;
        loadVersions.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,loadVersions));
        second.Report(Row(Demo.Replacement,Demo.Previous));
        await refresh2;await wait(60);
        Lab.Require(held.Task.IsCompleted==false&&!ios.Items.Contains(Demo.Replacement)&&
                    !ListingVersions&&demo.saveAttempts==0&&beforeWidth==loadVersions.ActualWidth&&
                    loadVersions.IsEnabled&&loadVersions.Content is Vector{Symbol:"refresh"}&&
                    System.Windows.Automation.AutomationProperties.GetName(loadVersions)=="Обновить список сборок",
                    "no hints after cancel, retry without resizing the button");
        preferences.AutoCheck=false;
        Navigate(Section.Releases);await wait(110);
        releasePhone.SelectedItem=main;
        var check=demo.Hold();
        var action=CheckReleases();
        await UntilPicker(()=>demo.directoryCalls==3,wait);
        var finalHint=Demo.Future with{Label="29.4",Version="29.4",Build="26D105"};
        var update=demo.earlyOutput!;
        update.Report(Row(finalHint,null!));await wait(90);
        Lab.Require(!releaseStep.Text.Contains("26D105")&&!releases[main.Product].Contains(finalHint),
                    "no malformed intermediate label");
        update.Report(Row(finalHint,alternate));await wait(135);
        Lab.Require(demo.askedEarly&&releaseStep.Text.Contains("29.4 (26D105)")&&feed==null&&
                    diff==null&&demo.saveAttempts==0&&releaseStep.IsVisible,"pending release shown before historical lookup");
        await shot("pending",1);
        Lab.Require(old!=null&&old.Same(checkingBasis),"manual check uses connected device even after selecting a future release");
        check.SetResult(new ReleaseFeed(main.Product,main.Hardware,null,[finalHint,final],false,false,
            "","","live","offline",false,old));
        await action;await wait(90);
        Lab.Require(!readingFeed&&feed?.Target==null&&releaseIssue==""&&demo.saveAttempts==0,
                    "an early list never substitutes a completed check");

    }

    async Task PickerTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
                     Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var main=models.Single(m=>m.Product=="iPhone18,1");
        var other=models.First(m=>m.Product!=main.Product);
        ReleaseFeed Reply(PhoneModel product,IosChoice[] update,IosChoice[]? another=null,bool live=true)
        {
            var table=new Dictionary<string,IosChoice[]>{{main.Product,update}};
            if(another!=null)table[other.Product]=another;
            return new ReleaseFeed(product.Product,product.Hardware,null,table.GetValueOrDefault(product.Product)??[],
                    live,false,"","",live?"live":"offline",live?"live":"offline",false,null,table);
        }
        bool Is(IosChoice v)=>ios.SelectedItem is IosChoice sel&&v==sel;
        Lab.Require(Connected&&HasIndex&&ios.Items.Count>4&&Is(Demo.PhoneBuild),"first paint combines initial list, partial cache and exact phone build");
        Lab.Require(releases.Count==models.Length&&models.Length>=31,"all supported models are preloaded");
        var first=demo.Hold();
        Navigate(Section.Downloads);
        var mark=downloads.Model.Rows.First(x=>x.CanMark);
        mark.Marked=true;downloads.Select(mark);SelectedCount();
        downloads.QueryBox.Text=mark.Name;await wait(190);
        Lab.Require(!busy&&ios.IsEnabled&&iphone.IsEnabled&&loadVersions.IsEnabled&&
                    loadVersions.Content is Vector{Symbol:"close"}&&demo.directoryCalls==1&&
                    System.Windows.Automation.AutomationProperties.GetName(loadVersions)=="Остановить обновление списка сборок",
                    "automatic background request without a global lock");
        var earlier=ios.ItemsSource;
        ios.IsDropDownOpen=true;await wait(60);
        Lab.Require(ios.IsDropDownOpen,"iOS popup open");
        first.SetResult(Reply(main,[Demo.Future,Demo.Replacement,Demo.Previous,Demo.Candidate,Demo.Beta]));
        await UntilPicker(()=>versionRequest==null,wait);
        Lab.Require(pendingChoices&&ReferenceEquals(earlier,ios.ItemsSource)&&Is(Demo.PhoneBuild),
                    "no mutation under pointer while iOS popup is open");
        ios.IsDropDownOpen=false;
        await UntilPicker(()=>!pendingChoices,wait);
        Lab.Require(Is(Demo.PhoneBuild)&&ios.Items.Count==6&&ios.Items.Contains(Demo.Future)&&
             ios.Items.Contains(Demo.Replacement),"keep unlisted phone build beside a reissued version");
        Lab.Require(HasIndex&&mark.Marked&&downloads.Selected==mark&&downloads.QueryBox.Text==mark.Name&&getMarked.IsEnabled,
                    "row selection, query, checked package and catalog preserved");
        Navigate(Section.Profiles);Navigate(Section.Downloads);await wait(60);
        Lab.Require(demo.directoryCalls==1,"reopening a current directory does not retry the network");
        var second=demo.Hold();
        loadVersions.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,loadVersions));
        await UntilPicker(()=>demo.directoryCalls==2,wait);
        ios.SelectedItem=Demo.Beta;
        Lab.Require(Is(Demo.Beta)&&!busy,"change build during manual refresh");
        second.SetResult(Reply(main,[Demo.Future,Demo.PhoneBuild,Demo.Previous,Demo.Candidate,Demo.Beta,Demo.Beta]));
        await UntilPicker(()=>!ListingVersions,wait);
        Lab.Require(Is(Demo.Beta)&&ios.Items.Count==5&&versionHint.Contains("Бета-версии — 1"),
                    "keep chosen beta at commit time, distinct build IDs, no duplicate");
        var third=demo.Hold();var refresh=Versions();
        await UntilPicker(()=>demo.directoryCalls==3,wait);
        iphone.SelectedItem=other;
        var fromOther=(IosChoice)ios.SelectedItem;
        var otherSource=ios.ItemsSource;
        iphone.IsDropDownOpen=true;await wait(70);
        third.SetResult(Reply(main,[Demo.Previous,Demo.PhoneBuild],[Demo.Future,fromOther]));
        await refresh;
        Lab.Require(iphone.IsDropDownOpen&&pendingChoices&&ReferenceEquals(otherSource,ios.ItemsSource),"model popup also defers the update");
        iphone.IsDropDownOpen=false;await UntilPicker(()=>!pendingChoices,wait);
        Lab.Require(ReferenceEquals(iphone.SelectedItem,other)&&Is(fromOther)&&!ios.Items.Contains(Demo.PhoneBuild)&&ios.Items.Contains(Demo.Future),
                    "different model protected from a late reply");
        iphone.SelectedItem=main;
        Lab.Require(Is(Demo.Beta)&&ios.Items.Contains(Demo.PhoneBuild),"returning to a model restores its own exact build");
        var shortReply=demo.Hold();refresh=Versions();
        shortReply.SetResult(Reply(main,[Demo.Previous,Demo.PhoneBuild],[Demo.Replacement]) with
            {IncompleteModels=[other.Product]});await refresh;
        Lab.Require(releases[other.Product].Contains(fromOther)&&releases[other.Product].Contains(Demo.Future)&&
                    releases[other.Product].Contains(Demo.Replacement)&&releases[main.Product].Length==2&&
                    !releases[main.Product].Contains(Demo.Replacement)&&Is(Demo.Beta),
                    "first short history does not erase the other model");
        Lab.Require(demo.askedSizes,"embedded model counts in download check");
        var partial=demo.Hold();refresh=Versions();
        partial.SetResult(Reply(main,[Demo.PhoneBuild],live:false));await refresh;
        Lab.Require(Is(Demo.Beta)&&ios.Items.Contains(Demo.Previous),"partial offline reply retains history");
        var notices=new List<string>();
        foreach(var (apple,history,word) in new[]{
            ("offline","live","AppleDB"),("missing","live","AppleDB"),
            ("live","offline","Apple"),("offline","offline","сохран"),
            ("recent","recent","сохран")})
        {
            var one=demo.Hold();refresh=Versions();
            one.SetResult(Reply(main,[Demo.Previous,Demo.PhoneBuild]) with{
                Apple=apple,Archive=history,Fresh=apple=="live"||history=="live"||history=="recent"
            });
            await refresh;
            if(strip.Tone!="Warning"||!strip.FullMessage.Contains(word,StringComparison.OrdinalIgnoreCase)||
                !Is(Demo.Beta))notices.Add(apple+"/"+history);
        }
        var finish=demo.Hold();refresh=Versions();
        finish.SetResult(Reply(main,[Demo.Previous,Demo.PhoneBuild]));await refresh;
        Lab.Require(strip.Tone=="Good"&&Is(Demo.Beta),"both live sources replace a partial-source notice");
        Lab.Require(notices.Count==0,"accurate partial refresh notices "+string.Join(", ",notices));
        var broken=demo.Hold();refresh=Versions();
        broken.SetException(new AdapterException("network","Нет сети."));await refresh;
        Lab.Require(!busy&&!sheet.Active&&Is(Demo.Beta)&&ios.IsEnabled&&loadVersions.IsEnabled,"network failure keeps picker usable");
        var unlisted=Demo.Future with{Label="30.6",Version="30.6",Build="27F900"};
        var seenBefore=newlyFound.ToHashSet();
        var previousRows=releases.ToDictionary();
        var invalidDescriptions=new[]{
            Demo.Future with{Label="29.30"},
            Demo.Future with{Label="29.3.1"},
            Demo.Future with{Label="29.3 beta 2"},
            Demo.Future with{Label="29.3 RC",Channel="beta"},
            Demo.Future with{Label="29.3 beta 3",Channel="local"},
            Demo.Future with{Label="29.3 · OTA · OTA"},
            Demo.Future with{Label="29.3 (26C518)"},
            Demo.Future with{Label="29.3 beta 0",Channel="beta"},
            Demo.Future with{Label="29.3 beta １",Channel="beta"},
            Demo.Future with{Label="29.3 · неизвестно"},
            Demo.Future with{Label="29.3\u202e"},
            Demo.Future with{Label="17.7",Version="17.7"},
            Demo.Future with{Label="17.7",Version="17.7",Channel="local"}
        };
        int accepted=invalidDescriptions.Count(choice=>ValidChoices([choice]));
        Lab.Require(accepted==0,"reject titles that misstate release identity, accepted "+accepted);
        Lab.Require(!ValidChoices([unlisted,Demo.Future with{Build=unlisted.Build}]),
            "a single build cannot refer to conflicting OS versions in one menu");
        foreach(var choice in new[]{
            Demo.Future,Demo.Beta,Demo.Candidate,Demo.Replacement,
            Demo.Future with{Label="29.3 beta 2.1 · OTA",Channel="beta"},
            Demo.Future with{Label="29.3 RC 2",Channel="rc"},
            Demo.Future with{Channel="rc"},Demo.Future with{Channel="beta"},
            Demo.Future with{Channel="local"},Demo.Future with{Channel="public"},
            Demo.Future with{Channel="release"},Demo.Future with{Label="29.3 · OTA"}
        })Lab.Require(ValidChoices([choice]),"preserve a legitimate menu title");
        Lab.Require(BuiltInReleases.All.Values.All(ValidChoices),"all embedded labels satisfy the live menu contract");
        foreach(var choice in invalidDescriptions)
        {
            var holdBad=demo.Hold();refresh=Versions();
            holdBad.SetResult(Reply(main,[unlisted],[choice]));await refresh;
            Lab.Require(newlyFound.SetEquals(seenBefore)&&previousRows.All(kv=>ReferenceEquals(kv.Value,releases[kv.Key]))
                &&Is(Demo.Beta)&&loadVersions.IsEnabled,"bad label on a second model leaves the active picker intact");
        }
        foreach(var malformed in new[]{
            Reply(main,[unlisted],[null!]),
            Reply(main,[unlisted],[Demo.Future with{Build=""}]),
            Reply(main,[unlisted],[Demo.Future with{Version="29.3\n"}]),
            Reply(main,[unlisted],[Demo.Future with{Released="2026-02-29"}]),
            Reply(main,[unlisted],[Demo.Future with{Label="29.3\n29.4"}]),
            Reply(main,[unlisted]) with{Latest=Demo.Candidate},
            Reply(main,[unlisted,unlisted with{Channel="rc"}]),
            Reply(main,[unlisted]) with{Versions=[unlisted with{Channel="rc"}]},
            Reply(main,[unlisted]) with{Versions=[unlisted,Demo.Previous],Latest=unlisted},
            Reply(main,[unlisted]) with{VersionLists=new(){{other.Product,[Demo.Previous]}}},
            Reply(main,[unlisted]) with{VersionLists=new(){{main.Product,[unlisted]},{"UNKNOWN",[Demo.Previous]}}},
            Reply(main,[unlisted]) with{IncompleteModels=[null!]},
            Reply(main,[unlisted]) with{Archive="other"},
            Reply(main,[unlisted]) with{Apple="other"},
            Reply(main,[unlisted]) with{Apple="memory",Fresh=true},
            Reply(main,[unlisted]) with{Apple="offline",Archive="offline",Fresh=true},
            Reply(main,[unlisted]) with{Apple="missing",Official=true},
            Reply(main,[unlisted]) with{Newer=true,Fresh=false},
            Reply(main,[unlisted]) with{IncompleteModels=[other.Product,other.Product]}
        })
        {
            var invalid=demo.Hold();refresh=Versions();
            invalid.SetResult(malformed);await refresh;
            Lab.Require(newlyFound.SetEquals(seenBefore)&&previousRows.All(kv=>ReferenceEquals(kv.Value,releases[kv.Key]))
                &&Is(Demo.Beta)&&loadVersions.IsEnabled,"partial or malformed directory cannot leak announcements");
        }
        var hold=demo.Hold();refresh=Versions();
        busy=true;SetDownloadAccess();
        hold.SetResult(Reply(main,[Demo.Future,Demo.PhoneBuild,Demo.Candidate]));await refresh;
        Lab.Require(pendingChoices&&Is(Demo.Beta),"defer catalog mutation while busy");
        busy=false;UpdateAccess();
        Lab.Require(!pendingChoices&&Is(Demo.Beta)&&ios.Items.Contains(Demo.Future),"apply deferred directory on idle");
        var cancel=demo.Hold();nextVersionCheck=TimeSpan.Zero;TryRefreshVersions();
        await UntilPicker(()=>versionRequest!=null,wait);
        SetReleaseOptions(false,preferences.Preview);
        await UntilPicker(()=>versionRequest==null,wait);
        int count=demo.directoryCalls;
        cancel.TrySetResult(Reply(main,[Demo.Replacement]));
        nextVersionCheck=TimeSpan.Zero;Navigate(Section.Profiles);Navigate(Section.Downloads);await wait(70);
        Lab.Require(Is(Demo.Beta)&&!ios.Items.Contains(Demo.Replacement)&&demo.directoryCalls==count,"disable cancels auto and ignores late result");
        var forced=demo.Hold();refresh=Versions();
        forced.SetResult(Reply(main,[Demo.Replacement,Demo.PhoneBuild]));await refresh;
        Lab.Require(Is(Demo.Beta)&&ios.Items.Contains(Demo.Replacement)&&demo.directoryCalls==count+1,"manual refresh remains available with automatic checks off");
        var collision=Demo.Future with {Build=Demo.Beta.Build};
        var oneBuild=demo.Hold();refresh=Versions();
        oneBuild.SetResult(Reply(main,[collision,Demo.PhoneBuild]));await refresh;
        var choices=ios.Items.Cast<IosChoice>().ToArray();
        Lab.Require(Is(Demo.Beta)&&choices.Count(x=>x.Build==Demo.Beta.Build)==1&&
            !choices.Contains(collision)&&choices.Contains(Demo.PhoneBuild)&&versionHint.Contains("другая версия"),
            "keep the exact user choice and suppress the conflicting duplicate");
        var recovered=demo.Hold();refresh=Versions();
        recovered.SetResult(Reply(main,[Demo.Beta,Demo.PhoneBuild]));await refresh;
        Lab.Require(Is(Demo.Beta)&&!versionHint.Contains("другая версия")&&ios.Items.Count==2,
            "a consistent refresh clears the conflict");
        SetReleaseOptions(true,preferences.Preview);
        pickedBuilds.Clear();releases.Clear();LoadPickers(null);
        Lab.Require(releases.Count==models.Length&&releases.Values.All(x=>x.Length>1),"built-in history for every model without cache");
        // Simulate a future product for which no bundled builds are known yet.
        releases.Remove(main.Product);
        var empty=demo.Hold();
        iphone.SelectedItem=main;await wait(60);
        Lab.Require(!busy&&ios.Items.Count==0&&versionRequest!=null,"empty cache starts automatically");
        empty.SetResult(Reply(main,[Demo.Beta,Demo.PhoneBuild]));
        await UntilPicker(()=>!ListingVersions,wait);
        Lab.Require(Is(Demo.PhoneBuild)&&ios.IsEnabled&&openFirmware.IsEnabled,"first public version becomes default, not beta");
        Lab.Require(connected!.Target!.Build=="24B156"&&plan.Count==0,"no plan or phone mutations");
    }

    async Task StopVersionTests(Func<int,Task> wait,Func<string,double,Task> shot,Action<ButtonBase> click)
    {
        Lab.Require(filesOnly&&!Connected&&sets.Length==0,"metadata stop, clean data, no USB");
        var target=models.Single(m=>m.Product=="iPhone18,1");
        foreach(bool shared in new[]{false,true})
        {
            Navigate(Section.Downloads);
            iphone.SelectedItem=target;
            ios.SelectedItem=releases[target.Product].First(x=>x.Channel=="beta");
            var selected=SelectedTarget!;
            click(loadVersions);
            System.Diagnostics.Process? live=null;
            await UntilPicker(()=>versionWorker is AdapterClient c&&(live=c.LabFileReader())!=null,wait);
            using var observer=live!;
            if(shared)Navigate(Section.Releases);
            await wait(180);
            Lab.Require(!observer.HasExited&&versionRequest is {IsCancellationRequested:false}&&
                        (!shared||releasePending),"observe live file reader before cancelling");
            var clock=System.Diagnostics.Stopwatch.StartNew();
            click(shared?checkButton:loadVersions);
            await UntilPicker(()=>versionRequest==null&&checking==null&&!ReleaseRunning,wait);
            clock.Stop();
            Lab.Require(observer.HasExited&&clock.ElapsedMilliseconds<6500&&(!shared||releaseIcon.Symbol=="release"),
                        "reader exited after stop "+(shared?"shared":"downloads")+" ms "+clock.ElapsedMilliseconds);
            Lab.Require((shared?checkButton:loadVersions).IsEnabled&&selected.Same(SelectedTarget)&&
                        plan.Count==0&&downloads.Model.Total==0&&!HasIndex&&!busy,
                        "worker gone, retry enabled, beta selection unchanged");
            await shot(shared?"shared-stopped":"downloads-stopped",1);
        }
    }

    async Task FirstPickerTests(bool online,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        Lab.Require(filesOnly&&!Connected&&sets.Length==0&&preferences.AutoCheck&&iphone.SelectedIndex<0,
                    "empty portable Data and no device, automatic checks enabled by default");
        Lab.Require(releases.Count==models.Length&&models.Length==65&&models.Count(m=>m.Tablet)==34,"every model has an offline directory before entering Downloads");
        Navigate(Section.Downloads);
        Lab.Require(versionRequest!=null&&!busy&&iphone.IsEnabled,"first visit refresh starts without waiting or pressing the button");
        var counts=new List<int>();
        foreach(var m in models)
        {
            iphone.SelectedItem=m;
            var choices=ios.Items.Cast<IosChoice>().ToArray();
            Lab.Require(choices.Length>1&&ios.IsEnabled&&choices.SequenceEqual(releases[m.Product])&&
                        choices.Select(x=>(x.Version,x.Build)).Distinct().Count()==choices.Length&&
                        ios.SelectedItem is IosChoice {Channel:"stable"}&&SelectedTarget?.Product==m.Product&&
                        SelectedTarget.Hardware==m.Hardware,"instant choice "+m.Label+" "+choices.Length);
            var required=m.Product switch
            {
                "iPad7,12"=>"22H401",
                "iPad8,3" or "iPad8,4" or "iPad8,7" or "iPad8,8" or "iPad11,2" or "iPad11,4" or "iPad11,7"=>"23H250",
                _=>"24C101"
            };
            Lab.Require(choices.Any(c=>c.Build==required&&c.Channel=="stable"&&c.Released=="2026-12-21"),
                        "December branch included from first open "+m.Product+" "+required);
            counts.Add(choices.Length);
        }
        // Display labels may change. The firmware identity sent to the
        // engine, the local folder, version number and build ID must not.
        foreach(var m in models)
        {
            foreach(var row in releases[m.Product])
            {
                var firmware=new Firmware(m.Product,m.Hardware,row.Version,row.Build);
                if(SystemTitle(firmware)!=row.Describe(m.SystemName)||!SystemTitle(firmware).Contains(" ("+row.Build+")")||
                   row.DisplayLabel.EndsWith(" beta",StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Invalid release title for "+m.Product+" "+row.Build);
            }
        }
        int reissued=0;
        foreach(var m in models)
        {
            var pair=releases[m.Product].Where(r=>r.Build is "24D5036h" or "24D5036l").ToArray();
            if(pair.Length==0)continue;
            iphone.SelectedItem=m;
            Lab.Require(pair.Length==2&&pair.Select(r=>r.Build).Distinct().Count()==2&&
                pair.All(r=>r.Channel=="beta"&&r.Version=="27.4"&&r.DisplayLabel=="27.4 beta 1"),
                "two distinct builds of the first beta "+m.Product);
            foreach(var r in pair)
            {
                string title=m.SystemName+" 27.4 beta 1 ("+r.Build+")";
                string day=r.Build=="24D5036h"?"15.12.2026":"22.12.2026";
                if(PickerText(r)!=title+" · "+day||r.Describe(m.SystemName)!=title||
                    SystemTitle(new(m.Product,m.Hardware,"—",r.Build))!=title)
                    throw new Exception("Incorrect date or cache label on "+m.Product+" "+r.Build);
            }
            reissued++;
        }
        Lab.Require(reissued==57,"correct tooltip dates and compact cache titles for all first-beta reissues");
        var pad=models.Single(m=>m.Product=="iPad13,2");
        iphone.SelectedItem=pad;
        var betaPad=releases[pad.Product].Single(v=>v.Build=="24D5036h");
        ios.SelectedItem=betaPad;
        Lab.Require(PickerText(betaPad)=="iPadOS 27.4 beta 1 (24D5036h) · 15.12.2026"&&
                    SystemTitle(new(pad.Product,pad.Hardware,"—","24D5036h"))=="iPadOS 27.4 beta 1 (24D5036h)"&&
                    SelectedTarget?.Version=="27.4"&&SelectedTarget.Build=="24D5036h"&&
                    SystemTitle(new(pad.Product,pad.Hardware,"—","99A123"))=="iPadOS · версия неизвестна (99A123)",
                    "iPad beta and cache without index, unknown build not guessed");
        var main=models.Single(m=>m.Product=="iPhone18,1");iphone.SelectedItem=main;
        var embedded=releases[main.Product];
        string Title(string id)=>PickerText(embedded.Single(v=>v.Build==id));
        Lab.Require(Title("24D5036h")=="iOS 27.4 beta 1 (24D5036h) · 15.12.2026"&&
                    Title("24D5036l")=="iOS 27.4 beta 1 (24D5036l) · 22.12.2026"&&
                    Title("24C5049f")=="iOS 27.3 beta 2 (24C5049f) · 19.11.2026"&&
                    Title("24C5049d")=="iOS 27.3 beta 2 (24C5049d) · 16.11.2026"&&
                    Title("24C65")=="iOS 27.3 RC (24C65) · 07.12.2026"&&Title("24C69")=="iOS 27.3 (24C69) · 14.12.2026"&&
                    PickerText(new("28.2","28.2","25B5123c","local"))=="iOS 28.2 (25B5123c)"&&
                    PickerText(new("28.2","28.2","25B5123c","local","2027-02-29"))=="iOS 28.2 (25B5123c)"&&
                    new IosChoice("28.2 beta · OTA","28.2","25B5123c","beta").Describe("iPadOS")=="iPadOS 28.2 beta 1 (25B5123c) · OTA"&&
                    new IosChoice("28.2 beta 11","28.2","25B5200z","beta").DisplayLabel=="28.2 beta 11"&&
                    new IosChoice("28.2","28.2","25B5200z","local").DisplayLabel=="28.2",
                    "friendly beta, reissues, RC, stable, future OTA and unclassified local builds");
        int count=embedded.Length;
        int stable=embedded.Count(x=>x.Channel=="stable"),rc=embedded.Count(x=>x.Channel=="rc"),beta=embedded.Count(x=>x.Channel=="beta");
        Lab.Require(counts.Distinct().Count()>5&&count>=75&&stable>=22&&rc>=10&&beta>=43&&
                    embedded.Any(x=>x.Build=="24D5036h"&&x.Channel=="beta")&&
                    ios.Items.Count==count&&versionCount.Text.StartsWith(count+" сбор")&&
                    versionHint.Contains($"Релизы — {stable}")&&versionHint.Contains($"RC) — {rc}")&&
                    versionHint.Contains($"Бета-версии — {beta}"),
                    "all embedded builds visible instantly for iPhone 17 Pro, including RC/beta");
        var chosen=ios.Items.Cast<IosChoice>().First(x=>x.Channel=="beta");
        ios.SelectedItem=chosen;
        if(online)await Lab.WaitForFile(()=>!ListingVersions,90000,1500);
        else await UntilPicker(()=>!ListingVersions,wait);
        Lab.Require(!busy&&loadVersions.IsEnabled&&ios.Items.Count>=count&&ios.IsEnabled&&
                    SelectedTarget?.Build==chosen.Build&&SelectedTarget.Product==main.Product&&!sheet.Active,
                    "choice preserved after automatic "+(online?"online refresh":"offline failure"));
        if(online)Lab.Require(nextVersionCheck>Uptime+TimeSpan.FromMinutes(50)&&nextVersionCheck<=Uptime+TimeSpan.FromMinutes(61),"fresh shared online directory for the whole application");
        Lab.Require(!HasIndex&&plan.Count==0&&downloads.Model.Total==0,"no package download or device change");
        await shot(online?"new-user-online":"new-user-offline",1);
    }

    async Task CachedPickerTests(Func<int,Task> wait,Func<string,double,Task> shot,
                                 Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var currentBuild=SelectedTarget;
        Lab.Require(filesOnly&&!Connected&&currentBuild?.Build=="24B156"&&ios.Items.Count>15&&
                    releases.Count==models.Length,"offline cold start with real cache, no USB");
        Lab.Log("Cache before navigation "+ios.Items.Count+" · "+versionHint.Replace("\n"," · "));
        Navigate(Section.Downloads);
        await UntilPicker(()=>!busy&&!ListingVersions,wait);
        Lab.Require(HasIndex&&currentBuild!.Same(SelectedTarget)&&ios.IsEnabled&&loadVersions.IsEnabled,
                    "offline background check preserves catalog and local selection");
        await shot("offline-versions",1);
        SetReleaseOptions(false,preferences.Preview);
        foreach(var m in models)
        {
            iphone.SelectedItem=m;
            var expected=releases[m.Product];
            Lab.Require(ios.Items.Cast<IosChoice>().SequenceEqual(expected)&&SelectedTarget?.Product==m.Product&&
                ios.IsEnabled&&loadVersions.IsEnabled&&!busy,"exact cached choices "+m.Product+" "+expected.Length);
        }
        iphone.SelectedItem=models.Single(m=>m.Product==currentBuild!.Product);
        Lab.Require(currentBuild!.Same(SelectedTarget),"stored active build after all model switches");
        resize(480,640);theme("dark",false,false);await wait(180);
        Lab.Require(!versionCount.IsVisible&&ios.ActualWidth>80,"narrow header leaves room for both fields");
        await shot("offline-small",1);
    }
}
#endif
