#if QA
using System.Text.Json;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;

internal sealed partial class Demo
{
    bool FlowTest=>Environment.GetEnvironmentVariable("TEST_MODE") is "releaseflow" or "basisshift";
    internal List<(string Product,bool Force,Firmware? Basis)> visits=[];
    internal TaskCompletionSource<bool>? delayFeed,delayCatalog;
    internal int catalogVisits;
    // Deliberately ignore cancellation until the test releases the gate. Late
    // delivery checks the actual view guard, not just the transport's token.
    async Task<ReleaseFeed> FlowNews(object? args)
    {
        var a=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        var id=a.GetProperty("product").GetString()!;
        Lab.Require(a.TryGetProperty("historySizes",out var sizes)&&
             sizes.GetProperty(id).GetInt32()==BuiltInReleases.All[id].Length,"embedded count in release check");
        Firmware? basis=a.TryGetProperty("baseline",out var b)?b.Deserialize<Firmware>(JsonFormat.Options):null;
        var phone=Read<Initialization>("hello").Models.Single(p=>p.Product==id);
        visits.Add((id,a.GetProperty("force").GetBoolean(),basis));
        if(delayFeed is {} task){delayFeed=null;await task.Task;}
        var latest=PhoneBuild;
        return new ReleaseFeed(id,phone.Hardware,latest,[latest],true,false,"","","live","live",true,basis);
    }
    async Task<ReleaseDiff> FlowDiff(object? args)
    {
        catalogVisits++;
        var a=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        Firmware target=a.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        if(delayCatalog is {} task){delayCatalog=null;await task.Task;}
        return new ReleaseDiff(target,null,1,0,false,[new("CarrierOne","","74.0","catalog")],[]);
    }
}

internal sealed partial class ShellWindow
{
    async Task UnsavedFeed(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        SetReleaseOptions(false,false,false);
        var target=connected!.Target!;
        var future=Demo.Future with{Released="2026-12-25"};
        const string message="Не удалось полностью сохранить список выпусков. Проверьте свободное место и доступ к папке Data.";
        var fresh=new ReleaseFeed(target.Product,target.Hardware,future,[future],false,false,message,
            "2026-12-22T13:15:00Z","live","live",true,target);
        foreach(var sample in new[]{fresh with{Apple="memory"},fresh with{Archive="memory"}})
        {
            Navigate(Section.Downloads);
            var one=demo.Hold();
            var pick=Versions();
            one.SetResult(sample with{Baseline=null});
            await pick;demo.pendingVersionReply=null;
            Lab.Require(strip.Tone=="Warning"&&strip.FullMessage.Contains("Data")&&ios.Items.Contains(future)&&
                ios.Items.Count>2&&HasIndex&&target.Same(SelectedTarget)&&nextVersionCheck<Uptime+TimeSpan.FromMinutes(5),
                "picker offers transient history without reporting a completed update or dropping older builds");
            Navigate(Section.Releases);await wait(80);
            var check=demo.Hold();
            var run=CheckReleases();
            check.SetResult(sample);await run;demo.pendingVersionReply=null;
            Lab.Require(feed!=null&&releaseCaption.Text.Contains("не завершено")&&!releaseTime.Text.Contains("Проверено")&&
                !releaseTime.Text.EndsWith(" ")&&releaseIcon.Symbol=="warning"&&releaseCaveat.Text.Contains("Data")&&
                demo.suggestionsRequested.Count==0&&demo.saveAttempts==0,"unsaved response shows the publication day only and skips transfers");
        }
        await shot("memory",1);
        await CheckReleases();
        Lab.Require(releaseIssue==""&&feed?.Fresh==true&&!releaseCaption.Text.Contains("не завершено")&&
            !releaseCaveat.Text.Contains("Data")&&releaseTime.Text.Contains("Проверено"),"healthy retry replaces the notice");
    }

