#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task AirSecond(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                         Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        resize(1240,880);Navigate(Section.Wizard);
        var old=connected!;
        // The device and SIM identities are synthetic. Only the edition and
        // firmware keys follow the reported case, no user Data or USB.
        var sim=old.Lines["kTwo"] with{Kind="eSIM",Usable=true,Identified=true,
            Profile="CTM_mo",Version="74.5.1",Original="MegaFon_ru 74.5",Native="MegaFon_ru 74.5"};
        var other=old.Lines["kOne"] with{Usable=true,Identified=true,Profile="Tele2_ru",Version="74.5"};
        var blocked=other with{Usable=false,Identified=false,Profile="",Version="",Status="Недоступна"};
        // Six-row fixture with the editions checked on this exact board.
        string[] names=["MTN_cy","MobiCom_mn","CTM_mo","MegaFon_ru","Tele2_ru","Vodafone_hu"];
        var rows=names.Select((name,i)=>new PackageData{
            Key=(i+1).ToString("x32"),Name=name,Version=name.EndsWith("_ru")?"74.5":"74.5.1",
            State="saved",Eligible=true,Original=true,Recommended=i==0?["kTwo"]:[],
        }).ToArray();
        var second=old with{Target=new("iPhone18,4","D23AP","27.4","24D5036l"),Lines=new(){{"kTwo",sim}},
            Rows=rows,DownloadOnly=[],Summary=new(rows.Length,rows.Length,0,0),
            Handle=new string('d',36),Context=new string('e',36),Session=new string('a',36)};
        async Task Read(CatalogData view)
        {
            fake.overridePhone=view;
            await ReadPhone(false);await wait(125);
            Lab.Require(connected!=null&&connected.Target==view.Target&&CanChange&&connected.Lines.Count==view.Lines.Count,"fresh Air state");
        }
        bool Selected(string key)=>System.Windows.Automation.AutomationProperties.GetName(simButtons[key]).EndsWith("Выбрана");
        await Read(second);
        Lab.Require(slot=="kTwo"&&Selected("kTwo")&&!Selected("kOne")&&!simButtons["kOne"].IsEnabled&&
            setupActions.ContainsKey("Wifi")&&!setupActions.ContainsKey("kOne"),"one eSIM keeps slot two");
        click(setupActions["Wifi"]);await wait(135);
        Lab.Require(setupIdentity is {Slot:"kTwo",Line.Profile:"CTM_mo"}&&
            BookVisual<System.Windows.Controls.TextBlock>(setupPage).Any(t=>t.Text.Contains("CTM_mo 74.5.1")),"SIM 2 profile and correct wizard");
        await shot("air-setup",1);click(setupActions["keep"]);Navigate(Section.Recovery);await wait(110);
        Lab.Require(chosenLines.Keys.SequenceEqual(["kTwo"])&&chosenLines["kTwo"].IsChecked!=true&&
            !repairs["restore"].IsEnabled&&!repairs["reset"].IsEnabled,"return starts without a pre-selected line");
        chosenLines["kTwo"].IsChecked=true;await wait(100);
        Lab.Require(repairHints["reset"].Text.Contains("SIM 2")&&!repairHints["reset"].Text.Contains("SIM 1")&&
            repairs["reset"].IsEnabled,"only chosen eSIM in the reset description");
        await shot("air-return",1);
        var both=second with{Lines=new(){{"kOne",other},{"kTwo",sim}},Handle=new string('c',36)};
        await Read(both);
        Lab.Require(slot=="kTwo"&&!repairs["reset"].IsEnabled,"second line survives refresh, permission does not");
        Navigate(Section.Wizard);await wait(100);
        ChooseSim("kOne");var stale=setupActions["Wifi"];var staleSelection=setupActions["kOne"];
        var package=profiles.Model.Rows.First(x=>PlanPermitted(x));Place(package);
        Lab.Require(plan.Count==1&&plan.ContainsKey("kOne"),"temporary plan for first line");
        var partial=second with{Lines=new(){{"kOne",blocked},{"kTwo",sim}},Handle=new string('b',36)};
        await Read(partial);
        Lab.Log($"After SIM 1 unavailable · slot {slot}, selected two {Selected("kTwo")}, wizard {setupActions.ContainsKey("Wifi")}, plans {plan.Count}");
        Lab.Require(slot=="kTwo"&&Selected("kTwo")&&!Selected("kOne")&&setupActions.ContainsKey("Wifi")&&
            plan.Count==0&&chosenLines.Keys.SequenceEqual(["kTwo"]),"available eSIM on same phone without retaining plan");
        click(stale);click(staleSelection);
        Lab.Require(setupStep==0&&slot=="kTwo"&&!sheet.Active&&plan.Count==0,"old actions cannot move to another SIM");
        theme("dark",true,false);resize(579,687);await wait(150);
        Navigate(Section.Profiles);await wait(155);await shot("air-partial",1);
        await Read(both);
        ChooseSim("kOne");Place(profiles.Model.Rows.First(x=>PlanPermitted(x)));
        await Read(second with{Handle=both.Handle});
        Lab.Require(slot=="kTwo"&&!plan.Any()&&Selected("kTwo"),"disappeared SIM is not selected even with a repeated handle");
        await Read(both);Place(profiles.Model.Rows.First(x=>PlanPermitted(x)));
        await Read(both with{Lines=new(){{"kTwo",sim},{"kOne",blocked}}});
        Lab.Require(slot=="kTwo"&&plan.Count==0,"change on the other SIM invalidates carry-over");
        var swapped=both with{Lines=new(){{"kTwo",sim},{"kOne",other}},Context=new string('f',36)};
        await Read(swapped);
        Lab.Require(slot=="kOne"&&Selected("kOne")&&!Selected("kTwo"),"new context follows slot order not key insertion order");
        Lab.Require(fake.answer==""&&fake.setupDownloads==0&&plan.Count==0&&!sheet.Active,"no device commands or transfers");
    }

    async Task WizardDeviceChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Require(bool ok,string text)=>Lab.Require(ok,"goals: "+text);
        bool Visible(DependencyObject host,string name)=>BookVisual<TextBlock>(host).Any(row=>row.Text.Contains(name));
        void Do(string id)=>click(setupActions[id]);
        var old=connected!;
        GuideSet Data(string product,string build)=>Handbook.Examples.Snapshots.Single(x=>x.Target.Product==product&&x.Target.Build==build);
        CatalogData Make(GuideSet guide,string active="MTS_ru",string? version=null)
        {
            var line=new SimLine{Operator="МТС",Mcc="250",Mnc="01",Profile=active,Version=version??guide.Find(active)!.Version,Kind="eSIM",Status="готова",Usable=true};
            return old with{Target=guide.Target,Lines=new(){{"kOne",line}},Rows=guide.Files.Select((f,i)=>new PackageData{
                Key=i.ToString("x32"),Name=f.Name,Version=f.Version,State="saved",Source="apple",Eligible=true,Original=true,
                Features=Handbook.Examples.Fields.Zip(f.Values).ToDictionary(x=>x.First,x=>x.Second)
            }).ToArray(),Summary=new(guide.Files.Length,guide.Files.Length,0,0)};
        }
        void Present(CatalogData view)
        {
            fake.setupView=view;connected=view;
            plan.Clear();slot="kOne";AcceptProfiles(view);
            PaintConnection();UpdateAccess();ReportPhone(view);
        }
        Navigate(Section.Wizard);
        int reads=fake.reads,count=0;
        foreach(var product in BuiltInReleases.All.Keys)
        {
            var target=new Firmware(product,"","27.3","24C69");
            bool lte=NetworkGuide.For(product)==RadioClass.LteOnly;
            foreach(var goal in Enum.GetValues<SetupGoal>())
            {
                bool allows=GuidedSetup.Allows(target,goal);
                var fields=GuidedSetup.Fields(target,goal);
                if(allows!=(fields.Length>0)||fields.Length!=fields.Distinct().Count()||
                    target.Tablet&&fields.Any(x=>x.Contains("VoWiFi")||x.Contains("звонков"))||
                    lte&&fields.Any(x=>x.Contains("5G"))||
                    !fields.All(Handbook.Examples.Fields.Contains))
                    throw new InvalidOperationException(product+" "+goal);
                count++;
            }
        }
        Require(count==325,"all 65 models, 5 goals and exact field names");
        var pad=Make(Data("iPad13,2","24D5036h"));
        theme("light",true,false);resize(1160,780);
        Present(pad);await wait(180);
        Require(!setupActions.ContainsKey("FiveG")&&!setupActions.ContainsKey("Wifi")&&
            !setupActions.ContainsKey("Both")&&setupActions.ContainsKey("Data")&&setupActions.ContainsKey("Tether")&&Visible(setupPage,"до LTE"),
            "Air 4 explains LTE and offers only data or tethering");
        var tablet=SetupSession.Capture(connected,slot)!;
        foreach(var blocked in new[]{SetupGoal.Both,SetupGoal.FiveG,SetupGoal.Wifi})
        {
            StartSetup(blocked);
            Require(setupStep==0&&GuidedSetup.Options(tablet,blocked,profiles.Model.Rows).Count==0,"can't select "+blocked+" on LTE-only iPad");
        }
        await shot("air-lte",1);
        var pro=Make(Data("iPad17,2","24C69"));
        Present(pro);await wait(180);
        Require(setupActions.ContainsKey("FiveG")&&!setupActions.ContainsKey("Both")&&
                setupActions.ContainsKey("Tether")&&!Visible(setupPage,"до LTE"),"iPad Pro has 5G without calling goals");
        Do("FiveG");await wait(80);Do("network");await wait(95);
        Require(Visible(sheet,"Модем · есть поддержка 5G")&&Visible(sheet,"Сотовых данных")&&!Visible(sheet,"Голос и данные"),
            "Cellular tablet uses data instructions");
        sheet.Dismiss();await wait(100);
        var phone=Make(Data("iPhone14,5","24C5049f"));
        Present(phone);await wait(180);
        StartSetup(SetupGoal.Data);
        Require(setupStep==0,"tablet-specific data action ignored on iPhone");
        Do("FiveG");await wait(160);
        Require(setupStep==1&&Visible(setupPage,"Отдельно добавить 5G нельзя")&&Visible(setupPage,"Vodafone_ro"),
            "iPhone 13 scope before selection");
        await shot("voice-or-5g",1);
        Do("network");await wait(110);
        Require(Visible(sheet,"iOS 27.3 beta 2 (24C5049f)")&&Visible(sheet,"A2635")&&
            Visible(sheet,"n79")&&Visible(sheet,"MTS_ru 74.0")&&Visible(sheet,"не найдено"),"exact current MTS profile from setup");
        await shot("mts-13",1);
        sheet.Dismiss();await wait(100);
        var key=profiles.Model.Rows.Single(x=>x.Name=="Vodafone_ro").Key;
        bool Priority(string id)=>setupActions[id].Style==Ui.Style("Primary");
        Lab.Log($"iPhone 13 · 5G only · keep {Priority("keep")}, change {Priority(key)}, loss visible {Visible(setupPage,"В текущем профиле они разрешены")}");
        Require(Visible(setupPage,"В текущем профиле они разрешены")&&Priority("keep")&&!Priority(key)&&
            setupActions[key].IsEnabled,"warn about losing roaming permission before a 5G-only choice");
        setupActions[key].BringIntoView();await wait(140);await shot("roaming-decision",1);
        Do(key);await wait(100);
        Require(setupStep==2&&Visible(setupPage,"Приоритет звонков")&&Visible(setupPage,"VoWiFi в роуминге")&&
            Visible(setupPage,"роуминге отключены")&&Visible(setupPage,"Что учесть")&&
            setupActions["continue"].IsEnabled&&plan.Count==0,"5G preview calls out roaming impact before any plan");
        Require(Priority("keep")&&!Priority("continue"),"consistent default through 5G-only review");
        resize(1240,928);await wait(150);
        await shot("5g-review",1);
        theme("dark",true,false);resize(515,630);await wait(200);
        setupActions["continue"].BringIntoView();await wait(120);
        var rect=AtStage(setupActions["continue"]);
        Require(rect.X>=0&&rect.Right<stage.ActualWidth&&rect.Y>0&&rect.Bottom<stage.ActualHeight&&rect.Width>60,"reachable on small screens");
        await shot("small-review",1);
        var ctx=setupIdentity!;
        var actual=Data("iPhone14,5","24C5049f").Find("Vodafone_ro")!;
        var altered=actual with{Values=[..actual.Values]};
        altered.Values[Array.IndexOf(Handbook.Examples.Fields,"VoWiFi в роуминге")]="Включено";
        var notices=GuidedSetup.Notices(ctx,null,altered,"example");
        Require(notices.All(n=>!n.Text.Contains("отключены"))&&
            GuidedSetup.Notices(ctx,null,actual,"example").Count(x=>x.Key=="roaming-off")==1,
            "actual variant overrides old example and warns without a baseline");
        Require(BookVisual<ReviewPanel>(setupPage).Count()==1&&
                BookVisual<TextBlock>(setupPage).Count(t=>t.Text.Contains("роуминге отключены"))==1,"one warning panel");
        var staleKeep=setupActions["keep"];
        plan["kOne"]=key;
        click(staleKeep);
        Require(plan.GetValueOrDefault("kOne")==key&&setupStep==2,"stale discard cannot remove a new plan");
        ShowSetup();await wait(100);
        Do("keep");await wait(130);
        Require(setupStep==0&&plan.Count==0&&!sheet.Active,"decline and keep current selection");
        Present(Make(Data("iPhone14,5","24C5049f"),version:"72.0"));
        Do("Both");Do("network");await wait(130);
        Require(!Visible(sheet,"MTS_ru 74.0")&&Visible(sheet,"не прочитаны"),"never substitute a different installed version");
        sheet.Dismiss();await wait(130);
        Require(!Visible(setupPage,"В текущем профиле они разрешены"),"no invented loss if the old edition is unavailable");
        var candidate=phone.Rows.Single(x=>x.Name=="Vodafone_ro");
        foreach(var value in new[]{"Включено","Нет данных","Выключено"})
        {
            var change=candidate with{Features=new Dictionary<string,string>(candidate.Features){["VoWiFi в роуминге"]=value}};
            var sample=phone with{Rows=phone.Rows.Select(x=>x.Name=="Vodafone_ro"?change:x).ToArray()};
            ResetSetup();Present(sample);await wait(130);
            Do("Both");await wait(130);
            Require(Visible(setupPage,"В текущем профиле они разрешены")==(value=="Выключено"),"use the actual selected edition "+value);
            if(value=="Выключено")Require(Priority("keep")&&!Priority(key)&&
                BookVisual<TextBlock>(setupPage).Count(t=>t.Text.Contains("в роуминге отключены")||
                    t.Text.Contains("выключены звонки по Wi-Fi в роуминге"))==1,"both goals keep one warning");
        }
        Require(fake.reads==reads&&fake.setupDownloads==0&&plan.Count==0&&fake.answer=="","no device or transfer side effects");
    }
}
#endif
