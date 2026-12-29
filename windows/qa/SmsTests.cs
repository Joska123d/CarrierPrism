#if QA
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task WizardMessages(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();
        publishToClipboard=sent.Add;
        Navigate(Section.Wizard);MinWidth=430;MinHeight=425;
        foreach(var (line,n) in new[]{("kTwo",2),("kOne",1)})
        {
            theme(n==1?"dark":"light",false,false);resize(n==1?475:1160,n==1?648:875);
            await wait(145);SetupLine(line);click(setupActions["Wifi"]);await wait(90);
            Lab.Require(!setupActions.ContainsKey("checkSms"),"no unrelated SMS link");
            click(setupActions["wishSms"]);await wait(130);
            var old=setupActions.GetValueOrDefault("checkSms");
            (old??setupActions["wishSms"]).BringIntoView();await wait(110);
            await shot("hint-"+n,1);
            Lab.Require(old!=null&&old.IsEnabled&&AtStage(old).Height>=31,"check SMS for selected SIM");
            click(old!);await wait(160);
            var kind=BookVisual<ComboBox>(sheet).Single(c=>AutomationProperties.GetName(c)=="SMS · Тип сообщения");
            Lab.Require(kind.IsVisible&&kind.SelectedIndex==0,"SMS view without prefilled answers");
            kind.SelectedIndex=1;await wait(80);
            BookVisual<ComboBox>(sheet).Single(c=>AutomationProperties.GetName(c)=="SMS · Без Wi-Fi · входящее").SelectedIndex=1;
            await wait(85);await shot($"survey-{n}",1);
            click(BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)=="Скопировать"));
            Lab.Require(sent.Last().StartsWith("Проверка SMS · SIM "+n),"report for active SIM "+n);
            sheet.Dismiss();await wait(160);
            click(setupActions["wishSms"]);await wait(120);
            click(old!);await wait(90);
            Lab.Require(!sheet.Active&&!setupActions.ContainsKey("checkSms")&&setupStep==1&&slot==line,
                "second click removes check and old button cannot reopen");
        }
        Lab.Require(reads==fake.readAttempts&&plan.Count==0&&sent.Count==2,"local checks only");
    }

    async Task TestTabs(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        theme("dark",false,false);
        ShowCallCheck();await wait(150);
        string[] labels=["Wi-Fi и сотовая сеть","Проверить VoLTE","Проверить SMS"];
        var tabs=labels.Select(name=>BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)==name)).ToArray();
        int failures=0;
        foreach(int width in new[]{430,461,490,540,601,740,818,1350,565,430})
        {
            resize(width,width==430?425:645);await wait(110);
            var scroll=Ui.Parent<ScrollViewer>(tabs[0])!;
            scroll.ScrollToHome();await wait(90);
            var boxes=tabs.Select(AtStage).ToArray();
            bool aligned=boxes.All(r=>!r.IsEmpty&&r.Height>=27&&r.Width>=44)&&boxes.Max(r=>r.Top)-boxes.Min(r=>r.Top)<1.1;
            Lab.Log($"Tabs {width} {aligned} {string.Join(" | ",boxes)}");
            if(!aligned)failures++;
            if(width is 430 or 1350)await shot("survey-"+width,1);
            for(int i=0;i<tabs.Length;i++)
            {
                click(tabs[i]);await wait(50);
                Lab.Require(AutomationProperties.GetName(tabs[i])==labels[i]&&tabs[i].ChoiceIndicator&&
                    tabs.Count(t=>t.ChoiceIndicator)==1,"one active tab "+i);
            }
        }
        Lab.Require(failures==0,"all three tabs on one line "+failures);
        sheet.Dismiss();
    }

    async Task SmsPanel(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();
        var before=plan.ToArray();
        publishToClipboard=sent.Add;
        ActionButton Button(string name)=>BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)==name);
        ComboBox Pick(string name)=>BookVisual<ComboBox>(sheet).Single(c=>AutomationProperties.GetName(c)=="SMS · "+name);
        string Visible()=>string.Join(" ",BookVisual<TextBlock>(sheet).Where(x=>x.IsVisible).Select(x=>x.Text));
        resize(1240,880);
        ShowCallCheck();await wait(140);
        Lab.Require(sheet.Title=="Звонки и SMS"&&!BookVisual<ComboBox>(sheet).Any(x=>
            AutomationProperties.GetName(x).StartsWith("SMS · ")),"SMS editor is lazy");
        BookVisual<ComboBox>(sheet).Single(x=>AutomationProperties.GetName(x)=="Сотовая сеть · вызовы").SelectedIndex=2;
        click(Button("Проверить SMS"));await wait(145);
        var kind=Pick("Тип сообщения");var signal=Pick("Условия при Wi-Fi");
        var cellIn=Pick("Без Wi-Fi · входящее");var cellOut=Pick("Без Wi-Fi · исходящее");
        var wifiIn=Pick("При Wi-Fi · входящее");var wifiOut=Pick("При Wi-Fi · исходящее");
        var copy=Button("Скопировать");
        Lab.Require(kind.IsVisible&&!signal.IsVisible&&!copy.IsEnabled,"empty SMS report despite cellular calls");
        kind.SelectedIndex=2;await wait(50);
        Lab.Require(!wifiOut.IsVisible&&Visible().Contains("RCS"),"green does not imply SMS");
        kind.SelectedIndex=1;cellIn.SelectedIndex=1;cellOut.SelectedIndex=1;
        Lab.Require(!wifiIn.IsEnabled&&signal.IsVisible,"select network condition first");
        signal.SelectedIndex=1;wifiIn.SelectedIndex=1;wifiOut.SelectedIndex=3;await wait(105);
        Lab.Require(Visible().Contains("пришло позже"),"late delivery classified");
        await shot("deferred",1);
        wifiIn.SelectedIndex=2;await wait(65);
        Lab.Require(Visible().Contains("Нет входящего SMS")&&Visible().Contains("Исходящее дошло после возврата"),
            "outgoing delay must not hide missing incoming");
        wifiOut.SelectedIndex=2;wifiIn.SelectedIndex=3;await wait(65);
        Lab.Require(Visible().Contains("Нет исходящего SMS")&&Visible().Contains("Входящее дошло после возврата"),
            "incoming delay must not hide missing outgoing");
        await shot("sms-both-issues",1);
        wifiOut.SelectedIndex=3;await wait(55);
        Lab.Require(Visible().Contains("Оба SMS пришли позже"),"two delayed messages are distinct from a single delay");
        wifiIn.SelectedIndex=1;await wait(45);
        click(copy);
        Lab.Require(sent.Count==1&&sent[0].StartsWith("Проверка SMS · SIM 1")&&
            sent[0].Contains("При Wi-Fi · исходящее — Доставлено после возврата сети")&&
            !sent[0].Contains("звонков")&&!sent[0].Contains("SIM 2"),"copy only SMS from active SIM");
        click(Button("SIM 2"));await wait(60);
        Lab.Require(kind.SelectedIndex==0&&!signal.IsVisible&&!copy.IsEnabled,"new SIM no prior results");
        kind.SelectedIndex=5;await wait(70);
        Lab.Require(Visible().Contains("24")&&!wifiIn.IsVisible,"activation guidance");
        click(copy);
        Lab.Require(sent.Count==2&&sent[1].Contains("SIM 2")&&!sent[1].Contains("входящее")&&
            !sent[1].Contains("1")&&!sent[1].Contains("24"),"no other line or diagnosis copied");
        click(Button("SIM 1"));await wait(80);
        Lab.Require(wifiOut.SelectedIndex==3&&cellIn.SelectedIndex==1,"back to prior line");
        signal.SelectedIndex=2;
        Lab.Require(wifiIn.SelectedIndex==0&&wifiOut.SelectedIndex==0&&cellIn.SelectedIndex==1,
            "network context resets both wireless observations only");
        wifiIn.SelectedIndex=1;wifiOut.SelectedIndex=1;
        Lab.Require(Visible().Contains("Доступны обе сети"),"coexisting networks are ambiguous");
        signal.SelectedIndex=1;wifiIn.SelectedIndex=1;wifiOut.SelectedIndex=1;await wait(110);
        Lab.Require(Visible().Contains("Оба SMS дошли"),"positive only with complete evidence");
        await shot("personal",1);
        click(Button("Проверить VoLTE"));await wait(100);
        Lab.Require(!kind.IsVisible&&!Visible().Contains("Оба SMS дошли"),"hidden results cannot mix");
        click(Button("Проверить SMS"));await wait(100);
        click(Button("Сбросить ответы"));await wait(65);
        Lab.Require(!copy.IsEnabled&&kind.SelectedIndex==0&&!cellIn.IsVisible,"reset this SIM");
        click(Button("Wi-Fi и сотовая сеть"));await wait(105);
        Lab.Require(!copy.IsEnabled,"reset clears both kinds of this line");
        click(Button("SIM 2"));click(Button("Проверить SMS"));await wait(135);
        Lab.Require(kind.SelectedIndex==5&&Visible().Contains("24"),"other SIM preserved");
        theme("dark",false,false);resize(510,640);await wait(210);
        await shot("activation",1);
        click(Button("Готово"));await wait(100);
        ShowCallCheck();await wait(140);
        click(Button("SIM 2"));click(Button("Проверить SMS"));await wait(110);
        Lab.Require(Pick("Тип сообщения").SelectedIndex==0&&!Button("Скопировать").IsEnabled&&
            reads==fake.readAttempts&&before.SequenceEqual(plan)&&fake.answer=="","no persistence, device request or plan");
        sheet.Dismiss();
    }

    async Task SmsFit(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        ShowCallCheck();await wait(140);
        ActionButton Button(string name)=>BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)==name);
        click(Button("Проверить SMS"));await wait(120);
        var order=new[]{"Тип сообщения","Условия при Wi-Fi","Без Wi-Fi · входящее","Без Wi-Fi · исходящее",
            "При Wi-Fi · входящее","При Wi-Fi · исходящее"};
        var boxes=order.Select(x=>BookVisual<ComboBox>(sheet).Single(c=>AutomationProperties.GetName(c)=="SMS · "+x)).ToArray();
        var copy=Button("Скопировать");var done=Button("Готово");
        var frame=Ui.Parent<ScrollViewer>(boxes[0])!;
        var states=new Dictionary<SmsFinding,SmsObservation>();
        for(int k=0;k<6;k++)for(int s=0;s<5;s++)for(int i=0;i<3;i++)for(int o=0;o<3;o++)
        for(int a=0;a<4;a++)for(int b=0;b<4;b++)
        {
            var reading=new SmsObservation().Set(SmsField.Kind,k).Set(SmsField.Signal,s)
                .Set(SmsField.CellIn,i).Set(SmsField.CellOut,o).Set(SmsField.WifiIn,a).Set(SmsField.WifiOut,b);
            states.TryAdd(reading.Evaluate(),reading);
        }
        int total=0,bad=0,labels=0;double movement=0;
        foreach(var (w,h) in new[]{(430,425),(495,570),(535,720),(622,665),(710,595),(788,710),(860,790),(1240,880)})
        foreach(var style in new[]{"light","dark"})
        {
            resize(w,h);theme(style,true,false);await wait(150);
            double min=double.MaxValue,max=0;
            foreach(var (key,reading) in states)
            {
                foreach(var field in Enum.GetValues<SmsField>())boxes[(int)field].SelectedIndex=reading.Index(field);
                sheet.UpdateLayout();
                var report=SmsGuide.Explain(key);
                var hint=BookVisual<TextBlock>(sheet).Single(t=>t.Text==report.Advice&&t.IsVisible);
                var header=BookVisual<TextBlock>(sheet).Single(t=>t.Text.EndsWith("·   "+report.Title)&&t.IsVisible);
                total++;
                if(AtStage(hint).Bottom>Math.Min(AtStage(copy).Top,AtStage(done).Top)||
                    AtStage(header).Bottom>AtStage(hint).Top+1||AtStage(frame).Bottom>AtStage(header).Top+1||
                    AtStage(copy).IntersectsWith(AtStage(done))||AtStage(done).Bottom>ActualHeight||
                    frame.ViewportHeight<117||!FitsText(hint)||!FitsText(header))
                {
                    if(++bad<=4)Lab.Log($"SMS geometry {w} {key} {frame.ViewportHeight:F1} {AtStage(hint)}");
                }
                foreach(var box in boxes.Where(x=>x.IsVisible))
                    foreach(var label in BookVisual<TextBlock>(box).Where(t=>t.IsVisible&&t.Text.Length>2))
                        if(!FitsText(label)&&++labels<=5)Lab.Log($"Cut SMS {w} {key} {label.Text}");
                min=Math.Min(min,frame.ViewportHeight);max=Math.Max(max,frame.ViewportHeight);
                if(key==SmsFinding.Activation&&w==430||key==SmsFinding.Deferred&&w==710)await shot(key+"-"+style,1);
            }
            movement=Math.Max(movement,max-min);
        }
        Lab.Log($"SMS layouts {total}, unreachable {bad}, clipped choices {labels}, maximum shift {movement:F1}");
        Lab.Require(total==16*Enum.GetValues<SmsFinding>().Length&&bad==0&&labels==0&&movement<=1,"stable readable SMS states");
        sheet.Dismiss();
    }

    static void CheckSmsSummary()
    {
        int count=0;var messages=new HashSet<string>();
        var labels=Enum.GetValues<SmsFinding>().Select(SmsGuide.Explain).ToArray();
        Lab.Require(labels.All(x=>x.Title.Length>=5&&x.Advice.Length>=20)&&
            labels.Distinct().Count()==labels.Length-1,"unique SMS findings with shared getting-started hint");
        Lab.Require(SmsGuide.Explain(SmsFinding.Activation).Advice.Contains("24")&&
            SmsGuide.Explain(SmsFinding.Activation).Advice.Contains("плата")&&
            SmsGuide.Explain(SmsFinding.Service).Advice.Contains("код")&&
            SmsGuide.Explain(SmsFinding.Type).Advice.Contains("RCS"),"cost, codes, green bubble ambiguity");
        foreach(var kind in Enum.GetValues<SmsKind>())foreach(var path in Enum.GetValues<SmsSignal>())
        foreach(int line in new[]{1,2})foreach(int x in new[]{0,1,2})foreach(int y in new[]{0,1,2})
        for(int a=0;a<4;a++)for(int b=0;b<4;b++)
        {
            var result=new SmsObservation().Set(SmsField.Kind,(int)kind).Set(SmsField.Signal,(int)path)
                .Set(SmsField.CellIn,x).Set(SmsField.CellOut,y).Set(SmsField.WifiIn,a).Set(SmsField.WifiOut,b);
            var report=SmsGuide.Summary(line,result);
            if((report.Length==0)!=!result.Any||report.Contains("SIM "+(3-line))||report.Contains("Не проверено")||
                SmsGuide.Summary(0,result)!=""||SmsGuide.Summary(3,result)!=""||
                (report.Contains("При Wi-Fi · входящее")!=(result.WifiIn!=0))||
                (report.Contains("При Wi-Fi · исходящее")!=(result.WifiOut!=0))||
                (report.Contains("Без Wi-Fi · входящее")!=(result.CellIn!=0))||
                (report.Contains("Без Wi-Fi · исходящее")!=(result.CellOut!=0))||
                (report.Contains("после возврата")!=(result.WifiIn==SmsOutcome.Deferred||result.WifiOut==SmsOutcome.Deferred))||
                report.Any(c=>char.IsDigit(c)&&c!='1'&&c!='2'))throw new Exception("inexact SMS summary");
            messages.Add(report);count++;
        }
        Lab.Require(count==8640&&messages.Count==909,"SMS reports · "+count+" inputs · "+messages.Count+" distinct");
    }

    static void CheckSmsConditions()
    {
        int inputs=0;
        var seen=new HashSet<SmsFinding>();
        var valid=new HashSet<SmsObservation>();
        for(int k=0;k<6;k++)for(int s=0;s<5;s++)
        for(int i=0;i<3;i++)for(int o=0;o<3;o++)
        for(int a=0;a<4;a++)for(int b=0;b<4;b++)
        {
            var reading=new SmsObservation().Set(SmsField.Kind,k).Set(SmsField.Signal,s)
                .Set(SmsField.CellIn,i).Set(SmsField.CellOut,o).Set(SmsField.WifiIn,a).Set(SmsField.WifiOut,b);
            var outcome=reading.Evaluate();
            seen.Add(outcome);valid.Add(reading);inputs++;
            if((outcome==SmsFinding.Observed)!=(k==1&&s==1&&i==1&&o==1&&a==1&&b==1))
                throw new Exception("incomplete SMS proof");
            if(k!=1&&(reading.Signal!=0||reading.CellIn!=0||reading.CellOut!=0))
                throw new Exception("not a personal SMS");
            if((k!=1||s is 0 or 4)&&(reading.WifiIn!=0||reading.WifiOut!=0))
                throw new Exception("wrong line reused");
            if(k==1&&s==1&&i!=2&&o!=2)
            {
                if(a==3||b==3)
                {
                    var late=(a,b) switch
                    {
                        (2,3)=>SmsFinding.DelayedOutMissingIn,(3,2)=>SmsFinding.DelayedInMissingOut,
                        (3,3)=>SmsFinding.BothDelayed,_=>SmsFinding.Deferred
                    };
                    if(outcome!=late)throw new Exception("delay and direction");
                }
                else if(outcome is SmsFinding.Deferred or SmsFinding.DelayedOutMissingIn or SmsFinding.DelayedInMissingOut or SmsFinding.BothDelayed)
                    throw new Exception("spurious delay");
                if((a,b)==(2,1)&&outcome!=SmsFinding.Incoming)throw new Exception("incoming");
                if((a,b)==(1,2)&&outcome!=SmsFinding.Outgoing)throw new Exception("outgoing");
                if((a,b)==(2,2)&&outcome!=SmsFinding.Neither)throw new Exception("both failed");
            }
            if(reading.Set(SmsField.Kind,0)!=default||reading.Set(SmsField.Kind,k)!=reading)
                throw new Exception("response lifetime");
            var changed=reading.Set(SmsField.Signal,(s+1)%5);
            if(changed.WifiIn!=0||changed.WifiOut!=0||changed.CellIn!=reading.CellIn||changed.CellOut!=reading.CellOut)
                throw new Exception("wrong context on signal change");
        }
        Lab.Require(inputs==4320&&valid.Count==455&&seen.SetEquals(Enum.GetValues<SmsFinding>()),
            $"SMS entries {inputs}, distinct {valid.Count}, outcomes {seen.Count}");
        foreach(int n in new[]{-1,99,int.MaxValue,int.MinValue})
        {
            var input=new SmsObservation().Set(SmsField.Kind,1).Set(SmsField.Signal,1);
            foreach(var field in Enum.GetValues<SmsField>())
                if(input.Set(field,n).Index(field)!=0)throw new Exception("out of range answer");
            if(input.Set((SmsField)n,1)!=input)throw new Exception("unexpected question");
        }
        Lab.Require(new SmsObservation().Set(SmsField.Kind,1).Set(SmsField.CellIn,3).CellIn==0,
            "deferral limited to a Wi-Fi observation");
    }
}
#endif
