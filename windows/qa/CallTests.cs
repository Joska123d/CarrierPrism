#if QA
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task VoiceConsistency(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        resize(480,550);
        ShowCallCheck();await wait(190);
        ActionButton Button(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        ComboBox Pick(string name)=>BookVisual<ComboBox>(sheet).Single(c=>AutomationProperties.GetName(c)==name);
        var cell=Pick("Сотовая сеть · вызовы");cell.SelectedIndex=4;
        click(Button("Проверить VoLTE"));await wait(165);
        var method=Pick("VoLTE · Откуда идёт интернет?");var calls=Pick("VoLTE · Входящий и исходящий");
        var radio=Pick("VoLTE · Значок сотовой сети");var page=Pick("VoLTE · Открылась новая страница?");
        var copy=Button("Скопировать");
        method.SelectedIndex=3;click(copy);
        Lab.Require(!calls.IsEnabled&&calls.SelectedIndex==0&&!sent.Single().Contains("Сотовая сеть")&&
            sent[0].Contains("Wi-Fi включён"),"ignore incompatible answer");
        method.SelectedIndex=0;
        Lab.Require(!copy.IsEnabled&&cell.SelectedIndex==4,"no hidden observations exported");
        method.SelectedIndex=1;Lab.Require(calls.IsEnabled&&calls.SelectedIndex==4,"restore earlier cellular observation");
        calls.SelectedIndex=1;
        var titles=new HashSet<string>();int cases=0;
        var done=Button("Готово");
        var view=Ui.Parent<ScrollViewer>(radio)!;
        var moment=Pick("VoLTE · Когда сменился значок?");
        foreach(var (w,h) in new[]{(480,550),(605,610),(1200,820)})
        {
            resize(w,h);theme(w==605?"dark":"light",true,false);await wait(140);
            void Inspect()
            {
                sheet.UpdateLayout();
                var visible=BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).ToArray();
                var heading=visible.Single(t=>t.Text.StartsWith("SIM 1   ·"));
                titles.Add(heading.Text);
                var advice=visible.Single(t=>t.Text.Length>34&&Ui.Parent<ScrollViewer>(t)==null);
                if(AtStage(advice).Bottom>AtStage(done).Top||AtStage(advice).Right>ActualWidth||
                    AtStage(done).Bottom>ActualHeight||view.ViewportHeight<117||
                    heading.Text.Contains("Звонок через LTE"))throw new InvalidOperationException("ambiguous or cropped LTE outcome "+heading.Text);
                cases++;
            }
            for(int i=0;i<4;i++){method.SelectedIndex=i;Inspect();}
            method.SelectedIndex=1;calls.SelectedIndex=4;Inspect();calls.SelectedIndex=1;
            for(int k=0;k<6;k++)
            {
                radio.SelectedIndex=k;Inspect();
                Lab.Require(moment.IsVisible==(k==2)&&page.IsVisible==(k!=2),"one relevant follow-up shown");
                if(moment.IsVisible)
                {
                    double before=view.ViewportHeight;
                    for(int t=1;t<=3;t++){moment.SelectedIndex=t;Inspect();}
                    Lab.Require(Math.Abs(view.ViewportHeight-before)<=1,"fixed survey height for radio change");
                }
                if(page.IsEnabled)for(int j=1;j<=2;j++){page.SelectedIndex=j;Inspect();}
            }
            if(w==480)await shot("lte-result",1);
        }
        Lab.Require(titles.Count==14&&cases==54,"voice status bounded "+titles.Count+" x "+cases);
        sheet.Dismiss();
    }
    async Task LtePanel(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        resize(1240,880);
        ShowCallCheck();await wait(190);
        ActionButton? Button(string name)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==name);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text));
        ComboBox Pick(string name)=>BookVisual<ComboBox>(sheet).Single(c=>AutomationProperties.GetName(c)==name);
        Lab.Require(Button("Проверить VoLTE")!=null,"live LTE observations");
        Pick("Сотовая сеть · вызовы").SelectedIndex=1;
        Pick("Пометка Wi-Fi у оператора").SelectedIndex=4;
        click(Button("Проверить VoLTE")!);await wait(150);
        var method=Pick("VoLTE · Откуда идёт интернет?");var calls=Pick("VoLTE · Входящий и исходящий");
        var radio=Pick("VoLTE · Значок сотовой сети");var page=Pick("VoLTE · Открылась новая страница?");
        Lab.Require(!radio.IsEnabled&&!page.IsEnabled&&calls.SelectedIndex==1&&TextIn().Contains("отсутствие переключателя"),"shared call, no guessed data");
        method.SelectedIndex=1;radio.SelectedIndex=1;page.SelectedIndex=1;await wait(125);
        Lab.Require(TextIn().Contains("Признаки VoLTE есть")&&TextIn().Contains("косвенная"),"qualified signal");
        var copy=Button("Скопировать")!;
        click(copy);await shot("lte",1);
        Lab.Require(sent.Single().Contains("SIM 1")&&sent[0].Contains("Новая страница")&&!sent[0].Contains("Есть пометка")&&
            !sent[0].Contains("iPhone")&&!sent[0].Contains("SIM 2"),"one-line LTE report");
        click(Button("SIM 2")!);Lab.Require(method.SelectedIndex==0&&!copy.IsEnabled,"LTE isolation");
        method.SelectedIndex=3;Lab.Require(!radio.IsEnabled&&TextIn().Contains("повторите без Wi-Fi",StringComparison.OrdinalIgnoreCase),"wifi excluded");
        click(Button("SIM 1")!);radio.SelectedIndex=2;
        Lab.Require(!page.IsEnabled&&page.SelectedIndex==0&&TextIn().Contains("3G или 2G"),"data reset on radio");
        Lab.Require(BookVisual<ComboBox>(sheet).Any(t=>t.IsVisible&&AutomationProperties.GetName(t)=="VoLTE · Когда сменился значок?"),
            "tell dialing from an established call before drawing a conclusion");
        var moment=Pick("VoLTE · Когда сменился значок?");
        Lab.Require(!page.IsVisible&&moment.IsEnabled&&moment.SelectedIndex==0,"request time only if the network changed");
        click(copy);
        Lab.Require(!sent[^1].Contains("Когда сменился"),"unknown moment stays out of the report");
        string[] phrases=["мог начаться","сохранить разговор","после отбоя"];
        string[] labels=["До ответа","Во время разговора","После отбоя"];
        for(int i=1;i<=3;i++)
        {
            moment.SelectedIndex=i;await wait(90);
            Lab.Require(TextIn().Contains(phrases[i-1]),"timing changes guidance");
            click(copy);
            Lab.Require(sent[^1].Contains("Когда сменился значок — "+labels[i-1])&&!sent[^1].Contains("Новая страница")&&
                !sent[^1].Contains("SIM 2")&&!sent[^1].Contains("IMEI")&&!sent[^1].Contains("iPhone"),"one observed moment, no stale data");
            await shot("radio-step-"+i,1);
        }
        click(Button("SIM 2")!);click(copy);
        Lab.Require(!moment.IsVisible&&moment.SelectedIndex==0&&!sent[^1].Contains("После отбоя"),"private timing per line");
        click(Button("SIM 1")!);
        Lab.Require(moment.SelectedIndex==3,"recover timing on return");
        radio.SelectedIndex=1;click(copy);
        Lab.Require(moment.SelectedIndex==0&&!moment.IsVisible&&page.IsVisible&&page.SelectedIndex==0&&
            !sent[^1].Contains("Когда сменился"),"new indicator clears timing");
        radio.SelectedIndex=2;moment.SelectedIndex=2;
        theme("dark",true,false);resize(500,675);await wait(170);
        radio.BringIntoView();radio.Focus();await wait(150);await shot("lte-narrow",1);
        radio.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
        await wait(240);
        var viewport=Ui.Parent<ScrollViewer>(moment)!;
        Lab.Require(moment.IsKeyboardFocusWithin&&!AtStage(moment).IsEmpty&&AtStage(moment).Top>=AtStage(viewport).Top+5&&
            AtStage(moment).Bottom<=AtStage(viewport).Bottom-5,"next keyboard step is visible above the pinned result");
        await shot("timing-visible",1);
        click(Button("Wi-Fi и сотовая сеть")!);Pick("Сотовая сеть · вызовы").SelectedIndex=4;
        click(Button("Проверить VoLTE")!);await wait(110);
        Lab.Require(radio.SelectedIndex==0&&!radio.IsEnabled&&!moment.IsVisible&&moment.SelectedIndex==0&&TextIn().Contains("Разговор не состоялся"),"call change invalidates radio");
        click(Button("Сбросить ответы")!);click(Button("SIM 2")!);
        Lab.Require(method.SelectedIndex==3&&reads==fake.readAttempts&&plan.Count==0,"reset only requested line, no device changes");
        sheet.Dismiss();
    }
    static void CheckVoiceEvidence()
    {
        var counts=new Dictionary<VoiceEvidence,int>();
        int tests=0;
        var unique=new HashSet<VoiceObservation>();
        foreach(var line in Enum.GetValues<TestLine>())
        foreach(var radio in Enum.GetValues<ObservedRadio>())
        foreach(var internet in Enum.GetValues<CallInternet>())
        foreach(var time in Enum.GetValues<RadioMoment>())
        foreach(var call in Enum.GetValues<CallDirection>())
        {
            var state=new VoiceObservation().WithLine(line).WithRadio(radio).WithInternet(internet).WithMoment(time);
            unique.Add(state);tests++;
            var result=state.Evaluate(call);
            counts[result.Kind]=counts.GetValueOrDefault(result.Kind)+1;
            bool likely=line==TestLine.SameWithoutWifi&&radio is ObservedRadio.KeptLte or ObservedRadio.FiveToLte&&
                internet==CallInternet.NewPage&&CallCheck.Connected(call);
            bool ask=line==TestLine.SameWithoutWifi&&radio==ObservedRadio.Fallback;
            bool explicitTime=ask&&time!=RadioMoment.Unknown&&CallCheck.Connected(call);
            if((state.Moment!=(ask?time:RadioMoment.Unknown))||
               (state.WithMoment((RadioMoment)(-4))!=state)||
               (state.WithRadio(ObservedRadio.KeptLte).Moment!=RadioMoment.Unknown)||
               (state.WithLine(TestLine.OtherOrUnsure).Moment!=RadioMoment.Unknown)||
               (explicitTime!=(result.Kind is VoiceEvidence.BeforeAnswer or VoiceEvidence.During or VoiceEvidence.After)))
                throw new InvalidOperationException("stale timing or wrong voice inference "+state+" / "+call);
            if((result.Kind==VoiceEvidence.LteWithData)!=likely||string.IsNullOrEmpty(result.Advice)||
               (call==CallDirection.Neither)!=(result.Kind==VoiceEvidence.NoCall)||
               (!state.CanObserve&&state.Radio!=ObservedRadio.Unknown)||(!state.CanCheckData&&state.Internet!=CallInternet.Unknown))
                throw new System.IO.InvalidDataException("incorrect voice evidence for "+state+" / "+call);
            if(state.WithLine(line).WithRadio(radio).WithInternet(internet)!=state||
               state.WithLine((TestLine)999).WithRadio((ObservedRadio)(-1)).WithInternet((CallInternet)8)!=state||
               state.WithLine(TestLine.Unknown)!=default)
                throw new InvalidOperationException("unstable voice evidence");
            if(state.CanCheckData&&(state.WithRadio(ObservedRadio.FiveOnly).Internet!=CallInternet.Unknown||
                state.WithLine(TestLine.WithWifi).Radio!=ObservedRadio.Unknown))
                throw new InvalidOperationException("stale radio or data");
        }
        Lab.Require(tests==1440&&counts.Count==14&&unique.Count==16&&counts[VoiceEvidence.LteWithData]==24,
            $"voice observations {tests} / {unique.Count} states / {counts.Count} outcomes");
    }
    async Task CallWalk(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var sent=new List<string>();publishToClipboard=sent.Add;
        int reads=fake.readAttempts;var old=plan.ToArray();
        MinWidth=430;MinHeight=425;
        ShowCallCheck();await wait(150);
        ActionButton Button(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        ComboBox? Find(string key)=>BookVisual<ComboBox>(sheet).SingleOrDefault(c=>AutomationProperties.GetName(c)==key);
        var mark=Find("Пометка Wi-Fi у оператора")!;var wifi=Find("Звонок по Wi-Fi · вызовы")!;
        var send=Button("Скопировать");var exit=Find("При выходе из зоны Wi-Fi");var back=Find("После возвращения в зону Wi-Fi");
        Lab.Require(exit!=null&&back!=null,"missing separate observations for leaving and returning");
        var leave=exit!;var again=back!;
        Lab.Require(!leave.IsVisible&&!again.IsVisible,"not tested");
        mark.SelectedIndex=4;wifi.SelectedIndex=4;
        Lab.Require(!leave.IsVisible,"failed calls do not move");
        wifi.SelectedIndex=2;click(send);
        Lab.Require(leave.IsVisible&&!again.IsVisible&&!sent[^1].Contains("Выход из зоны"),"optional until observed");
        int count=0;
        var scroll=Ui.Parent<ScrollViewer>(leave)!;
        foreach(var (w,h) in new[]{(430,425),(520,610),(880,780),(1390,920)})
        foreach(var style in new[]{"light","dark"})
        {
            resize(w,h);theme(style,true,false);await wait(140);
            leave.SelectedIndex=1;sheet.UpdateLayout();double original=scroll.ViewportHeight;
            Lab.Require(again.IsVisible&&again.Items.Count==5,"ask about the same call");
            string[] phrases=["маршрут","после отбоя","новый звонок","возвращении"];
            for(int i=1;i<=4;i++)
            {
                again.SelectedIndex=i;sheet.UpdateLayout();scroll.ScrollToEnd();sheet.UpdateLayout();
                var advice=BookVisual<TextBlock>(sheet).Single(t=>t.IsVisible&&t.Text.Contains(phrases[i-1])&&AtStage(t).Top>=AtStage(again).Bottom-1);
                Lab.Require(Math.Abs(scroll.ViewportHeight-original)<1&&FitsText(advice)&&AtStage(advice).Right<=ActualWidth&&
                    AtStage(advice).Bottom<=AtStage(scroll).Bottom+1&&AtStage(advice).Top>=AtStage(scroll).Top-1,"walk note visible "+w+" / "+i);
                click(send);count++;
                Lab.Require(sent[^1].Contains("SIM 1")&&sent[^1].Contains("Выход из зоны Wi-Fi — "+leave.SelectedItem)&&
                    sent[^1].EndsWith("Возврат в зону Wi-Fi — "+again.SelectedItem)&&!sent[^1].Contains(advice.Text),"only direct observations");
                if(i==3&&((w==430&&style=="dark")||(w==880&&style=="light")))await shot("walk-"+w,1);
            }
            leave.SelectedIndex=2;sheet.UpdateLayout();click(send);
            Lab.Require(!again.IsVisible&&again.SelectedIndex==0&&!sent[^1].Contains("Возврат")&&sent[^1].Contains("оборвался"),"exit interrupts return");
        }
        leave.SelectedIndex=1;again.SelectedIndex=3;
        click(Button("Проверить VoLTE"));Lab.Require(!leave.IsVisible&&!send.IsEnabled,"LTE isolation");
        click(Button("Проверить SMS"));Lab.Require(!leave.IsVisible&&!send.IsEnabled,"SMS isolation");
        click(Button("Wi-Fi и сотовая сеть"));click(Button("SIM 2"));
        mark.SelectedIndex=4;wifi.SelectedIndex=1;click(send);
        Lab.Require(leave.SelectedIndex==0&&!again.IsVisible&&sent[^1].Contains("SIM 2")&&!sent[^1].Contains("Выход из зоны"),"isolated SIM");
        click(Button("SIM 1"));Lab.Require(leave.SelectedIndex==1&&again.SelectedIndex==3,"return to first line");
        wifi.SelectedIndex=3;Lab.Require(leave.SelectedIndex==0&&!again.IsVisible,"new call clears prior route");
        leave.SelectedIndex=1;again.SelectedIndex=1;mark.SelectedIndex=2;mark.SelectedIndex=4;wifi.SelectedIndex=1;click(send);
        Lab.Require(!again.IsVisible&&!sent[^1].Contains("Выход из зоны"),"missing mark clears route");
        leave.SelectedIndex=2;click(Button("Сбросить ответы"));click(Button("SIM 2"));click(Button("SIM 1"));
        Lab.Require(leave.SelectedIndex==0&&!leave.IsVisible&&!send.IsEnabled&&fake.readAttempts==reads&&old.SequenceEqual(plan),"no persistent state or USB effects");
        Lab.Log($"Wi-Fi walks {count}, reports {sent.Count}, opposite direction, tabs, line isolation and reset");
    }

    async Task CallRoute(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        int reads=fake.readAttempts;
        var old=plan.ToArray();
        MinWidth=430;MinHeight=425;
        ShowCallCheck();await wait(150);
        ActionButton Button(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        ComboBox? Find(string key)=>BookVisual<ComboBox>(sheet).SingleOrDefault(c=>AutomationProperties.GetName(c)==key);
        var mark=Find("Пометка Wi-Fi у оператора")!;var cell=Find("Сотовая сеть · вызовы")!;
        var wifi=Find("Звонок по Wi-Fi · вызовы")!;var audio=Find("Звонок по Wi-Fi · звук")!;
        var copy=Button("Скопировать");
        var pick=Find("Условия сбоя Wi-Fi");
        Lab.Require(pick!=null&&!pick.IsVisible,"missing Wi-Fi context control");
        var route=pick!;
        mark.SelectedIndex=4;wifi.SelectedIndex=1;audio.SelectedIndex=1;
        Lab.Require(!route.IsVisible,"context should be optional");
        audio.SelectedIndex=2;
        Lab.Require(route.IsVisible&&route.SelectedIndex==0&&route.Items.Count==5,"intermittent sound");
        string[] checks=["другой сети","несколько точек","VoLTE на этой SIM","после паузы"];
        int tests=0;
        var scroll=Ui.Parent<ScrollViewer>(route)!;
        foreach(var (w,h) in new[]{(430,425),(520,610),(880,780),(1390,920)})
        foreach(var style in new[]{"light","dark"})
        {
            resize(w,h);theme(style,true,false);await wait(135);
            route.SelectedIndex=0;sheet.UpdateLayout();double original=scroll.ViewportHeight;
            foreach(int i in new[]{1,3,4,2})
            {
                route.SelectedIndex=i;
                sheet.UpdateLayout();scroll.ScrollToEnd();sheet.UpdateLayout();
                var step=BookVisual<TextBlock>(sheet).Single(t=>t.IsVisible&&t.Text.Contains(checks[i-1]));
                Lab.Require(Math.Abs(scroll.ViewportHeight-original)<1&&FitsText(step)&&AtStage(step).Right<ActualWidth&&AtStage(step).Bottom<=AtStage(scroll).Bottom+1&&
                    AtStage(step).Top>=AtStage(scroll).Top-1&&AtStage(step).Top>AtStage(route).Bottom,"clipped context at "+w+" / "+i);
                click(copy);
                Lab.Require(sent[^1].Contains("SIM 1")&&sent[^1].EndsWith("Условия — "+route.SelectedItem)&&!sent[^1].Contains(checks[i-1]),"context in active line only");
                tests++;
            }
            if((w==430&&style=="dark")||(w==880&&style=="light"))await shot("rooms-"+w,1);
        }
        cell.SelectedIndex=1;Lab.Require(route.SelectedIndex==2,"cell result should not erase Wi-Fi context");
        click(Button("Проверить VoLTE"));Lab.Require(!route.IsVisible&&!copy.IsEnabled,"LTE tab isolation");
        Find("VoLTE · Откуда идёт интернет?")!.SelectedIndex=1;click(copy);
        Lab.Require(sent[^1].Contains("VoLTE")&&!sent[^1].Contains("комнатами"),"no context in LTE report");
        click(Button("Wi-Fi и сотовая сеть"));click(Button("SIM 2"));
        Lab.Require(!route.IsVisible&&route.SelectedIndex==0,"line isolation");
        mark.SelectedIndex=3;route.SelectedIndex=3;
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("Вне зоны Wi-Fi")),"lost label is not a dropped call");
        click(copy);Lab.Require(sent[^1].Contains("SIM 2")&&!sent[^1].Contains("комнатами"),"line two report");
        click(Button("SIM 1"));Lab.Require(route.SelectedIndex==2,"return to SIM 1");
        audio.SelectedIndex=4;Lab.Require(route.IsVisible&&route.SelectedIndex==0,"different event clears prior condition");
        route.SelectedIndex=2;wifi.SelectedIndex=4;click(copy);
        Lab.Require(!route.IsVisible&&route.SelectedIndex==0&&!sent[^1].Contains("Условия"),"no stale entry when call failed");
        click(Button("SIM 2"));click(Button("Сбросить ответы"));click(Button("SIM 1"));click(Button("SIM 2"));
        Lab.Require(route.SelectedIndex==0&&!route.IsVisible&&!copy.IsEnabled&&fake.readAttempts==reads&&old.SequenceEqual(plan),"no state or USB effects");
        Lab.Log($"Wi-Fi context views {tests}, reports {sent.Count}, SIM isolation, reset and dependent fields");
        sheet.Dismiss();
    }
    async Task CallPanel(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        resize(1240,880);
        BookForOperator("t2");await wait(180);
        ActionButton Button(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        string TextIn()=>string.Join(" ",BookVisual<TextBlock>(sheet).Select(t=>t.Text));
        ComboBox Box(string name)=>BookVisual<ComboBox>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        var entry=BookVisual<ActionButton>(bookCanvas).SingleOrDefault(b=>AutomationProperties.GetName(b)=="Звонки и SMS");
        Lab.Require(entry!=null,"entry from guide");
        int calls=fake.readAttempts;
        var old=plan.ToArray();
        click(entry!);await wait(160);
        var badge=Box("Пометка Wi-Fi у оператора");var cell=Box("Сотовая сеть · вызовы");var wifi=Box("Звонок по Wi-Fi · вызовы");
        var voice=Box("Звонок по Wi-Fi · звук");var audio=Box("Сотовая сеть · звук");
        Lab.Require(!voice.IsEnabled&&!wifi.IsEnabled&&!audio.IsEnabled&&cell.IsEnabled,"unknown by default");
        cell.SelectedIndex=1;audio.SelectedIndex=2;badge.SelectedIndex=4;wifi.SelectedIndex=1;voice.SelectedIndex=1;
        Lab.Require(TextIn().Contains("лучше слышно по Wi-Fi"),"conditional guidance");
        await shot("calls",1);
        click(Button("SIM 2"));
        Lab.Require(!wifi.IsEnabled&&cell.SelectedIndex==0&&badge.SelectedIndex==0,"separate second line");
        badge.SelectedIndex=3;
        Lab.Require(TextIn().Contains("до звонка"),"loss before call");
        theme("dark",true,false);resize(500,675);await wait(190);await shot("narrow",1);
        click(Button("SIM 1"));
        Lab.Require(voice.SelectedIndex==1&&audio.SelectedIndex==2,"return to first line");
        cell.SelectedIndex=2;audio.SelectedIndex=4;wifi.SelectedIndex=3;voice.SelectedIndex=4;
        Lab.Require(TextIn().Contains("Обрыв разговора в обоих режимах")&&
            TextIn().Contains("Без Wi-Fi не прошёл исходящий")&&TextIn().Contains("По Wi-Fi не прошёл входящий"),"connect then drop with opposite directions");
        await shot("disconnects",1);
        cell.SelectedIndex=1;audio.SelectedIndex=4;wifi.SelectedIndex=4;
        Lab.Require(TextIn().Contains("Обрыв разговора без Wi-Fi")&&TextIn().Contains("По Wi-Fi нет соединения")&&
            !TextIn().Contains("Прошли только обычные звонки"),"no winner despite a connection");
        await shot("mixed-drop",1);
        cell.SelectedIndex=2;audio.SelectedIndex=3;wifi.SelectedIndex=3;voice.SelectedIndex=4;
        Lab.Require(TextIn().Contains("Обрыв разговора по Wi-Fi")&&TextIn().Contains("Без Wi-Fi слышно в одну сторону")&&
            TextIn().Contains("Без Wi-Fi не прошёл исходящий")&&TextIn().Contains("По Wi-Fi не прошёл входящий"),"distinct events on two paths");
        await shot("split-audio",1);
        cell.SelectedIndex=1;audio.SelectedIndex=3;voice.SelectedIndex=3;
        Lab.Require(TextIn().Contains("Слышно в одну сторону в обоих режимах")&&TextIn().Contains("По Wi-Fi не прошёл входящий")&&
            TextIn().Contains("без гарнитуры"),"one-way audio is not a successful call");
        await shot("one-way",1);
        cell.SelectedIndex=2;audio.SelectedIndex=3;voice.SelectedIndex=2;
        Lab.Require(TextIn().Contains("По Wi-Fi пропадает звук")&&TextIn().Contains("Слышно в одну сторону без Wi-Fi"),"gaps and one-way audio");
        cell.SelectedIndex=1;audio.SelectedIndex=2;wifi.SelectedIndex=4;
        Lab.Require(TextIn().Contains("Пропадает звук без Wi-Fi")&&TextIn().Contains("По Wi-Fi нет соединения"),"gaps on the only available path");
        await shot("gaps",1);
        cell.SelectedIndex=3;
        Lab.Require(TextIn().Contains("Без Wi-Fi не прошёл входящий")&&TextIn().Contains("По Wi-Fi нет соединения"),"incomplete in one path and unavailable in the other");
        await shot("missing-direction",1);
        cell.SelectedIndex=1;wifi.SelectedIndex=1;voice.SelectedIndex=1;
        Lab.Require(TextIn().Contains("Оцените звук без Wi-Fi"),"precise missing rating in actual form");
        await shot("missing-score",1);
        badge.SelectedIndex=2;
        Lab.Require(!wifi.IsEnabled&&voice.SelectedIndex==0&&cell.SelectedIndex==1,"old Wi-Fi answers cleared");
        click(Button("Сбросить ответы"));click(Button("SIM 2"));Lab.Require(badge.SelectedIndex==3,"reset affects only one line");
        click(Button("Готово"));await wait(100);
        ShowCallCheck();await wait(120);
        click(Button("SIM 2"));
        Lab.Require(Box("Пометка Wi-Fi у оператора").SelectedIndex==0&&calls==fake.readAttempts&&old.SequenceEqual(plan),"no stored answers, no USB or plan changes");
        sheet.Dismiss();
        Lab.Require(!BookVisual<ActionButton>(ServiceCheck(true)).Any(b=>AutomationProperties.GetName(b) is "Звонки и SMS" or "Проверка звонков"),"no voice tool for iPad");
        var saved=connected!;
        string prior=slot;
        try
        {
            connected=saved with{Lines=new(saved.Lines){
                ["kOne"]=saved.Lines["kOne"] with{Operator="t2",Mcc="250",Mnc="20",Profile="MTN_cy"},
                ["kTwo"]=saved.Lines["kTwo"] with{Operator="МегаФон",Mcc="250",Mnc="02",Profile="MTN_cy"}}};
            slot="kOne";
            async Task Open(string network,int line)
            {
                var previous=slot;
                BookForOperator(network);await wait(95);
                var go=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)==CallCheckTitle);
                click(go);await wait(120);
                Lab.Require(sheet.Active&&Button("SIM "+line).ChoiceIndicator&&!Button("SIM "+(3-line)).ChoiceIndicator&&
                    TextIn().Contains("SIM "+line+"   ·")&&slot==previous,"guide opens correct SIM "+network+" "+line);
                click(Button("Проверить SMS"));await wait(80);
                Lab.Require(TextIn().Contains("SIM "+line+"   ·")&&!Button("Скопировать").IsEnabled,
                    "empty SMS tab still points at correct SIM");
                click(Button("Готово"));await wait(110);
            }
            await Open("mega",2);
            slot="kTwo";await Open("t2",1);
            connected=connected with{Lines=new(connected.Lines){["kOne"]=connected.Lines["kTwo"]}};
            await Open("mega",2);
            slot="kOne";await Open("mega",1);
            connected=connected with{Lines=new(connected.Lines){["kOne"]=connected.Lines["kOne"] with{Usable=false}}};
            await Open("mega",2);
            await Open("other",1);
            connected=null;await Open("mega",1);
            Lab.Require(calls==fake.readAttempts&&old.SequenceEqual(plan),"no plan or phone action from guide");
        }
        finally{connected=saved;slot=prior;}
    }
    async Task CallViewports(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int clipped=0,total=0;double movement=0;
        MinWidth=430;MinHeight=425;
        ShowCallCheck();await wait(150);
        ComboBox Pick(string key)=>BookVisual<ComboBox>(sheet).Single(c=>AutomationProperties.GetName(c)==key);
        var mark=Pick("Пометка Wi-Fi у оператора");
        var cell=Pick("Сотовая сеть · вызовы");var audio=Pick("Сотовая сеть · звук");
        var wifi=Pick("Звонок по Wi-Fi · вызовы");var voice=Pick("Звонок по Wi-Fi · звук");
        var footer=BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)=="Готово");
        var copy=BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)=="Скопировать");
        var frame=Ui.Parent<ScrollViewer>(mark)!;
        var states=new Dictionary<CallFindingText,CallCheck>();
        for(int c=0;c<5;c++)for(int a=0;a<5;a++)for(int i=0;i<5;i++)
        for(int w=0;w<5;w++)for(int b=0;b<5;b++)
        {
            var s=new CallCheck().Set(CallField.Cellular,c).Set(CallField.Mark,i).Set(CallField.Wireless,w)
                .Set(CallField.CellularAudio,a).Set(CallField.WirelessAudio,b);
            states.TryAdd(s.Evaluate(),s);
        }
        foreach(var (w,h) in new[]{(430,425),(480,550),(497,520),(510,640),(608,608),(702,650),(800,650),(1290,850)})
        foreach(var style in new[]{"light","dark"})
        {
            resize(w,h);theme(style,true,false);await wait(160);
            Lab.Require(Math.Abs(ActualWidth-w)<2&&Math.Abs(ActualHeight-h)<2,"actual viewport");
            double min=double.MaxValue,max=0;
            foreach(var (text,s) in states)
            {
                cell.SelectedIndex=(int)s.Cellular;audio.SelectedIndex=(int)s.CellularAudio;
                mark.SelectedIndex=(int)s.Mark;wifi.SelectedIndex=(int)s.Wireless;voice.SelectedIndex=(int)s.WirelessAudio;
                sheet.UpdateLayout();
                var match=BookVisual<TextBlock>(sheet).Single(t=>t.Text==text.Advice);
                var head=BookVisual<TextBlock>(sheet).Single(t=>t.Text.EndsWith("·   "+text.Headline));
                var line=AtStage(match);var title=AtStage(head);var done=AtStage(footer);var send=AtStage(copy);
                total++;
                if(line.Bottom>Math.Min(done.Top,send.Top)||line.Right>ActualWidth||title.Right>ActualWidth||
                   title.Bottom>line.Top+1||AtStage(frame).Bottom>title.Top+1||done.Bottom>ActualHeight||done.IntersectsWith(send)||
                   frame.ViewportHeight<117||!FitsText(match)||!FitsText(head)||Ui.Parent<ScrollViewer>(match)!=null)
                {
                    if(++clipped<4)Lab.Log($"Failed {w} {text.Headline} {title} {line} viewport {frame.ViewportHeight:F1}");
                }
                min=Math.Min(min,frame.ViewportHeight);max=Math.Max(max,frame.ViewportHeight);
                if(frame.ViewportHeight<min+1&&max-min>1&&style=="light")
                    Lab.Log("Delta "+w+" "+text.Headline+" "+title.Height+" + "+line.Height);
                if(w==430&&text.Headline=="Пометка Wi-Fi исчезает")await shot("dense-"+style,1);
                if(w==480&&text.Kind==CallFinding.Start&&style=="light")await shot("base-480",1);
                if(w==480&&text.Headline=="Обрыв разговора по Wi-Fi"&&text.Advice.StartsWith("Без Wi-Fi не прошёл исходящий. По Wi-Fi не прошёл входящий. Без Wi-Fi слышно"))
                    await shot("full-"+style,1);
            }
            Lab.Log($"Calls {style} {w} {h} viewport {min:F1}–{max:F1} delta {max-min:F1}");
            movement=Math.Max(movement,max-min);
        }
        Lab.Log($"Call views {total}, unreachable {clipped}, results {states.Count}");
        Lab.Require(clipped==0&&states.Count>=40,"result visible while answering");
        Lab.Require(movement<=1,"scroll viewport stable for all results");
        sheet.Dismiss();
    }
    async Task CallShare(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        resize(480,550);
        ShowCallCheck();await wait(180);
        ActionButton? Button(string name)=>BookVisual<ActionButton>(sheet).SingleOrDefault(b=>AutomationProperties.GetName(b)==name);
        ComboBox Box(string name)=>BookVisual<ComboBox>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        var copy=Button("Скопировать");
        Lab.Require(copy is {IsEnabled:false},"no empty report");
        var badge=Box("Пометка Wi-Fi у оператора");
        Box("Сотовая сеть · вызовы").SelectedIndex=2;
        Box("Сотовая сеть · звук").SelectedIndex=3;
        badge.SelectedIndex=4;
        Box("Звонок по Wi-Fi · вызовы").SelectedIndex=1;
        Box("Звонок по Wi-Fi · звук").SelectedIndex=1;
        click(copy!);await wait(65);
        Lab.Require(Button("Скопировано")==copy&&sent.Single().Replace("\r","")==
            "Проверка звонков · SIM 1 · ответы пользователя\nСотовая сеть — Только входящий\nЗвук без Wi-Fi — Слышно в одну сторону\nВызовы по Wi-Fi — Есть пометка Wi-Fi\nЧерез Wi-Fi — Оба проходят\nЗвук по Wi-Fi — Слышно хорошо","selected answers only");
        await shot("copy",1);
        click(Button("SIM 2")!);
        Lab.Require(Button("Скопировать") is {IsEnabled:false},"nothing from previous line");
        badge.SelectedIndex=3;
        publishToClipboard=_=>throw new System.Runtime.InteropServices.COMException("PRIVATE-CANARY");
        click(copy!);await wait(60);
        Lab.Require(Button("Буфер занят")==copy&&sent.Count==1&&!BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("PRIVATE")),"clipboard retry, no internal message");
        publishToClipboard=sent.Add;click(copy!);
        Lab.Require(sent.Count==2&&sent[1].Replace("\r","")=="Проверка звонков · SIM 2 · ответы пользователя\nВызовы по Wi-Fi — Пометка исчезает","one answer, no other SIM");
        click(Button("SIM 1")!);
        badge.SelectedIndex=1;
        click(copy!);
        Lab.Require(sent.Count==3&&!sent[2].Contains("Звук по Wi-Fi")&&!sent[2].Contains("Через Wi-Fi")&&sent[2].Contains("Сотовая сеть"),"old observations not copied");
        click(Button("Сбросить ответы")!);
        Lab.Require(Button("Скопировать") is {IsEnabled:false}&&reads==fake.readAttempts,"clear and no queries");
        sheet.Dismiss();
    }
    static void CallPriority()
    {
        int tests=0,bad=0;
        for(int a=0;a<5;a++)
        for(int b=0;b<5;b++)
        for(int mark=0;mark<5;mark++)
        {
            var s=new CallCheck().Set(CallField.Cellular,a).Set(CallField.Mark,mark).Set(CallField.Wireless,b);
            int w=mark==4?b:0;
            string t=s.Evaluate().Headline;
            void Expect(string what){tests++;if(!t.Contains(what))bad++;}
            if(a==4&&w==0)Expect("Без Wi-Fi оба");
            if(a==0&&w==4)Expect("По Wi-Fi оба");
            if(a==4&&w==4)Expect("обоих режимах");
            if((a==2&&w==3)||(a==3&&w==2))Expect("разные вызовы");
            else if(a is 2 or 3||w is 2 or 3)
            {
                Expect((a is 2 or 3?a:w)==3?"не прошёл входящий":"не прошёл исходящий");
                Expect(a==w?"В обеих сетях":a is 2 or 3?"Без Wi-Fi":"По Wi-Fi");
            }
        }
        for(int a=0;a<=4;a++)
        for(int b=0;b<=4;b++)
        {
            var s=new CallCheck().Set(CallField.Mark,4).Set(CallField.Cellular,1).Set(CallField.Wireless,1)
                .Set(CallField.CellularAudio,a).Set(CallField.WirelessAudio,b);
            if(a!=4&&b!=4)continue;
            tests++;
            if(!s.Evaluate().Headline.Contains("Обрыв разговора "+(a==b?"в обоих режимах":a==4?"без Wi-Fi":"по Wi-Fi")))bad++;
        }
        var lost=new HashSet<CallCheck>();int overlooked=0,comparisons=0;
        for(int c=0;c<5;c++)for(int w=0;w<5;w++)for(int m=0;m<5;m++)
        for(int a=0;a<5;a++)for(int b=0;b<5;b++)
        {
            var sample=new CallCheck().Set(CallField.Cellular,c).Set(CallField.Mark,m).Set(CallField.Wireless,w)
                .Set(CallField.CellularAudio,a).Set(CallField.WirelessAudio,b);
            if((sample.CellularAudio!=CallSound.Dropped&&sample.WirelessAudio!=CallSound.Dropped)||!lost.Add(sample))continue;
            var outcome=sample.Evaluate();
            if(outcome.Kind!=CallFinding.Interrupted)overlooked++;
            if(outcome.Kind is CallFinding.CompareCell or CallFinding.CompareWifi)comparisons++;
            if(outcome.Kind==CallFinding.Interrupted)
            {
                string where=sample.CellularAudio==sample.WirelessAudio?"в обоих режимах":
                    sample.CellularAudio==CallSound.Dropped?"без Wi-Fi":"по Wi-Fi";
                if(!outcome.Headline.Contains(where)||!outcome.Advice.Contains("Повторите"))bad++;
                if(sample.Cellular==CallDirection.Neither&&!outcome.Advice.Contains("Без Wi-Fi"))bad++;
                if(sample.Wireless==CallDirection.Neither&&!outcome.Advice.Contains("По Wi-Fi"))bad++;
                if(sample.Cellular==CallDirection.IncomingOnly&&!outcome.Advice.Contains("Без Wi-Fi не прошёл исходящий"))bad++;
                if(sample.Cellular==CallDirection.OutgoingOnly&&!outcome.Advice.Contains("Без Wi-Fi не прошёл входящий"))bad++;
                if(sample.Wireless==CallDirection.IncomingOnly&&!outcome.Advice.Contains("По Wi-Fi не прошёл исходящий"))bad++;
                if(sample.Wireless==CallDirection.OutgoingOnly&&!outcome.Advice.Contains("По Wi-Fi не прошёл входящий"))bad++;
            }
        }
        Lab.Log($"Interrupted {lost.Count}, hidden {overlooked}, compared {comparisons}");
        Lab.Require(lost.Count==105&&overlooked==0&&comparisons==0,"all user-reported dropped calls retained");
        Lab.Log($"Checks {tests} misleading {bad}");
        Lab.Require(bad==0,"call directions and disconnections");
    }
    static void CallLogic()
    {
        var kinds=new HashSet<CallFinding>();
        var states=new HashSet<CallCheck>();
        int tests=0;
        foreach(var c in Enum.GetValues<CallDirection>())
        foreach(var ca in Enum.GetValues<CallSound>())
        foreach(var m in Enum.GetValues<WifiIndicator>())
        foreach(var w in Enum.GetValues<CallDirection>())
        foreach(var wa in Enum.GetValues<CallSound>())
        {
            var s=new CallCheck().Set(CallField.Cellular,(int)c).Set(CallField.CellularAudio,(int)ca)
                .Set(CallField.Mark,(int)m).Set(CallField.Wireless,(int)w).Set(CallField.WirelessAudio,(int)wa);
            var result=s.Evaluate();
            kinds.Add(result.Kind);states.Add(s);tests++;
            if(m!=WifiIndicator.Present&&(s.Wireless!=default||s.WirelessAudio!=default||
                result.Kind is CallFinding.CompareWifi or CallFinding.CompareCell or CallFinding.BothClear or CallFinding.BothPoor))
                throw new Exception("ineligible Wi-Fi conclusion");
            if(result.Kind==CallFinding.BothClear&&
               (c!=CallDirection.Both||w!=c||ca!=CallSound.Clear||wa!=ca))throw new Exception("unearned success");
            if((!CallCheck.Connected(c)&&s.CellularAudio!=default)||(!CallCheck.Connected(w)&&s.WirelessAudio!=default))
                throw new Exception("audio without call");
            foreach(var field in Enum.GetValues<CallField>())
                if(s.Set(field,s.Index(field))!=s||s.Set(field,int.MinValue)!=s||s.Set(field,int.MaxValue)!=s)
                    throw new Exception("invalid index or no-op changed state");
            if(s.Set(CallField.Mark,0).WirelessAudio!=default||s.Set(CallField.Cellular,0).CellularAudio!=default)
                throw new Exception("stale sound");
        }
        int checks=0,returned=0;
        foreach(var state in states)
        foreach(var exit in Enum.GetValues<ExitObservation>())
        foreach(var back in Enum.GetValues<ReturnObservation>())
        {
            var walk=new WifiWalk().WithExit((int)exit).WithReturn((int)back);
            bool eligible=state.Mark==WifiIndicator.Present&&state.Wireless is CallDirection.Both or CallDirection.IncomingOnly or CallDirection.OutgoingOnly;
            bool outside=eligible&&exit!=ExitObservation.Unknown;
            bool returning=eligible&&exit==ExitObservation.Continued&&back!=ReturnObservation.Unknown;
            if((exit!=ExitObservation.Continued&&walk.Back!=ReturnObservation.Unknown)||walk.WithExit(0).Back!=ReturnObservation.Unknown||
                walk.WithReturn(int.MaxValue)!=walk||walk.WithExit(-1)!=walk||walk.Advice.Length<30)throw new Exception("ineligible walk");
            foreach(int line in new[]{0,1,2,3})
            {
                string text=CallReport(line,state,WifiSituation.BetweenRooms,walk);
                bool allowed=line==1||line==2;
                if(text.Contains("Выход из зоны Wi-Fi — ")!=(allowed&&outside)||
                    text.Contains("Возврат в зону Wi-Fi — ")!=(allowed&&returning)||
                    text.Contains("Условия — ")!=(allowed&&state.CanLocalize)||text.Contains(walk.Advice)||
                    text.Contains("SIM "+(3-line))||!allowed&&text!="")throw new Exception("cross-line Wi-Fi walk");
                if(returning&&allowed)returned++;
                checks++;
            }
        }
        Lab.Log($"Wi-Fi walks · {checks} facts checked, {returned} included both parts");
        Lab.Require(checks>10000&&returned>0,"closed observation set across all calls and line numbers");
        int gaps=0,hiddenGaps=0,unrated=0,comparisons=0;
        foreach(var sample in states)
        {
            if(sample.CellularAudio!=CallSound.Intermittent&&sample.WirelessAudio!=CallSound.Intermittent)continue;
            gaps++;
            var result=sample.Evaluate();
            string diagnosis=result.Headline+" "+result.Advice;
            if(!diagnosis.Contains("пропада",StringComparison.OrdinalIgnoreCase))hiddenGaps++;
            if(result.Kind is CallFinding.CompareCell or CallFinding.CompareWifi or CallFinding.BothClear)
            {
                comparisons++;
                if(sample.Cellular!=CallDirection.Both||sample.Wireless!=CallDirection.Both||
                   (result.Kind==CallFinding.CompareCell?sample.CellularAudio:sample.WirelessAudio)!=CallSound.Clear)unrated++;
            }
        }
        Lab.Log($"Speech gaps {gaps}, hidden {hiddenGaps}, compared {comparisons}, unreliable {unrated}");
        Lab.Require(gaps==105&&hiddenGaps==0&&comparisons==2&&unrated==0,"intermittent sound and reliable comparison");
        int incomplete=0,hiddenFailure=0,unnamed=0,noncomparable=0;
        foreach(var sample in states)
        {
            var result=sample.Evaluate();
            string diagnosis=result.Headline+" "+result.Advice;
            bool failedCell=sample.Cellular==CallDirection.Neither;
            bool failedWifi=sample.Wireless==CallDirection.Neither;
            bool partial=sample.Cellular is CallDirection.IncomingOnly or CallDirection.OutgoingOnly||
                         sample.Wireless is CallDirection.IncomingOnly or CallDirection.OutgoingOnly;
            if(partial&&(failedCell||failedWifi))
            {
                incomplete++;
                if(!diagnosis.Contains((failedCell?"Без":"По")+" Wi-Fi нет соединения"))hiddenFailure++;
            }
            if(result.Kind is CallFinding.CompareCell or CallFinding.CompareWifi&&
               (sample.Cellular!=CallDirection.Both||sample.Wireless!=CallDirection.Both))noncomparable++;
            if(result.Kind==CallFinding.Rate)
            {
                string missing=sample.CellularAudio==sample.WirelessAudio?"в обоих режимах":
                    sample.CellularAudio==CallSound.Unchecked?"без Wi-Fi":"по Wi-Fi";
                if(!result.Advice.Contains(missing))unnamed++;
            }
        }
        Lab.Log($"Incomplete calls {incomplete}, hidden failure {hiddenFailure}, missing rating {unnamed}, incomparable {noncomparable}");
        Lab.Require(incomplete==20&&hiddenFailure==0&&unnamed==0&&noncomparable==0,"missing evidence identified");
        int one=0,combined=0,hidden=0,winner=0;
        foreach(var sample in states)
        {
            if(sample.CellularAudio!=CallSound.OneWay&&sample.WirelessAudio!=CallSound.OneWay)continue;
            var result=sample.Evaluate();
            string diagnosis=result.Headline+" "+result.Advice;
            one++;
            if(sample.CellularAudio==CallSound.Dropped||sample.WirelessAudio==CallSound.Dropped)combined++;
            string path=sample.CellularAudio==sample.WirelessAudio?"в обоих режимах":
                sample.CellularAudio==CallSound.OneWay?"без Wi-Fi":"по Wi-Fi";
            if(!diagnosis.Contains("в одну сторону")||
                (result.Kind==CallFinding.Interrupted?!result.Advice.Contains(path+" слышно в одну сторону",StringComparison.OrdinalIgnoreCase):
                result.Kind!=CallFinding.OneWay||!result.Headline.Contains(path)))hidden++;
            if(result.Kind is CallFinding.CompareCell or CallFinding.CompareWifi or CallFinding.BothClear)winner++;
        }
        Lab.Log($"One-way {one} including dropped {combined}, hidden {hidden}, compared {winner}");
        Lab.Require(one==105&&combined==18&&hidden==0&&winner==0,"one way does not imply a usable call");
        Lab.Log($"Call inputs {tests}, distinct states {states.Count}, findings {kinds.Count}");
        Lab.Require(tests==3125&&states.Count==357&&kinds.Count==Enum.GetValues<CallFinding>().Length,"bounded call states and every outcome");
    }
}
#endif
