#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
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
        foreach(var example in src.Where(x=>x.Set.Target.Tablet))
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
                if(id=="mts")await shot("book-apn-"+example.Set.Target.Build,1);
                sheet.Dismiss();await wait(80);
                copy.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,copy));
                Lab.Require(sent.Count==count+1&&BookSet==example.Set,"dismissed access action is inert");
            }
            BookForOperator("mtsby");await wait(74);
            Lab.Require(Entry()==null,"no Russian APN for Belarus");
        }
        bookSource.SelectedItem=src.First(x=>!x.Set.Target.Tablet);BookForOperator("t2");await wait(96);
        Lab.Require(Entry()==null&&sent.Count==8&&reads==fake.readAttempts&&old.SequenceEqual(plan),"no stale tablet or USB writes");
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
            string text=GuidedSetup.ModemCheck(t2,sample,false);
            if((text.Contains("совпадает")!=(first.StartsWith("INTERNET")||second.StartsWith("internet")))||
               (text.Contains("другой APN")!=(first.StartsWith("third")||second.StartsWith("different")))||
               (text.Contains("не удалось")!=(first.StartsWith("Нет")||second.StartsWith("Неиз")))||
               GuidedSetup.ModemCheck(t2,sample,true)!="")throw new InvalidOperationException("ambiguous section or tablet");
            checks+=2;
        }
        Lab.Log("Address cases "+checks);
        foreach(var label in new[]{"Несколько APN · фиксирован","Несколько APN · internet / data · фиксирован",
            "internet / data · редактируется","Несколько APN · нет флага правки"})
        {
            var sample=known with{Values=known.Values.ToArray()};sample.Values[14]=sample.Values[15]=label;
            string text=GuidedSetup.ModemCheck(t2,sample,false);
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
