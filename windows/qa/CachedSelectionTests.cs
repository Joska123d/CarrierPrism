#if QA
namespace CarrierSelector;
internal sealed partial class Demo
{
    internal int diskCalls,onlineCalls;
    internal CatalogData? localReply;
    internal CatalogData? lateLocal;
    internal TaskCompletionSource<bool>? holdColdDisk;
}
internal sealed partial class ShellWindow
{
    async Task CacheBank(Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot)
    {
        Lab.Require(filesOnly&&!Connected&&sets.Length==3&&pendingCatalog?.Tablet==true&&
                    localIndexes.Count==3,"three prepared indexes and devices, no USB");
        Navigate(Section.Downloads);
        await wait(()=>!busy,30000);
        foreach(var product in new[]{"iPhone18,1","iPad13,7","iPad13,6","iPhone18,1"})
        {
            var set=sets.Single(x=>x.Product==product);
            var m=models.Single(x=>x.Product==product);
            iphone.SelectedItem=m;
            Lab.Require(set.Target.Same(SelectedTarget),"first selection restores the actual saved firmware "+product);
            await wait(()=>!busy&&HasIndex,30000);
            Lab.Log($"Source {set.Product} {set.Hardware} {set.Build}, verified {downloads.Model.Saved} of {set.Matched}");
            Lab.Require(set.Target.Same(downloads.Model.Target)&&downloads.Model.Saved==set.Matched&&
                downloads.Model.Errors==0&&!Connected,"storage and full inventory agree for "+product);
        }
        await shot("offline-iphone-bank",1);
        var different=ios.Items.Cast<IosChoice>().First(x=>x.Channel=="stable"&&x.Build!=SelectedTarget!.Build);
        ios.SelectedItem=different;
        var wanted=SelectedTarget!;
        iphone.SelectedItem=models.Single(x=>x.Product=="iPad13,7");
        await wait(()=>HasIndex&&!busy,30000);
        await shot("offline-tablet-bank",1);
        iphone.SelectedItem=models.Single(x=>x.Product==wanted.Product);
        await pause(385);
        Lab.Require(!HasIndex&&!busy&&wanted.Same(SelectedTarget)&&ios.SelectedItem as IosChoice==different&&
            !getAll.IsEnabled,"explicit alternate build wins over available files on this device");
    }

    async Task CacheSession(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause)
    {
        Navigate(Section.Downloads);
        await pause(125);
        var target=connected!.Target!;
        var other=models.First(m=>m.Product!=target.Product&&!m.Tablet);
        var first=Demo.Previous;
        var second=Demo.Candidate;
        var exact=new Firmware(other.Product,other.Hardware,first.Version,first.Build);
        var fresh=exact with{Build=second.Build};
        var disk=fake.Read<CatalogData>("disk");
        Dictionary<string,IosChoice[]> old=new(){{other.Product,[first,second,Demo.Beta]}};
        StoreVersionLists(old,false,withIndexes:true);
        iphone.SelectedItem=other;
        fake.overrideDisk=disk with{Target=exact};
        Lab.Require(await OpenCatalog(true),"opened a catalog that was absent at startup");
        var n=fake.diskCalls;
        StoreVersionLists(old,false,withIndexes:true);
        ios.SelectedItem=second;
        await pause(285);
        Lab.Require(!HasIndex&&!busy&&fake.diskCalls==n,"sibling build not treated as recently opened");
        ios.SelectedItem=first;
        await wait(()=>HasIndex&&!busy,3500);
        Lab.Require(fake.diskCalls==++n&&exact.Same(downloads.Model.Target),"newly inspected catalog survives an older directory reply");
        fake.overrideDisk=new CatalogData{Target=exact};
        await OpenCatalog(true);
        ios.SelectedItem=second;ios.SelectedItem=first;
        await pause(300);
        Lab.Require(!HasIndex&&!busy&&fake.diskCalls==++n,"missing catalog retired without automatic retry");
        ios.SelectedItem=second;
        fake.overrideDisk=disk with{Target=fresh};
        var marked=second with{InspectLocal=true};
        var table=new Dictionary<string,IosChoice[]>{{other.Product,[first,marked,Demo.Beta]}};
        ReleaseFeed feed=new(other.Product,other.Hardware,first,[first,second,Demo.Beta],true,false,"","","live","live",true,null,table);
        OfferVersions(feed);
        await wait(()=>HasIndex&&!busy,3500);
        OfferVersions(feed);await pause(290);
        Lab.Require(fake.diskCalls==++n&&fresh.Same(downloads.Model.Target)&&fake.onlineCalls==0,
            "new file for the selected RC discovered exactly once while the user stays in Downloads");
    }

