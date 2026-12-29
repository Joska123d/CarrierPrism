#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task RegionPanel(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var old=plan.ToArray();
        Navigate(Section.Wizard);theme("light",true,false);resize(1220,888);await wait(140);
        void Do(string key)=>click(setupActions[key]);
        bool Has(string part)=>BookVisual<TextBlock>(setupPage).Any(s=>s.Text.Contains(part));
        ActionButton ByName(string label)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==label);
        ComboBox Pick()=>BookVisual<ComboBox>(sheet).Single();
        CheckBox Mnp()=>BookVisual<CheckBox>(sheet).Single();
        Do("Wifi");Do("area");await wait(120);
        var first=setupIdentity!;
        Lab.Require(Pick().SelectedIndex==0&&Mnp().IsChecked==false,"no inferred location");
        Pick().SelectedIndex=1;Mnp().IsChecked=true;await wait(110);
        await shot("t2-port",1);
        var orphan=ByName("Применить");
        click(ByName("Отмена"));await wait(110);
        Lab.Require(!sheet.Active&&Conditions(first)==default,"cancel keeps baseline");
        Do("area");await wait(100);
        orphan.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Lab.Require(sheet.Active&&Pick().SelectedIndex==0&&Conditions(first)==default,"stale submit ignored");
        Pick().SelectedIndex=1;Mnp().IsChecked=true;
        click(ByName("Применить"));await wait(120);
        Lab.Require(Conditions(first)==new LineConditions(UseArea.Moscow,true)&&Has("временный номер")&&Has("в Москве"),
            "Moscow and transfer saved in one session only");
        await shot("t2-applied",1);
        SetupLine("kTwo");Do("Wifi");await wait(115);
        var other=setupIdentity!;
        Lab.Require(other!=first&&Conditions(other)==default&&!Has("временный номер"),"second line independent");
        theme("dark",true,false);resize(460,620);await wait(175);
        Do("area");await wait(120);Pick().SelectedIndex=3;Mnp().IsChecked=true;await wait(100);
        await shot("away",1);
        click(ByName("Применить"));await wait(150);
        Lab.Require(Conditions(other).Away(Handbook.Manual.ById("mega"))&&Has("за пределами страны")&&!Has("30 минут"),
            "away and no t2 durations");
        SetupLine(first.Slot);Do("Wifi");Do("area");await wait(120);
        Lab.Require(Pick().SelectedIndex==1&&Mnp().IsChecked==true,"back to t2");
        click(ByName("Сбросить"));click(ByName("Применить"));await wait(120);
        Lab.Require(Conditions(first)==default&&Conditions(other).Porting,"reset affects only one line");
        Do("area");await wait(90);Pick().SelectedIndex=4;
        connected=connected! with{Session=first.Session+"2"};
        click(ByName("Применить"));ShowSetup();await wait(105);
        Lab.Require(!sheet.Active&&setupConditions.Count==0&&setupStep==0,"session replacement cancels dialog and clears all choices");
        Lab.Require(reads==fake.readAttempts&&old.SequenceEqual(plan),"no device access or plan change");
    }

    async Task RegionRanking(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var old=plan.ToArray();
        Navigate(Section.Wizard);theme("light",true,false);resize(1220,888);await wait(140);
        var target=connected!.Target!;
        var rows=profiles.Model.Rows;
        PackageData Make(string name,string roaming)
        {
            var file=rows.First(x=>x.Name==name&&!x.Bundled).Data;
            var f=new Dictionary<string,string>(file.Features) {["VoWiFi в роуминге"]=roaming,
                ["VoWiFi без проверки услуги"]="Включено",["Приоритет звонков"]="Wi-Fi"};
            return file with{Features=f,State="saved",Eligible=true};
        }
        var off=Make("MTN_cy","Выключено");
        var on=Make("MobiCom_mn","Включено");
        var unknown=Make("Vodafone_hu","Нет данных");
        connected=connected! with{Rows=[off,on,unknown]};
        slot="kOne";ResetSetup();AcceptProfiles(connected);PaintConnection();UpdateAccess();ShowSetup();StartSetup(SetupGoal.Wifi);
        var ctx=setupIdentity!;
        void Set(UseArea area,bool port)
        {
            setupConditions[slot]=(ctx,new LineConditions(area,port));ShowSetup();UpdateLayout();
        }
        bool Primary(string id)=>setupActions[id].Style==Ui.Style("Primary");
        double Y(string id)=>setupActions[id].TranslatePoint(new Point(),setupPage).Y;
        bool See(string text)=>BookVisual<TextBlock>(setupPage).Any(s=>s.Text.Contains(text));
        Set(UseArea.Moscow,true);await wait(150);
        await shot("pending",1);
        Lab.Require(Primary("keep")&&new[]{off,on,unknown}.All(r=>!Primary(r.Key)&&setupActions[r.Key].IsEnabled),
            "pending transfer prioritises keeping current, comparison still possible");
        click(setupActions[on.Key]);await wait(100);
        Lab.Require(setupStep==2&&Primary("keep")&&!Primary("continue")&&setupActions["continue"].IsEnabled,
            "comparison keeps advice, without blocking explicit plan");
        click(setupActions["back"]);Set(UseArea.Belarus,false);await wait(115);
        Lab.Require(Primary(on.Key)&&Y(on.Key)<Y(unknown.Key)&&Y(unknown.Key)<Y(off.Key)&&See("Для поездки")&&
            Wishes(ctx)==LineWish.None,"roaming first, unknown second, blocked last, no automatic wish");
        await shot("trip-sorted",1);
        click(setupActions[off.Key]);await wait(115);
        Lab.Require(Primary("keep")&&!Primary("continue"),"blocked travel option does not highlight continue");
        click(setupActions["back"]);Set(UseArea.Moscow,false);await wait(70);
        Lab.Require(Primary(off.Key)&&Y(off.Key)<Y(on.Key)&&!See("Для поездки")&&
            target.Same(connected!.Target)&&old.SequenceEqual(plan)&&reads==fake.readAttempts,"return home restores natural order");
    }

    async Task RegionPlan(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        Navigate(Section.Wizard);theme("light",true,false);resize(1220,964);await wait(145);
        var first=SetupSession.Capture(connected,"kOne")!;
        var second=SetupSession.Capture(connected,"kTwo")!;
        var mobile=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn"&&!s.Bundled);
        var mtn=profiles.Model.Rows.First(s=>s.Name=="MTN_cy"&&!s.Bundled);
        setupConditions[first.Slot]=(first,new(UseArea.Moscow,true));
        setupConditions[second.Slot]=(second,new(UseArea.Belarus,false));
        Place(mobile);SetupLine(second.Slot);Place(mtn);ReviewPlan();await wait(195);
        int Count(string part)=>BookVisual<TextBlock>(sheet).Count(t=>t.Text.Contains(part));
        Lab.Require(plan.Count==2&&sheet.Active&&Wishes(first)==LineWish.None&&Wishes(second)==LineWish.None,"ordinary plan without preferences");
        await shot("two",1);
        Lab.Require(Count("SIM 1 · Москва")==1&&Count("переноса номера")==1&&Count("SIM 2 · Беларусь")==1&&
            Count("SIM 2 · Москва")==0&&Count("SIM 1 · Беларусь")==0&&Count("30 минут")==0,
            "only one pending transfer, separate destination for SIM 2");
        click(BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Убрать SIM 1 из плана"));await wait(190);
        Lab.Require(plan.Count==1&&sheet.Active&&Count("SIM 1 · Москва")==0&&Count("переноса номера")==0&&Count("SIM 2 · Беларусь")==1,
            "unplanned line no longer gets conditions");
        theme("dark",true,false);resize(478,604);await wait(130);await shot("narrow",1);
        sheet.Dismiss();setupConditions[second.Slot]=(second with{Slot=first.Slot},new(UseArea.Moscow,true));
        ReviewPlan();await wait(135);
        Lab.Require(Count("переноса номера")==0&&Count("SIM 2 · Беларусь")==0&&Count("SIM 2 · Москва")==0&&
            Conditions(first).Porting&&plan.Count==1&&reads==fake.readAttempts,"foreign context refused, no additional USB reads");
    }

    async Task FreshWizard(Demo fake,Func<int,Task> wait,Action<ButtonBase> click)
    {
        Navigate(Section.Wizard);await wait(128);
        Lab.Require(SamePhoneView(fake.PhoneRead()),"refresh can reuse unmodified page");
        await ReadPhone(false);await wait(130);
        click(setupActions["Both"]);await wait(120);
        Lab.Require(setupGoal==SetupGoal.Both,"goal accepted after an equivalent manual read");
        await ReadPhone(true);await wait(125);
        var link=setupActions["network"];
        click(link);await wait(128);
        Lab.Require(sheet.Active,"network help survives an equivalent background read");
        sheet.Dismiss();await wait(165);
        var ctx=setupIdentity!;
        var old=setupActions["back"];
        var replacement=fake.PhoneRead();
        Lab.Require(!ReferenceEquals(connected,replacement)&&SamePhoneView(replacement),"distinct materialisation of same view");
        connected=replacement;
        click(old);await wait(90);
        Lab.Require(setupStep==0&&ctx==SetupSession.Capture(connected,slot),"equivalent refresh keeps back action working");
        var pick=setupActions["Tether"];
        connected=replacement with{Target=replacement.Target! with{Build="99A998"}};
        click(pick);
        Lab.Require(setupStep==0,"another firmware with the same handle is rejected");
        connected=replacement with{Rows=replacement.Rows.Select((r,i)=>i==0?r with{Eligible=!r.Eligible}:r).ToArray()};
        click(pick);
        Lab.Require(setupStep==0,"new eligibility before redraw is rejected");
        connected=replacement with{Lines=replacement.Lines.ToDictionary(x=>x.Key,x=>x.Key==slot?x.Value with{Profile="Other"}:x.Value)};
        click(pick);
        Lab.Require(setupStep==0&&plan.Count==0,"different active SIM before redraw remains blocked");
    }

    async Task WizardOwnership(Demo fake,Func<int,Task> wait,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        void Late(ButtonBase b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        Navigate(Section.Wizard);await wait(140);
        var goal=setupActions["Tether"];var other=setupActions["kTwo"];
        click(setupActions["Both"]);await wait(80);
        var network=setupActions["network"];
        click(setupActions["back"]);click(setupActions["Wifi"]);await wait(80);
        Late(network);
        Lab.Require(!sheet.Active&&setupGoal==SetupGoal.Wifi,"old 5G link cannot reopen on voice page");
        Late(other);Late(goal);
        Lab.Require(setupGoal==SetupGoal.Wifi&&slot=="kOne","old line and goal ignored");
        click(setupActions["back"]);click(setupActions["Tether"]);await wait(115);
        var access=setupActions["apn"];ShowSetup();await wait(110);
        Late(access);
        Lab.Require(current==Section.Wizard&&!sheet.Active,"old APN link after redraw ignored");
        click(setupActions["back"]);click(setupActions["Both"]);await wait(110);
        var active=setupActions["network"];click(active);await wait(95);
        Lab.Require(sheet.Active,"live link still opens");
        var back=setupActions["back"];Late(back);
        Lab.Require(sheet.Active&&setupGoal==SetupGoal.Both,"navigation underneath modal blocked");
        sheet.Dismiss();await wait(145);click(setupActions["back"]);
        var line=setupActions["kTwo"];
        connected=connected! with{Session=connected.Session+"*"};
        Late(line);Late(setupActions["Tether"]);await wait(100);
        Lab.Require(slot=="kOne"&&setupStep==0&&plan.Count==0&&reads==fake.readAttempts,"device renewal invalidates current cards before redraw");
    }

    static void CheckRegions()
    {
        int cases=0,away=0,transfer=0;
        var index=Handbook.Manual;
        foreach(var op in index.Entries.Cast<GuideOperator?>().Append(null))
        foreach(var area in Enum.GetValues<UseArea>())
        foreach(bool mnp in new[]{false,true})
        foreach(bool tablet in new[]{false,true})
        foreach(var goal in Enum.GetValues<SetupGoal>())
        {
            var ctx=new LineConditions(area,mnp).ForDevice(tablet);
            var msg=ctx.Location(op,tablet,goal);
            var caution=ctx.Transfer(op);
            var links=ctx.Sources(op,tablet);
            cases++;
            if((msg=="")!=(area==UseArea.Unspecified)||(caution!="")!=(mnp&&!tablet))throw new Exception("inferred context");
            bool crossed=op?.Id switch
            {
                "other" or null=>false,
                "mtsby" or "life" or "a1"=>area is not (UseArea.Belarus or UseArea.Unspecified),
                _=>area is UseArea.Belarus or UseArea.Abroad
            };
            if(ctx.Away(op)!=crossed||links.Contains("roamingApple")!=crossed)throw new Exception("travel rule");
            if(crossed)away++;
            if((msg+caution).Contains("30 минут")!=(mnp&&!tablet&&op?.Id=="t2")||
               (msg+caution).Contains("6 часов")!=(mnp&&!tablet&&op?.Id=="t2"))throw new Exception("foreign duration");
            if(tablet&&(msg.Contains("звонк")||msg.Contains("SMS")||links.Contains("dualApple")))throw new Exception("tablet scope");
            if(links.Distinct().Count()!=links.Length||links.Any(x=>index.Sources.GetValueOrDefault(x)?.Allowed!=true)||
               (op?.Id!="t2"&&links.Any(x=>x.StartsWith("t2")))||(op?.Id!="mts"&&links.Contains("mtsWifi")))throw new Exception("wrong references");
            if(caution!="")transfer++;
        }
        Lab.Log($"REGION {cases} away {away} porting {transfer}");
        Lab.Require(cases==1500&&away==580&&transfer==375,"full country and device matrix");
        Lab.Require(new LineConditions((UseArea)100,true).ForDevice(true)==default,"invalid input defaults to no situation");
        Lab.Require(Enum.GetValues<UseArea>().Select(LineConditions.Label).Distinct().Count()==5,"distinct labels");
    }
}
#endif
