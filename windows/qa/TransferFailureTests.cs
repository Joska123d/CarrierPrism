#if QA
using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class Demo
{
    internal List<string[]> attempts=[];
    internal Dictionary<string,PackageData> simulatedFiles=[];
    internal DownloadResult SimulateStop(object? args)
    {
        var input=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        var target=input.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        var keys=input.GetProperty("keys").EnumerateArray().Select(i=>i.GetString()!).ToArray();
        attempts.Add(keys);
        var accepted=attempts.Count==1?keys[..1]:keys;
        return new(attempts.Count==1?"cancelled":"verified","Загрузка отменена",target,keys.Length,accepted.Length,0,
            accepted.Length,accepted.Select(k=>simulatedFiles[k] with{State="saved"}).ToArray(),[],904,"");
    }
    internal DownloadResult SimulateInterruption(object? args)
    {
        var input=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        var keys=input.GetProperty("keys").EnumerateArray().Select(x=>x.GetString()!).ToArray();
        var target=input.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        attempts.Add(keys);
        Lab.Require(input.GetProperty("mode").GetString()=="selection","retry is always a selection");
        PackageData FileFor(string key)=>simulatedFiles[key] with{State="saved"};
        if(attempts.Count==1)
        {
            var failure=new FailureItem(keys[1],simulatedFiles[keys[1]].Name+" "+simulatedFiles[keys[1]].Version,
                "На диске не хватает места. Проверьте, где хранятся папка Data и временные файлы Windows. Освободите место и повторите загрузку.","space");
            return new("interrupted","Загрузка прервана",target,3,1,0,1,[FileFor(keys[0])],[failure],600,failure.Reason);
        }
        return new("verified","Загрузка завершена",target,keys.Length,keys.Length,0,keys.Length,
            keys.Select(FileFor).ToArray(),[],600,"");
    }
}

internal sealed partial class ShellWindow
{
    async Task ProfileArchiveChecks(Demo demo,Func<int,Task> wait)
    {
        Navigate(Section.Downloads);
        await wait(180);
        var m=profiles.Model;
        var target=m.Target!;
        var row=m.Rows.First(r=>r.CanMark&&downloads.Model.Row(r.Key)?.CanMark==true);
        Lab.Require(HasIndex&&target.Same(downloads.Model.Target)&&!RequiresArchive(profiles,row),"shared firmware");
        unverifiable.Add(row.Name);
        Navigate(Section.Profiles);await wait(150);
        Lab.Require(RequiresArchive(profiles,row)&&ActionTitle(row)=="Сохранить ZIP","same ZIP destination on both lists");
        var review=Fetch(profiles,[row]);await wait(180);
        Lab.Require(sheet.Active&&sheet.Title=="Сохранить оригиналы отдельно?","profile routes to archive confirmation");
        sheet.Dismiss();await review;await wait(125);
        Lab.Require(!busy&&demo.attempts.Count==0&&plan.Count==0&&row.CanMark,"cancel clean");
        unverifiable.Clear();
        var phone=connected!;
        outlineVisible=true; // No usable download list, keep the phone's own report.
        connected=phone with{Sigcheck=new SignatureCheck("ready",1,1,1,Unverified:[row.Name])};
        Lab.Require(RequiresArchive(profiles,row)&&!RequiresArchive(profiles,m.Rows.First(r=>r.CanMark&&r.Name!=row.Name)),"use the phone report by name");
        connected=phone with{Sigcheck=new SignatureCheck("format",0,0,0)};
        Lab.Require(RequiresArchive(profiles,row),"archive only while format is unknown");
        connected=phone with{Target=target with{Build="123Z99"},Sigcheck=new SignatureCheck("format",0,0,0)};
        Lab.Require(!RequiresArchive(profiles,row),"separate firmware reports");
        connected=phone;outlineVisible=false;
    }