    async Task CacheNotice(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot)
    {
        Navigate(Section.Downloads);
        await pause(125);
        var target=connected!.Target!;
        var m=models.Single(x=>x.Product==target.Product);
        var other=models.First(x=>x.Product!=target.Product);
        var old=lastProblem;
        var online=fake.onlineCalls;
        async Task Back()
        {
            var before=fake.diskCalls;
            iphone.SelectedItem=other;
            iphone.SelectedItem=m;
            await wait(()=>fake.diskCalls>before&&!busy&&automaticCatalog==null,3000);
            await pause(120);
        }
        fake.diskUnavailable=true;
        await Back();
        Lab.Require(strip.Message.Contains("прервана")&&!HasIndex&&!sheet.Active&&ReferenceEquals(old,lastProblem),
            "cancelled status should not be overwritten with model caption");
        fake.diskUnavailable=false;
        fake.overrideDisk=new CatalogData{Target=target};
        await Back();
        Lab.Require(!HasIndex&&!sheet.Active&&downloads.LabEmptyText.Contains("каталога")&&
            strip.Message.Contains("каталог")&&ReferenceEquals(old,lastProblem)&&openFirmware.IsEnabled,
            "a stale hint is a normal cache miss with a useful next action");
        await shot("missing-index",1);
        fake.overrideDisk=null;
        Lab.Require(await OpenCatalog(true)&&HasIndex&&!strip.Message.Contains("нет каталог")&&
            online==fake.onlineCalls&&fake.saveAttempts==0,"explicit recheck clears the missing message without an online request");
    }

