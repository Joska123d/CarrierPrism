#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task WizardExcluded(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts,transfers=fake.setupDownloads;
        var old=connected!;
        Navigate(Section.Wizard);
        var sample=old.Rows.First(x=>x.Name=="MTN_cy"&&x.Source=="apple");
        var sim=old.Lines["kOne"];
        var example=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24B156");
        var data=example.Find("MTN_cy")!;
        var fields=Handbook.Examples.Fields.Zip(data.Values).ToDictionary(z=>z.First,z=>z.Second);
        int cases=0,broken=0;
        string Texts()=>string.Join(" ",BookVisual<TextBlock>(setupPage).Where(t=>t.IsVisible).Select(t=>t.Text));
        foreach(bool beeline in new[]{true,false})
        foreach(var goal in new[]{SetupGoal.Wifi,SetupGoal.FiveG,SetupGoal.Both})
        {
            bool calls=goal==SetupGoal.Wifi;
            bool skip=!calls||beeline;
            resize(beeline?510:1120,760);theme(beeline?"dark":"light",false,false);
            var candidate=sample with{Features=new(fields){["Выбор 5G в меню"]="Включено"},State="saved",Eligible=true};
            var line=sim with{Operator=beeline?"билайн":"t2",Mcc="250",Mnc=beeline?"99":"20",
                Profile=beeline?"VimpelCom_ru":"Tele2_ru",Version="73.0"};
            var view=old with{Target=example.Target,Lines=new(){{"kOne",line}},Rows=[candidate]};
            connected=view;slot="kOne";setupWishes.Clear();ResetSetup();AcceptProfiles(view);PaintConnection();UpdateAccess();ShowSetup();
            StartSetup(goal);await wait(96);click(setupActions[candidate.Key]);await wait(121);
            Lab.Require(setupStep==2&&setupActions.ContainsKey("continue"),"can initially review "+goal);
            var later=candidate with{BeelineIncomingRisk=calls,
                Features=new(candidate.Features){["Выбор 5G в меню"]=calls?"Включено":"Выключено"}};
            profiles.Model.Apply([later]);MarkerUpdate();ShowSetup();await wait(118);
            var text=Texts();
            bool ok=skip?setupStep==1&&!setupActions.ContainsKey(candidate.Key)&&
                text.Contains("Мастер исключил "+candidate.Name+" "+candidate.Version)&&
                text.Contains(calls?"пропадали входящие":"выбор 5G")&&
                !text.Contains("Файл или состояние линии изменились"):
                setupStep==2&&!text.Contains("Мастер исключил")&&!text.Contains("пропадали входящие");
            if(skip&&goal!=SetupGoal.Both)await shot(calls?"voice":beeline?"beeline-wide-text":"menu",1);
            profiles.Model.Apply([candidate]);MarkerUpdate();ShowSetup();await wait(95);
            ok&=!Texts().Contains("Мастер исключил")&&(!skip||setupActions.ContainsKey(candidate.Key));
            if(!ok){broken++;Lab.Log("unexplained "+line.Operator+" "+goal);}
            cases++;
        }
        Lab.Log("excluded "+cases+" errors "+broken);
        Lab.Require(cases==6&&broken==0,"reason and return for each file and line");
        Lab.Require(plan.Count==0&&fake.readAttempts==reads&&fake.setupDownloads==transfers,"no operations");
    }

    static GuideFile WishDatum(string home,string away,string sms,bool? air,string share)
    {
        Dictionary<string,string> props=new(){
            ["Приоритет звонков"]=home,["VoWiFi в роуминге"]=away,["SMS через IMS в Wi-Fi"]=sms,
            ["Режим модема"]=share+" · редактируется"};
        return new("Demo","1",false,null,Handbook.Examples.Fields.Select(k=>props.GetValueOrDefault(k,"Нет данных")).ToArray()){AirplaneCalls=air};
    }
    async Task WishDecision(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var old=connected!;
        Navigate(Section.Wizard);theme("light",true,false);resize(1220,930);await wait(140);
        var row=profiles.Model.Rows.First(x=>x.Name=="MTN_cy"&&!x.Bundled).Data;
        var sim=old.Lines["kOne"];
        int cases=0,unexpected=0;
        bool Primary(string id)=>setupActions[id].Style==Ui.Style("Primary");
        void Do(string id)=>click(setupActions[id]);
        var example=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24B156");
        var original=example.Find("Tele2_ru")!;
        var baseline=row with{Key="1".PadLeft(32,'c'),Name=original.Name,Version=original.Version,State="saved",Eligible=true,
            Features=Handbook.Examples.Fields.Zip(original.Values).ToDictionary(z=>z.First,z=>z.Second)};
        var sample=example.Find("MTN_cy")!;
        var fields=Handbook.Examples.Fields.Zip(sample.Values).ToDictionary(z=>z.First,z=>z.Second);
        foreach(var (goal,wish,prop,val,accept) in new[]{
            ("Wifi","Home","Приоритет звонков","Сотовая сеть",false),
            ("Wifi","Home","Приоритет звонков","IMS",false),
            ("Wifi","Home","Приоритет звонков","Wi-Fi",true),
            ("Wifi","Roaming","VoWiFi в роуминге","Выключено",false),
            ("Wifi","Roaming","VoWiFi в роуминге","Нет данных",false),
            ("Wifi","Roaming","VoWiFi в роуминге","Включено",true),
            ("Wifi","Sms","SMS через IMS в Wi-Fi","Выключено",false),
            ("Wifi","Sms","SMS через IMS в Wi-Fi","Включено",true),
            ("Wifi","Sms","VoWiFi без проверки услуги","Выключено",false),
            ("Tether","Tether","Режим модема","demo.invalid · редактируется",false),
            ("Tether","Tether","Режим модема",original.Field("Режим модема"),true)})
        {
            var actual=new Dictionary<string,string>(fields){["VoWiFi без проверки услуги"]="Включено",["SMS через IMS в Wi-Fi"]="Включено",[prop]=val};
            var candidate=row with{Features=actual,State="saved",Eligible=true};
            var view=old with{Target=example.Target,Lines=new(){{"kOne",sim with{Operator="t2",Mcc="250",Mnc="20",Profile=original.Name,Version=original.Version}}},
                Rows=[baseline,candidate]};
            connected=view;slot="kOne";setupWishes.Clear();ResetSetup();AcceptProfiles(view);PaintConnection();UpdateAccess();ShowSetup();
            Do(goal);Do("wish"+wish);
            bool list=Primary(row.Key);
            Do(row.Key);await wait(100);
            bool proceed=Primary("continue"),keep=Primary("keep");
            bool matches=list==accept&&proceed==accept&&keep!=accept&&setupActions["continue"].IsEnabled&&plan.Count==0;
            Lab.Log($"Wish {goal} · {wish} · {val} · expected {accept}, option {list}, plan {proceed}, keep {keep}");
            if(!matches)unexpected++;
            if(++cases is 1 or 3)
            {
                setupActions["keep"].BringIntoView();await wait(125);
                await shot("priority-"+cases,1);
            }
        }
        Lab.Log($"Choice-to-review checks {cases}, unexpected {unexpected}");
        Lab.Require(cases==11&&unexpected==0,"no endorsement of conflicts, unknowns or unverified service");
        Lab.Require(plan.Count==0&&fake.readAttempts==reads&&fake.setupDownloads==0,"no devices or downloads");
    }

    async Task CatalogWishes(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var saved=plan.ToArray();
        Navigate(Section.Wizard);theme("light",true,false);resize(1490,958);await wait(150);
        click(setupActions["Wifi"]);click(setupActions["wishHome"]);click(setupActions["wishSms"]);await wait(120);
        var ctx=setupIdentity!;
        var candidate=profiles.Model.Rows.First(x=>x.Name=="MTN_cy"&&!x.Bundled);
        Navigate(Section.Profiles);profiles.Select(candidate);await wait(270);RenderDetail();
        bool Panel(string part)=>BookVisual<TextBlock>(inspectorBody).Any(t=>t.Text.Contains(part));
        bool Read(string part)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(part));
        await shot("line-fit",1);
        Lab.Require(attachedDetails&&Panel("Пожелания для SIM 1")&&Panel("Приоритет Wi-Fi · ")&&Panel("SMS по Wi-Fi · "),
            "wizard priorities visible in the selected row");
        var visual=inspectorBody.Child;
        RenderDetail();
        Lab.Require(visual==inspectorBody.Child,"same facts retain scroll host");
        ViewProfile(profiles,candidate);await wait(130);
        Lab.Require(Read("Пожелания для SIM 1")&&Read("SMS по Wi-Fi · ")&&!Read("VoWiFi за рубежом · "),"same evidence in sheet");
        await shot("line-sheet",1);
        sheet.Dismiss();await wait(110);
        ChooseSim("kTwo");profiles.Select(candidate);RenderDetail();
        Lab.Require(!Panel("Пожелания для SIM")&&!Panel("SMS по Wi-Fi · "),"second slot independent");
        ChooseSim(ctx.Slot);profiles.Select(candidate);RenderDetail();
        Lab.Require(Panel("Пожелания для SIM 1"),"back to selected line");
        setupWishes[ctx.Slot]=(ctx,LineWish.Roaming);
        RenderDetail();
        Lab.Require(!Panel("SMS по Wi-Fi · ")&&Panel("VoWiFi за рубежом · "),"new wishes repaint same package");
        setupWishes.Clear();RenderDetail();
        Lab.Require(!Panel("Пожелания для SIM")&&reads==fake.readAttempts&&saved.SequenceEqual(plan),"cleared, no side effects");
    }

    async Task BothGoals(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=fake.readAttempts;
        var old=plan.ToArray();
        Navigate(Section.Wizard);resize(1220,930);await wait(140);
        var row=profiles.Model.Rows.First(x=>x.Name=="MTN_cy"&&!x.Bundled).Data;
        var eg=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1").Find("MTN_cy")!;
        var values=Handbook.Examples.Fields.Zip(eg.Values).ToDictionary(x=>x.First,x=>x.Second);
        values["SMS через IMS в LTE"]="Выключено";
        values["Переключатель VoLTE"]="Выключено";
        values["Приоритет звонков"]="Сотовая сеть";
        values["VoWiFi в роуминге"]="Выключено";
        values["VoWiFi без проверки услуги"]="Выключено";
        values["Выбор 5G в меню"]="Включено";
        var trial=connected! with{Rows=[row with{Features=values,State="saved",Eligible=true}]};
        void Present(CatalogData data)
        {
            connected=data;slot="kOne";ResetSetup();AcceptProfiles(data);PaintConnection();UpdateAccess();ShowSetup();
            StartSetup(SetupGoal.Both);
        }
        bool See(string text)=>BookVisual<TextBlock>(setupPage).Any(b=>b.Text.Contains(text));
        Present(trial);await wait(140);
        Lab.Require(setupActions.ContainsKey(row.Key)&&See("показа 5G"),"combined goal has eligible example");
        setupActions[row.Key].BringIntoView();await wait(110);
        await shot("both",1);
        Lab.Require(See("В приоритете сотовая сеть")&&See("в роуминге")&&See("проверка услуги у оператора"),
            "combined goal includes actual voice properties");
        Lab.Require(See("выключены SMS через IMS в LTE")&&See("Переключатель VoLTE скрыт")&&
            setupActions[row.Key].Style!=Ui.Style("Primary"),"both limitations survive and no highlighted service");
        var missing=trial with{Target=trial.Target! with{Build="99A999"},Rows=[row with{Features=[],State="cloud",Eligible=true}]};
        Present(missing);await wait(100);
        Lab.Require(See("Для этой сборки нет точных данных")&&!See("В приоритете сотовая сеть")&&
            !See("Переключатель VoLTE скрыт"),"new release cannot inherit displayed values");
        var off=new Dictionary<string,string>(values) {["Выбор 5G в меню"]="Выключено"};
        Present(trial with{Rows=[row with{Features=off,State="saved",Eligible=true}]});await wait(100);
        Lab.Require(!setupActions.ContainsKey(row.Key)&&See("Лучше сохранить текущий профиль"),"hidden 5G is not proposed");
        Lab.Require(old.SequenceEqual(plan)&&reads==fake.readAttempts,"navigation has no side effects");
    }

    static void CheckWishFacts()
    {
        var all=(LineWish)31;
        var yes=WishDatum("Wi-Fi","Включено","Включено",true,"internet");
        var no=WishDatum("Сотовая сеть","Выключено","Выключено",false,"other");
        var unknown=WishDatum("IMS","Не указано","Нет данных",null,"A B");
        for(int mask=0;mask<=31;mask++)
        {
            var flags=(LineWish)mask;
            foreach(var file in new[]{yes,no,unknown,null})
            {
                var facts=SetupBenefits.Read(false,flags,yes,file);
                if(facts.Length!=System.Numerics.BitOperations.PopCount((uint)mask)||
                    facts.Select(x=>x.Wish).Distinct().Count()!=facts.Length||
                    facts.Any(x=>x.State!=(file==yes?WishState.Matches:file!=no?WishState.Unknown:
                        x.Wish==LineWish.Tether?WishState.Different:WishState.Conflict)))
                    throw new Exception("inexact flags at "+mask);
                var tablet=SetupBenefits.Read(true,flags,yes,file);
                if(tablet.Length!=((mask&16)!=0?1:0)||tablet.Any(x=>x.Wish!=LineWish.Tether))
                    throw new Exception("phone flag on tablet");
            }
        }
        var real=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24B156");
        var home=real.Find("Tele2_ru")!;
        var mob=real.Find("MobiCom_mn")!;
        var actual=SetupBenefits.Read(false,all,home,mob);
        Lab.Require(actual.Single(x=>x.Wish==LineWish.Home).State==WishState.Unknown&&
            actual.Single(x=>x.Wish==LineWish.Sms).State==WishState.Unknown&&
            actual.Single(x=>x.Wish==LineWish.Tether).State==WishState.Different,"T2 verified example and 256 flag combinations");
        Lab.Require(SetupBenefits.Read(false,all,null,yes).Last().State==WishState.Unknown,"missing current hotspot stays unknown");
        Lab.Require(SetupBenefits.Read(false,LineWish.Home,null,real.Find("Vodafone_hu")).Single().State==WishState.Unknown,
            "IMS alone cannot prefer Wi-Fi");
    }
    async Task WizardKeys(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        var target=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn"&&!s.Bundled);
        Navigate(Section.Wizard);await wait(105);
        int failures=0;
        async Task Follow(ActionButton source,string destination)
        {
            source.BringIntoView();source.Focus();await wait(95);
            Lab.Require(source.IsKeyboardFocused,"navigation starts on the requested button");
            click(source);await wait(145);
            var actual=setupActions.FirstOrDefault(b=>b.Value.IsKeyboardFocused).Key;
            bool fit=actual==destination&&AtStage(setupActions[destination]).Height>=29;
            if(!fit)failures++;
            Lab.Log($"Keyboard expects {destination}, got {actual}, fit {fit}");
        }
        foreach(var w in new[]{1280,450})
        {
            theme(w==450?"dark":"light",false,false);resize(w,w==450?550:864);await wait(190);
            await Follow(setupActions["kTwo"],"kTwo");
            await Follow(setupActions["kOne"],"kOne");
            await Follow(setupActions["Wifi"],"back");
            await Follow(setupActions[target.Key],"back");
            await Follow(setupActions["back"],target.Key);
            await shot("returned-"+w,1);
            await Follow(setupActions["back"],"Wifi");
            await Follow(setupActions["Wifi"],"back");
            await Follow(setupActions[target.Key],"back");
            await Follow(stepLinks[0],"kOne");
        }
        Lab.Require(failures==0&&plan.Count==0&&slot=="kOne","all keyboard targets visible and no implicit plan");
    }

    async Task WizardWelcome(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        int reads=fake.readAttempts;
        Navigate(Section.Wizard);await wait(80);
        if(filesOnly)
        {
            resize(932,748);await wait(150);
            var commands=BookVisual<ActionButton>(setupPage).Where(t=>t.IsVisible).ToArray();
            await shot("offline",1);
            static string Label(ActionButton b)=>System.Windows.Automation.AutomationProperties.GetName(b);
            var menu=commands.Where(b=>b.Name!="OpenFaq").ToArray();
            var faq=commands.Single(b=>b.Name=="OpenFaq");
            Lab.Require(!stepsHost.IsVisible&&menu.Length==3&&commands.Length==4&&
                menu.Count(b=>Label(b)=="В загрузки")==1&&
                menu.Count(b=>Label(b).StartsWith("Как выбрать профиль."))==1&&
                menu.Count(b=>Label(b).StartsWith("Выпуски ОС."))==1&&
                commands.All(b=>Label(b)!="Диагностика USB")&&Label(faq)==FaqTitle,
                "three unique offline choices and one FAQ shortcut");
            click(faq);await wait(180);
            Lab.Require(sheet.Active&&sheet.Title==FaqTitle&&
                BookVisual<ActionButton>(sheet).Count(b=>b.IsVisible&&b.Name=="FaqQuestion")==Faq.Count,
                "full FAQ available in files-only mode");
            sheet.Dismiss();await wait(180);
            Lab.Require(!sheet.Active&&current==Section.Wizard&&!Connected&&reads==fake.readAttempts,
                "offline FAQ returns to Wizard without USB");
            click(menu.Single(b=>Label(b)=="В загрузки"));await wait(90);
            Lab.Require(current==Section.Downloads&&!Connected,"go to files without USB");
            return;
        }
        Lab.Require(stepsHost.IsVisible,"steps available after reading");
        Disconnect("Нет устройства","Подключите устройство по USB.");
        lastState="empty";ShowSetup();strip.Idle("Подключите iPhone или iPad по USB.");
        int mistakes=0;
        foreach(var (w,h) in new[]{(430,425),(480,675),(650,755),(785,620),(940,720),(1360,890)})
        {
            theme(w is 430 or 785 or 1360?"light":"dark",false,false);
            resize(w,h);await wait(165);
            var controls=BookVisual<ActionButton>(setupPage).Where(t=>t.IsVisible).ToArray();
            var retry=controls.First(t=>System.Windows.Automation.AutomationProperties.GetName(t).StartsWith("Проверить"));
            var help=controls.First(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="Диагностика USB");
            bool fit(ActionButton b)=>AtStage(b).Height>=31&&AtStage(b).Width>=b.ActualWidth-1;
            bool fitAll=fit(retry)&&fit(help)&&!AtStage(help).IntersectsWith(AtStage(retry))&&!stepsHost.IsVisible;
            Lab.Log($"Start {w} {h} retry {AtStage(retry)} help {AtStage(help)} visible {fitAll}");
            if(!fitAll)mistakes++;
            if(w is 430 or 650 or 1360)await shot($"start-{w}",1);
        }
        Lab.Require(mistakes==0&&reads==fake.readAttempts,"clear starting point, no unnecessary steps or device reads");
    }

    async Task WizardColumns(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        var target=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn"&&!s.Bundled);
        Navigate(Section.Wizard);await wait(80);
        click(setupActions["Wifi"]);await wait(90);
        click(setupActions[target.Key]);await wait(100);
        int failures=0;
        foreach(int width in new[]{430,530,700,765,1050,1240})
        {
            theme(width%3==1?"dark":"light",false,false);resize(width,width<600?690:910);await wait(180);
            var cells=BookVisual<TextBlock>(setupPage).Where(t=>t.IsVisible).ToArray();
            var name=cells.First(t=>t.Text==target.Caption);
            var share=cells.First(t=>t.Text=="Режим модема");
            var v1=cells.First(t=>t.Text.StartsWith("internet.tele2.ru ·"));
            var v2=cells.First(t=>t.Text.StartsWith("internet ·"));
            double y=share.TranslatePoint(new Point(),setupPage).Y;
            bool consistent=Math.Abs(v1.TranslatePoint(new Point(),setupPage).Y-v2.TranslatePoint(new Point(),setupPage).Y)<1;
            bool pass=consistent&&v1.ActualWidth>=145&&v2.ActualWidth>=145&&name.ActualHeight<25&&
                (width>=720||y+share.ActualHeight<=v1.TranslatePoint(new Point(),setupPage).Y+1)&&
                new[]{name,v1,v2,share}.All(x=>InspectText(x)=="ok");
            if(!pass)failures++;
            Lab.Log($"Review {width} {name.ActualHeight:F1} widths {v1.ActualWidth:F1}, {v2.ActualWidth:F1} aligned {consistent} fit {pass}");
            setupActions["showDifferences"].BringIntoView();
            setupScroll.ScrollToVerticalOffset(Math.Max(0,name.TranslatePoint(new Point(),setupPage).Y-140));
            await wait(120);
            if(width is 430 or 765 or 1240)await shot($"columns-{width}",1);
        }
        Lab.Require(failures==0&&plan.Count==0,"readable side-by-side settings in six layouts");
    }

    async Task WizardDiff(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        var target=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn"&&!s.Bundled);
        bool Includes(string value)=>BookVisual<TextBlock>(setupPage).Any(x=>x.Text==value&&x.IsVisible);
        Navigate(Section.Wizard);theme("light",false,false);resize(1220,935);await wait(150);
        click(setupActions["Wifi"]);await wait(100);
        click(setupActions[target.Key]);await wait(145);
        var old=setupActions.GetValueOrDefault("showDifferences");
        await shot("full",1);
        Lab.Require(Includes(Handbook.Server)&&Includes("Режим модема")&&Includes("SMS через Wi-Fi"),"three kinds on opening");
        Lab.Require(old is { IsEnabled:true },"can hide exact matches");
        old!.Focus();click(old);await wait(145);
        Lab.Require(!Includes(Handbook.Server)&&Includes("Режим модема")&&Includes("SMS через Wi-Fi")&&
            Includes("Проверка услуги VoWiFi")&&Includes("Приоритет звонков")&&old.IsKeyboardFocused,"unknown fields stay visible");
        await shot("filtered",1);
        resize(430,560);await wait(200);
        var currentFilter=setupActions["showDifferences"];
        Lab.Require(currentFilter.IsKeyboardFocused&&!Includes(Handbook.Server)&&plan.Count==0,"resizing retains filtered state and keyboard focus");
        click(old);Lab.Require(!Includes(Handbook.Server),"retired toggle cannot run");
        click(currentFilter);await wait(100);
        Lab.Require(Includes(Handbook.Server)&&plan.Count==0,"second click restores full table");
        click(currentFilter);click(setupActions["back"]);await wait(90);
        click(setupActions[target.Key]);await wait(120);
        Lab.Require(Includes(Handbook.Server)&&plan.Count==0,"new comparison shows full table");
    }

    static void CheckReviewFacts()
    {
        var known=WishDatum("IMS","Выключено","Нет данных",null,"Internet");
        var missing=WishDatum("Неизвестно","Нет данных","Нет данных",null,"Internet");
        Lab.Log("IMS visible: "+GuidedSetup.Value(known,"Приоритет звонков"));
        Lab.Require(GuidedSetup.Value(known,"Приоритет звонков").Contains("выбор сети не указан"),"IMS not a network preference");
        Lab.Require(GuidedSetup.Value(missing,"Приоритет звонков")!="Не указано","unknown technology stays distinct from a missing entry");
        var other=WishDatum("Wi-Fi","Включено","Включено",false,"Data");
        GuideFile File(string field,string value)
        {
            var file=known with{Values=known.Values.ToArray()};
            file.Values[Array.IndexOf(Handbook.Examples.Fields,field)]=value;
            return file;
        }
        string preferred="Приоритет звонков",sms="SMS через IMS в Wi-Fi",away="VoWiFi в роуминге";
        void Check(string field,GuideFile? a,GuideFile? b,GuidedSetup.Match expected)
        {
            Lab.Require(GuidedSetup.Compare(field,a,b)==expected&&GuidedSetup.Compare(field,b,a)==expected,field+" · "+expected);
        }
        var unknown=GuidedSetup.Match.Unknown;
        var diff=GuidedSetup.Match.Different;
        var same=GuidedSetup.Match.Same;
        Check(preferred,known,known,unknown);Check(preferred,other,known,unknown);
        Check(preferred,other,other,same);Check(preferred,other,File(preferred,"Сотовая сеть"),diff);
        Check(sms,null,other,unknown);Check(sms,missing,missing,unknown);
        Check(sms,other,missing,unknown);Check(sms,other,File(sms,"Выключено"),diff);
        Check(away,known,other,diff);Check(away,known,known,same);
        var server=Handbook.Server;
        var absent=File(server,Handbook.Absent);
        var host=File(server,"example.org");
        var hidden=File(server,Handbook.Hidden);
        Check(server,host,absent,diff);Check(server,host,hidden,unknown);Check(server,hidden,hidden,unknown);
        Check(server,host,File(server,"EXAMPLE.org"),same);Check(server,absent,absent,same);
        var data="Режим модема";
        Check(data,known,File(data,"internet · редактируется"),same);
        Check(data,known,File(data,"internet · нет флага правки"),unknown);
        Check(data,known,File(data,"internet · фиксирован"),diff);Check(data,known,other,diff);
        Check(data,known,File(data,"без адреса"),unknown);
        var service="VoWiFi без проверки услуги";
        Check(service,File(service,"Включено"),File(service,"Выключено"),diff);
        Check(service,File(service,"Включено"),missing,unknown);
    }

    async Task WizardResize(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        resize(1240,880);Navigate(Section.Wizard);theme("light",false,false);await wait(150);
        click(setupActions["Wifi"]);click(setupActions["wishRoaming"]);await wait(160);
        var ctx=setupIdentity!;
        int rebuilt=0,lost=0,replaced=0;
        foreach(var (w,h) in new[]{(1110,610),(1040,669),(804,633),(775,515),(1250,875),(655,674),(480,520),(430,455),(1000,700)})
        {
            bool prev=pocket;
            var before=setupPage.Child;
            var original=setupActions["wishRoaming"];
            original.BringIntoView();original.Focus();await wait(80);
            Lab.Require(original.IsKeyboardFocused,"focused before resize");
            resize(w,h);await wait(175);
            bool changed=!ReferenceEquals(before,setupPage.Child);
            var focus=setupActions["wishRoaming"];
            if(changed)rebuilt++;
            if(prev==pocket&&changed)replaced++;
            if(!focus.IsKeyboardFocused||AtStage(focus).Height<30)lost++;
            Lab.Log($"Wizard {w} {h} rebuilt {changed} focused {focus.IsKeyboardFocused} visible {AtStage(focus).Height:F2}");
            Lab.Require(Wishes(ctx)==LineWish.Roaming&&setupStep==1&&setupIdentity==ctx&&plan.Count==0,
                "wizard state retained");
            if(w==430)await shot("narrow",1);
        }
        Lab.Log($"Wizard redraws {rebuilt}, unnecessary {replaced}, lost choice {lost}");
        Lab.Require(replaced==0&&lost==0,"keyboard focus and stable controls across resize");
    }

    async Task WizardSteps(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        var target=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn"&&!s.Bundled);
        Navigate(Section.Wizard);
        foreach(int width in new[]{1256,430})
        {
            theme(width>500?"light":"dark",false,false);
            resize(width,width>500?865:585);await wait(180);
            click(setupActions["Wifi"]);await wait(100);
            var ctx=setupIdentity!;
            if(Wishes(ctx)==LineWish.None)click(setupActions["wishHome"]);
            await wait(100);
            click(setupActions[target.Key]);await wait(140);
            Lab.Require(setupStep==2&&plan.Count==0,"no implicit plan");
            await shot($"steps-{width}",1);
            var tabs=BookVisual<ActionButton>(stepsHost).Where(x=>x.IsVisible).ToArray();
            Lab.Require(tabs.Length==2&&tabs.All(x=>x.IsEnabled&&x.Focusable&&AtStage(x).Height>=36),
                "two usable earlier steps, no forward jumps");
            click(tabs[1]);await wait(115);
            click(tabs[0]);
            Lab.Require(setupStep==1&&setupActions.ContainsKey(target.Key)&&Wishes(ctx)==LineWish.Home,
                "return to options with wishes, stale step ignored");
            click(setupActions[target.Key]);await wait(120);
            click(BookVisual<ActionButton>(stepsHost).First());await wait(130);
            Lab.Require(setupStep==0&&Wishes(ctx)==LineWish.Home&&plan.Count==0&&slot==ctx.Slot&&
                !BookVisual<ActionButton>(stepsHost).Any(),"return to line with all local choices");
        }
    }

    async Task WishLayout(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Wizard);theme("light",false,false);await wait(150);
        click(setupActions["Wifi"]);await wait(110);
        var ctx=setupIdentity!;
        int failures=0;
        foreach(int w in new[]{1160,1170,1200,1220,1360,1536,940,705,510,430})
        {
            resize(w,w<700?635:812);await wait(130);
            ActionButton[] Choices()=>SetupBenefits.All.Select(x=>setupActions["wish"+x]).ToArray();
            ((Panel)setupActions["wishSms"].Parent).BringIntoView();await wait(80);
            var before=Choices().Select(b=>b.TranslatePoint(new Point(),setupPage)).ToArray();
            click(Choices()[1]);await wait(95);
            var after=Choices().Select(b=>b.TranslatePoint(new Point(),setupPage)).ToArray();
            var drift=after.Zip(before,(a,b)=>(a-b).Length).Max();
            var rows=after.GroupBy(t=>Math.Round(t.Y)).Select(gr=>gr.Count()).ToArray();
            bool fit=drift<1.1&&!rows.Contains(4)&&Choices().All(b=>
                b.ActualHeight>=32&&AtStage(b).Width>=b.ActualWidth-1&&
                BookVisual<TextBlock>(b).All(t=>InspectText(t)=="ok"&&t.ActualWidth<=b.ActualWidth-29));
            Lab.Log($"Wish row {w} delta={drift:F2} counts={string.Join(",",rows)} fit={fit}");
            if(!fit)failures++;
            if(w is 1200 or 430 or 1360)await shot($"wishes-{w}",1);
        }
        Lab.Require(failures==0,"stable aligned wish controls "+failures);
        click(setupActions["wishHome"]);click(setupActions["wishSms"]);await wait(110);
        var old=setupActions["clearWishes"];
        click(setupActions["wishTether"]);click(old);
        Lab.Require(Wishes(ctx)==(LineWish.Home|LineWish.Sms|LineWish.Tether),"retired clear is inert");
        click(setupActions["clearWishes"]);await wait(80);
        Lab.Require(Wishes(ctx)==LineWish.None&&!setupActions["clearWishes"].IsEnabled&&plan.Count==0&&
                    setupStep==1,"only local wishes cleared");
        var target=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn"&&!s.Bundled);
        Place(target);SetupLine("kTwo");
        click(setupActions["Wifi"]);click(setupActions["wishRoaming"]);
        var second=setupIdentity!;
        SetupLine(ctx.Slot);click(setupActions["Wifi"]);click(setupActions["wishTether"]);
        var currentClear=setupActions["clearWishes"];
        currentClear.Focus();click(currentClear);await wait(110);
        Lab.Require(Wishes(ctx)==LineWish.None&&Wishes(second)==LineWish.Roaming&&
            second.Slot!=ctx.Slot&&plan.Count==1&&plan.GetValueOrDefault(ctx.Slot)==target.Key,
            "other line and existing plan intact");
        Lab.Require(setupActions["wishHome"].IsKeyboardFocused,"focus returns to first available choice");
    }

    async Task WishTests(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        CheckWishFacts();
        void Do(string id)=>click(setupActions[id]);
        void Toggle(LineWish wish)=>Do("wish"+wish);
        bool Contains(string text)=>BookVisual<TextBlock>(setupPage).Any(x=>x.Text.Contains(text));
        Navigate(Section.Wizard);theme("light",true,false);resize(1220,878);await wait(150);
        Do("Wifi");await wait(100);
        var ctx=setupIdentity!;
        var old=setupActions["wishHome"];
        Toggle(LineWish.Home);Toggle(LineWish.Sms);Toggle(LineWish.Tether);await wait(155);
        var flags=LineWish.Home|LineWish.Sms|LineWish.Tether;
        old.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,old));
        Lab.Require(Wishes(ctx)==flags&&plan.Count==0&&Contains("Приоритет Wi-Fi · ")&&Contains("SMS по Wi-Fi · ")&&Contains("Раздача интернета · "),"real multi-select, stale event ignored");
        await shot("wishes",1);
        Lab.Require(Contains("лучше оставить текущий профиль")&&plan.Count==0&&
            setupActions["keep"].Style==Ui.Style("Primary"),"no unambiguous fit, suggest keeping the line instead");
        var mobile=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn"&&!s.Bundled);
        Do(mobile.Key);await wait(135);
        Lab.Require(setupStep==2&&Contains("Приоритет Wi-Fi · ")&&plan.Count==0,"comparison retains priorities without a write");
        await shot("review",1);
        Do("back");Toggle(LineWish.Sms);await wait(145);
        Lab.Require(Wishes(ctx)==(LineWish.Home|LineWish.Tether)&&!Contains("SMS по Wi-Fi · "),"second click removes only one criterion");
        SetupLine("kTwo");Do("Wifi");await wait(110);
        var other=setupIdentity!;
        Lab.Require(other!=ctx&&Wishes(other)==LineWish.None&&!Contains("Приоритет Wi-Fi · "),"second SIM has separate priorities");
        Toggle(LineWish.Roaming);Toggle(LineWish.Airplane);
        theme("dark",true,false);resize(485,692);await wait(210);
        setupActions["wishAirplane"].BringIntoView();await wait(130);await shot("narrow",1);
        SetupLine(ctx.Slot);Do("Wifi");await wait(175);
        Lab.Require(Wishes(ctx)==(LineWish.Home|LineWish.Tether)&&Wishes(other)==(LineWish.Roaming|LineWish.Airplane),
            "choices remain independent within a session");
        var mtn=profiles.Model.Rows.First(s=>s.Name=="MTN_cy"&&!s.Bundled);
        resize(1240,928);await wait(140);
        Place(mobile);SetupLine(other.Slot);Place(mtn);ReviewPlan();await wait(180);
        int Count(string part)=>BookVisual<TextBlock>(sheet).Count(t=>t.Text.Contains(part));
        Lab.Require(sheet.Active&&plan.Count==2&&Count("Приоритет Wi-Fi · ")==1&&Count("Раздача интернета · ")==1&&
            Count("Авиарежим · ")==1&&Count("VoWiFi за рубежом · ")==1&&Count("SMS по Wi-Fi · ")==0,
            "two independent wish sets reach the ordinary plan");
        await shot("two-review",1);
        var remove=BookVisual<ActionButton>(sheet).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Убрать SIM 1 из плана");
        click(remove);await wait(205);
        Lab.Require(sheet.Active&&plan.Count==1&&Count("Приоритет Wi-Fi · ")==0&&Count("Раздача интернета · ")==0&&
            Count("Авиарежим · ")==1&&Count("VoWiFi за рубежом · ")==1,"removing a line removes its wishes from the plan");
        await shot("one-review",1);
        sheet.Dismiss();plan.Clear();MarkerUpdate();SetupLine(ctx.Slot);Do("Wifi");await wait(90);
        connected=connected! with{Session=ctx.Session+"2"};ShowSetup();
        Lab.Require(setupWishes.Count==0&&setupStep==0&&plan.Count==0,"session invalidates both sets");
        var m=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24B156");
        var sim=new SimLine{Operator="МТС",Mcc="250",Mnc="01",Profile="MTS_ru",Version="73.0",Usable=true};
        PackageData Make(string name,string key,string[] values)=>new(){
            Key=key.PadLeft(32,'a'),Name=name,Version="73.0",State="saved",Eligible=true,
            Features=Handbook.Examples.Fields.Zip(values).ToDictionary(x=>x.First,x=>x.Second)};
        var known=Make("Vodafone_tr","01",m.Find("Vodafone_tr")!.Values);
        var alternate=Make("Vodafone_ro","02",m.Find("Vodafone_ro")!.Values);
        var trial=connected! with{Lines=new(){{"kOne",sim}},Rows=[known,alternate]};
        void Set(CatalogData catalog)
        {
            connected=catalog;slot="kOne";ResetSetup();AcceptProfiles(catalog);PaintConnection();UpdateAccess();ShowSetup();
            Do("Wifi");
        }
        resize(1200,873);await wait(150);
        var state=Make("MTS_ru","04",m.Find("MTS_ru")!.Values);
        var secondOrigin=state with{Key="05".PadLeft(32,'a'),Source="app",State="included"};
        var duplicates=trial with{Rows=[known,alternate,state,secondOrigin]};
        Set(duplicates);MarkerUpdate();await wait(125);
        var ambiguous=profiles.Model.Rows.Where(r=>r.Name=="MTS_ru").ToArray();
        Lab.Require(ambiguous.Length==2&&NativeCurrent(profiles)==null&&ambiguous.All(r=>
            !r.Current&&!r.OtherLine&&!r.Description.Contains("активен")&&r.Marker!="SIM 1"&&!PlanPermitted(r)),
            "two origins never invent two installed files");
        Lab.Require(ambiguous.All(r=>ActionTitle(r).Contains("Уточните")&&r.Description.Contains("совпадают")),
            "action and accessible text explain why neither copy can be proposed");
        profiles.Model.SetLine("kTwo",sim with{Profile="Vodafone_tr"},null);
        Lab.Require(ambiguous.All(r=>r.Marker!="SIM 1"&&!r.OtherLine)&&
            profiles.Model.Row(known.Key)!.Current,"two ambiguous matches cannot become the other line");
        Set(duplicates with{Rows=[state,known,alternate]});MarkerUpdate();await wait(85);
        Lab.Require(NativeCurrent(profiles)?.Key==state.Key&&profiles.Model.Rows.Count(r=>r.Current)==1&&
            profiles.Model.Row(state.Key)!.Marker=="SIM 1","unique match restored after inventory refresh");
        Set(trial);Toggle(LineWish.Roaming);await wait(100);
        Lab.Require(Contains("совпали все отмеченные условия")&&setupActions[known.Key].Style==Ui.Style("Primary")&&
            setupActions[alternate.Key].Style!=Ui.Style("Primary"),"only the option with explicit roaming permission receives emphasis");
        await shot("roaming",1);
        var oldChoice=setupActions[known.Key];
        var oldBack=setupActions["back"];
        var oldKeep=setupActions["keep"];
        void Stale(ActionButton b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        ShowSetup();Stale(oldChoice);Stale(oldKeep);Stale(oldBack);await wait(95);
        Lab.Require(setupStep==1&&setupGoal==SetupGoal.Wifi&&!sheet.Active&&plan.Count==0,
            "detached compare and keep commands cannot act on an identical render");
        Do(known.Key);await wait(110);
        var oldCommit=setupActions["continue"];
        ShowSetup();Stale(oldCommit);await wait(120);
        Lab.Require(plan.Count==0&&setupStep==2&&!sheet.Active,"detached review button stays inert");
        var mismatch=known with{Features=alternate.Features};
        profiles.Model.Apply([mismatch]);Do("continue");await wait(100);
        Lab.Require(plan.Count==0&&setupStep==1&&!sheet.Active&&Contains("изменились"),
            "same key with new settings must be compared again");
        Do(known.Key);await wait(110);Do("continue");await wait(105);
        Lab.Require(plan.Count==1&&sheet.Active,"fresh review after replacement permits plan only");
        sheet.Dismiss();plan.Clear();MarkerUpdate();await wait(80);
        var synthetic=trial with{Rows=[known with{Features=alternate.Features},alternate with{Features=known.Features}]};
        Set(synthetic);await wait(105);
        Lab.Require(setupActions[alternate.Key].Style==Ui.Style("Primary")&&
            setupActions[alternate.Key].TranslatePoint(new Point(),setupPage).Y<setupActions[known.Key].TranslatePoint(new Point(),setupPage).Y,
            "actual fields outrank static order");
        Lab.Require(!Contains("Во всех примерах Vodafone_tr")&&
            Contains("В профиле выключены звонки по Wi-Fi в роуминге"),
            "actual roaming data displaces conflicting static claims");
        Set(trial with{Rows=[known with{State="cloud",Features=[]}],Target=m.Target with{Build="99A999"}});
        await wait(95);
        Lab.Require(!Contains("Во всех примерах Vodafone_tr")&&!Contains("Приоритет сотовой сети")&&
            Contains("Для этой сборки нет точных данных"),"no present tense claims without evidence");
        Set(trial);
        if(Wishes(setupIdentity!)==LineWish.None)Toggle(LineWish.Roaming);
        Set(trial with{Rows=[alternate]});await wait(100);
        Lab.Require(Contains("противоречит")&&plan.Count==0,"explicit conflict, no automatic fallback");
        Set(trial with{Rows=[known with{State="cloud",Features=[]}],Sigcheck=new SignatureCheck("format",0,0,0)});
        await wait(100);
        await shot("zip",1);
        Lab.Log($"before archive · {Wishes(setupIdentity!)} · {HasIndex} · {NeedsZip(profiles.Model.Row(known.Key)!)} · {connected?.Sigcheck?.State} · {RequiresArchive(profiles,profiles.Model.Row(known.Key)!)} · {downloads.Model.Row(known.Key)?.Name} · {setupActions[known.Key].IsEnabled}");
        Lab.Require(Contains("нет доступных вариантов")&&!setupActions[known.Key].IsEnabled&&plan.Count==0,"a ZIP-only reference cannot be preferred");
        var without=new Dictionary<string,string>(known.Features){["VoWiFi без проверки услуги"]="Выключено"};
        Set(trial with{Rows=[known with{Features=without}]});
        await wait(140);
        Lab.Require(setupActions.ContainsKey(known.Key)&&Contains("проверка услуги у оператора")&&
            setupActions[known.Key].Style!=Ui.Style("Primary"),"not exempt from entitlement does not mean calling is disabled or confirmed");
        Do(known.Key);await wait(150);
        Lab.Require(Contains("Флаг «без проверки» выключен")&&Contains("Вызовы зависят от регистрации у оператора")&&plan.Count==0,
            "entitlement condition follows into review");
        Do("back");Do("back");
        var hidden=new Dictionary<string,string>(alternate.Features){["Выбор 5G в меню"]="Выключено"};
        Set(trial with{Rows=[alternate with{Features=hidden}]});
        Do("back");Do("Both");await wait(155);
        Lab.Require(!setupActions.ContainsKey(alternate.Key)&&plan.Count==0,"a directly disabled menu stays excluded");
        foreach(var (country,code,name,text) in new[]{
            ("257","02","МТС","у МТС Беларусь"),("257","01","A1","Для A1 в Беларуси"),
            ("257","04","life:)","Для life:) в Беларуси"),("250","99","билайн","билайна в России"),
            ("250","01","МТС","Технологическая метка")})
        {
            var region=sim with{Operator=name,Mcc=country,Mnc=code,Profile="",Version=""};
            Set(trial with{Lines=new(){{"kOne",region}}});await wait(95);
            Lab.Require(Contains(text)&&Contains("Технологическая метка")==(country=="250"&&code=="01")&&
                plan.Count==0,"regional call policy · "+country+" "+code);
            if(country=="257"&&code=="02")await shot("belarus",1);
        }
        Lab.Require(Handbook.Manual.Entries.Where(x=>x.Id!="other").All(x=>x.VoicePolicy.Length>0&&x.Refs.Length>0),"all operators have a scoped caution");
    }
}
#endif
