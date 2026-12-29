#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task GlossaryChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var all=ProfileGlossary.All;
        var extra=new[]{ProfileAttribute.Airplane,ProfileAttribute.Listed,ProfileAttribute.Scope,
            ProfileAttribute.Conditions,ProfileAttribute.SpeechGroup,"Режим EVS 1","Режим EVS 8"};
        var labels=Handbook.Examples.Fields.Concat(extra).ToArray();
        Lab.Require(labels.Length==38&&labels.All(field=>ProfileGlossary.ForField(field).Length>0&&
            ProfileGlossary.Label(field,false)==field&&!ProfileGlossary.Label(field,true).Any(c=>c is >= 'А' and <= 'я'))&&
            ProfileGlossary.ForField("unknown field").Length==0&&ProfileGlossary.ForField("Режим EVS 9").Length==0,
            "glossary covers all file rows and additional comparisons without guessing");
        Lab.Require(all.Length>=44&&all.DistinctBy(x=>x.Code).Count()==all.Length&&all.All(t=>
            t.English.Length>0&&t.Russian.Length>0&&t.BodyEn.Length>40&&t.BodyRu.Length>40&&
            t.Source.Length>0&&t.BodyRu.Any(c=>c is >= 'А' and <= 'я')&&!t.BodyEn.Any(c=>c is >= 'А' and <= 'я')),
            "distinct glossary entries, both languages and provenance");
        foreach(bool english in new[]{true,false})
        {
            Lab.Require(all.All(e=>ProfileGlossary.Search(e.Id,english).First()==e&&
                ProfileGlossary.Search(e.Russian,english).Contains(e)&&ProfileGlossary.Search(e.English,english).Contains(e)),
                "search names in both languages and prioritise exact codes");
            foreach(var (query,id) in new[]{("s.w.b.","SWB"),("ипотека xyz",""),("ВАЙ-ФАЙ","VoWiFi"),
                ("баланс","USSD"),("IMS приоритет","IMS"),("точка доступа","APN"),("Evs","EVS"),
                ("super wideband","SWB"),("Wi-Fi calling","VoWiFi"),("сверхширокая","SWB"),("n79","n79")})
            {
                var results=ProfileGlossary.Search(query,english).ToArray();
                Lab.Require(id==""?results.Length==0:results.Any(e=>e.Id==id),"offline lookup "+query);
            }
        }
        var original=plan.ToArray();
        var counts=(fake.readAttempts,fake.onlineCalls,fake.saveAttempts,fake.storageWrites);
        Activate();Navigate(Section.Profiles);
        ActionButton[] Buttons(string name)=>BookVisual<ActionButton>(sheet).Where(b=>b.IsVisible&&b.Name==name).ToArray();
        TextBox SearchBox()=>BookVisual<TextBox>(sheet).Single(b=>b.IsVisible&&b.Name=="SearchBox");
        bool Contains(string value)=>BookVisual<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text.Contains(value));
        void CheckToolbar(string label)
        {
            var title=BookVisual<TextBlock>(glossaryCommand).Single(t=>t.IsVisible&&t.Text==label);
            var position=AtStage(glossaryCommand);
            Lab.Require(FitsText(title)&&position.Left>=AtStage(railToggle).Right+12&&
                position.Right<=AtStage(networkBadge).Left&&AtStage(title).Right<=position.Right&&
                System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(glossaryCommand),
                "labeled glossary fits between navigation and network controls");
        }
        resize(760,660);await wait(150);
        CheckToolbar("Словарь терминов");
        foreach(var (width,height) in new[]{(1110,793),(430,551)})
        {
            resize(width,height);theme(width==430?"dark":"light",false,false);await wait(150);
            if(width==430)Press(this,Key.D,true);
            else
            {
                Lab.Require(glossaryCommand.IsVisible,"glossary toolbar shortcut visible");
                CheckToolbar("Словарь терминов");
                click(glossaryCommand);
            }
            await wait(180);
            var input=SearchBox();
            Lab.Require(sheet.Active&&sheet.Title==GlossaryCaption&&input.IsKeyboardFocused&&
                Buttons("GlossaryTerm").Length==all.Length,"search focus and full list");
            input.Text="IMS";await wait(85);
            var ims=all.Single(x=>x.Id=="IMS");
            Lab.Require(Equals(Buttons("GlossaryTerm")[0].Tag,"IMS")&&Contains(ims.Explanation(Locale.English)),
                "exact term opens a definition");
            await shot("glossary-"+width,1);
            var lang=BookVisual<ActionButton>(sheet).Single(b=>Equals(b.Content,Locale.English?"Русский":"English"));
            click(lang);await wait(100);
            Lab.Require(input.Text=="IMS"&&Contains(ims.Explanation(!Locale.English))&&
                !Contains(ims.Explanation(Locale.English)),"read in the other language without changing settings");
            click(lang);await wait(65);
            input.Text="нетсовпадений404";await wait(50);
            Lab.Require(Buttons("GlossaryTerm").Length==0,"empty results do not leave stale definitions");
            input.Text="SWB";await wait(60);
            Press(input,Key.Enter);await wait(75);
            var first=Buttons("GlossaryTerm")[0];
            Lab.Require(first.IsKeyboardFocused&&Contains(all.Single(t=>t.Id=="SWB").Explanation(Locale.English)),
                "Enter focuses an expanded first match");
            click(first);await wait(50);
            Lab.Require(!Contains(all.Single(t=>t.Id=="SWB").Explanation(Locale.English)),"second click collapses");
            Press(first,Key.F,true);await wait(50);Press(input,Key.Escape);await wait(55);
            Lab.Require(input.IsKeyboardFocused&&input.Text==""&&Buttons("GlossaryTerm").Length==all.Length,
                "Ctrl F then Escape resets the list");
            Press(input,Key.Escape);await wait(85);
            Lab.Require(!sheet.Active&&current==Section.Profiles,"glossary dismisses to the same section");
        }
        resize(900,760);await wait(100);
        Press(this,Key.F1);await wait(95);
        var open=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==GlossaryCaption);
        click(open);await wait(105);
        Lab.Require(sheet.Title==GlossaryCaption&&SearchBox().IsKeyboardFocused,"keyboard help opens glossary");
        sheet.Dismiss();await wait(100);
        var row=profiles.Model.Rows.First(x=>x.CanCompare&&x.Data.Features.Count>0);
        profiles.Select(row);
        ViewProfile(profiles,row);await wait(175);
        string previous=sheet.Title;
        var search=SearchBox();search.Text="USSD";await wait(95);
        var field=Buttons("GlossaryField").Single(b=>AutomationProperties.GetName(b).Contains("USSD"));
        field.BringIntoView();await wait(100);click(field);await wait(200);
        var ussd=all.Single(t=>t.Id=="USSD");
        Lab.Require(sheet.Title==previous&&search.Text=="USSD"&&Contains(ussd.Explanation(Locale.English)),
            "inline definition keeps profile and filters");
        await shot("glossary-profile",1);
        click(field);await wait(60);
        Lab.Require(!Contains(ussd.Explanation(Locale.English))&&search.Text=="USSD","collapse preserves filter");
        sheet.Dismiss();await wait(100);
        bool priorEnglish=Locale.English;
        try
        {
            Locale.SetLanguage("en");
            theme("light",false,false);resize(1100,800);await wait(140);
            CheckToolbar("Glossary of terms");
            Press(this,Key.D,true);await wait(160);
            var searchEn=SearchBox();searchEn.Text="SWB";await wait(85);
            var swb=all.Single(t=>t.Id=="SWB");
            Lab.Require(sheet.Title=="Glossary"&&Contains(swb.English)&&Contains(swb.BodyEn),
                "English UI shows English terms without a second language selection");
            await shot("glossary-en",1);
            var other=BookVisual<ActionButton>(sheet).Single(b=>Equals(b.Content,"Русский"));
            click(other);await wait(120);
            Lab.Require(Contains(swb.Russian)&&Contains(swb.BodyRu)&&Locale.English,"explicit Russian entry survives English presentation");
            sheet.Dismiss();await wait(100);
            Press(this,Key.F1);await wait(115);
            Lab.Require(sheet.Title=="Keyboard shortcuts"&&Contains("Open the offline glossary"),"English shortcut help");
            await shot("glossary-keys-en",1);
            sheet.Dismiss();await wait(100);
            Navigate(Section.Library);await wait(135);BookHelp();await wait(140);
            Lab.Require(Contains("Understand a setting")&&Contains("Search the archive"),"English guide help");
            await shot("glossary-guide-en",1);
            sheet.Dismiss();await wait(100);
            Navigate(Section.Profiles);await wait(135);ViewProfile(profiles,row);await wait(155);
            var query=SearchBox();query.Text="personal hotspot";await wait(90);
            var link=Buttons("GlossaryField").Single(b=>AutomationProperties.GetName(b).Contains("Personal Hotspot"));
            link.BringIntoView();await wait(80);click(link);await wait(195);
            Lab.Require(Contains(all.Single(t=>t.Id=="hotspot").BodyEn)&&query.Text=="personal hotspot",
                "English search and inline explanation");
            await shot("glossary-profile-en",1);
            sheet.Dismiss();await wait(100);
        }
        finally{Locale.SetLanguage(priorEnglish?"en":"ru");}
        sheet.ShowContent("QA",Ui.Stack(),[Ui.Btn("OK")],critical:true);
        ShowGlossary("USSD");await wait(90);
        Lab.Require(sheet.Critical&&sheet.Title=="QA","glossary never replaces a pending decision");
        sheet.Dismiss();
        Lab.Require(plan.SequenceEqual(original)&&counts==(fake.readAttempts,fake.onlineCalls,fake.saveAttempts,fake.storageWrites),
            "definitions require no adapter, changes or downloads");
    }
}
#endif
