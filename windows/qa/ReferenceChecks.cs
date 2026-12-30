#if QA
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;

internal sealed partial class Demo
{
    internal DownloadResult SimulateReference(object? args)
    {
        var input=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        var keys=input.GetProperty("keys").EnumerateArray().Select(i=>i.GetString()!).ToArray();
        var target=input.GetProperty("target").Deserialize<Firmware>(JsonFormat.Options)!;
        Lab.Require(input.GetProperty("mode").GetString()=="selection","reference retry is manual");
        attempts.Add(keys);
        PackageData FileFor(string key)=>simulatedFiles[key] with{State="saved",Original=true};
        if(attempts.Count==1)
        {
            var issues=keys.Skip(1).Take(3).Select(k=>new FailureItem(k,simulatedFiles[k].Name,
                "Подпись пакета не подтверждена. Нет контрольных данных для этой сборки. Проверьте подключение к интернету, откройте каталог заново и повторите загрузку. До успешной проверки установка недоступна.","reference")).ToArray();
            return new("failed","Загрузка остановлена",target,keys.Length,1,1,0,[FileFor(keys[0])],issues,0,"");
        }
        return new("verified","Загрузка завершена",target,keys.Length,keys.Length,0,keys.Length,
                   keys.Select(FileFor).ToArray(),[],1234,"");
    }
}
internal sealed partial class ShellWindow
{
    async Task ReferenceChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Require(bool ok,string id)=>Lab.Require(ok,"reference: "+id);
        Navigate(Section.Downloads);
        await wait(230);
        var m=downloads.Model;
        var disk=fake.Read<CatalogData>("disk");
        var data=disk with{NeedsReference=true,Sigcheck=new SignatureCheck("pending",0,0,0)};
        Require(HasIndex&&data.Summary!=null&&data.Target!.Same(m.Target),"connected fixture");
        AcceptDownloads(data);
        Require(!unsupported.IsVisible&&!referenceHint,"idle cache without failure");
        var badSet=data.Rows.Where(r=>r.Source=="apple"&&r.State=="cloud").Take(3).ToArray();
        Require(badSet.Length==3,"cloud fixture");
        var bad=data with{Summary=data.Summary! with{Missing=data.Summary.Missing-3,Errors=3},
            Rows=data.Rows.Select(row=>badSet.Contains(row)?row with{State="error"}:row).ToArray()};
        AcceptDownloads(bad);
        await wait(140);
        Require(unsupported.IsVisible&&referenceHint&&unsupported.Text.Contains("Открыть каталог")&&
            !ArchiveOnly&&unverifiable.Count==0&&m.Errors==3,"offline hint on failed rows only");
        await shot("offline-badge",1);
        AcceptDownloads(bad with{Sigcheck=new SignatureCheck("format",0,0,0)});
        Require(ArchiveOnly&&!referenceHint&&unsupported.Text.Contains("ZIP"),"archive has priority");
        resize(820,610);await wait(190);
        Require(ArchiveOnly&&!referenceHint&&unsupported.Text.Contains("ZIP"),"ZIP notice survives a compact layout");
        resize(1190,810);await wait(190);
        Require(ArchiveOnly&&!referenceHint&&unsupported.Text.Contains("ZIP"),"ZIP notice survives a wide layout");
        var old=m.Row(badSet[0].Key)!.Data;
        CurrentPhone();
        Require(ArchiveOnly&&ReferenceEquals(old,m.Row(old.Key)!.Data)&&m.Errors==3,
            "same target cannot erase archive restrictions or file state");
        AcceptDownloads(bad with{Sigcheck=new SignatureCheck("ready",1,1,1,Unverified:[badSet[0].Name])});
        Require(!ArchiveOnly&&!referenceHint&&unsupported.Text.Contains(badSet[0].Name)&&
            RequiresArchive(downloads,m.Row(badSet[0].Key)!),"per-profile notice retained");
        CurrentPhone();
        Require(!ArchiveOnly&&unverifiable.Count==1&&m.Errors==3&&
            RequiresArchive(downloads,m.Row(badSet[0].Key)!),"same target keeps partial restriction");
        AcceptDownloads(bad with{Excluded=["unsupported.bundle"]});
        Require(referenceHint,"pending notice before exclusions");
        ReferenceNotice(false);
        Require(!referenceHint&&unsupported.IsVisible&&unsupported.Text.Contains("Пропущено"),"exclusions restored on repair");
        AcceptDownloads(disk);
        m.Query("",ProfileFilter.All);
        Require(!unsupported.IsVisible&&m.Errors==0,"notice gone after refresh");
        var rows=m.Rows.Where(r=>r.CanMark).Take(11).ToArray();
        fake.simulatedFiles=rows.ToDictionary(x=>x.Key,x=>x.Data);
        var failure=new FailureItem(rows[1].Key,"secret-title","secret-data","reference");
        var desc=new DownloadResult("failed","secret-message",m.Target!,10,1,1,0,
            [rows[0].Data with{State="saved"}],[failure,failure with{Key=rows[2].Key},failure with{Key=rows[3].Key}],0,"");
        var report=TransferReport(downloads,desc).Text;
        Require(report.Contains("Нужна повторная сверка с Apple")&&report.Contains("Без проверки 6")&&!report.Contains("secret"),"public issue category");
        await Fetch(downloads,rows[..10]);
        await wait(150);
        Require(!busy&&fake.attempts.Count==1&&sheet.Active&&sheet.Title=="Загрузка прервана"&&
            referenceHint&&m.Errors==3&&rows[0].Available&&rows[10].CanFetch&&plan.Count==0,"partial verification stopped");
        var reportLines=RenderedItems<TextBlock>(sheet).Select(x=>x.Text).ToArray();
        Require(reportLines.Count(x=>x.Contains("контрольных данных"))==1&&
            reportLines.Any(x=>rows[1..4].All(r=>x.Contains(r.Name)))&&
            reportLines.Any(x=>x.Contains("Не обработано 6")),"one reason plus a precise count of unprocessed profiles");
        ActionButton ByName(string name)=>RenderedItems<ActionButton>(sheet).Single(x=>AutomationProperties.GetName(x)==name);
        foreach(var (w,h,palette) in new[]{(1150,770,"light"),(490,560,"dark")})
        {
            theme(palette,true,false);resize(w,h);await wait(300);
            var position=AtStage(ByName("Продолжить (9)"));
            Require(position.Left>=0&&position.Right<stage.ActualWidth+1&&position.Bottom<=stage.ActualHeight&&position.Height>14,"retry fits "+w);
            await shot("reference-"+palette,1);
        }
        sheet.ChooseForLab();
        for(int i=0;i<80&&(busy||fake.attempts.Count<2);i++)await wait(40);
        await wait(130);
        Require(!busy&&!sheet.Active&&fake.attempts.Count==2&&
                fake.attempts.Last().SequenceEqual(rows[1..10].Select(r=>r.Key))&&
                rows[..10].All(r=>r.Available)&&rows[10].CanFetch&&plan.Count==0,
                "resume failed and unprocessed only");
        Require(!referenceHint&&!unsupported.IsVisible&&m.Errors==0,"clear after transfer");
        AcceptDownloads(disk);
        m.Query("",ProfileFilter.All);
        ShowTransferIssues(downloads,desc,rows[..10].Select(x=>x.Key).ToArray(),false);
        await wait(120);
        var change=m.Row(rows[2].Key)!;
        m.Apply([change.Data with{Compatibility="New row"}]);
        sheet.ChooseForLab();await wait(130);
        Require(!busy&&fake.attempts.Count==2&&strip.Message.Contains("Каталог изменился"),"stale retry declined");
        var cancel=desc with{Status="cancelled"};
        ShowTransferIssues(downloads,cancel,rows[..10].Select(x=>x.Key).ToArray(),false);
        await wait(120);
        Require(sheet.Active&&ByName("Повторить (3)").IsEnabled&&fake.attempts.Count==2,"no automatic restart after cancel");
        sheet.Dismiss();
    }
}
#endif
