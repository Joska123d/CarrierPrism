#if QA
using System.Text.Json;

namespace CarrierSelector;

// Device-free UI check. Deliberately use a build missing from the snapshot.
// This test is never compiled into a public executable.
internal sealed partial class Demo
{
    internal int archiveWrites;
    internal Action? duringSuggestion;
    internal bool ProtocolLab=>Environment.GetEnvironmentVariable("TEST_MODE")=="releaseproof";
    internal bool corrupt,peersAvailable;
    internal int referenceDownloads;
    internal TaskCompletionSource? transferPause;
    internal int referenceInventory;
    internal DiskSet[] ReferenceInventory()
    {
        referenceInventory++;
        return [];
    }
    internal string failNext="";
    internal Firmware? verifiedTarget;
    internal static PackageData ApprovedRow(string key="one",string name="ATT_US")=>new()
    {Key=key,Name=name,Version="82.0",Source="apple",State="saved",Original=true};
    internal static SignatureCheck ConfirmedCheck()=>new("rotated",3,6,3,"",null,3,3,6);
    internal DownloadResult SimulateRetry(object? args)
    {
        var a=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        var target=a.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        Lab.Require(peersAvailable&&target.Same(verifiedTarget)&&a.GetProperty("keys").GetArrayLength()==1&&
            a.GetProperty("mode").GetString()=="selection","retry only with renewed proof");
        referenceDownloads++;
        string fail=failNext;failNext="";
        if(fail=="network")throw new AdapterException("NetworkError","Сеть недоступна");
        if(fail=="partial")return new("interrupted","",target,1,0,0,0,[],[new("one","","","space")],0,"");
        return new("verified","",target,1,1,0,1,[ApprovedRow()],[],123,"");
    }
    internal CatalogData SimulateImport(object? args)
    {
        var a=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        Lab.Require(a.GetProperty("stamp").GetString()==new string('a',64)&&a.GetProperty("filename").GetString()=="Test.zip",
            "selection bound to explicit confirmation");
        return new(){Target=verifiedTarget,Ready=true,Summary=new(2,2,0,0),Sigcheck=ConfirmedCheck(),
            Rows=[ApprovedRow(),ApprovedRow("two","Verizon_LTE_US")]};
    }
    internal ReleaseFeed FutureFeed(object? args)
    {
        var a=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        var id=a.GetProperty("product").GetString()!;
        var list=Hello(null).Models;
        var model=list.Single(p=>p.Product==id);
        var latest=new IosChoice("28.0","28.0","25A123","stable");
        var listed=new Dictionary<string,IosChoice[]>();
        foreach(var m in list)listed[m.Product]=[latest];
        return new(id,model.Hardware,latest,[latest],true,false,"","","live","live",true,null,listed);
    }
    static PackageChange[] DemoCatalog()=>[new("ATT_US","","82.0","catalog"),
        new("TMobile_US","","82.0","catalog"),new("Verizon_LTE_US","","82.0","catalog")];
    internal ReleaseDiff FutureCompare(object? args)
    {
        var a=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        var target=a.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        bool auto=a.GetProperty("autoPackages").GetBoolean();
        if(auto)
        {
            var change=duringSuggestion;duringSuggestion=null;
            change?.Invoke();
        }
        if(peersAvailable)
        {
            verifiedTarget=target;
            return new(target,null,3,0,false,DemoCatalog(),[],ConfirmedCheck(),auto?["one"]:[],auto,[]);
        }
        var info=new SignatureAnalysis("","","","Смена ключа не подтверждена.","",["ATT_US · другой формат","TMobile_US · другой формат","Verizon_LTE_US · другой формат"]);
        var check=new SignatureCheck(corrupt?"invalid":"format",0,0,0,"",info,3,0,0,"",["ATT_US","TMobile_US","Verizon_LTE_US"]);
        return new(target,null,3,0,false,DemoCatalog(),[],check,[],false,
            auto&&!corrupt?["one"]:[]);
    }
    internal OriginalArchive SimulateArchive(object? args)
    {
        var a=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        Lab.Require(a.GetProperty("automatic").GetBoolean()&&a.GetProperty("keys").GetArrayLength()==1,
                     "only a separate ZIP is allowed for unconfirmed protocols");
        archiveWrites++;
        var target=a.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        var keys=a.GetProperty("keys").Deserialize<string[]>(JsonFormat.Options)!;
        var receipt=new OriginalArchive(1,"Test.zip",target,keys);
        Lab.Require(receipt.Matches(target,keys,true)&&receipt.Matches(target,keys,false)&&
            !(receipt with {Reused=true}).Matches(target,keys,false)&&
            !(receipt with {Filename="../wrong.zip"}).Matches(target,keys,true)&&
            !(receipt with {Target=target with {Hardware="bad"}}).Matches(target,keys,true)&&
            !(receipt with {Target=target with {Build="24C69"}}).Matches(target,keys,true)&&
            !(receipt with {Keys=["other"]}).Matches(target,keys,true)&&
            !(receipt with {Count=2,Keys=["one","one"]}).Matches(target,["one","two"],false)&&
            !(receipt with {Keys=null!}).Matches(target,keys,true),
            "receipt bound to model, board, build, selection and source");
        return receipt;
    }
}
internal sealed partial class ShellWindow
{
    async Task ProtocolUi(Demo demo,Func<Func<bool>,int,Task> wait,Func<string,double,Task> shot,
                          Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Lab.Require(!Connected&&WatchModel==null&&preferences.AutoCheck&&preferences.AutoPackages,"new release test prerequisites");
        favorites.Add("ATT_US");
        Navigate(Section.Releases);
        foreach(var id in new[]{"iPhone17,2","iPad13,2"})
        {
            var m=models.Single(x=>x.Product==id);
            if(id.StartsWith("iPad")){theme("dark",false,false);resize(920,695);}
            int initialAttempts=demo.saveAttempts;
            demo.duringSuggestion=()=>favorites.Remove("ATT_US");
            releasePhone.SelectedItem=m;
            await wait(()=>!ReleaseRunning&&checking==null,13000);
            Lab.Require(demo.duringSuggestion==null&&demo.saveAttempts==initialAttempts&&
                feed?.Target is {} candidate&&diff!=null&&newlyFound.Contains((id,candidate.Build))&&
                !archivedReleases.Contains(candidate)&&releaseSaved.Text.Contains("избранн"),
                "discard superseded ZIP suggestions on "+id);
            favorites.Add("ATT_US");
            await CheckReleases();
            Lab.Require(feed?.Latest?.Version=="28.0"&&diff?.Sigcheck is {Confirmed:false}&&releaseSaved.Text.Contains("ZIP")&&
                        !Connected&&SelectedTarget==null&&plan.Count==0,"separate original, no device writes "+id);
            Lab.Require(releaseTrust.Text.Contains("недоступна")&&releaseCaveat.Text=="","no silent approval");
            await shot(id.StartsWith("iPad")?"ipad-archive":"iphone-archive",1);
            ShowSignatureAnalysis();
            await wait(()=>sheet.Active,5000);
            await shot(id.StartsWith("iPad")?"ipad-report":"iphone-report",1);
            sheet.Dismiss();await wait(()=>!sheet.Active,5000);
            await CheckReleases();
            int before=demo.referenceDownloads;
            demo.peersAvailable=true;
            demo.duringSuggestion=()=>favorites.Add("Verizon_LTE_US");
            await CheckReleases();
            Lab.Require(demo.duringSuggestion==null&&demo.referenceDownloads==before&&
                !completedTransfers.Contains(feed!.Target!)&&newlyFound.Contains((id,feed.Target!.Build))&&
                diff?.FullCoverage==true&&releaseSaved.Text.Contains("избранн"),
                "discard superseded cache selection on "+id);
            favorites.Remove("Verizon_LTE_US");
            bool showFailure=id.StartsWith("iPad");
            if(showFailure)
            {
                var existing=Demo.ApprovedRow() with {Features=new(){{"test","cached"}}};
                var saved=new CatalogData{Target=feed!.Target,Ready=true,Summary=new(1,1,0,0),Rows=[existing]};
                downloads.Model.Update(saved);profiles.Model.Update(saved);
                plan["test"]=existing.Key;
            }
            demo.failNext=id.StartsWith("iPad")?"partial":"network";
            await CheckReleases();
            Lab.Require(demo.referenceDownloads==before+1&&releaseIssue!=""&&releaseSaved.Text=="",
                "failed auto transfer leaves an actionable warning");
            if(showFailure)
            {
                Lab.Require(ForFirmware(feed!.Target!).Count()==2&&ForFirmware(feed.Target!).All(x=>
                   x.Model.Row("one")?.Data is {State:"error",Original:false,Features.Count:0})&&
                   ForFirmware(feed.Target!).All(x=>x.Model.Row("one")!.ToolTipText.Contains("места на диске"))&&plan.Count==0,
                   "background error invalidates both visible copies and plan");
            }
            before++;
            if(showFailure)demo.transferPause=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var recovery=CheckReleases();
            if(showFailure)
            {
                await wait(()=>autoTransfer,4000);
                var previous=demo.referenceInventory;
                Navigate(Section.Storage);
                Lab.Require(busy&&storageDeferred&&!reloadSets.IsEnabled&&demo.referenceInventory==previous,
                    "inventory waits for writing worker");
                var attempt=await Run<DiskSet[]>("inventory","Проверка");
                Lab.Require(attempt==null&&demo.referenceInventory==previous,"foreground command cannot race the writer");
                demo.transferPause!.TrySetResult();demo.transferPause=null;
                await recovery;
                await wait(()=>!busy&&demo.referenceInventory>previous,4000);
                Lab.Require(demo.referenceInventory==previous+1&&reloadSets.IsEnabled&&!storageDeferred,
                    "one deferred inventory after successful write");
            }
            else await recovery;
            Lab.Require(demo.referenceDownloads==before+1&&diff?.Sigcheck?.Confirmed==true&&
                releaseSaved.Text.Contains("Автозагрузка")&&plan.Count==0,"retry when reference images are available");
            Lab.Require(diff!.LargeSet&&releaseIssue==""&&releaseCaveat.Text.Contains("вручную")&&
                !strip.Message.Contains("прервана"),"a bounded set of favorites is complete on "+id);
            await shot(showFailure?"ipad-selected":"iphone-selected",1);
            await CheckReleases();
            Lab.Require(demo.referenceDownloads==before+1,"no second auto transfer");
            if(showFailure)
            {
                Lab.Require(ForFirmware(feed!.Target!).All(x=>x.Model.Row("one")!.Available&&
                    !x.Model.Row("one")!.ToolTipText.Contains("места на диске")),
                    "successful retry refreshes both copies and clears error");
                profiles.Model.Clear();downloads.Model.Clear();
                Navigate(Section.Releases);
                await wait(()=>!ReleaseRunning&&checking==null,6000);
                Lab.Require(demo.referenceDownloads==before+1,"reopen releases without duplicate packages");
            }
            demo.peersAvailable=false;
        }
        Lab.Require(demo.archiveWrites==2,"no duplicate exports after re-entry");
        preferences.AutoPackages=false;
        releasePhone.SelectedItem=models.Single(x=>x.Product=="iPhone17,1");
        await wait(()=>!ReleaseRunning&&checking==null,13000);
        Lab.Require(demo.archiveWrites==2&&releaseSaved.Text=="","auto download switch off");
        preferences.AutoPackages=true;
        demo.corrupt=true;
        releasePhone.SelectedItem=models.Single(x=>x.Product=="iPhone18,1");
        await wait(()=>!ReleaseRunning&&checking==null,13000);
        Lab.Require(demo.archiveWrites==2&&diff?.Sigcheck?.State=="invalid"&&plan.Count==0,"invalid is not a new protocol");
        Navigate(Section.Settings);
        var denied=new ArchiveCheck(2,12,0,"Test.zip",diff!.Target,"format",[],"",["ATT_US 82.0","Verizon_LTE_US 82.0"]);
        Lab.Require(!CanImport(denied),"source match alone cannot import");
        ShowArchiveCheck(denied);
        await shot("archive-result",1);
        sheet.Dismiss();await wait(()=>!sheet.Active,5000);
        var accepted=new ArchiveCheck(2,12,2,"Test.zip",diff.Target,"rotated",
            ["ATT_US 82.0","Verizon_LTE_US 82.0"],new string('a',64));
        Lab.Require(CanImport(accepted)&&!CanImport(accepted with{State="invalid"})&&
            !CanImport(accepted with{Stamp=""})&&!CanImport(accepted with{Signed=0})&&
            !CanImport(accepted with{Approved=["ATT_US 82.0","ATT_US 82.0"]}),"verified selection and stamp");
        var many=accepted with{Count=681,Files=3462,Signed=680,
            Excluded=["Example_681 82.0"],Approved=Enumerable.Range(1,680).Select(i=>$"Profile_{i} 82.0").ToArray()};
        Lab.Require(CanImport(many),"long list with one unverified item");
        ShowArchiveCheck(many);
        await shot("archive-long",1);
        sheet.Dismiss();await wait(()=>!sheet.Active,5000);
        ShowArchiveCheck(accepted);
        await shot("archive-verified",1);
        sheet.Dismiss();await wait(()=>!sheet.Active,5000);
        demo.verifiedTarget=accepted.Target;
        await ImportVerifiedArchive(accepted);
        Lab.Require(sheet.Active&&!Connected&&plan.Count==0&&SelectedTarget==null&&
            demo.lastMethod=="archive_import","cache only, no selection, no device");
        await shot("archive-imported",1);
        sheet.Dismiss();
        await wait(()=>!sheet.Active&&!busy,5000);
        demo.corrupt=false;
        demo.peersAvailable=true;
        var oldCount=demo.referenceDownloads;
        var active=feed!.Target!;
        newlyFound.Add((active.Product,active.Build));
        foreach(var how in new[]{"global","packages","strip"})
        {
            autoRelease.IsChecked=packageRelease.IsChecked=true;
            demo.transferPause=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var run=CheckReleases(ReleaseCheck.Manual);
            await wait(()=>autoTransfer&&busy,4000);
            if(how=="global")autoRelease.IsChecked=false;
            else if(how=="packages")packageRelease.IsChecked=false;
            else CancelNow();
            var stopped=checking==null||checking.IsCancellationRequested;
            demo.transferPause.TrySetResult();demo.transferPause=null;
            await run;
            Lab.Require(stopped&&!autoTransfer&&!busy&&activeCancel==null&&checking==null&&
                demo.referenceDownloads==oldCount&&releaseSaved.Text.Length==0&&!completedTransfers.Contains(active),
                "auto phase stopped during manual release check via "+how);
            Lab.Require(releaseIssue.Contains("Автозагрузка")&&releaseIssue.Contains("остановлена"),
                 "distinguish data transfer from release search");
        }
        await CheckReleases();
        Lab.Require(demo.referenceDownloads==oldCount+1&&completedTransfers.Contains(active),
            "ordinary manual retry after interrupted auto phase");
    }
}
#endif