    async Task BasisShift(Demo demo,Func<int,Task> wait)
    {
        SetReleaseOptions(false,false,false);
        Navigate(Section.Releases);await wait(105);
        var old=connected!;
        var fresh=old.Target! with{Version="27.3",Build="24C69"};
        var gate=demo.delayFeed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first=CheckReleases();
        await UntilPicker(()=>demo.visits.Count==1,wait);
        connected=old with{Target=fresh};
        gate.SetResult(true);await first;
        Lab.Require(feed==null&&diff==null&&releaseIssue.Contains("сборк")&&demo.catalogVisits==0&&
            !releasePending&&!ReleaseRunning,"changed basis rejects late news even with the same model");
        var scan=demo.delayCatalog=new(TaskCreationOptions.RunContinuationsAsynchronously);
        preferences.AutoCheck=true;
        var next=CheckReleases();
        await UntilPicker(()=>demo.catalogVisits==1,wait);
        connected=old;scan.SetResult(true);
        await next;await UntilPicker(()=>checking==null&&!releasePending&&!ReleaseRunning,wait);
        Lab.Require(demo.visits.Count==3&&demo.catalogVisits==2&&old.Target!.Same(feed?.Baseline)&&
            diff!=null&&releaseIssue==""&&demo.saveAttempts==0&&demo.visits[1].Basis!.Same(fresh)&&
            demo.visits[2].Basis!.Same(old.Target),"a stale comparison triggers one fresh visible check for the current firmware");
    }

    async Task FeedContext(Demo demo,Func<int,Task> wait)
    {
        SetReleaseOptions(false,false,false);
        Navigate(Section.Releases);await wait(100);
        var target=connected!.Target!;
        var row=Demo.PhoneBuild;
        var good=new ReleaseFeed(target.Product,target.Hardware,row,[row],true,false,"","","live","live",true,target);
        var original=releases[target.Product];
        var old=newlyFound.ToHashSet();
        int calls=demo.suggestionsRequested.Count;
        async Task Review(ReleaseFeed current)
        {
            var source=demo.Hold();
            var run=CheckReleases();
            source.SetResult(current);
            await run;
            demo.pendingVersionReply=null;
        }
        ReleaseFeed Offer(IosChoice build)=>good with{Latest=build,Versions=[build],Official=false};
        var bad=new[]{
            good with{Baseline=null},good with{Baseline=target with{Build="24B123"}},
            good with{Baseline=target with{Product="iPad13,7"}},good with{Baseline=target with{Hardware="J308AP"}},
            good with{Baseline=target with{Version="27.3"}},good with{Newer=true},
            good with{Latest=null},Offer(Demo.Candidate),Offer(Demo.Beta),Offer(row with{Channel="local"}),
            Offer(Demo.Future) with{Newer=true,Fresh=false},Offer(Demo.Previous) with{Newer=true},
            Offer(row with{Label="27.3",Version="27.3"})
        };
        int leaks=0;
        foreach(var sample in bad)
        {
            await Review(sample);
            if(!ReferenceEquals(releases[target.Product],original)||feed!=null||releaseIssue==""||
               demo.suggestionsRequested.Count!=calls||!newlyFound.SetEquals(old)||demo.saveAttempts!=0)leaks++;
        }
        Lab.Log($"Failed to isolate {leaks} of {bad.Length} invalid release replies");
        Lab.Require(leaks==0,"reject wrong basis, unsubscribed channels and contradictory freshness before catalog or metadata update");
        await Review(good);
        Lab.Require(releaseIssue==""&&feed?.Target?.Same(target)==true&&demo.suggestionsRequested.Count==calls+1,
                    "valid retry restores an ordinary feed");
    }

