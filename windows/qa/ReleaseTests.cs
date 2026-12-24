#if QA
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task PartialRetry(Demo fake,Func<int,Task> wait)
    {
        SetReleaseOptions(false,false);Navigate(Section.Releases);await wait(250);
        await CheckReleases();
        var target=feed!.Target!;
        var full=diff! with{Sigcheck=new SignatureCheck("ready",679,1,1,Total:679,Verified:679)};
        var partial=full with{Sigcheck=full.Sigcheck! with{Verified=678,Unverified=["Tele2_ru"]}};
        preferences.AutoCheck=true;preferences.AutoPackages=true;
        newlyFound.Add((target.Product,target.Build));fake.samplePair=partial;
        fake.suggestionsRequested.Clear();
        await CheckReleases(ReleaseCheck.Scheduled);
        Lab.Require(diff==partial&&releaseTrust.Text.Contains("678")&&releaseIcon.Symbol=="warning","subset visible");
        bool pending=!checkedReleases.Contains(target)&&newlyFound.Contains((target.Product,target.Build));
        await wait(170);
        Lab.Require(fake.suggestionsRequested.Count==1,"no busy retry loop");
        fake.samplePair=full;
        await CheckReleases(ReleaseCheck.Scheduled);
        await CheckReleases(ReleaseCheck.Scheduled);
        Lab.Log($"Incomplete tracked {pending}, requests {string.Join(',',fake.suggestionsRequested)}");
        Lab.Require(pending&&fake.suggestionsRequested.SequenceEqual(new[]{true,true})&&diff==full&&
                    checkedReleases.Contains(target)&&!newlyFound.Contains((target.Product,target.Build))&&
                    fake.saveAttempts==0&&releaseIcon.Symbol=="verified","retry until complete");
    }
    async Task AutoSafety(Demo fake,Func<int,Task> wait)
    {
        SetReleaseOptions(false,false);Navigate(Section.Releases);await wait(250);
        await CheckReleases();
        var proof=new SignatureCheck("ready",679,1,1,Total:679,Verified:679);
        var first=diff! with{Sigcheck=proof,AutoKeys=["a"]};
        var archive=first with{Sigcheck=proof with{State="format",Verified=0},AutoKeys=[],ArchiveKeys=["a"]};
        preferences.AutoCheck=true;preferences.AutoPackages=true;
        int leaks=0,stale=0;
        foreach(var bad in new[]{first with{ManualOnly=true},first with{ArchiveKeys=["b"]},
            first with{AutoKeys=["x","x"]},first with{AutoKeys=["a",""]},first with{Sigcheck=proof with{Verified=0}},
            first with{AutoKeys=Enumerable.Range(1,13).Select(i=>i.ToString()).ToArray()},
            first with{Sigcheck=proof with{Verified=680}},first with{Sigcheck=proof with{Verified=670,Unverified=["one"]}},
            archive with{ManualOnly=true},archive with{AutoKeys=["x"]},archive with{ArchiveKeys=["a","a"]},
            archive with{Sigcheck=proof with{State="invalid"}}})
        {
            newlyFound.Add((bad.Target.Product,bad.Target.Build));fake.samplePair=bad;
            int prior=fake.saveAttempts;
            await CheckReleases();
            if(fake.saveAttempts!=prior)leaks++;
            if(diff!=null||releaseIssue.Length==0)stale++;
        }
        preferences.AutoCheck=false;fake.samplePair=first;
        await CheckReleases();
        if(diff!=null)stale++;
        Lab.Log($"Inconsistent suggestions · attempted {leaks} · accepted {stale}");
        Lab.Require(leaks==0&&stale==0&&!busy&&plan.Count==0&&checking==null,"automatic destinations");
    }
    async Task ProofState(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        SetReleaseOptions(false,false);Navigate(Section.Releases);await wait(250);
        await CheckReleases();
        bool overclaim=releaseIcon.Symbol=="verified";
        var exact=diff! with{Sigcheck=new SignatureCheck("ready",679,1,1,Total:679,Verified:679)};
        fake.samplePair=exact;
        await CheckReleases();
        Lab.Require(releaseIcon.Symbol=="verified"&&releaseTrust.Text.Contains("679"),"confirmed badge");
        fake.unavailableCatalog=true;
        await CheckReleases();
        await shot("unavailable",1);
        bool stale=diff!=null||releaseTrust.IsVisible||releaseIcon.Symbol!="warning"||checkedReleases.Contains(exact.Target);
        Lab.Log($"Overclaim {overclaim}, stale {stale}, message {releaseIssue}");
        fake.unavailableCatalog=false;
        preferences.AutoCheck=true;
        await CheckReleases(ReleaseCheck.Scheduled);
        preferences.AutoCheck=false;
        Lab.Require(releaseIcon.Symbol=="verified"&&diff==exact&&releaseIssue=="","automatic retry");
        fake.networkDown=true;
        await CheckReleases();
        bool dated=releaseTrust.Text.Contains("предыдущей")&&releaseIcon.Symbol=="warning";
        Lab.Require(!overclaim&&!stale&&dated,"no stale evidence");
    }
    async Task MatchCatalog(Func<int,Task> wait,Func<string,double,Task> shot,
         Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);Navigate(Section.Releases);await wait(250);
        var phone=new Firmware("iPhone18,1","V53AP","27.3.1","24C101");
        var old=phone with{Version="27.3",Build="24C69"};
        var good=new ReleaseDiff(phone,old,681,681,true,[],[],FilesCompared:681);
        var bad=new ReleaseDiff[]{
            good with{Items=[new("Test","72.0","74.0","changed")]},
            good with{Items=[new("Test","","74.0","added")]},
            good with{Items=[new("Test","73.0","","absent")]},
            good with{Items=[new("Test","73.0","","unresolved")]},
            good with{Baseline=old with{Hardware="D94AP"}},
            good with{Baseline=old with{Product="iPad13,2"}}
        };
        int accepted=bad.Count(x=>x.Matches(x.Baseline,x.Target,true));
        Lab.Log($"Inconsistent file or model counts accepted {accepted}/{bad.Length}");
        Lab.Require(accepted==0,"reject impossible match counts");
        Lab.Require(good.Matches(old,phone,true)&&(good with{Items=[new("Test","73.0","73.0","files")]}).Matches(old,phone,true),
            "equal version with different files is a part of files compared");
        var partial=good with{FilesCompared=680,FilesUnknown=1};
        var pad=phone with{Product="iPad13,2",Hardware="J308AP"};
        if(models.All(x=>x.Product!=pad.Product))models=[..models,new(pad.Product,pad.Hardware,"iPad Air 4")];
        var tablet=good with{Target=pad,Baseline=pad with{Version=old.Version,Build=old.Build},Previous=309,Total=309,FilesCompared=309};
        int cases=0;
        foreach(var style in new[]{"light","dark"})
        foreach(var w in new[]{483,731,1256})
        {
            theme(style,true,false);resize(w,637);await wait(145);
            foreach(var x in new[]{good,partial,tablet,good with{FilesCompared=0,FilesUnknown=681},
                good with{PreviousExcluded=1},good with{Excluded=["Other.bundle"]},
                good with{Baseline=phone},good with{FilesCompared=0},good with{FilesCompared=680,Items=[new("A","2","3","newer")]}})
            {
                chosenPair=x;ShowChanges();UpdateLayout();releaseScroll.ScrollToBottom();UpdateLayout();
                bool confirmed=x==good||x==tablet;
                var text=releaseNotes.Text;
                Lab.Require(text.Contains("файлы всех профилей совпадают")==confirmed&&
                    (!confirmed||text.Contains(x==good?"iPhone 17 Pro":"iPad Air")),"complete contents only for this model");
                Lab.Require((x.FilesUnknown>0)==text.Contains("данных недостаточно")&&
                    (x!=partial||text.Contains("680 из 681")),"unknown file coverage stays explicit");
                Lab.Require(releaseNotes.IsVisible&&FitsText(releaseNotes)&&FitsText(releaseTotals)&&
                    AtStage(releaseNotes).Right<ActualWidth&&!AtStage(releaseNotes).IntersectsWith(AtStage(releaseTotals)),
                    "catalog verdict fits "+w);
                if(w==483&&style=="dark"&&x==partial)await shot("partial",1);
                if(w==1256&&style=="light"&&x==good)await shot("complete",1);
                cases++;
            }
        }
        Lab.Log($"File match states {cases}, simulation with full and partial reference material");
    }
    async Task PairIntegrity(Demo fake,Func<int,Task> wait)
    {
        SetReleaseOptions(false,false);Navigate(Section.Releases);await wait(250);
        var valid=fake.Read<ReleaseDiff>("../livepubnews/diff");
        var row=valid.Items[0];
        var bad=new ReleaseDiff[]{valid with{FilesCompared=900},valid with{Items=[row,row]},
            valid with{Items=[row with{Name=" "}]},valid with{Items=[row with{State="added"}]},
            valid with{FilesUnknown=-2},valid with{PreviousExcluded=-1},valid with{Excluded=[null!]},
            valid with{Items=[row with{State="drift"}]}, valid with{Items=[row with{State="files",New=row.Old}]},
            valid with{Compared=false},valid with{Baseline=valid.Target},valid with{Target=valid.Baseline!}};
        int accepted=0;
        foreach(var candidate in bad)
        {
            fake.samplePair=candidate;
            await ComparePair(WatchModel!,valid.Baseline!,valid.Target);
            if(chosenPair!=null||pairNotice.Text.Length==0)accepted++;
        }
        fake.samplePair=valid;
        await ComparePair(WatchModel!,valid.Baseline!,valid.Target);
        Lab.Log($"Malformed comparisons accepted {accepted}/{bad.Length}");
        Lab.Require(chosenPair==valid&&pairNotice.Text==""&&!busy&&checking==null,"next comparison recovers");
        Lab.Require(accepted==0,"reject inconsistent comparison");
    }
    async Task ReleaseHint(Func<int,Task> wait,Func<string,double,Task> shot,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);Navigate(Section.Releases);await wait(250);
        int error=0,steps=0;
        foreach(int width in new[]{483,728,1090,585})
        {
            resize(width,672);await wait(105);
            foreach(var state in new[]{"idle","failed","pending","busy","idle"})
            {
                releasePending=state=="pending";busy=state=="busy";
                releaseIssue=state=="failed"?"Сеть недоступна.":"";
                RenderReleases();UpdateLayout();
                string text=System.Windows.Automation.AutomationProperties.GetName(checkButton);
                string tip=System.Windows.Automation.AutomationProperties.GetHelpText(releaseChannel);
                if(busy?tip.Contains("F5"):!tip.Contains("«"+text+"»")||releasePending&&tip.Contains("F5")||
                    !releasePending&&!releaseCaption.Text.Contains("«"+text+"»"))error++;
                if(width==483&&state=="failed")await shot("narrow",1);
                if(width==1090&&state=="pending")await shot("stop",1);
                steps++;
            }
        }
        Lab.Log($"{error} of {steps} prompts inconsistent");
        Lab.Require(error==0&&WatchModel!=null&&!busy&&checkButton.IsEnabled,"release prompts");
    }
    async Task ReleaseChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize,bool automatic)
    {
        theme("light",false,false);
        await wait(120);
        Lab.Require(WatchModel?.Product=="iPhone18,1","uses connected model");
        if(automatic)
        {
            SetReleaseOptions(true,true);
            releaseClock.Stop();releaseClock.Interval=TimeSpan.FromMilliseconds(300);releaseClock.Start();
            await wait(900);
            Lab.Require(checking==null&&fake.newsCalls==1&&diff?.Total==681&&releaseDot.IsVisible,"automatic notification");
            Lab.Require(SelectedTarget!.Build=="24B156"&&Connected&&plan.Count==0,"automatic check keeps active selection");
            Navigate(Section.Releases);
            await UntilPicker(()=>!ReleaseRunning,wait);
            Navigate(Section.Profiles);
            strip.Idle("Завершена проверка устройства","Good");
            await CheckReleases(ReleaseCheck.Scheduled);
            Lab.Require(!releaseDot.IsVisible&&strip.Message=="Завершена проверка устройства",
                "seen release does not reclaim the status bar every hour");
            var rcFeed=feed!;
            var promoted=rcFeed.Latest! with{Label="27.3",Channel="stable"};
            feed=rcFeed with{Latest=promoted};RenderReleases();
            Lab.Require(releaseDot.IsVisible,"same build promoted from RC is a separate announcement");
            feed=rcFeed;RenderReleases();
            Lab.Require(!releaseDot.IsVisible,"reverting to a seen channel does not alert again");
            SetReleaseOptions(false,true);
            Lab.Require(!releaseClock.IsEnabled,"timer disabled");
            return;
        }
        Navigate(Section.Releases);
        Lab.Require(ReleaseRunning&&releasePhone.IsEnabled&&releaseStep.Visibility==Visibility.Visible,"entry starts a check synchronously");
        UpdateLayout();
        Lab.Require(releaseStep.IsVisible,"progress visible as soon as the page is laid out");
        await UntilPicker(()=>!ReleaseRunning,wait);
        if(Environment.GetEnvironmentVariable("TEST_MODE")=="stable273")
        {
            Lab.Require(fake.newsCalls==1&&feed is {Newer:true,Fresh:true}&&feed.Latest?.Build=="24C69"&&
                        feed.Latest.Channel=="stable"&&diff is {Total:681},"final public iOS 27.3");
            await shot("news",1);
            theme("dark",false,false);
            resize(1350,870);fake.latest=true;
            await ShowRelease("MobiCom_mn");await wait(360);
            Lab.Require(current==Section.Downloads&&SelectedTarget?.Build=="24C69"&&downloads.Model.Total==684&&
                        downloads.Model.Included==3&&downloads.Model.Saved==1,"latest stable catalog");
            Lab.Require(downloads.Selected is {Name:"MobiCom_mn",Version:"74.0"}&&downloads.Model.View.Count==1,"one stable profile selected");
            Lab.Require(connected!.Target!.Build=="24B156"&&plan.Count==0,"stable catalog does not change the connected phone");
            await shot("newer-profile",1);
            return;
        }
        await shot("new-ios",1);
        Lab.Require(fake.newsCalls==1&&feed is {Newer:false,Fresh:true} &&diff is {Total:679},"entry checks even an unchanged public release");
        await CheckReleases();await wait(200);
        Lab.Require(fake.newsCalls==2&&diff is {Total:679},"manual check still works");
        await shot("stable",1);
        Navigate(Section.Settings);await wait(170);
        previewRelease.IsChecked=true;
        Lab.Require(preferences.Preview,"preview enabled");
        await shot("settings",1);
        Navigate(Section.Releases);await UntilPicker(()=>!ReleaseRunning,wait);
        Lab.Require(diff?.Total==681&&feed?.Newer==true&&fake.newsCalls==3,"reopening with RC enabled checks automatically");
        Lab.Require(SelectedTarget!.Build=="24B156"&&Connected&&plan.Count==0,"page check preserves download model and plan");
        await shot("news",1);
        theme("dark",false,false);
        releaseQuery.Text="мегафон";
        await wait(260);
        Lab.Require(releaseRows.Children.Count==1,"operator alias differentiated from host brand");
        await shot("news-dark",1);
        resize(505,650);releaseQuery.Text="mobicom";await wait(270);
        Lab.Require(releaseRows.Children.Count==1,"one match");
        await shot("news-small",1);
        var remembered=diff!;
        releaseQuery.Text="";
        diff=remembered with {Items=[new("Softbank_jp","58.5.12","58.5.12","files"),new("Bell_ca","58.5","58.5.1","changed")],FilesCompared=28,FilesUnknown=7};
        ShowChanges();await wait(190);releaseRows.BringIntoView();await wait(130);
        await shot("same-version-small",1);
        Lab.Require(releaseNotes.Text.Contains("версии — 1.")&&releaseNotes.Text.Contains("файлам — 28.")&&releaseNotes.Text.Contains("сверки — 7."),"separate file evidence");
        Lab.Require(BookVisual<TextBlock>(releaseRows).Any(t=>t.Text=="Файлы изменились · 58.5.12"&&t.ActualWidth>120),"file change at equal version");
        resize(1350,870);theme("light",false,false);await wait(190);releaseRows.BringIntoView();await wait(100);
        await shot("same-version-wide",1);
        Lab.Require(!miniRelease&&BookVisual<TextBlock>(releaseRows).Count(t=>t.Text.StartsWith("Файлы изменились"))==1,"responsive file status");
        diff=remembered with {Items=[new("MTS_ru","72.0","","unresolved")],Excluded=["MTS_ru.bundle"],PreviousExcluded=2};
        ShowChanges();
        Lab.Require(releaseNotes.Text.Contains("версии — 0.")&&releaseNotes.Text.Contains("2 → 1")&&
            !releaseNotes.Text.Contains("открыть его")&&releaseRows.Children[0] is ActionButton {IsEnabled:false},"unrecognized format is not a removal");
        diff=remembered;ShowChanges();
        await HistoryChecks(fake,wait,shot,resize);
        resize(1350,870);fake.latest=true;
        await ShowRelease("MobiCom_mn");await wait(360);
        Lab.Require(current==Section.Downloads&&SelectedTarget.Build=="24C65"&&downloads.Model.Total==684&&downloads.Model.Included==3&&downloads.Model.Saved==1,"opens exactly the requested build");
        Lab.Require(downloads.Selected is {Name:"MobiCom_mn",Version:"74.0"}&&downloads.Model.View.Count==1,"one profile selected");
        Lab.Require(connected!.Target!.Build=="24B156"&&plan.Count==0,"no effect on device");
        await shot("newer-profile",1);
        fake.networkDown=true;
        Navigate(Section.Releases);await UntilPicker(()=>!ReleaseRunning,wait);
        Lab.Require(feed?.Fresh==false&&releaseCaveat.IsVisible&&!releaseDot.IsVisible,"no fresh state on connection error");
        await shot("news-offline",1);
        fake.networkDown=false;
        var pending=CheckReleases();StopVisibleCheck();await pending;
        Lab.Require(checking==null&&releaseIssue=="Проверка остановлена.","stop");
    }
    async Task HistoricalCatalogs(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Lab.Require(filesOnly&&!Connected&&plan.Count==0,"offline packages only");
        SetReleaseOptions(false,false);
        Navigate(Section.Releases);
        var m=models.Single(x=>x.Product=="iPad13,2");
        releasePhone.SelectedItem=m;
        var a=new Firmware(m.Product,m.Hardware,"18.0","22A5282m");
        var b=a with{Build="22A5297f"};
        if(LocalOnly)
        {
            await wait(100);
            Lab.Require(pickPair.IsVisible&&pickPair.IsEnabled&&releases.Count==1&&HistoryChoices(m).Length==2&&
                HistoryChoices(m).All(r=>r.Channel=="beta"),"only two indexed beta builds, no proposed network queries");
            PickPair();
            await shot("offline-comparison",1);
            var menus=BookVisual<System.Windows.Controls.ComboBox>(sheet).ToArray();
            Lab.Require(menus.Length==2&&menus.All(x=>x.Items.Count==2)&&menus[0].SelectedItem!=menus[1].SelectedItem,
                "two local choices with different initial selections");
            sheet.Hide();
        }
        await ComparePair(m,a,b);
        Lab.Log("Pair "+pairNotice.Text+" "+releaseTotals.Text+" "+releaseNotes.Text);
        Lab.Require(chosenPair is {Previous:300,Total:303,FilesCompared:278,FilesUnknown:0,Items.Length:27}&&
            releaseTotals.Text.Contains("iPadOS 18.0 beta 1 (22A5282m)")&&releaseTotals.Text.Contains("beta 2 (22A5297f)"),"archive reproduces two iPadOS builds");
        await wait(100);
        ActionButton Filter()=>BookVisual<ActionButton>(diffCard).Single(x=>System.Windows.Automation.AutomationProperties.GetName(x).StartsWith("Без смены версии"));
        void Press(Button btn)=>btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,btn));
        var toggle=Filter();
        Press(toggle);await wait(100);
        Lab.Require(releaseRows.Children.Count==2&&BookVisual<TextBlock>(releaseRows).Count(x=>x.Text.StartsWith("Файлы изменились"))==2,"two rare replacements");
        await shot("history-ipad",1);
        releaseQuery.Text="softbank";await wait(150);
        Lab.Require(releaseRows.Children.Count==1&&BookVisual<TextBlock>(releaseRows).Any(t=>t.Text=="Softbank_jp"),"filter intersection");
        releaseQuery.Clear();theme("dark",false,false);resize(480,690);await wait(180);releaseRows.BringIntoView();await wait(100);
        await shot("history-ipad-compact",1);
        Press(toggle);await wait(70);
        Lab.Require(releaseRows.Children.Count>2&&Filter()==toggle,"second click clears the filter");
        Press(toggle);await ComparePair(m,b,a);
        Lab.Require(chosenPair?.Previous==303&&releaseRows.Children.Count>2&&plan.Count==0&&!Connected,"new direction resets the old filter");
    }

    async Task HistoryChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,Action<double,double> resize)
    {
        var priorFeed=feed;var priorDiff=diff;var priorPick=SelectedTarget;var reads=fake.readAttempts;
        var model=WatchModel!;
        resize(480,650);await wait(170);
        PickPair();await wait(220);
        var boxes=BookVisual<ComboBox>(sheet).ToArray();
        Lab.Require(boxes.Length==2&&boxes[0].Items.Count>5,"release pair choices");
        var first=boxes[0];var second=boxes[1];
        var a=(IosChoice)first.SelectedItem;var b=(IosChoice)second.SelectedItem;
        Lab.Require(a.Build=="24B156"&&a.Build!=b.Build,"paired connected version");
        await shot("history-menu",1);
        var swap=BookVisual<ActionButton>(sheet).Single(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="Поменять местами");
        second.SelectedItem=a;
        Lab.Require(!swap.IsEnabled,"same build disabled");
        second.SelectedItem=b;
        swap.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,swap));
        Lab.Require(Equals(first.SelectedItem,b)&&Equals(second.SelectedItem,a),"explicit reversal");
        sheet.ChooseForLab();
        await UntilPicker(()=>!ReleaseRunning,wait);await wait(210);
        Lab.Require(chosenPair?.Target.Build==a.Build&&chosenPair.Baseline?.Build==b.Build&&releaseTotals.Text.Contains(a.Build)&&leavePair.IsVisible,"selected review separate");
        releaseRows.BringIntoView();await wait(180);await shot("history-result",1);
        Lab.Require(fake.historyCalls==1&&fake.readAttempts==reads&&plan.Count==0&&feed==priorFeed&&diff==priorDiff&&priorPick==SelectedTarget,"pair read independent");
        var currentPair=chosenPair!;
        ClearPair();
        Lab.Require(!leavePair.IsVisible&&chosenPair==null&&releaseTotals.Text=="Изменения в пакетах","return to latest catalog");
        fake.staleHistory=true;
        await ComparePair(model,currentPair.Baseline!,currentPair.Target);fake.staleHistory=false;
        Lab.Require(chosenPair==null&&pairNotice.IsVisible&&feed==priorFeed,"stale reply ignored");
        var work=ComparePair(model,currentPair.Baseline!,currentPair.Target);
        StopVisibleCheck();await work;
        Lab.Require(checking==null&&!comparingPair&&pairNotice.Text.Contains("остановлено")&&feed==priorFeed,"independent cancel");
        ClearPair();resize(1350,870);
    }
}
#endif
