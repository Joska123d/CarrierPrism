#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task FaqChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                         Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var all=Faq.Find("").Items;
        Lab.Require(all.Length==34&&all.DistinctBy(e=>e.Id).Count()==all.Length,"complete FAQ and unique IDs");
        foreach(var a in all)
        {
            Lab.Require(a.QuestionRu.EndsWith('?')&&a.QuestionEn.EndsWith('?')&&
                        a.AnswerRu.Length>60&&a.AnswerEn.Length>60&&!a.AnswerEn.Any(c=>c is >= 'А' and <= 'я'),
                        "FAQ in two languages "+a.Id);
            foreach(var text in new[]{a.QuestionRu,a.QuestionEn})
                Lab.Require(Faq.Find(text).Items.FirstOrDefault()?.Id==a.Id,"FAQ title search "+text);
        }
        foreach(var (query,id) in new (string,string)[]{
            ("мщцшаш","service"),("wi‑fi","service"),("не видит","usb"),("Две SIM","lines"),
            ("73.0.0","history"),("airlift","airlift"),("восстановить заводской","return"),
            ("бета rc","preview"),("резервная копия","backup"),("приоритет","priority"),
            ("eSIM","lines"),("StartCheck","windows"),("отправить 4PDA","support"),
            ("offline","offline"),("verify zip","zip"),("USB disconnected","reboot"),
            ("нет переключателя volte","volte"),("airplane mode","wificheck"),
            ("не приходят sms","smswifi"),("Wi-Fi Calling work abroad","roaming"),
            ("0861","voicemail"),("visual voicemail","visualmail"),
            ("t2 EVS","evs"),("обновить настройки оператора","carrierupdate"),
            ("IMESSAGE","imessage"),("привязка после сброса","reset"),
            ("нет смс","smswifi"),("смс по вай фай","smswifi"),("горячая точка","hotspot"),("tethering","hotspot"),("пароль VPN","networkreset"),
            ("N79","radio"),("обратная связь","support"),("feedback","support")})
            Lab.Require(Faq.Find(query).Items.FirstOrDefault()?.Id==id,"FAQ search "+query);
        Lab.Require(Faq.Find("???").Items.Length==0&&Faq.Find(new string('щ',150)).Items.Length==0&&
                    Faq.Find("USB unknown_99988").Items.Length==0&&Faq.Find("мщцшаш").Layout&&
                    !Faq.Find("USB").Layout&&Faq.Find(" \t ").Items.Length==Faq.Count,"FAQ handles unknown and empty input");
        var priorEnglish=Locale.English;var savedPlan=plan.ToArray();
        var counts=(fake.readAttempts,fake.onlineCalls,fake.saveAttempts,fake.storageWrites);
        ActionButton[] Questions()=>BookVisual<ActionButton>(sheet).Where(b=>b.Name=="FaqQuestion"&&b.IsVisible).ToArray();
        bool Contains(string text)=>BookVisual<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text.Contains(text));
        Activate();Navigate(Section.Wizard);
        try
        {
            foreach(var (lang,width,height,appearance) in new[]{
                ("ru",1180,882,"light"),("en",1110,810,"dark"),("ru",430,551,"dark"),("en",490,585,"light")})
            {
                Locale.SetLanguage(lang);theme(appearance,false,false);resize(width,height);await wait(230);
                if(width==1180)
                {
                    var faq=BookVisual<ActionButton>(setupPage).Single(b=>b.IsVisible&&b.Name=="OpenFaq");
                    faq.BringIntoView();await wait(80);click(faq);
                }
                else if(width==1110)
                {
                    Press(this,Key.F1);await wait(120);
                    var faq=BookVisual<ActionButton>(sheet).Single(b=>b.IsVisible&&b.Name=="OpenFaq");
                    click(faq);
                }
                else Press(this,Key.F1,true);
                await wait(210);
                var input=BookVisual<TextBox>(sheet).Single(b=>b.IsVisible&&b.Name=="SearchBox");
                Lab.Require(sheet.Active&&sheet.Title==FaqTitle&&Questions().Length==Faq.Count&&input.IsKeyboardFocused&&
                    Contains(RiskTitle)&&Contains(RiskText)&&Contains(all[0].Answer(lang=="en"))==(height>=640),"FAQ layout, warning and focus "+width);
                Lab.Require(BookVisual<Border>(sheet).Count(b=>b.Name=="DeviceRisk"&&b.IsVisible)==1,
                    "FAQ warning visible once");
                await shot("faq-"+lang+"-"+width,1);
                var first=Questions()[0];
                if(height<640)
                {
                    click(first);await wait(150);
                    Lab.Require(Contains(all[0].Answer(lang=="en")),"first answer opens on compact screen");
                }
                click(first);await wait(90);
                Lab.Require(!Contains(all[0].Answer(lang=="en")),"collapse current answer");
                var other=Questions()[1];click(other);await wait(135);
                Lab.Require(Contains(all[1].Answer(lang=="en")),"open adjacent answer");
                input.Focus();input.Text="AirLift";await wait(170);
                Lab.Require(Questions().Length==1&&Contains(all.Single(e=>e.Id=="airlift").Answer(lang=="en")),"single hit opens");
                input.Text="мщцшаш";await wait(130);
                Lab.Require(input.Text=="мщцшаш"&&Equals(Questions()[0].Tag,"service")&&input.IsKeyboardFocused,"alternate layout");
                Press(input,Key.Enter);await wait(130);
                Lab.Require(Contains(all.Single(e=>e.Id=="service").Answer(lang=="en")),"Enter opens best answer");
                ActionButton Control(string id)=>BookVisual<ActionButton>(sheet).Single(b=>b.Name==id);
                var contact=Control("FaqFeedbackTab");
                var back=Control("FaqQuestionsTab");
                var copy=Control("FeedbackCopy");
                var oldSend=submitClipboard;
                string copied="";int copyCount=0;
                try
                {
                    publishToClipboard=text=>{copied=text;copyCount++;};
                    var selectedAnswer=all.Single(e=>e.Id=="service").Answer(lang=="en");
                    Lab.Require(!copy.IsVisible&&sheet.Title==FaqTitle,"copy is hidden on questions");
                    contact.BringIntoView();await wait(85);click(contact);await wait(220);
                    var review=BookVisual<TextBlock>(sheet).Single(t=>t.Name=="FeedbackSummary");
                    string expected=(lastProblem??SupportReport.Session(connected?.Target)).InLanguage(lang=="en");
                    Lab.Require(sheet.Title==FeedbackTitle&&sheet.OwnsCommand(copy)&&copy.IsVisible&&
                                !input.IsVisible&&Questions().Length==0&&review.IsVisible&&review.Text==expected&&
                                AutomationProperties.GetHelpText(copy)==expected&&copyCount==0&&
                                Control("FeedbackTopic").IsVisible&&Control("FeedbackLog").IsVisible,
                                "Feedback tab shows only the approved local preview "+width);
                    await shot("feedback-"+lang+"-"+width,1);
                    review.Text="unexpected content";
                    click(copy);await wait(70);
                    Lab.Require(copyCount==0&&review.Text==expected,"repair before copying changed review");
                    click(copy);await wait(75);
                    Lab.Require(copied==expected&&copyCount==1,"explicit copy of displayed report");
                    back.BringIntoView();await wait(50);click(back);await wait(160);
                    Lab.Require(sheet.Title==FaqTitle&&input.IsVisible&&input.IsKeyboardFocused&&input.Text=="мщцшаш"&&
                                Contains(selectedAnswer)&&!copy.IsVisible,"FAQ preserves query, selection and focus on return");
                    copy.RaiseEvent(new RoutedEventArgs(ActionButton.ClickEvent,copy));
                    Lab.Require(copyCount==1,"hidden feedback action inert");
                    input.Text="n79";await wait(90);
                    Lab.Require(Questions().Length==1&&Contains(all.Single(e=>e.Id=="radio").Answer(lang=="en")),
                                "5G single result expanded");
                    input.Text="iMessage";await wait(105);
                    Lab.Require(Questions().Any(b=>Equals(b.Tag,"imessage")),"activation is searchable");
                }
                finally{submitClipboard=oldSend;}
                input.Focus();input.Text="QQQ777qqq";await wait(95);
                Lab.Require(Questions().Length==0&&Contains(lang=="en"?"No matches":"Совпадений нет"),"old answer removed");
                input.Clear();await wait(100);
                Lab.Require(Questions().Length==all.Length&&Contains(all[0].Answer(lang=="en"))==(height>=640),"all questions after clearing");
                if(width==1180)
                {
                    Press(input,Key.Tab,true);await wait(135);
                    Lab.Require(sheet.Title==FeedbackTitle&&contact.IsKeyboardFocused&&copy.IsVisible,
                                "keyboard can reach feedback without tabbing through 34 rows");
                    Press(contact,Key.Tab,true);await wait(135);
                    Lab.Require(sheet.Title==FaqTitle&&input.IsKeyboardFocused,"keyboard returns to search");
                }
                sheet.Dismiss();await wait(115);
                if(width==1180||width==1110)
                {
                    Navigate(Section.About);await wait(195);
                    var direct=BookVisual<ActionButton>(this).Single(b=>b.Name=="OpenFeedback"&&b.IsVisible);
                    direct.BringIntoView();await wait(145);click(direct);await wait(210);
                    Lab.Require(sheet.Title==FeedbackTitle&&Control("FeedbackCopy").IsVisible,
                                "About opens feedback directly");
                    var openLog=Control("FeedbackLog");
                    openLog.BringIntoView();await wait(80);click(openLog);await wait(165);
                    Lab.Require(current==Section.Journal&&!sheet.Active,"feedback opens log");
                    Navigate(Section.Wizard);await wait(145);
                    openLog.RaiseEvent(new RoutedEventArgs(ActionButton.ClickEvent,openLog));
                    Lab.Require(current==Section.Wizard&&!sheet.Active,"stale button cannot navigate");
                }
            }
        }
        finally{Locale.SetLanguage(priorEnglish?"en":"ru");}
        sheet.ShowContent("QA",Ui.Stack(),[Ui.Btn("OK")],critical:true);
        ShowFaq();Press(this,Key.F1,true);await wait(90);
        Lab.Require(sheet.Critical&&sheet.Title=="QA","FAQ cannot replace a confirmation");
        sheet.Dismiss();
        Lab.Require(plan.SequenceEqual(savedPlan)&&counts==(fake.readAttempts,fake.onlineCalls,fake.saveAttempts,fake.storageWrites),
            "FAQ never changes plan, downloads or reads a device");
    }
}
#endif
