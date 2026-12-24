#if QA
using System.Text.Json;
using System.IO;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
namespace CarrierSelector;

internal sealed partial class Demo
{
    internal Func<Task<OriginalComparison>>? checkFiles;
}

internal sealed partial class ShellWindow
{
    async Task CheckArchiveReplies(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        theme("dark",false,false);resize(506,630);Navigate(Section.Settings);await wait(180);
        var f=fake.Read<CatalogData>("disk").Target!;
        var good=new ArchiveCheck(2,10,1,"Ref_1.2.zip",f,"ready",["MTN_cy 73.0"],new string('a',64),["MobiCom_mn 73.0"]);
        var bad=new[]{good with{Files=0},good with{Files=1},good with{Files=32769},good with{Count=2501,Files=2501},
            good with{Count=0},good with{Signed=-1},good with{Signed=3},good with{State="invalid"},
            good with{State="pending"},good with{State="format"},good with{Stamp=null!},
            good with{Stamp="a"},good with{Stamp=new string('x',64)},good with{Approved=[null!]},
            good with{Approved=[""]},good with{Approved=["MTN_cy 0"]},good with{Approved=["a. 1.0"]},
            good with{Approved=["MTN_cy 73.0\n"]},good with{Approved=["A_1234567 73.0"]},
            good with{Excluded=[]},good with{Excluded=[null!]},good with{Excluded=good.Approved},
            good with{Excluded=["MobiCom_mn 73.0","MobiCom_mn 73.0"]},good with{Target=null!},
            good with{Target=f with{Build="99-apple"}},good with{Target=f with{Product="macOS"}},
            good with{Target=f with{Hardware="Board/.."}},good with{Target=f with{Version="27.a"}},
            good with{Filename="../other.zip"},good with{Filename=null!},good with{Filename="nodot"},
            good with{Filename="file.zip\n"},good with{Filename=new string('a',231)+".zip"}};
        int unexpected=bad.Count(CanImport);
        Lab.Log("Invalid archives allowed "+unexpected+" of "+bad.Length);
        Lab.Require(unexpected==0,"no incomplete archive offered for import");
        foreach(var item in bad)
        {
            ShowArchiveCheck(item);await wait(32);
            Lab.Require(sheet.Active&&!BookVisual<ActionButton>(sheet).Any(b=>
                AutomationProperties.GetName(b).StartsWith("Добавить в кеш")),"archive rejected before choice");
            if(item.Files==0)await shot("refused",1);
            sheet.Dismiss();await wait(25);
        }
        var path=Path.GetFullPath(Path.Combine("..","apple-public-labels.txt"));
        if(File.Exists(path))
        {
            int labels=0;
            foreach(var group in File.ReadLines(path).Chunk(2500))
            {
                var test=good with{Count=group.Length,Signed=group.Length,Files=group.Length*6,Approved=group,Excluded=[]};
                Lab.Require(CanImport(test),"archive label batch "+labels);
                labels+=group.Length;
            }
            Lab.Log("Archive historical labels "+labels);
        }
        Lab.Require(CanImport(good)&&CanImport(good with{Target=new("iPad13,2","J308AP","28.2","25C5088a")}),
            "partial signed selection for both platforms");
        ShowArchiveCheck(good);await wait(130);await shot("partial",1);
        var add=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b).StartsWith("Добавить в кеш"));
        fake.lastMethod="";
        sheet.Explain("Другое окно","Проверка");
        add.RaiseEvent(new System.Windows.RoutedEventArgs(ButtonBase.ClickEvent,add));await wait(150);
        Lab.Require(fake.lastMethod!="archive_import"&&sheet.Active&&sheet.Title=="Другое окно",
                    "hidden archive confirmation cannot import");
        sheet.Dismiss();await wait(90);
    }

    async Task CheckOriginalAnswers(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        theme("light",false,false);resize(1260,790);
        Navigate(Section.Downloads);await wait(140);
        var disk=fake.Read<CatalogData>("disk");
        AcceptDownloads(disk);
        var r=downloads.Model.Rows.First(x=>x.State=="saved"&&profiles.Model.Row(x.Key)?.State=="saved");
        var known=r.Data with{Original=false};
        var f=disk.Target!;
        var good=new OriginalComparison(true,true,0,6,new string('d',64),f,r.Key);
        var bad=new[]{good with{Changed=1},good with{Same=false},good with{Count=0},good with{Count=4097},
            good with{Changed=-1,Same=false},good with{Changed=4103,Same=false},good with{Fingerprint=""},
            good with{Fingerprint=new string('x',64)},good with{Fingerprint=null!},good with{Key="other"},
            good with{Target=f with{Build="99A101"}},good with{Target=f with{Version="98.0"}},
            good with{Target=f with{Hardware="X99AP"}},good with{Target=f with{Product="iPad13,2"}},
            good with{Key=null!},good with{Target=null!}};
        Lab.Require(good.Matches(f,r.Key)&&bad.All(x=>!x.Matches(f,r.Key))&&
            (good with{Changed=4102,Same=false}).Matches(f,r.Key),"wire identity and possible path counts");
        foreach(string miss in new[]{"same","signed","changed"})
        {
            var doc=JsonSerializer.SerializeToNode(good,JsonFormat.Options)!.AsObject();
            Lab.Require(doc.Remove(miss),"expected wire member "+miss);
            try{doc.Deserialize<OriginalComparison>(JsonFormat.Options);throw new Exception("accepted omitted "+miss);}
            catch(JsonException){}
        }
        bool Both(Func<PackageData,bool> match)=>ForFirmware(f).Count()==2&&
            ForFirmware(f).All(pane=>match(pane.Model.Row(r.Key)!.Data));
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Select(x=>x.Text));
        async Task Check(OriginalComparison reply)
        {
            if(sheet.Active){sheet.Dismiss();await wait(55);}
            foreach(var pane in ForFirmware(f))pane.Sync(()=>pane.Model.Apply([known]));
            fake.checkFiles=()=>Task.FromResult(reply);
            await VerifyOriginal(downloads,r);await wait(65);
        }
        int rejected=0;
        foreach(var answer in bad)
        {
            await Check(answer);
            if(rejected==0)
            {
                Lab.Log("Conflicting reply original="+r.Data.Original+" status="+strip.Message);
                await shot("inconsistent",1);
            }
            Lab.Require(Both(p=>!p.Original)&&lastProblem?.Text.Contains("Результат не совпал с запросом")==true&&
                strip.Tone!="Good"&&!TextIn().Contains("Все файлы совпали"),"inconsistent reply never enables an original badge");
            rejected++;
        }
        Lab.Log("Inconsistent comparison replies rejected "+rejected);
        await Check(good with{Item=known with{Original=true,PreviewFacts=false}});
        Lab.Require(Both(p=>p.Original)&&strip.Tone=="Good"&&TextIn().Contains("совпали"),"same and signed");
        await shot("confirmed",1);
        theme("dark",false,false);resize(516,630);
        await Check(good with{Signed=false});
        Lab.Require(Both(p=>!p.Original&&p.State=="error")&&strip.Tone!="Good"&&strip.Message.Contains("подпись")&&
            TextIn().Contains("подпись")&&!TextIn().Contains("Все файлы совпали"),"equal files do not imply a verified signature");
        await shot("equal-unsigned",1);
        await Check(good with{Same=false,Changed=9});
        Lab.Require(Both(p=>!p.Original&&p.State=="error")&&TextIn().Contains("Различий")&&strip.Tone!="Good",
            "different files even with verified reference");
        await shot("changed",1);
        Lab.Require(!busy&&fake.attempts.Count==0&&plan.Count==0,"read-only, no downloads or writes");
        sheet.Dismiss();await wait(120);
    }

    async Task CheckFileReadback(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        resize(1160,813);theme("light",false,false);Navigate(Section.Profiles);await wait(150);
        var catalog=fake.Read<CatalogData>("disk");AcceptDownloads(catalog);
        var t=catalog.Target!;
        var row=profiles.Model.Rows.Single(p=>p.Name=="MobiCom_mn"&&p.Version=="73.0");
        var file=row.Data with{Original=true,PreviewFacts=false};
        var ok=new OriginalComparison(true,true,0,9,new string('d',64),t,file.Key,file);
        var reads=fake.readAttempts;
        bool Both(Func<PackageData,bool> match)=>ForFirmware(t).Count()==2&&
            ForFirmware(t).All(pane=>match(pane.Model.Row(row.Key)!.Data));
        async Task Compare(OriginalComparison reply)
        {
            if(sheet.Active){sheet.Dismiss();await wait(55);}
            fake.checkFiles=()=>Task.FromResult(reply);
            await VerifyOriginal(profiles,row);await wait(125);
        }
        ChooseSim("kOne");Place(row);ChooseSim("kTwo");Place(row);
        Lab.Require(plan.Count==2&&Both(p=>p.State=="saved"),"two saved rows and assignments");
        await Compare(ok with{Item=null});
        Lab.Log("Files equal, no disk proof · state "+row.State+" · plan "+plan.Count+" · "+strip.Message);
        await shot("metadata",1);
        Lab.Require(strip.Tone!="Good"&&strip.Message.Contains("кеш")&&plan.Count==0&&
            Both(p=>!p.Original&&p.State=="error"&&p.Features.Count==0),"no authority from matching content alone");
        await Compare(ok);
        Lab.Require(strip.Tone=="Good"&&plan.Count==0&&Both(p=>p.Original&&p.State=="saved"&&
            PackageData.EqualMap(p.Features,file.Features)),"fresh cache verification restores data without restoring a plan");
        theme("dark",false,false);resize(520,645);
        await shot("verified",1);
        var states=new[]{file with{Key="wrong"},file with{Source="app"},file with{State="error"},
            file with{Name="Wrong"},file with{Version="74.0"},file with{Original=false},
            file with{PreviewFacts=true},file with{Features=null!},file with{Notes=null!}};
        foreach(var damaged in states)
        {
            await Compare(ok with{Item=damaged});
            Lab.Require(strip.Tone!="Good"&&Both(p=>!p.Original&&p.State=="error")&&
                lastProblem?.Text.Contains("не совпал с запросом")==true,"mismatched verified row");
        }
        await Compare(ok);
        Lab.Require(Both(p=>p.Original)&&!busy&&plan.Count==0&&fake.readAttempts==reads&&
            fake.attempts.Count==0,"no implicit download, USB access or consent");
        sheet.Dismiss();await wait(90);
    }
}
#endif
