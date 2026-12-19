#if QA
using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class Demo
{
    internal List<string[]> attempts=[];
    internal Dictionary<string,PackageData> simulatedFiles=[];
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
            MatchesDownload(model.Target!,requested,ok with{Status="failed",Saved=1,Items=[first],Issues=[bad]}),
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