    async Task ReleaseFlowTests(Demo demo, Func<int,Task> wait,Func<string,double,Task> shot,Action<ButtonBase> click)
    {
        var main=models.Single(m=>m.Product=="iPhone18,1");
        var us=models.Single(m=>m.Product=="iPhone19,3");
        var other=models.Single(m=>m.Product=="iPhone19,7");
        Task Finish()=>UntilPicker(()=>!ReleaseRunning&&checking==null&&versionRequest==null,wait);
        bool Match(PhoneModel m)=>WatchModel==m&&feed?.Product==m.Product&&diff?.Target.Product==m.Product&&
                                 diff.Target.Hardware==m.Hardware&&checkButton.IsEnabled;
        Lab.Require(!Connected&&WatchModel==null&&SelectedTarget==null&&preferences.AutoCheck,"fresh user with no phone and no saved model");
        Navigate(Section.Releases);await wait(70);
        Lab.Require(!ReleaseRunning&&demo.visits.Count==0&&!checkButton.IsEnabled&&releasePlaceholder.IsVisible,"no implicit phone or request before choosing");
        double idleWidth=releasePhone.ActualWidth;
        await shot("first-open",1);
        var slowly=demo.delayFeed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        releasePhone.SelectedItem=main;
        Lab.Require(ReleaseRunning&&releasePhone.IsEnabled&&checkButton.IsEnabled,"first selection immediately starts and does not lock the model picker");
        await UntilPicker(()=>demo.visits.Count==1,wait);
        Lab.Require(releaseStep.IsVisible&&!releaseCaption.IsVisible&&!releasePlaceholder.IsVisible,"no manual prompt while running");
        Lab.Require(Math.Abs(releasePhone.ActualWidth-idleWidth)<1,"model selector width remains stable during a check");
        await shot("first-in-flight",1);
        releasePhone.SelectedItem=us;
        releasePhone.SelectedItem=other;
        Lab.Require(releasePending&&checking is {IsCancellationRequested:true}&&feed==null&&diff==null,"multiple quick model changes supersede the in-flight answer");
        slowly.SetResult(true);await Finish();
        Lab.Require(Match(other)&&demo.visits.Select(v=>v.Product).SequenceEqual(new[]{main.Product,other.Product})&&
                    demo.catalogVisits==1&&demo.visits.All(x=>x.Force),"late release ignored, only final requested model loads a catalog");
        var earlier=demo.delayCatalog=new(TaskCreationOptions.RunContinuationsAsynchronously);
        releasePhone.SelectedItem=us;
        await UntilPicker(()=>demo.catalogVisits==2,wait);
        Lab.Require(feed?.Product==us.Product&&diff==null&&releasePhone.IsEnabled,"separate regional variants even while loading catalog");
        releasePhone.SelectedItem=main;
        earlier.SetResult(true);await Finish();
        Lab.Require(Match(main)&&SelectedTarget==null&&plan.Count==0,"late catalog ignored and no Downloads selection created");
        var count=demo.visits.Count;
        var firstFeed=feed;var firstDiff=diff;var due=nextRelease;
        for(int i=0;i<6;i++)
        {
            Navigate(Section.Profiles);Navigate(Section.Releases);
            Lab.Require(!ReleaseRunning&&checking==null&&demo.visits.Count==count&&nextRelease==due&&
                        ReferenceEquals(firstFeed,feed)&&ReferenceEquals(firstDiff,diff)&&Match(main),
                "returning keeps the comparison and does not poll "+i);
        }
        var holdManual=demo.delayFeed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        click(checkButton);
        await UntilPicker(()=>demo.visits.Count==count+1,wait);
        var pendingManual=checking;
        Navigate(Section.Profiles);Navigate(Section.Releases);
        Lab.Require(ReferenceEquals(pendingManual,checking)&&!releasePending&&checking is {IsCancellationRequested:false},
                    "returning during a manual refresh leaves one request running");
        holdManual.SetResult(true);await Finish();
        Lab.Require(demo.visits.Count==count+1&&Match(main)&&demo.visits[^1].Force,"manual refresh after returning fetches once");
        var holdTimer=demo.delayFeed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        Navigate(Section.Profiles);
        var periodic=CheckReleases(ReleaseCheck.Scheduled);
        await UntilPicker(()=>demo.visits.Count==count+2,wait);
        var timerCheck=checking;
        Navigate(Section.Releases);
        Lab.Require(ReferenceEquals(timerCheck,checking)&&!releasePending&&checking is {IsCancellationRequested:false},
                    "navigation cannot interrupt or duplicate the independent scheduled lookup");
        holdTimer.SetResult(true);await periodic;await Finish();
        Lab.Require(demo.visits.Count==count+2&&feed?.Product==main.Product,"scheduled response accepted once");
        busy=true;UpdateAccess();releasePhone.SelectedItem=us;
        Lab.Require(releasePending&&checking==null,"check deferred for the foreground operation");
        busy=false;UpdateAccess();RefreshWhenIdle();await Finish();
        Lab.Require(Match(us),"completion resumes check immediately");
        busy=true;UpdateAccess();releasePhone.SelectedItem=main;
        Navigate(Section.Profiles);
        busy=false;UpdateAccess();RefreshWhenIdle();
        Lab.Require(!ReleaseRunning&&releaseVisitDue,"deferred check is not consumed while page is hidden");
        Navigate(Section.Releases);await Finish();
        Lab.Require(Match(main)&&!releaseVisitDue,"first eligible visit resumes exactly once");
        releasePhone.SelectedItem=us;await Finish();
        var sourcePhone=WatchModel!;
        var shared=demo.Hold();
        nextVersionCheck=TimeSpan.Zero;
        Navigate(Section.Downloads);
        iphone.SelectedItem=other;
        Lab.Require(versionRequest!=null&&WatchModel==other,"explicit Downloads choice overrides the last watched model");
        var selection=SelectedTarget;
        Navigate(Section.Releases);
        Lab.Require(releasePending&&releasePhone.IsEnabled&&checkButton.IsEnabled,"the open request survives a busy Downloads directory");
        await shot("shared-directory",1);
        demo.pendingVersionReply=null;
        shared.SetResult(new ReleaseFeed(sourcePhone.Product,sourcePhone.Hardware,Demo.PhoneBuild,[Demo.PhoneBuild],true,false,"","","live","live",true,null));
        await Finish();
        Lab.Require(Match(other),"entry after Downloads obtains the selected model and catalog");
        Lab.Require(!demo.visits[^1].Force,"use the concurrent successful model-wide refresh once");
        Lab.Require(demo.visits[^1].Basis?.Same(selection)==true&&selection!.Same(SelectedTarget),"preserve the exact comparison baseline and selected build");
        var failed=demo.Hold();nextVersionCheck=TimeSpan.Zero;
        Navigate(Section.Downloads);iphone.SelectedItem=main;
        Navigate(Section.Releases);
        await UntilPicker(()=>demo.directoryCalls==2,wait);
        demo.pendingVersionReply=null;
        failed.SetException(new AdapterException("network","Нет сети."));await Finish();
        Lab.Require(Match(main)&&demo.visits[^1].Force,"failed metadata refresh retries real sources on visible page");
        var stalled=demo.Hold();nextVersionCheck=TimeSpan.Zero;
        Navigate(Section.Downloads);iphone.SelectedItem=other;
        Navigate(Section.Releases);await UntilPicker(()=>demo.directoryCalls==3,wait);
        count=demo.visits.Count;click(checkButton);
        await wait(150);
        Lab.Require(!ReleaseRunning&&versionRequest==null&&checkButton.IsEnabled&&!stalled.Task.IsCompleted,
                    "stop shared lookup before the transport completes");
        demo.pendingVersionReply=null;
        stalled.SetResult(new ReleaseFeed(main.Product,main.Hardware,Demo.Future,[Demo.Future],
            true,true,"","","live","live",true,null));await Finish();
        Lab.Require(demo.visits.Count==count&&releaseIssue=="Проверка остановлена."&&releaseIcon.Symbol=="release","stopping a queued check does not restart it");
        Lab.Require(nextRelease==nextVersionCheck&&nextRelease>Uptime+TimeSpan.FromMinutes(59)&&
                    nextRelease<=Uptime+TimeSpan.FromHours(1),"stopping shared check keeps an hour of quiet across both pages");
        var pickerStop=demo.Hold();
        nextVersionCheck=nextRelease=TimeSpan.Zero;
        Navigate(Section.Downloads);
        await UntilPicker(()=>versionRequest!=null,wait);
        click(loadVersions);
        await Finish();
        var firstQuiet=nextRelease==nextVersionCheck&&nextRelease>Uptime+TimeSpan.FromMinutes(59);
        demo.pendingVersionReply=null;
        pickerStop.SetResult(new ReleaseFeed(main.Product,main.Hardware,Demo.Future,[Demo.Future],
            true,true,"","","live","live",true,null));
        nextVersionCheck=TimeSpan.Zero;
        var again=demo.delayFeed=new(TaskCreationOptions.RunContinuationsAsynchronously);
        Navigate(Section.Releases);
        await wait(75);
        Lab.Require(!ReleaseRunning&&demo.visits.Count==count&&releaseIssue==LookupStopped,
                    "reopening after Stop never requeues the stopped work");
        click(checkButton);
        await UntilPicker(()=>demo.visits.Count==count+1&&readingFeed,wait);
        click(checkButton);again.SetResult(true);await Finish();
        var bothQuiet=nextRelease==nextVersionCheck&&nextRelease>Uptime+TimeSpan.FromMinutes(59);
        Lab.Log($"Stop covers both readers from Downloads={firstQuiet}, from Releases={bothQuiet}");
        Lab.Require(firstQuiet&&bothQuiet,"neither background timer may restart an explicitly stopped shared list");
        TryRefreshVersions(true);
        Lab.Require(versionRequest==null&&checking==null&&!ReleaseRunning,"scheduled refresh stays quiet after stop");
        count=demo.visits.Count;
        SetReleaseOptions(false,false);
        releasePhone.SelectedItem=main;
        Navigate(Section.Profiles);Navigate(Section.Releases);await wait(130);
        Lab.Require(!ReleaseRunning&&demo.visits.Count==count&&checkButton.IsEnabled,"opt-out respected on opening and changing model");
        click(checkButton);await Finish();
        Lab.Require(Match(main)&&demo.visits.Count==count+1&&demo.visits[^1].Force,"manual button still checks current release with auto off");
        SetReleaseOptions(true,false);await Finish();
        foreach(var model in models)
        {
            if(WatchModel==model)continue;
            releasePhone.SelectedItem=model;
            Lab.Require(ReleaseRunning,"immediate response "+model.Product);
            await Finish();
            Lab.Require(Match(model)&&demo.visits[^1].Force,"release and catalog for "+model.Product);
        }
        Lab.Require(demo.visits.Select(x=>x.Product).Distinct().Count()==models.Length&&plan.Count==0&&
                    !HasIndex&&!Connected,"all supported models covered without changing phone, downloads or plan");
    }

