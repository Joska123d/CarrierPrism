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
        Lab.Require(all.Length>=20&&all.DistinctBy(e=>e.Id).Count()==all.Length,"complete FAQ and unique IDs");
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
            ("offline","offline"),("verify zip","zip"),("USB disconnected","reboot")})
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
                input.Focus();input.Text="QQQ777qqq";await wait(95);
                Lab.Require(Questions().Length==0&&Contains(lang=="en"?"No matches":"Совпадений нет"),"old answer removed");
                input.Clear();await wait(100);
                Lab.Require(Questions().Length==all.Length&&Contains(all[0].Answer(lang=="en"))==(height>=640),"all questions after clearing");
                sheet.Dismiss();await wait(115);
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
