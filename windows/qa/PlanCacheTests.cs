#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Text.Json;
namespace CarrierSelector;

internal sealed partial class Demo
{
    internal CatalogData? testImport;
    internal List<Dictionary<string,string>> offeredChoices=[];
    DeviceResult DeclineLabPlan(object? args)
    {
        var choices=JsonSerializer.SerializeToElement(args,JsonFormat.Options).GetProperty("choices");
        offeredChoices.Add(choices.Deserialize<Dictionary<string,string>>()!);
        return new DeviceResult("cancelled","Отмена в тесте");
    }
}

internal sealed partial class ShellWindow
{
    async Task CheckStalePlan(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        resize(950,740);theme("light",false,false);Navigate(Section.Profiles);await wait(190);
        var source=connected!;
        var first=profiles.Model.Rows.Single(r=>r.Name=="MobiCom_mn"&&r.Version=="73.0");
        var second=profiles.Model.Rows.Single(r=>r.Name=="MTN_cy"&&r.Version=="73.0");
        var known=first.Data;
        ActionButton ByName(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        static void Send(ButtonBase button)=>button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,button));
        int checks=0;
        foreach(var mode in new[]{"replace","drop","extra","session","handle","sameKey","unavailable","unselect",
            "dismiss","other","hiddenRemove","removeAgain"})
        {
            if(sheet.Active){sheet.Dismiss();await wait(70);}
            connected=source;
            profiles.Sync(()=>profiles.Model.Apply([known]));
            plan.Clear();ChooseSim("kOne");Place(first);
            if(mode!="extra"){ChooseSim("kTwo");Place(second);}
            Lab.Require(plan.Count==(mode=="extra"?1:2)&&CanChange,"ready "+mode);
            ReviewPlan();await wait(65);
            var check=ByName("Проверить план");var remove=ByName("Убрать SIM 1 из плана");
            switch(mode)
            {
                case "replace":case "unselect":plan["kOne"]=second.Key;break;
                case "drop":plan.Remove("kTwo");break;
                case "extra":plan["kTwo"]=first.Key;break;
                case "session":connected=source with{Session="new-lab-session"};break;
                case "handle":connected=source with{Handle="another-lab-handle"};break;
                case "sameKey":profiles.Sync(()=>profiles.Model.Apply([known with{Original=!known.Original}]));break;
                case "unavailable":profiles.Sync(()=>profiles.Model.Apply([known.Rejected()]));break;
                case "dismiss":sheet.Dismiss();break;
                case "other":case "hiddenRemove":sheet.Explain("Другое окно","Проверка");break;
                case "removeAgain":
                    Send(remove);await wait(85);Lab.Require(!plan.ContainsKey("kOne")&&sheet.Active,"valid remove");
                    plan["kOne"]=second.Key;break;
            }
            var before=plan.ToArray();
            Send(mode is "unselect" or "hiddenRemove" or "removeAgain"?remove:check);
            await wait(145);
            Lab.Log($"Plan stage {mode} · requested {fake.offeredChoices.Count} · kept {plan.SequenceEqual(before)}");
            Lab.Require(fake.offeredChoices.Count==0&&plan.SequenceEqual(before)&&!busy,"stale plan blocked "+mode);
            if(mode is "other" or "hiddenRemove")
                Lab.Require(sheet.Active&&sheet.Title=="Другое окно","newer dialog intact");
            if(mode=="replace")await shot("declined",1);
            checks++;
        }
        if(sheet.Active)sheet.Dismiss();
        await wait(110);connected=source;
        plan.Clear();ChooseSim("kOne");Place(first);ChooseSim("kTwo");Place(second);
        var expected=plan.ToArray();
        ReviewPlan();await wait(130);
        var valid=ByName("Проверить план");Send(valid);Send(valid);
        for(int i=0;i<60&&busy;i++)await wait(45);
        Lab.Require(checks==12&&fake.offeredChoices.Count==1&&expected.Length==2&&
            fake.offeredChoices[0].SequenceEqual(expected)&&!busy,"12 stale cases rejected and one exact two-line request declined by fake");
    }

    async Task CheckPlanCache(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        resize(1240,798);theme("light",false,false);Navigate(Section.Profiles);
        await wait(150);
        var source=fake.Read<CatalogData>("disk");
        var m=profiles.Model;
        var target=source.Target!;
        var pair=new[]{"MobiCom_mn","MTN_cy"}.Select(n=>m.Rows.Single(r=>r.Name==n&&r.Version=="73.0")).ToArray();
        Lab.Require(pair.All(p=>p.Available&&p.Data.Eligible)&&CanChange&&target.Same(m.Target)&&target.Same(SelectedTarget),
            "two distinct available packages");
        var before=fake.readAttempts;
        int cases=0;
        foreach(bool shared in new[]{false,true})
        foreach(string change in new[]{"error","cloud","absent","import","unchanged"})
        {
            if(sheet.Active){sheet.Dismiss();await wait(90);}
            fake.overrideDisk=source;
            Lab.Require(await OpenCatalog(true),"baseline read");
            Lab.Require(cases==0||!plan.ContainsKey("kOne")||plan["kOne"]==pair[0].Key,"no new assignment after disk read");
            plan.Clear();MarkerUpdate();
            ChooseSim("kOne");Place(pair[0]);
            ChooseSim("kTwo");Place(pair[shared?0:1]);
            Lab.Require(plan.Count==2,"two line fixture "+change);
            var affected=pair[0].Key;
            var rows=source.Rows.Where(p=>change!="absent"||affected!=p.Key)
                .Select(p=>p.Key!=affected?p:change switch
                {
                    "error" or "import"=>p.Rejected(),
                    "cloud"=>p.Rejected() with{State="cloud"},
                    _=>p
                }).ToArray();
            var data=source with{Rows=rows,Summary=new(rows.Count(x=>x.Source=="apple"),rows.Count(x=>x.State=="saved"),
                rows.Count(x=>x.State=="cloud"),rows.Count(x=>x.State=="error"))};
            if(change=="import")
            {
                var name=pair[1].Name;
                fake.testImport=data with{Sigcheck=Demo.ConfirmedCheck(),
                    Rows=data.Rows.Select(p=>p.Key==pair[1].Key?p with{Original=true}:p).ToArray()};
                await ImportVerifiedArchive(new ArchiveCheck(1,6,1,"Check.zip",target,"ready",
                    [name+" "+pair[1].Version],new string('b',64)));
                Lab.Require(sheet.Active&&sheet.Title=="Профили готовы","unrelated archive import");
                sheet.Dismiss();await wait(110);
            }
            else
            {
                fake.overrideDisk=data;
                Lab.Require(await OpenCatalog(true),"disk inspection "+change);
            }
            int expected=change=="unchanged"?2:shared?0:1;
            Lab.Log($"plan cache change={change} shared={shared} left={plan.Count} expect={expected} row={pair[0].State}");
            if(cases==0){ReviewPlan();await shot("partial",1);sheet.Dismiss();await wait(100);}
            Lab.Require(plan.Count==expected&&plan.Keys.All(k=>m.Row(plan[k])!.Available)&&
                (expected==0||plan.GetValueOrDefault("kTwo")==pair[shared?0:1].Key)&&
                (change=="unchanged")==(pair[0].Available&&plan.ContainsKey("kOne")),
                "remove only unavailable plan entries "+change);
            Lab.Require(AutomationProperties.GetName(planButton)=="План установки · "+expected,
                "plan badge matches surviving entries");
            if(shared&&change=="error")
            {
                theme("dark",false,false);resize(501,613);ReviewPlan();await wait(125);
                Lab.Require(!BookVisual<Button>(sheet).Any(b=>AutomationProperties.GetName(b)=="Проверить план"),
                    "no action on an invalidated shared choice");
                await shot("cleared",1);sheet.Dismiss();await wait(105);
            }
            if(change!="unchanged")
            {
                fake.overrideDisk=source;
                Lab.Require(await OpenCatalog(true)&&plan.Count==expected&&!plan.ContainsKey("kOne")&&pair[0].Available,
                    "a new file never restores consent");
            }
            cases++;
        }
        Lab.Require(cases==10&&fake.readAttempts==before&&fake.attempts.Count==0&&!busy,"10 complete cache transitions, no USB or retries");
    }
}
#endif