    async Task ReviewChangeChecks(Demo demo,Func<int,Task> wait)
    {
        Navigate(Section.Downloads);
        await wait(180);
        var m=downloads.Model;
        m.Query("",ProfileFilter.All);
        var rows=m.Rows.Where(r=>r.CanMark).Take(16).ToArray();
        demo.simulatedFiles=rows.ToDictionary(x=>x.Key,x=>x.Data);
        async Task Approve(Task fetch,Action modify,string caseName)
        {
            await wait(200);
            Lab.Require(sheet.Active,"dialog "+caseName);
            modify();
            sheet.ChooseForLab();
            await fetch;
            await wait(125);
            Lab.Require(!busy&&!sheet.Active&&strip.Message.Contains("Каталог изменился")&&
                demo.attempts.Count==0&&plan.Count==0,"no I/O "+caseName);
        }
        void Reload()=>rows[0].Replace(rows[0].Data with{});
        await Approve(Fetch(downloads,rows),Reload,"same keys, new catalog");
        await Approve(Fetch(downloads,[],all:true),Reload,"all, same firmware");
        await Approve(Fetch(downloads,rows),()=>unverifiable.Add(rows[0].Name),"one entry requires ZIP");
        await Approve(Fetch(downloads,[rows[0]]),Reload,"reviewing ZIP");
        unverifiable.Clear();
        await Fetch(downloads,[rows[0],rows[0]]);
        Lab.Require(!sheet.Active&&demo.attempts.Count==0,"no duplicate request");
        var selected=rows[..15].ToList();
        var request=Fetch(downloads,selected);
        await wait(210);selected[0]=rows[^1];sheet.ChooseForLab();await request;
        Lab.Require(demo.attempts.Single().SequenceEqual(rows[..15].Select(x=>x.Key)),"immutable reviewed list");
    }