    // Optional real HTTPS test on an empty portable copy. No USB, no writes
    // to the user's Data directory. The latest builds are deliberately removed
    // from both pickers before making a single network request.
    async Task DiscoveryTests(Func<Func<bool>,int,Task> wait,Func<string,double,Task> shot,
                              Action<string,bool,bool> theme)
    {
        Lab.Require(filesOnly&&!Connected&&sets.Length==0&&WatchModel==null&&preferences.AutoCheck&&preferences.AutoPackages,"clean portable copy and auto checks");
        preferences.Betas=true;
        var ids=new[]{"iPhone17,2","iPad13,2"};
        foreach(var id in ids)
            releases[id]=releases[id].Where(r=>Version.TryParse(r.Version,out var n)&&n.Major<=26).ToArray();
        // Common to both reference catalogs. Never mirror the full firmware.
        favorites.Add("MTS_ru");
        Navigate(Section.Releases);
        foreach(var id in ids)
        {
            var model=models.Single(m=>m.Product==id);
            if(model.Product.StartsWith("iPad"))
            {
                Lab.Require(releases[id].Any(r=>r.Channel=="beta"&&Version.Parse(r.Version).Major>=27),
                     "background phone check also discovers releases for iPad");
                theme("dark",true,false);
            }
            releasePhone.SelectedItem=model;
            Lab.Require(ReleaseRunning&&!busy,"starts on selection "+id);
            await Lab.WaitForFile(()=>!ReleaseRunning&&checking==null,310000,7200);
            Lab.Require(feed?.Latest is {} offer&&releaseHeading.Text.Contains(offer.Describe(model.SystemName))&&
                        !releaseCaption.Text.Contains(offer.Build),"release title includes the system, channel and exact build "+id);
            Lab.Log($"DISCOVERY {id} · {feed?.Latest?.Describe(model.SystemName)} · {diff?.Total} · {diff?.Sigcheck?.State} · {releaseSaved.Text} · {releaseIssue}");
            string name=model.Product.StartsWith("iPad")?"ipad":"iphone";
            await shot(name+"-found",1);
            Lab.Require(feed is {Fresh:true}&&feed.Product==id&&diff?.Target.Same(feed.Target)==true&&diff.Total>0&&
                        Version.Parse(diff.Target.Version).Major>=27&&diff.Sigcheck is {Confirmed:true,Analysis:not null},
                        "real discovery, catalog and analysis for "+id);
            Lab.Require(diff?.AutoKeys?.Length==1&&releaseSaved.Text.Contains("1 из 1")&&releaseIssue==""&&
                        !Connected&&plan.Count==0&&SelectedTarget==null,"one verified favorite, no plan change "+id);
            ShowSignatureAnalysis();
            await wait(()=>sheet.Active,5000);
            await shot(name+"-signatures",1);
            sheet.Dismiss();
            await wait(()=>!sheet.Active,5000);
        }
    }

