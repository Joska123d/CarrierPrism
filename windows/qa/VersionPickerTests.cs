#if QA
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;

internal sealed partial class Demo
{
    internal TaskCompletionSource<ReleaseFeed>? pendingVersionReply;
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
        Lab.Require(!busy&&ios.IsEnabled&&iphone.IsEnabled&&!loadVersions.IsEnabled&&demo.directoryCalls==1,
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
        var partial=demo.Hold();refresh=Versions();
        partial.SetResult(Reply(main,[Demo.PhoneBuild],live:false));await refresh;
        Lab.Require(Is(Demo.Beta)&&ios.Items.Contains(Demo.Previous),"partial offline reply retains history");
        var broken=demo.Hold();refresh=Versions();
        broken.SetException(new AdapterException("network","Нет сети."));await refresh;
        Lab.Require(!busy&&!sheet.Active&&Is(Demo.Beta)&&ios.IsEnabled&&loadVersions.IsEnabled,"network failure keeps picker usable");
        var hold=demo.Hold();refresh=Versions();
        busy=true;SetDownloadAccess();
        hold.SetResult(Reply(main,[Demo.Future,Demo.PhoneBuild,Demo.Candidate]));await refresh;
        Lab.Require(pendingChoices&&Is(Demo.Beta),"defer catalog mutation while busy");
        busy=false;UpdateAccess();
        Lab.Require(!pendingChoices&&Is(Demo.Beta)&&ios.Items.Contains(Demo.Future),"apply deferred directory on idle");
        var cancel=demo.Hold();nextVersionCheck=DateTime.MinValue;TryRefreshVersions();
        await UntilPicker(()=>versionRequest!=null,wait);
        SetReleaseOptions(false,preferences.Preview);
        await UntilPicker(()=>versionRequest==null,wait);
        int count=demo.directoryCalls;
        cancel.TrySetResult(Reply(main,[Demo.Replacement]));
        nextVersionCheck=DateTime.MinValue;Navigate(Section.Profiles);Navigate(Section.Downloads);await wait(70);
        Lab.Require(Is(Demo.Beta)&&!ios.Items.Contains(Demo.Replacement)&&demo.directoryCalls==count,"disable cancels auto and ignores late result");
        var forced=demo.Hold();refresh=Versions();
        forced.SetResult(Reply(main,[Demo.Replacement,Demo.PhoneBuild]));await refresh;
        Lab.Require(Is(Demo.Beta)&&ios.Items.Contains(Demo.Replacement)&&demo.directoryCalls==count+1,"manual refresh remains available with automatic checks off");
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
        var pad=models.Single(m=>m.Product=="iPad13,2");
        iphone.SelectedItem=pad;
        var betaPad=releases[pad.Product].Single(v=>v.Build=="24D5036h");
        ios.SelectedItem=betaPad;
        Lab.Require(PickerText(betaPad)=="iPadOS 27.4 beta 1 (24D5036h)"&&
                    SystemTitle(new(pad.Product,pad.Hardware,"—","24D5036h"))==PickerText(betaPad)&&
                    SelectedTarget?.Version=="27.4"&&SelectedTarget.Build=="24D5036h"&&
                    SystemTitle(new(pad.Product,pad.Hardware,"—","99A123"))=="iPadOS · версия неизвестна (99A123)",
                    "iPad beta and cache without index, unknown build not guessed");
        var main=models.Single(m=>m.Product=="iPhone18,1");iphone.SelectedItem=main;
        var embedded=releases[main.Product];
        string Title(string id)=>PickerText(embedded.Single(v=>v.Build==id));
        Lab.Require(Title("24D5036h")=="iOS 27.4 beta 1 (24D5036h)"&&
                    Title("24C5049f")=="iOS 27.3 beta 2 (24C5049f)"&&Title("24C5049d")=="iOS 27.3 beta 2 (24C5049d)"&&
                    Title("24C65")=="iOS 27.3 RC (24C65)"&&Title("24C69")=="iOS 27.3 (24C69)"&&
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
        await UntilPicker(()=>!ListingVersions,wait);
        Lab.Require(!busy&&loadVersions.IsEnabled&&ios.Items.Count>=count&&ios.IsEnabled&&
                    SelectedTarget?.Build==chosen.Build&&SelectedTarget.Product==main.Product&&!sheet.Active,
                    "choice preserved after automatic "+(online?"online refresh":"offline failure"));
        if(online)Lab.Require(nextVersionCheck>DateTime.UtcNow.AddMinutes(50)&&nextVersionCheck<=DateTime.UtcNow.AddMinutes(61),"fresh shared online directory for the whole application");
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