    async Task SplitBatchChecks(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
                                Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Downloads);
        await wait(180);
        var m=downloads.Model;
        m.Query("",ProfileFilter.All);
        var rows=m.Rows.Where(r=>r.CanMark).Take(3).ToArray();
        demo.simulatedFiles=rows.ToDictionary(x=>x.Key,x=>x.Data);
        unverifiable.Add(rows[1].Name);
        rows[0].Marked=rows[1].Marked=true;
        SelectedCount();
        await Fetch(downloads,m.Marked);
        Lab.Require(sheet.Active&&sheet.Title=="Как сохранить подборку?"&&demo.attempts.Count==0,
            "mixed selection waits for explicit choice");
        foreach(var (w,h,tone) in new[]{(1220,820,"light"),(490,570,"dark")})
        {
            theme(tone,true,false);resize(w,h);await wait(250);
            var boxes=RenderedItems<ActionButton>(sheet).Where(b=>b.IsEnabled).Select(AtStage).ToArray();
            Lab.Require(boxes.Length>=4&&boxes.All(r=>r.Width>16&&r.Right<=stage.ActualWidth+1&&r.Bottom<=stage.ActualHeight+1)
                &&!boxes.Where((r,i)=>boxes.Skip(i+1).Any(t=>r.IntersectsWith(t))).Any(),"mixed choice fits "+w);
            await shot("split-"+tone,1);
        }
        sheet.Dismiss();await wait(160);
        Lab.Require(m.Marked.Count==2&&demo.attempts.Count==0,"dismiss keeps both groups");
        await Fetch(downloads,m.Marked);
        await wait(230);sheet.ChooseForLab();
        for(int i=0;i<60&&(demo.attempts.Count==0||busy);i++)await wait(40);
        Lab.Require(demo.attempts.Single().SequenceEqual(new[]{rows[0].Key})&&rows[1].Marked&&rows[1].CanFetch&&
            rows[2].CanFetch&&plan.Count==0,"only ordinary group sent to cache");
        using var cts=new CancellationTokenSource();
        busy=true;activeCancel=cts;operation="download";transferring=m.Target;
        ChangeWaiting(downloads,[rows[1]]);
        Lab.Require(later.Count==0&&!rows[1].Queued&&rows[1].Marked&&sheet.Active,"unconfirmed item never queued for cache");
        sheet.Dismiss();
        var batch=m.Rows.Where(r=>r.CanMark&&!NeedsZip(r)).Take(4).ToArray();
        ChangeWaiting(downloads,batch);
        ChangeWaiting(downloads,[batch[1]]);
        ChangeWaiting(downloads,[batch[1]]);
        var order=TakeWaiting(m.Target!,downloads,out var source);
        Lab.Require(source==downloads&&order.SequenceEqual(new[]{batch[0],batch[2],batch[3],batch[1]})&&
            later.Count==0&&batch.All(r=>!r.Queued),"re-added entries go to end of queue");
        ChangeWaiting(downloads,batch);
        unverifiable.Add(batch[2].Name);
        var stale=TakeWaiting(m.Target!,downloads,out _);
        Lab.Require(stale.Length==0&&later.Count==0&&batch.All(r=>!r.Queued)&&plan.Count==0,
            "changed verification pauses entire queue before dispatch");
        unverifiable.Remove(batch[2].Name);
        activeCancel=null;busy=false;operation="";transferring=null;
    }

    async Task ResumeChecks(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
                            Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Downloads);
        await wait(180);
        var m=downloads.Model;
        m.Query("",ProfileFilter.All);
        var set=m.Rows.Where(r=>r.CanMark).Take(4).ToArray();
        demo.simulatedFiles=set.ToDictionary(r=>r.Key,r=>r.Data);
        await Fetch(downloads,set[..3]);
        await wait(220);
        string ButtonName()=>System.Windows.Automation.AutomationProperties.GetName(getMarked);
        Lab.Require(!busy&&set[0].Available&&m.Marked.SequenceEqual(set[1..3])&&!set[3].Marked&&
            getMarked.IsEnabled&&ButtonName()=="Продолжить (2)"&&demo.attempts.Count==1,
            "stopped selection excludes completed and unrelated rows, no automatic retry");
        set[3].Marked=true;SelectedCount();
        Lab.Require(!ButtonName().StartsWith("Продолжить"),"edits turn resume into an ordinary selection");
        set[3].Marked=false;SelectedCount();
        foreach(var (w,h,tone) in new[]{(1260,820,"light"),(490,560,"dark")})
        {
            theme(tone,true,false);resize(w,h);await wait(250);
            var bb=AtStage(getMarked);
            Lab.Require(bb.Width>44&&bb.Right<=stage.ActualWidth+1&&bb.Left>=0&&
                !AtStage(getAll).IntersectsWith(bb),"resume fits "+w);
            await shot("resume-"+tone,1);
        }
        downloads.QueryBox.Text=set[1].Name;
        downloads.Filter(ProfileFilter.Pending);
        var original=downloads.QueryBox.Text;
        ToggleMarkedView();
        await wait(100);
        Lab.Require(m.View.Count==2&&m.Filter==ProfileFilter.Marked&&m.Search==""&&m.Marked.All(m.View.Contains),
            "marked filter reveals hidden selections");
        set[2].Marked=false;downloads.RefreshMarked();
        Lab.Require(m.View.Count==1&&!m.View.Contains(set[2]),"unmarked row disappears");
        set[2].Marked=true;downloads.RefreshMarked();
        ToggleMarkedView();
        Lab.Require(m.Filter==ProfileFilter.Pending&&downloads.QueryBox.Text==original,"search and filter restored");
        downloads.Reset();
        await Fetch(downloads,m.Marked);
        await wait(120);
        Lab.Require(demo.attempts.Count==2&&demo.attempts.Last().SequenceEqual(set[1..3].Select(r=>r.Key))
            &&set[..3].All(r=>r.Available)&&!set[3].Available&&m.Marked.Count==0&&plan.Count==0,
            "only the remaining packages are requested on explicit resume");
        OfferRemainder(m.Target! with{Build="99A01"},[set[3].Key]);
        Lab.Require(!set[3].Marked,"never offer a different build");
    }

    async Task InterruptedDownload(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
                                   Action<string,bool,bool> theme,Action<double,double> resize)
    {
        var model=profiles.Model;
        model.Query("",ProfileFilter.All);
        var rows=new[]{"MobiCom_mn","MTN_cy","MegaFon_ru","MTS_ru"}
            .Select(name=>model.Rows.Single(r=>r.Name==name&&!r.Bundled)).ToArray();
        model.Apply(rows.Select(r=>r.Data with{State="cloud",Features=[],Original=false}).ToArray());
        demo.simulatedFiles=rows.ToDictionary(x=>x.Key,x=>x.Data);
        await Fetch(profiles,rows[..3]);
        await wait(250);
        Lab.Require(sheet.Active&&sheet.Title=="Загрузка прервана"&&rows[0].Available&&rows[1].State=="error"
            &&rows[2].CanFetch&&rows[3].CanFetch&&plan.Count==0,"partial batch handled without changing the plan");
        const string secret=@"C:\Users\Private\sim-card";
        var bad=new FailureItem(rows[1].Key,secret,secret,"access");
        var summary=TransferReport(profiles,new("interrupted",secret,model.Target!,3,1,0,1,
            [rows[0].Data],[bad,bad with{Kind=secret, Key=secret}],0,secret)).Text;
        Lab.Require(!summary.Contains("Private")&&!summary.Contains(rows[1].Key)&&summary.Contains(rows[1].Caption)
            &&summary.Contains("Нет доступа")&&summary.Contains("iPhone 17 Pro")&&summary.Contains("iOS 27.2.1 (24B156)"),
            "summary contains public facts only");
        var requested=rows[..2].Select(r=>r.Key).ToArray();
        var first=rows[0].Data with{State="saved"};
        var second=rows[1].Data with{State="saved"};
        var ok=new DownloadResult("verified","",model.Target!,2,2,0,2,[first,second],[],0,"");
        Lab.Require(MatchesDownload(model.Target!,requested,ok)&&
            !MatchesDownload(model.Target!,requested,ok with{Items=[first,first]})&&
            !MatchesDownload(model.Target!,requested,ok with{Saved=1,Items=[first]})&&
            !MatchesDownload(model.Target!,requested,ok with{Status="failed",Saved=1,Items=[first],Issues=[bad with{Key=first.Key}]})&&
            !MatchesDownload(model.Target!,requested,ok with{Issues=[bad]})&&
            !MatchesDownload(model.Target!,requested,ok with{Items=[first,second with{Key=secret}]})&&
            !MatchesDownload(model.Target!,requested,ok with{Status="other"})&&
            !MatchesDownload(model.Target!,requested,ok with{Fetched=1})&&
            !MatchesDownload(model.Target!,requested,ok with{Fetched=-1,Existing=3})&&
            !MatchesDownload(model.Target!,requested,ok with{Fetched=int.MaxValue,Existing=int.MaxValue})&&
            !MatchesDownload(model.Target!,requested,ok with{Existing=-1,Fetched=3})&&
            !MatchesDownload(model.Target!,requested,ok with{Status="failed",Saved=1,Items=[first],Issues=[bad]})&&
            !MatchesDownload(model.Target!,requested,ok with{Status="interrupted",Saved=1,Items=[first],Issues=[bad]})&&
            !MatchesDownload(model.Target!,requested,ok with{Status="cancelled",Fetched=-1})&&
            !MatchesDownload(model.Target!,requested,ok with{Bytes=-1})&&
            !MatchesDownload(model.Target!,[..requested,requested[0]],ok)&&
            MatchesDownload(model.Target!,requested,ok with{Status="failed",Saved=1,Fetched=1,Items=[first],Issues=[bad]})&&
            MatchesDownload(model.Target!,requested,ok with{Status="cancelled",Saved=1,Fetched=1,Items=[first]}),
            "no duplicate, foreign, contradictory or incomplete successful result");
        foreach(var (width,height,tone) in new[]{(1200,805,"light"),(540,575,"dark")})
        {
            theme(tone,true,false);
            resize(width,height);
            await wait(270);
            var actions=RenderedItems<ActionButton>(sheet).Where(b=>b.IsEnabled).ToArray();
            var boxes=actions.Select(AtStage).ToArray();
            Lab.Require(boxes.Length>=3&&boxes.All(b=>b.Width>=16&&b.Height>=16)
                &&!boxes.Where((r,i)=>boxes.Skip(i+1).Any(other=>r.IntersectsWith(other))).Any(),
                "failure actions visible and separated at "+width);
            await shot("failure-"+tone,1);
        }
        sheet.ChooseForLab();
        for(int n=0;n<80&&(demo.attempts.Count<2||busy);n++)await wait(35);
        await wait(160);
        Lab.Require(!busy&&!sheet.Active&&demo.attempts.Count==2
            &&demo.attempts.Last().SequenceEqual(new[]{rows[1].Key,rows[2].Key})
            &&rows[..3].All(r=>r.Available)&&rows[3].CanFetch&&plan.Count==0,
            "only the failed and pending selections resume, never a saved or unrelated row");
    }
}
#endif
