#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task IncomingPlan(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=fake.readAttempts,tests=0,failures=0;
        var source=connected!;
        Navigate(Section.Profiles);
        profiles.Filter(ProfileFilter.All);
        foreach(string bee in Slots)
        foreach(bool? danger in new bool?[]{true,false,null})
        {
            double width=bee=="kOne"?1170:485;
            resize(width,width<500?645:882);theme(width<500?"dark":"light",false,false);
            plan.Clear();setupWishes.Clear();
            var data=source with{Lines=source.Lines.ToDictionary(pair=>pair.Key,pair=>pair.Key==bee?
                    pair.Value with{Mcc="250",Mnc="99",Operator="Билайн",Profile="VimpelCom_ru"}:
                    pair.Value with{Mcc="250",Mnc="20",Operator="T2",Profile="Tele2_ru"}),
                Rows=source.Rows.Select(x=>x.Name=="MobiCom_mn"?
                    x with{BeelineIncomingRisk=danger,Recommended=["kOne","kTwo"]}:x).ToArray()};
            connected=data;AcceptProfiles(data);
            var candidate=profiles.Model.Rows.Single(x=>x.Name=="MobiCom_mn"&&x.Version=="73.0");
            foreach(var key in Slots)
            {
                ChooseSim(key);profiles.Select(candidate);
                var context=SetupSession.Capture(data,key)!;
                bool wish=GuidedSetup.Options(context,SetupGoal.Wifi,profiles.Model.Rows).Any(x=>x.Row.Key==candidate.Key);
                bool allow=danger!=true||key!=bee;
                bool ok=candidate.Recommended==allow&&wish==allow&&
                    (candidate.Priority==0)==allow&&candidate.Data.Eligible&&candidate.Available;
                if(!ok){failures++;Lab.Log($"pick {key} {bee} {danger} {candidate.Recommended} {wish} {candidate.Priority}");}
                Place(candidate);tests++;
            }
            await wait(97);ReviewPlan();await wait(180);
            var list=BookVisual<TextBlock>(sheet).Where(x=>x.IsVisible&&x.Text.Contains("пропадали входящие")).ToArray();
            if(!(sheet.Active&&plan.Count==2&&list.Length==(danger==true?1:0)&&
                list.All(x=>x.Text.StartsWith(Ui.Slot(bee)+" · "))))
            {failures++;Lab.Log("plan "+bee+" "+list.Length+" "+danger);}
            if(danger==true)await shot("incoming-"+bee,1);
            sheet.Dismiss();await wait(102);tests++;
        }
        bool tablet=source.Rows.All(r=>(r with{BeelineIncomingRisk=true}).IncomingNotice("beeline",true)==null);
        Lab.Log("beeline checks "+tests+" errors "+failures);
        Lab.Require(tablet&&tests==18&&failures==0&&reads==fake.readAttempts,"line-specific plan, manual override and guided alternatives");
    }

    async Task PlanAccessView(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=fake.readAttempts;
        var source=connected!;
        Navigate(Section.Profiles);
        profiles.Filter(ProfileFilter.All);
        int failed=0,rounds=0;
        async Task View(string tag,string value,bool wish=false,bool missing=false,bool split=false)
        {
            double width=rounds++%2==0?480:1190;
            resize(width,width<500?650:830);theme(width<500?"light":"dark",false,false);
            plan.Clear();setupWishes.Clear();
            var data=source with{Rows=source.Rows.Select(x=>x.Name switch{
                "MobiCom_mn"=>x with{Features=new(x.Features){["Режим модема"]=value,
                    ["APN интернета"]=split?"cell · редактируется":value}},
                "Tele2_ru" when missing=>x with{State="error",Features=[]},
                _=>x}).ToArray()};
            connected=data;AcceptProfiles(data);
            var candidate=profiles.Model.Rows.Single(x=>x.Name=="MobiCom_mn"&&x.Version=="73.0");
            foreach(var key in new[]{"kOne","kTwo"})
            {
                ChooseSim(key);profiles.Select(candidate);Place(candidate);
                if(wish)setupWishes[key]=(SetupSession.Capture(data,key)!,LineWish.Tether);
            }
            await wait(95);ReviewPlan();await wait(162);
            var blocks=BookVisual<TextBlock>(sheet).Where(x=>x.IsVisible).Select(x=>x.Text).ToArray();
            string one=string.Join(" ",blocks.Where(x=>x.StartsWith("SIM 1 · t2 · ")));
            string two=string.Join(" ",blocks.Where(x=>x.StartsWith("SIM 2 · МегаФон · ")));
            string all=string.Join(" ",blocks);
            bool good=sheet.Active&&plan.Count==2&&two.Contains("SMS")&&!two.Contains("internet.tele2.ru")&&
                (tag switch{
                "paired"=>one.Contains("internet.tele2.ru → internet")&&two.Contains("совпадает (internet)")&&
                    one.Contains("не указано, можно ли менять")&&two.Contains("не указано, можно ли менять")&&
                    !all.Contains("фиксирован")&&!all.Contains("указан APN"),
                "locked"=>one.Contains("запрещает менять APN")&&two.Contains("запрещает менять APN")&&
                    !all.Contains("не указано, можно ли менять"),
                "wishes"=>all.Split("internet.tele2.ru").Length==2&&all.Contains("в файлах разные APN")&&
                    !all.Contains("указан APN")&&one.Contains("не указано, можно ли менять"),
                "unknown"=>one.Contains("не удалось")&&!one.Contains("internet.tele2.ru")&&!one.Contains("совпадает"),
                "split"=>one.Contains("интернета")&&one.Contains("раздачи")&&one.Contains("→ cell")&&
                    one.Contains("→ share")&&!two.Contains("совпадает"),
                "invalid"=>!all.Contains("unexpected:field")&&!all.Contains("совпадает")&&one.Contains("Сверьте APN"),
                _=>false});
            Lab.Log($"Plan APN {tag} {good} · {one} / {two}");
            if(!good)failed++;
            if(tag is "paired" or "locked" or "wishes" or "split")await shot(tag,1);
            sheet.Dismiss();await wait(93);
        }
        const string noflag="internet · нет флага правки";
        await View("paired",noflag);
        await View("locked","internet · фиксирован");
        await View("wishes",noflag,wish:true);
        await View("unknown",noflag,missing:true);
        await View("split","share · редактируется",split:true);
        await View("invalid","unexpected:field · редактируется");
        Lab.Log($"Plan APN rounds {rounds} failed {failed}");
        Lab.Require(failed==0&&rounds==6&&reads==fake.readAttempts,"data and tethering evidence per SIM in review only");
    }

    async Task VisibleNetworks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();publishToClipboard=sent.Add;
        resize(1240,882);Navigate(Section.Guide);await wait(190);
        var ru=operators.Single(x=>x.Id=="mts").Button;
        var by=operators.Single(x=>x.Id=="mtsby").Button;
        searchApn.Text="мтс Беларусь";await wait(130);
        click(ru);await wait(115);
        bool hidden=guideSelection=="mtsby"&&by.IsVisible&&!ru.IsVisible;
        await shot("belarus",1);
        searchApn.Clear();OpenOperator("mtsby",true);await wait(100);
        var copy=BookVisual<ActionButton>(guideDetails).Single(b=>AutomationProperties.GetName(b).StartsWith("Скопировать настройки"));
        sheet.Explain("Справка","Тест поверх окна");await wait(110);
        if(copy.IsEnabled)click(copy);
        if(ru.IsEnabled)click(ru);
        bool overlay=sent.Count==0&&guideSelection=="mtsby";
        sheet.Dismiss();await wait(150);
        OpenOperator("mtsby",true);Navigate(Section.Journal);await wait(100);click(ru);
        bool other=guideSelection=="mtsby"&&current==Section.Journal;
        Navigate(Section.Guide);await wait(120);click(ru);await wait(100);
        bool live=guideSelection=="mts";
        Lab.Log($"APN visible hidden {hidden}, overlay {overlay}, off {other}, active {live}");
        Lab.Require(hidden&&overlay&&other&&live&&reads==fake.readAttempts,"visible APN entries own navigation and copy");
    }

    async Task AccessToGuide(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        resize(1240,880);
        var old=connected!;int reads=fake.readAttempts;
        var tablet=Handbook.Examples.Snapshots.First(s=>s.Target.Tablet);
        Navigate(Section.Library);await wait(140);
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(s=>s.Set==tablet);
        int failures=0;
        async Task Follow(string tag,Firmware target)
        {
            connected=old with{Target=target};PaintConnection();
            OpenAccessHelp("mega");await wait(115);
            var link=BookVisual<ActionButton>(guideDetails).Single(b=>AutomationProperties.GetName(b)=="Гид по профилям");
            click(link);await wait(145);
            bool exact=current==Section.Library&&bookId=="mega"&&BookSet.Target.Same(target);
            Lab.Log($"Access route {tag} exact {exact}, source {bookActive.Label}");
            await shot(tag,1);
            if(!exact)failures++;
        }
        await Follow("phone",old.Target!);
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(s=>s.Pane==profiles);
        await Follow("tablet",tablet.Target);
        Lab.Require(failures==0&&reads==fake.readAttempts&&plan.Count==0,"APN follows its own device into the guide");
        connected=old with{Target=tablet.Target with{Build="99Z999",Version="99.0"}};PaintConnection();
        OpenAccessHelp("mega");await wait(115);
        click(BookVisual<ActionButton>(guideDetails).Single(b=>AutomationProperties.GetName(b)=="Гид по профилям"));
        await wait(135);await shot("missing",1);
        Lab.Require(sheet.Active&&current==Section.Guide&&bookId=="mega","missing guide asks to load an exact catalog");
    }

    async Task SearchReturn(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        resize(505,600);Navigate(Section.Guide);await wait(190);
        searchApn.Text="мтс";
        var foreign=operators.Single(x=>x.Id=="mtsby");
        click(foreign.Button);await wait(170);
        Press(guideBack,System.Windows.Input.Key.F,true);await wait(140);
        bool list=countries.IsVisible&&searchApn.IsKeyboardFocused&&searchApn.SelectedText=="мтс"&&guideSelection=="mtsby";
        Lab.Log("APN search returned to selected country "+list);await shot("apn",1);
        Press(searchApn,System.Windows.Input.Key.Enter);await wait(150);
        Lab.Require(guideDetails.IsVisible&&guideSelection=="mtsby","APN selection retained");
        Navigate(Section.Library);await wait(160);BookTab(false);bookQuery.Text="мтс";await wait(130);
        var item=bookRows.Single(x=>x.Id=="mtsby");
        Lab.Require(bookRows.Count>1&&bookRows[0].Id!="mtsby","same name across country borders");
        click(item.Button);await wait(150);
        Press(bookBack,System.Windows.Input.Key.F,true);await wait(130);
        Lab.Require(bookId=="mtsby"&&bookQuery.IsKeyboardFocused&&bookQuery.SelectedText=="мтс","guide keeps active query");
        Press(bookQuery,System.Windows.Input.Key.Down);await wait(140);
        bool down=item.Button.IsKeyboardFocused;
        bookQuery.Focus();Press(bookQuery,System.Windows.Input.Key.Enter);await wait(180);
        Lab.Log($"Selected by Down {down}, Enter chose {bookId}");await shot("operator",1);
        Lab.Require(list&&down&&bookId=="mtsby"&&bookHasDetails&&fake.readAttempts==reads,
            "Ctrl+F and Enter retain Belarus in both views");
        BookFocus();bookQuery.Text="МегаФон";await wait(110);
        Press(bookQuery,System.Windows.Input.Key.Enter);await wait(130);
        Lab.Require(bookId=="mega","new search can replace older selection");
    }

    async Task DetachedPhoneHelp(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var saved=connected!;
        var sent=new List<string>();publishToClipboard=sent.Add;
        connected=saved with{Target=Handbook.Examples.Snapshots.First(x=>x.Target.Tablet).Target};
        Navigate(Section.Library);resize(1130,836);await wait(140);
        var phone=bookSource.Items.OfType<BookSource>().First(x=>x.Pane==null&&!x.Set.Target.Tablet);
        bookSource.SelectedItem=phone;BookForOperator("t2");await wait(125);
        ActionButton Link()=>BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="APN и MMS");
        var link=Link();
        click(link);await wait(145);await shot("phone",1);
        Lab.Require(current==Section.Library&&sheet.Active&&BookSet==phone.Set,"phone example retained with tablet connected");
        ActionButton Copy()=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b).StartsWith("Скопировать настройки"));
        var copy=Copy();click(copy);
        Lab.Require(sent.Count==1&&sent[0].Contains("iPhone")&&sent[0].Contains("MMS")&&
            sent[0].Split("Если интернет и раздача работают").Length==2&&
            sent[0].Contains(SystemTitle(phone.Set.Target))&&!sent[0].Contains("iPad"),"copy describes selected phone only");
        click(BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Из справочника"));
        click(copy);
        Lab.Require(sent.Count==2&&sent[1].Contains("internet.tele2.ru")&&!sent[1].Contains("iPad"),"source switch within modal");
        sheet.Dismiss();await wait(120);
        BookForOperator("mtsby");await wait(100);
        link.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,link));
        copy.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,copy));
        Lab.Require(!sheet.Active&&current==Section.Library&&bookId=="mtsby"&&sent.Count==2,"stale phone help rejected");
        click(Link());await wait(145);click(Copy());
        Lab.Require(sent.Count==3&&sent[2].Contains("Беларусь")&&!sent[2].Contains("internet.mts.ru")&&
            fake.readAttempts==reads&&plan.Count==0,"Belarus reference and no USB");
    }

    async Task ApnSources(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();publishToClipboard=sent.Add;
        Navigate(Section.Library);resize(1120,920);await wait(130);
        BookForOperator("t2");await wait(150);
        string TextIn(DependencyObject source)=>string.Join(" ",BookVisual<TextBlock>(source).Select(t=>t.Text));
        var info=BookVisual<TextBlock>(bookCanvas).First(t=>t.Text.Contains("Справочный APN")||t.Text.Contains("APN в инструкции"));
        info.BringIntoView();await wait(115);await shot("guide",1);
        Lab.Require(TextIn(bookCanvas).Contains("APN в инструкции")&&TextIn(bookCanvas).Contains("internet.tele2.ru")&&
            TextIn(bookCanvas).Contains("в справочнике"),"guide exposes split between manual and old reference");
        BookForOperator("mts");await wait(125);
        Lab.Require(!TextIn(bookCanvas).Contains("APN в инструкции")&&!TextIn(bookCanvas).Contains("tele2.ru"),"no invented difference");
        OpenAccessHelp("t2");await wait(155);
        ActionButton Find(string name)=>BookVisual<ActionButton>(guideDetails).Single(b=>
            b.IsVisible&&AutomationProperties.GetName(b).StartsWith(name));
        click(Find("Скопировать настройки"));
        Lab.Require(TextIn(guideDetails).Contains("различаются")&&!TextIn(guideDetails).Contains("tele2.ru")&&
            sent.Single().Contains("различаются")&&!sent[0].Contains("tele2.ru"),"operator source alone on manual");
        click(Find("Из справочника"));click(Find("Скопировать настройки"));
        Lab.Require(TextIn(guideDetails).Contains("различаются")&&sent[1].Contains("различаются")&&
            sent[1].Contains("internet.tele2.ru")&&!sent[1].Contains("APN — internet\r"),"legacy values never merged");
        await shot("reference",1);
        Lab.Require(fake.readAttempts==reads&&plan.Count==0,"read-only advice");
    }

    async Task ApnCopies(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();publishToClipboard=sent.Add;
        var first=SetupSession.Capture(connected,"kOne")!;
        setupConditions[slot]=(first,new(UseArea.Belarus,true));
        resize(1240,839);Navigate(Section.Guide);await wait(140);
        OpenOperator("t2",true);await wait(130);
        ActionButton Find(string name)=>BookVisual<ActionButton>(guideDetails).Single(b=>
            b.IsVisible&&AutomationProperties.GetName(b).StartsWith(name));
        string Screen()=>string.Join(" ",BookVisual<TextBlock>(guideDetails).Select(t=>t.Text));
        var firstCopy=Find("Скопировать настройки");
        click(firstCopy);await shot("roaming",1);
        Lab.Require(sent.Count==1&&sent[0].Contains("домашнего оператора")&&Screen().Contains("домашнего оператора")&&
            !sent[0].Contains("Беларусь")&&!sent[0].Contains("перенос")&&!sent[0].Contains("tele2.ru"),
            "scope visible in manual and copy, travel place and MNP private");
        click(Find("Из справочника"));click(firstCopy);
        Lab.Require(sent.Count==2&&sent[1].Contains("internet.tele2.ru")&&sent[1].Contains("справочник")&&
            !sent[1].Contains("домашнего оператора")&&!sent[1].Contains("раздачи указан"),"reference separated");
        click(Find("По инструкции"));setupConditions.Remove(slot);click(firstCopy);
        Lab.Require(sent.Count==2,"stale manual does not copy");
        SuggestOperator();await wait(85);var next=Find("Скопировать настройки");
        click(next);click(firstCopy);
        Lab.Require(next!=firstCopy&&sent.Count==3&&!sent[2].Contains("домашнего оператора"),"refresh same SIM after conditions changed");
        OpenOperator("mega",true);await wait(125);click(Find("Скопировать настройки"));
        Lab.Require(sent.Last().Contains("для другой модели",StringComparison.OrdinalIgnoreCase)&&
            sent.Last().Split("iPhone 14").Length==2&&reads==fake.readAttempts,"model limitation exactly once on copy");
        await shot("limited",1);
    }

    async Task ApnConditions(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        int reads=fake.readAttempts;
        Navigate(Section.Wizard);await wait(128);
        StartSetup(SetupGoal.Tether);
        string Screen()=>string.Join(" ",BookVisual<TextBlock>(setupPage).Select(t=>t.Text));
        void Set(UseArea area)
        {
            setupConditions[slot]=(setupIdentity!,new(area,false));
            ShowSetup();UpdateLayout();
        }
        var target=connected!.Target!;
        var t2=Handbook.Manual.ById("t2")!;
        var mega=Handbook.Manual.ById("mega")!;
        int samples=0;
        foreach(var variant in Handbook.Variants.Where(v=>!v.Tablet))
        {
            var sample=target with{Product=variant.Product};
            var young=!(variant.Name.StartsWith("iPhone 12")||variant.Name.StartsWith("iPhone 13")||variant.Name=="iPhone SE 3");
            if((Handbook.Manual.Advice("t2")!.Limitation(t2,sample,default)=="")!=young||
               (Handbook.Manual.Advice("mega")!.Limitation(mega,sample,default)=="")!=(variant.Name is "iPhone 14" or "iPhone 14 Pro"))
                throw new InvalidOperationException("APN device "+variant.Name);
            samples++;
        }
        Lab.Require(samples>=90&&Handbook.Manual.Advice("t2")!.Limitation(t2,target with{Product="iPhone99,1"},default)!="",
            "checked known hardware variants and unknown product "+samples);
        Set(UseArea.Moscow);
        Lab.Require(Screen().Contains("интернета и раздачи указан другой APN"),"Moscow t2 scope");
        Set(UseArea.Belarus);await wait(130);await shot("away",1);
        Lab.Require(!Screen().Contains("указан другой APN")&&Screen().Contains("домашнего оператора")&&
            Screen().Contains("в поездке"),"no local APN replacement for roaming");
        Set(UseArea.RussiaElsewhere);
        Lab.Require(!Screen().Contains("совпадает с инструкцией")&&!Screen().Contains("указан другой APN")&&
            Screen().Contains("своего региона"),"Moscow advice kept local");
        SetupLine("kTwo");StartSetup(SetupGoal.Tether);await wait(105);
        Lab.Require(Screen().Contains("iPhone 14 и 14 Pro")&&Screen().Contains("другой модели")&&
            !Screen().Contains("указан другой APN")&&!Screen().Contains("совпадает с инструкцией"),
            "MegaFon guidance not projected to a 17 Pro");
        await shot("other-model",1);
        Lab.Require(plan.Count==0&&fake.readAttempts==reads&&Wishes(setupIdentity!)==LineWish.None,"no changes to preferences or phone");
    }

    async Task BookAccessChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var old=plan.ToArray();
        Lab.Require(connected is {Target.Tablet:false},"phone context");
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        resize(1050,760);Navigate(Section.Library);await wait(190);
        ActionButton? Entry()=>BookVisual<ActionButton>(bookCanvas).SingleOrDefault(b=>AutomationProperties.GetName(b)=="APN для iPad");
        var src=bookSource.Items.OfType<BookSource>().Where(x=>x.Pane==null).ToArray();
        var tablets=src.Where(x=>x.Set.Target.Tablet).ToArray();
        Lab.Require(tablets.Length==4&&tablets.Count(x=>x.Set.Match!=null)==2,"all independent and matched tablet guides");
        foreach(var example in tablets)
        {
            bookSource.SelectedItem=example;
            foreach(var id in new[]{"mts","mega","beeline","t2"})
            {
                BookForOperator(id);await wait(64);
                var button=Entry();
                Lab.Require(button?.IsVisible==true,"iPad access in guide "+id);
                click(button!);await wait(130);
                var copy=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b).StartsWith("Скопировать настройки"));
                int count=sent.Count;
                click(copy);
                Lab.Require(sent.Count==count+1&&sent.Last().Contains(SystemTitle(example.Set.Target))&&
                    sent.Last().Contains(example.Set.Title,StringComparison.Ordinal)&&
                    !sent.Last().Contains("iPhone")&&!sent.Last().Contains("MMS")&&
                    (id=="t2"?sent.Last().Contains("Инструкция t2 для iPad"):sent.Last().Contains("Из штатного пакета")),
                    "model and source are exact");
                if(id!="t2")
                {
                    var proof=example.Set.Match;
                    Lab.Require(proof==null?!sent.Last().Contains("файлы совпадают"):
                        sent.Last().Contains("файлы совпадают с "+proof.SourceLabel),"exact equivalence citation");
                }
                if(id=="mts")await shot("book-apn-"+example.Set.Target.Build,1);
                sheet.Dismiss();await wait(80);
                copy.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,copy));
                Lab.Require(sent.Count==count+1&&BookSet==example.Set,"dismissed access action is inert");
            }
            BookForOperator("mtsby");await wait(74);
            Lab.Require(Entry()==null,"no Russian APN for Belarus");
        }
        bookSource.SelectedItem=src.First(x=>!x.Set.Target.Tablet);BookForOperator("t2");await wait(96);
        Lab.Require(Entry()==null&&sent.Count==16&&reads==fake.readAttempts&&old.SequenceEqual(plan),"no stale tablet or USB writes");
    }

    async Task SearchAccess(Func<int,Task> wait,Func<string,double,Task> shot,Action<double,double> resize)
    {
        Navigate(Section.Guide);resize(1130,770);await wait(180);
        void Check(string input,params string[] expected)
        {
            searchApn.Text=input;
            var found=operators.Where(e=>e.Button.IsVisible).Select(e=>e.Id).ToHashSet();
            Lab.Require(found.SetEquals(expected),"APN search ["+input+"] "+string.Join(",",found));
        }
        Check("ru МТС","mts");
        Check("by мтс","mtsby");
        Check("МТС","mts","mtsby");
        Check("мтс беларусь","mtsby");
        Check("МТС рф","mts");
        Check("Беларусь","life","mtsby","a1");
        Check("mts_rU","mts");
        Check(" by   RU ");
        Check("ВТБ мобайл","vtb");
        Check("bank sber","sber");
        Check("мегафон мега","mega");
        Check("интернет Некто");
        Check("йота","yota");Check("Ета","yota");
        Check("internet.Yota","yota");
        Check("internet.tele2.ru","t2");
        Check("Velcom by","a1");
        Check("лайф рб","life");
        Check("ГПБ Мобайл","gpb");
        Check("enjgt");
        Check("vtufajy","mega");
        Check("RU T2","t2");
        Check("BELARUS mts","mtsby");
        searchApn.Focus();Press(searchApn,System.Windows.Input.Key.Down);
        Lab.Require(operators.Single(x=>x.Id=="mtsby").Button.IsKeyboardFocusWithin,"keyboard to matched APN");
        resize(620,610);await wait(170);searchApn.Focus();Press(searchApn,System.Windows.Input.Key.Enter);
        await wait(180);
        Lab.Require(!countries.IsVisible&&guideDetails.IsVisible&&guideSelection=="mtsby","open matched APN");
        await shot("apn-query",1);
        searchApn.Text="xoxo";Press(searchApn,System.Windows.Input.Key.Enter);
        Lab.Require(noApn.IsVisible&&!guideDetails.IsVisible&&plan.Count==0,"empty Enter has no action");
    }
    async Task CompactAccess(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.Guide);resize(510,640);await wait(220);
        var life=operators.Single(e=>e.Id=="life");
        life.Button.BringIntoView();await wait(140);
        var viewer=Ui.Parent<ScrollViewer>(guides)!;
        Lab.Require(viewer.VerticalOffset>20&&life.Button.IsVisible,"access list position");
        click(life.Button);await wait(210);
        ActionButton? Back()=>BookVisual<ActionButton>(pages[Section.Guide])
            .FirstOrDefault(b=>b.IsVisible&&AutomationProperties.GetName(b)=="К операторам");
        Lab.Require(!countries.IsVisible&&viewer.VerticalOffset<1&&guideDetails.IsVisible&&Back()!=null,"compact APN card opens at top");
        await shot("apn-small",1);
        click(Back()!);await wait(170);
        Lab.Require(countries.IsVisible&&life.Button.IsVisible&&viewer.VerticalOffset>20&&!guideDetails.IsVisible,"returns to operator list");
        searchApn.Text="мтс";await wait(110);
        var foreign=operators.Single(e=>e.Id=="mtsby");
        click(foreign.Button);await wait(145);
        resize(1240,800);await wait(150);
        Lab.Require(countries.IsVisible&&guideDetails.IsVisible&&Back()==null&&guideSelection=="mtsby","APN wide retains selected country");
        resize(650,655);await wait(140);
        Lab.Require(!countries.IsVisible&&guideDetails.IsVisible&&Back()!=null,"APN narrow keeps choice");
        Press(Back()!,System.Windows.Input.Key.Escape);await wait(110);
        Lab.Require(countries.IsVisible&&!guideDetails.IsVisible&&searchApn.Text=="мтс","escape keeps APN search");
        click(foreign.Button);searchApn.Text="nonsense";await wait(130);
        Lab.Require(noApn.IsVisible&&!guideDetails.IsVisible&&Back()==null,"empty query hides back");
        searchApn.Clear();OpenAccessHelp("mega");await wait(170);
        Lab.Require(Back()!=null&&guideSelection=="mega","wizard opens compact instructions directly");
        await shot("apn-return",1);
    }
    async Task AccessSwap(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.readAttempts;
        var old=connected!;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        Navigate(Section.Guide);resize(1130,770);await wait(180);
        ActionButton Copy()=>BookVisual<ActionButton>(guideDetails).Single(b=>b.IsVisible&&
            AutomationProperties.GetName(b).StartsWith("Скопировать настройки"));
        searchApn.Text="мега";
        await wait(120);
        var stale=Copy();click(stale);
        Lab.Require(sent.Single().Contains("iPhone 14"),"phone advice shown");
        connected=old with{Target=new("iPad13,7","J518XAP","27.3","24C69")};
        click(stale);
        Lab.Require(sent.Count==1,"discard stale APN");
        PaintConnection();await wait(140);
        click(Copy());
        Lab.Require(guideSelection=="mega"&&searchApn.Text=="мега"&&sent.Last().Contains("iPadOS 27.3"),"filtered APN follows tablet");
        var keep=guideDetails.Child;
        for(int i=0;i<20;i++)PaintConnection();
        Lab.Require(ReferenceEquals(keep,guideDetails.Child),"unchanged APN keeps current tab");
        click(stale);await shot("apn-swapped",1);
        var filtered=Copy();searchApn.Text="нет такого";await wait(80);click(filtered);
        Lab.Require(sent.Count==2,"hidden APN ignores late copies");
        searchApn.Clear();OpenOperator("t2",true);await wait(130);
        click(Copy());Navigate(Section.Journal);connected=old;PaintConnection();
        Navigate(Section.Guide);await wait(180);click(Copy());
        Lab.Require(sent.Count==4&&sent[2].Contains("iPad")&&!sent[3].Contains("iPad"),"same line after page change");
        connected=null;PaintConnection();await wait(130);
        Lab.Require(reads==demo.readAttempts&&plan.Count==0,"unplug does not start USB actions");
    }
    static void TabletPairs()
    {
        var data=Handbook.Manual.TabletApn;
        Lab.Require(data?.Boards.Count==26&&data.Profiles.Count==8,"tablet data");
        int singles=0;
        foreach(var group in Handbook.Examples.Snapshots.Concat(Handbook.Matches).Where(x=>x.Target.Tablet))
            foreach(var file in group.Files.Where(f=>!f.Bundled))
            {
                bool emptyA=FieldReading.Empty(file.Values[14]),emptyB=FieldReading.Empty(file.Values[15]);
                if(emptyA==emptyB)continue;
                var partial=TabletApnPair.Read(group.Target,file.Name);
                if(partial==null||FieldReading.Empty(partial.Cellular)||FieldReading.Empty(partial.Modem)||
                    !emptyA&&partial.Cellular!=file.Values[14]||!emptyB&&partial.Modem!=file.Values[15]||
                    partial.Cellular==partial.Modem)throw new Exception("Partial iPad APN roles were combined");
                singles++;
            }
        Lab.Require(singles>0,"all single-role iPad profiles have a separate explanation");
        var first=Handbook.Exact(new("iPad17,2","J818AP","27.3","24C69"))!;
        foreach(var (product,board) in data!.Boards)
        {
            var f=new Firmware(product,board.ToLowerInvariant(),data.Version,data.Build);
            foreach(var (name,version) in data.Profiles)
            {
                var match=TabletApnPair.Read(f,name);
                var file=first.Find(name)!;
                Lab.Require(match==new TabletApnPair(name,version,file.Values[14],file.Values[15]),"APN lookup "+product+" / "+name);
                foreach(var other in new[]{f with{Hardware=board+"X"},f with{Build="24C70"},f with{Version="27.3.1"}})
                    Lab.Require(TabletApnPair.Read(other,name)==null,"no APN extrapolation "+name);
            }
            Lab.Require(TabletApnPair.Read(f,"Tele2_ru")==null&&TabletApnPair.Read(f,"MTS_ru@73.0")==null,"unknown tablet profile");
        }
        Lab.Require(TabletApnPair.Read(new("iPhone18,1","V53AP","27.3","24C69"),"MTS_ru")==null&&
            TabletApnPair.Read(new("iPad13,2","J308AP","27.4","24D5036h"),"MTS_ru") is {Cellular:"internet.mts.ru · редактируется"},
            "independent iPadOS build");
        foreach(var same in Handbook.Matches.Where(g=>g.Target.Tablet))
        {
            foreach(var name in new[]{"MTS_ru","MegaFon_ru","VimpelCom_ru"})
            {
                var target=same.Target;
                var file=Handbook.Exact(same.Match!.Source)!.Find(name)!;
                Lab.Require(TabletApnPair.Read(target,name)==new TabletApnPair(name,file.Version,file.Values[14],file.Values[15])&&
                    TabletApnPair.Read(target with{Hardware="J000AP"},name)==null&&
                    TabletApnPair.Read(target with{Version=target.Version+".9"},name)==null&&
                    TabletApnPair.Read(target with{Build="24C200"},name)==null,"verified tablet reference only "+target.Build+" / "+name);
            }
        }
    }

    async Task TabletHelp(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.readAttempts;
        var old=connected!;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        Navigate(Section.Guide);resize(1130,770);await wait(180);
        ActionButton? VisibleCopy()=>BookVisual<ActionButton>(guideDetails).SingleOrDefault(b=>
            b.IsVisible&&AutomationProperties.GetName(b).StartsWith("Скопировать настройки"));
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(guideDetails).Where(x=>x.IsVisible).Select(t=>t.Text));
        connected=old with{Target=new("iPad13,7","J518XAP","27.3","24C69")};
        foreach(var item in operators)
        {
            OpenOperator(item.Id,false);await wait(54);
            var b=VisibleCopy();
            if(item.Id is "mts" or "beeline" or "mega" or "t2")
            {
                if(b!=null)click(b);
                Lab.Require(b!=null&&sent.Last().Contains("iPadOS 27.3 (24C69)")&&!sent.Last().Contains("MMS")&&
                    (item.Id=="t2"?sent.Last().Contains("Инструкция t2 для iPad")&&sent.Last().Contains("APN — internet"):
                        sent.Last().Contains("_ru 74.0")&&sent.Last().Contains("фиксирован")),"tablet-only APN values");
                if(item.Id=="mega")await shot("tablet-mega",1);
            }
            else Lab.Require(b==null&&TextIn().Contains("не подтверждены"),"unsupported APN hidden "+item.Id);
            Lab.Require(!TextIn().Contains("MMS")&&!TextIn().Contains("iPhone"),"no phone instructions");
        }
        resize(800,675);
        connected=old with{Target=new("iPad13,2","J308AP","27.4","24D5036h")};
        OpenOperator("mts",true);await wait(280);click(VisibleCopy()!);
        Lab.Require(sent.Last().Contains("iPadOS 27.4 beta 1 (24D5036h)"),"iPadOS channel label");
        await shot("tablet-beta",1);
        connected=old with{Target=new("iPad13,2","J308AP","28.0","25A001")};
        OpenOperator("mega",true);await wait(220);
        Lab.Require(VisibleCopy()==null&&sent.Count==5&&reads==demo.readAttempts,"unknown release keeps carrier blank");
        await shot("tablet-unknown",1);
    }
    async Task AccessScope(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.readAttempts;
        var old=connected!;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        Navigate(Section.Guide);resize(1120,792);await wait(180);
        var cases=new[]{("sber","sberbank",true),("rt","internet.rtk.ru",true),("tm","tt",true),
            ("yota","internet.yota",false),("gpb","gpb",false)};
        void Copy()=>click(BookVisual<ActionButton>(guideDetails).Single(b=>AutomationProperties.GetName(b).StartsWith("Скопировать настройки")));
        foreach(var (id,apn,modem) in cases)
        {
            OpenOperator(id,true);await wait(95);Copy();
            var report=sent.Last();
            Lab.Require(report.Contains("Сотовые данные · APN — "+apn)&&report.Contains("по инструкции оператора")&&
                report.Contains("Режим модема · APN")==modem&&(!modem||report.Contains("Режим модема · APN — "+apn)),"specific public evidence "+id);
            if(id=="yota")await shot("yota",1);
        }
        foreach(var id in new[]{"vtb","mtsby","a1","life"})
        {
            OpenOperator(id,false);await wait(40);Copy();
            Lab.Require(sent.Last().Contains("справочник")&&!sent.Last().Contains("по инструкции оператора"),"no invented official settings "+id);
        }
        connected=old with{Target=Handbook.Examples.Snapshots.First(s=>s.Target.Tablet).Target};
        OpenOperator("t2",true);await wait(140);Copy();
        Lab.Require(sent.Last().Contains("iPad")&&!sent.Last().Contains("iPhone")&&
            !BookVisual<ActionButton>(guideDetails).Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="По инструкции"),"tablet does not inherit phone instructions");
        await shot("apn-tablet",1);
        connected=old;OpenOperator("t2",false);await wait(80);Copy();
        Lab.Require(sent.Last().Contains("iPhone 14")&&plan.Count==0&&reads==demo.readAttempts,"return to phone, no USB");
    }

    async Task AccessGoals(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        resize(1100,845);Navigate(Section.Wizard);await wait(140);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(setupPage).Select(t=>t.Text));
        int reads=fake.readAttempts;
        searchApn.Text="йота";
        StartSetup(SetupGoal.Tether);await wait(120);
        Lab.Require(setupActions.ContainsKey("apn")&&TextIn().Contains("интернета и раздачи указан другой APN — internet."),
            "conditional t2 instructions before selection");
        var known=Handbook.Examples.Snapshots[0].Find("Tele2_ru")!;
        var t2=Handbook.Manual.ById("t2")!;
        int checks=0;
        foreach(string first in new[]{"INTERNET · редактируется","third · фиксирован","Нет данных"})
        foreach(string second in new[]{"internet · нет флага правки","different · редактируется","Неизвестно"})
        {
            var sample=known with{Values=known.Values.ToArray()};sample.Values[14]=first;sample.Values[15]=second;
            string text=GuidedSetup.ModemCheck(t2,sample,setupIdentity!.Firmware);
            if((text.Contains("совпадает")!=(first.StartsWith("INTERNET")||second.StartsWith("internet")))||
               (text.Contains("другой APN")!=(first.StartsWith("third")||second.StartsWith("different")))||
               (text.Contains("не удалось")!=(first.StartsWith("Нет")||second.StartsWith("Неиз")))||
               GuidedSetup.ModemCheck(t2,sample,Handbook.Examples.Snapshots.First(s=>s.Target.Tablet).Target)!="")throw new InvalidOperationException("ambiguous section or tablet");
            checks+=2;
        }
        Lab.Log("Address cases "+checks);
        foreach(var label in new[]{"Несколько APN · фиксирован","Несколько APN · internet / data · фиксирован",
            "internet / data · редактируется","Несколько APN · нет флага правки"})
        {
            var sample=known with{Values=known.Values.ToArray()};sample.Values[14]=sample.Values[15]=label;
            string text=GuidedSetup.ModemCheck(t2,sample,setupIdentity!.Firmware);
            Lab.Require(text.Contains("не удалось")&&!text.Contains("другой APN")&&!text.Contains("совпадает"),"multiple APNs not a single address");
        }
        var stale=setupActions["apn"];
        await shot("t2-apn",1);
        click(stale);await wait(125);
        Lab.Require(current==Section.Guide&&guideSelection=="t2"&&searchApn.Text=="","open exact APN despite old filter");
        Navigate(Section.Wizard);await wait(110);
        Lab.Require(setupStep==1&&setupGoal==SetupGoal.Tether,"return without a plan");
        SetupLine("kTwo");StartSetup(SetupGoal.Tether);await wait(95);click(stale);
        Lab.Require(current==Section.Wizard&&TextIn().Contains("iPhone 14 и 14 Pro")&&
            !TextIn().Contains("интернета и раздачи указан другой APN"),"no old line advice");
        click(setupActions["apn"]);await wait(90);
        Lab.Require(guideSelection=="mega"&&plan.Count==0&&fake.readAttempts==reads&&fake.setupDownloads==0,"no network, write, download or plan");
    }

    async Task AccessCards(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        resize(1250,890);
        Navigate(Section.Guide);await wait(120);
        OpenOperator("t2",true);await wait(170);
        string Visible()=>string.Join(" ",BookVisual<TextBlock>(guideDetails).Where(x=>x.IsVisible).Select(x=>x.Text));
        ActionButton? Find(string title)=>BookVisual<ActionButton>(guideDetails)
            .SingleOrDefault(b=>b.IsVisible&&AutomationProperties.GetName(b).StartsWith(title));
        Lab.Require(Find("По инструкции")!=null&&Visible().Contains("iPhone 14")&&!Visible().Contains("tele2.ru"),"t2 manual values first");
        click(Find("Скопировать настройки")!);
        Lab.Require(sent.Single().Contains("модема · APN — internet")&&!sent[0].Contains("tele2.ru"),"copy visible t2 manual only");
        await shot("t2-manual",1);
        click(Find("Инструкция оператора")!);await wait(160);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("раздача и MMS")),"operator sources accessible");
        sheet.Dismiss();await wait(120);
        click(Find("Из справочника")!);await wait(110);
        click(Find("Скопировать настройки")!);
        Lab.Require(Visible().Contains("mms.tele2.ru")&&sent[1].Contains("internet.tele2.ru")&&
            sent[1].Contains("справочник")&&!sent[1].Contains("iPhone 14"),"reference and warning copied separately");
        click(Find("По инструкции")!);click(Find("По инструкции")!);await wait(70);
        Lab.Require(!Visible().Contains("tele2.ru"),"repeated choice is stable");
        theme("dark",true,false);resize(510,640);await wait(170);
        OpenOperator("mega",true);await wait(180);
        click(Find("Скопировать настройки")!);
        Lab.Require(sent[2].Contains("gdata")&&!sent[2].Contains("Сотовые данные")&&!sent[2].Contains("t2"),"model scope retained after switch");
        await shot("modem",1);
        OpenOperator("mts",true);await wait(180);click(Find("Скопировать настройки")!);
        Lab.Require(sent[3].Contains("internet.mts.ru")&&!sent[3].Contains("512000"),"manual MTS values");
        OpenOperator("mtsby",true);await wait(180);click(Find("Скопировать настройки")!);
        Lab.Require(sent[4].Contains("Беларусь")&&!sent[4].Contains("mts.ru"),"country boundaries");
        foreach(var entry in operators)
        {
            OpenOperator(entry.Id,false);guideDetails.UpdateLayout();
            bool split=Handbook.Manual.Advice(entry.Id)!=null;
            if((Find("По инструкции")!=null)!=split||Find("Скопировать настройки")==null)
                throw new InvalidOperationException("unexpected controls "+entry.Id);
        }
        Lab.Require(plan.Count==0&&reads==fake.readAttempts&&sent.Count==5,"passive browsing, explicit copy only");
    }

    static void AccessChecks()
    {
        var m=Handbook.Manual;
        var t=m.ById("t2")!;
        var a=m.Advice(t.Id);
        Lab.Require(a!=null&&t.Apn=="internet.tele2.ru"&&a.Cellular=="internet"&&a.Modem=="internet"&&a.Login=="",
            "separate t2 file and manual instructions");
        Lab.Require(a!.Fields().Any(x=>x.Value=="http://mms")&&!a.Message(t).Contains("tele2.ru")&&
            a.Message(t).Contains("пустыми"),"MMS and blank are explicit, not mixed with default");
        var mega=m.Advice("mega")!;
        Lab.Require(mega.Modem=="internet"&&mega.Cellular==null&&mega.Login=="gdata"&&mega.Scope.Contains("iPhone 14")&&
            !mega.Message(m.ById("mega")!).Contains("Сотовые данные"),"MegaFon is a scoped tethering tip only");
        Lab.Require(m.Advice("mts")!.Message(m.ById("mts")!).Contains("192.168.192.192:8080")&&
            m.Advice("beeline")!.Modem=="internet.beeline.ru","MTS and beeline operator evidence");
        Lab.Require(m.Advice("other")==null&&m.Advice("absent")==null&&m.Entries.Where(x=>x.ManualApn!=null).All(x=>m.Advice(x.Id)!=null),"known or absent, no implicit network");
        var variants=new[]{a with{Network="mtsby"},a with{Refs=[]},a with{Refs=["f7226"]},a with{Refs=["repo"]},
            a with{Cellular=null,Modem=null},a with{Modem="internet:42"},a with{Login="bad\nline"},
            a with{Cellular="internet..t2"},a with{Modem="a.-bad"},a with{Modem=new string('x',64)},
            a with{Other=[new("MMS","")]},a with{Scope=""},a with{Refs=["t2","t2"]},a with{Refs=["mts"]}};
        Lab.Require(variants.All(x=>!x.ValidFor(t,m.Sources))&&!a.ValidFor(m.ById("mtsby")!,m.Sources),"reject mixed networks and malformed instructions");
        Lab.Require(!(a with{Login=null}).Fields().Any(x=>x.Label.Contains("пароль")),"omitted field stays unknown");
    }
}
#endif