    async Task FirstReleaseTests(bool online,Func<Func<bool>,int,Task> wait,Func<string,double,Task> shot)
    {
        Lab.Require(filesOnly&&!Connected&&sets.Length==0&&WatchModel==null&&preferences.AutoCheck,"empty portable copy, no USB or saved model");
        Navigate(Section.Releases);
        var main=models.Single(m=>m.Product=="iPhone18,1");
        releasePhone.SelectedItem=main;
        Lab.Require(ReleaseRunning&&releasePhone.IsEnabled&&!busy,"selecting a model begins the first check without any button");
        if(online)await Lab.WaitForFile(()=>!ReleaseRunning&&checking==null,120000,4200);
        else await wait(()=>!ReleaseRunning&&checking==null,120000);
        Lab.Log("FIRST "+feed?.Product+" · "+feed?.Latest?.Build+" · "+feed?.Apple+"/"+feed?.Archive+" · catalog "+diff?.Total+" · "+releaseCaveat.Text);
        await shot(online?"first-live":"first-offline",1);
        if(!online)
        {
            Lab.Require(feed?.Fresh!=true&&releaseCaveat.IsVisible&&checkButton.IsEnabled&&!sheet.Active,"offline first use gives a retry without a false success");
            return;
        }
        Lab.Require(feed is {Fresh:true}&&feed.Product==main.Product&&diff?.Target.Same(feed.Target)==true&&diff.Total>0,
                    "real release and catalog from first launch without Downloads");
        void CheckTally()
        {
            var p=diff?.Sigcheck;
            Lab.Log($"Receipt · {p?.State} · sample {p?.Checked}/{p?.Groups} · all {p?.Verified}/{p?.Total} · signatures {p?.AllGroups} · detail {p?.Analysis?.Displayable}");
            Lab.Require(p!=null&&diff!.ValidCoverage()&&diff!.FullCoverage&&p.Analysis is {Displayable:true},"complete live receipt and usable diagnostics");
        }
        CheckTally();
        var next=models.Single(x=>x.Product=="iPhone19,7");
        releasePhone.SelectedItem=next;
        Lab.Require(ReleaseRunning&&feed==null&&diff==null,"old result disappears immediately on switch");
        await Lab.WaitForFile(()=>!ReleaseRunning&&checking==null,120000,4200);
        Lab.Log("NEXT "+feed?.Product+" · "+feed?.Latest?.Build+" · "+feed?.Apple+"/"+feed?.Archive+" · catalog "+diff?.Total+" · "+releaseCaveat.Text);
        await shot("second-live",1);
        Lab.Require(feed is {Fresh:true}&&feed.Product==next.Product&&diff?.Target.Same(feed.Target)==true&&diff.Total>0,
                    "real release and catalog for the new model without button");
        CheckTally();
        nextVersionCheck=TimeSpan.Zero;
        Navigate(Section.Downloads);
        iphone.SelectedItem=main;
        ios.SelectedItem=ios.Items.Cast<IosChoice>().First(x=>x.Channel=="beta");
        var selected=SelectedTarget!;
        Navigate(Section.Releases);
        Lab.Require(WatchModel==main&&releasePending,"Downloads model passed to the live check while its directory is busy");
        await Lab.WaitForFile(()=>!ReleaseRunning&&checking==null,120000,4200);
        Lab.Log("SHARED "+feed?.Product+" · "+feed?.Latest?.Build+" · "+feed?.Apple+"/"+feed?.Archive+" · catalog "+diff?.Total+" · "+releaseCaveat.Text);
        Lab.Require(feed is {Fresh:true}&&feed.Product==main.Product&&selected.Same(feed.Baseline)&&selected.Same(SelectedTarget)&&
                    diff?.Target.Same(feed.Target)==true&&diff.Total>0&&!HasIndex&&!Connected&&plan.Count==0,
                    "real Downloads handoff checks releases and retains exact beta build");
        CheckTally();
        await shot("downloads-entry",1);
    }
}
#endif