    async Task CancelledReply(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause)
    {
        Navigate(Section.Downloads);
        await pause(125);
        var target=connected!.Target!;
        var disk=fake.Read<CatalogData>("disk");
        var profile=disk.Rows.First(x=>x.State=="cloud"&&x.Source=="apple");
        var newer=disk with{Sigcheck=new SignatureCheck("ready",1,1,1,Unverified:[profile.Name])};
        var m=models.Single(x=>x.Product==target.Product);
        var other=models.First(x=>x.Product!=target.Product);
        int local=fake.diskCalls;
        var stop=fake.holdColdDisk=new(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.lateLocal=disk;
        iphone.SelectedItem=other;
        iphone.SelectedItem=m;
        await wait(()=>busy&&operation=="disk",2500);
        iphone.SelectedItem=other;iphone.SelectedItem=m;
        Lab.Require(activeCancel?.IsCancellationRequested==true&&target.Same(pendingCatalog),"first scan cancelled, new scan queued");
        fake.localReply=newer;
        fake.holdColdDisk=null;stop.SetResult(true);
        await wait(()=>HasIndex&&!busy,3500);await pause(320);
        Lab.Require(fake.diskCalls==local+2&&target.Same(downloads.Model.Target)&&unverifiable.Contains(profile.Name),
                    "A-B-A cannot commit obsolete signature list");
        stop=fake.holdColdDisk=new(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.lateLocal=disk;
        iphone.SelectedItem=other;iphone.SelectedItem=m;
        await wait(()=>busy&&operation=="disk",2500);
        CancelNow();fake.holdColdDisk=null;stop.SetResult(true);
        await wait(()=>!busy&&automaticCatalog==null,3000);await pause(345);
        Lab.Require(!HasIndex&&!outlineVisible&&pendingCatalog==null&&fake.diskCalls==local+3&&!sheet.Active,
                    "manual cancel rejects completed disk answer and does not retry");
        Lab.Require(await OpenCatalog(true)&&HasIndex&&unverifiable.Contains(profile.Name)&&fake.diskCalls==local+4,
                    "user can retry without re-pairing");
    }

    async Task CachedPick(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot)
    {
        Navigate(Section.Downloads);
        await pause(120);
        var original=connected!.Target!;
        var model=models.First(m=>m.Product!=original.Product&&!m.Tablet);
        var item=Demo.Previous;
        var alternate=new Firmware(model.Product,model.Hardware,item.Version,item.Build);
        StoreVersionLists(new(){{model.Product,[item with{InspectLocal=true},Demo.Candidate,Demo.Beta]}},false,withIndexes:true);
        var disk=fake.Read<CatalogData>("disk");
        fake.localReply=disk with{Target=alternate};
        int reads=fake.readAttempts,local=fake.diskCalls,online=fake.onlineCalls;
        iphone.SelectedItem=model;
        Lab.Require(alternate.Same(SelectedTarget),"other phone preselects local stable release");
        ios.SelectedItem=Demo.Beta;
        await pause(335);
        Lab.Require(!busy&&!HasIndex&&fake.diskCalls==local,"leaving a known build while moving through choices skips inspection");
        ios.IsDropDownOpen=true;
        ios.SelectedItem=item;
        await pause(365);
        Lab.Require(fake.diskCalls==local,"no inspection while list open");
        ios.IsDropDownOpen=false;
        await wait(()=>HasIndex&&!busy,3500);
        Lab.Require(fake.diskCalls==++local&&alternate.Same(downloads.Model.Target),"one inspection after selection settles");
        var selected=downloads.Model.Rows.First(x=>x.CanMark);
        selected.Marked=true;downloads.Select(selected);
        pendingChoices=true;ApplyOfferedChoices();
        await pause(335);
        Lab.Require(fake.diskCalls==local&&selected.Marked,"refresh of names preserves marks");
        await shot("cached-target",1);
        ios.SelectedItem=Demo.Candidate;
        await pause(340);
        Lab.Require(!HasIndex&&!busy&&fake.diskCalls==local,"no cache shortcut for a different build with the same version");
        ios.SelectedItem=item;
        await OpenCatalog(true);
        await pause(340);
        Lab.Require(HasIndex&&fake.diskCalls==++local,"explicit request consumes pending check");
        Lab.Require(fake.readAttempts==reads&&fake.onlineCalls==online&&fake.saveAttempts==0&&original.Same(connected?.Target),
                    "selection does not pair, fetch, transfer, or switch the connected phone");
    }

    void LocalMarkers()
    {
        var target=connected!.Target!;
        var other=models.First(m=>m.Product!=target.Product);
        var row=Demo.PhoneBuild;
        var marked=System.Text.Json.JsonSerializer.Deserialize<IosChoice>(
            """{"label":"27.2.1","version":"27.2.1","build":"24B156","channel":"stable","inspectLocal":true}""",JsonFormat.Options)!;
        Lab.Require(marked.InspectLocal&&marked.Description()==row,"transport advice separate from public fields");
        Dictionary<string,IosChoice[]> table=new(){{target.Product,[marked]},{other.Product,[row]}};
        ReleaseFeed feed=new(target.Product,target.Hardware,row,[row],true,false,"","","live","live",true,null,table);
        OfferVersions(feed);
        Lab.Require(localIndexes.SetEquals([target])&&releases[target.Product].Single()==row&&ios.SelectedItem as IosChoice==row,
                    "same build on two models does not imply two local indexes");
        StoreVersionLists(new(){{other.Product,[Demo.Future]}},true);
        Lab.Require(localIndexes.SetEquals([target]),"early response is not a scan");
        var local=Demo.Beta with{Label=Demo.Beta.Version,Channel="local",InspectLocal=true};
        StoreVersionLists(new(){{target.Product,[Demo.Beta]}},true);
        StoreVersionLists(new(){{target.Product,[local]}},true,withIndexes:true);
        var wanted=target with{Version=local.Version,Build=local.Build};
        Lab.Require(localIndexes.SetEquals([wanted])&&releases[target.Product].Contains(Demo.Beta),"beta label kept independent of file identity");
        table[target.Product]=[marked with{Channel="rc"}];
        try{OfferVersions(feed);throw new Exception("wrong edition accepted");}catch(VersionListException){}
        Lab.Require(localIndexes.SetEquals([wanted]),"failed validation never partially updates local state");
        table[target.Product]=[row];
        OfferVersions(feed);
        Lab.Require(localIndexes.Count==0&&HasIndex,"last directory replaces stale hints without invalidating the active view");
    }

    async Task BackToDisk(Demo fake,Func<Func<bool>,int,Task> wait,Func<int,Task> pause,Func<string,double,Task> shot)
    {
        Navigate(Section.Downloads);
        await pause(135);
        var original=connected!;
        var target=original.Target!;
        var model=models.First(m=>m.Product!=target.Product);
        var disk=fake.Read<CatalogData>("disk");
        var profile=disk.Rows.First(x=>x.State=="cloud"&&x.Source=="apple");
        fake.localReply=disk with{Sigcheck=new SignatureCheck("ready",1,1,1,Unverified:[profile.Name])};
        var reads=fake.readAttempts;
        (int local,int online)=(fake.diskCalls,fake.onlineCalls);
        foreach(bool partial in new[]{false,true})
        {
            connected=partial?original with{Handle="",Ready=false,Summary=null}:original;
            iphone.SelectedItem=model;
            await pause(50);
            Lab.Require(SelectedTarget?.Product!=target.Product&&!HasIndex,"left old target");
            var gate=fake.holdColdDisk=new(TaskCreationOptions.RunContinuationsAsynchronously);
            CurrentPhone();
            Lab.Require(busy&&operation=="disk"&&target.Same(automaticCatalog)&&iphone.IsEnabled&&ios.IsEnabled&&
                !HasIndex&&target.Same(SelectedTarget),"choose current device inspects local disk only, full="+!partial);
            gate.SetResult(true);fake.holdColdDisk=null;
            await wait(()=>!busy&&automaticCatalog==null,5000);
            Lab.Require(HasIndex&&unverifiable.Contains(profile.Name)&&
                RequiresArchive(downloads,downloads.Model.Row(profile.Key)!),"per-package restriction from fresher scan");
            Lab.Require(fake.diskCalls==++local&&fake.onlineCalls==online&&fake.readAttempts==reads&&
                fake.saveAttempts==0&&plan.Count==0&&CanChange!=partial,"no pairing, automatic transfer or permission");
            CurrentPhone();await pause(95);
            Lab.Require(!busy&&fake.diskCalls==local,"no redundant scan");
            await shot(partial?"without-phone-catalog":"with-phone-catalog",1);
        }
    }
}
#endif
