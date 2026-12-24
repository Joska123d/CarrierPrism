#if QA
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task DetailFreshness(Func<int,Task> wait)
    {
        Navigate(Section.Profiles);
        var saved=connected!;
        var chosen=profiles.Model.Rows.First(x=>x.Name=="Ufone_pk");
        profiles.Reset();
        profiles.Select(chosen);
        await wait(240);
        Lab.Require(attachedDetails&&profiles.Selected==chosen,"selected detail attached");
        var entry=chosen.Data;
        bool Shows(string text)=>BookVisual<TextBlock>(inspectorBody).Any(t=>t.Text.Contains(text));
        void SetOperator(string title,string mnc)
        {
            connected=saved with{Lines=new(saved.Lines){[slot]=saved.Lines[slot] with{Operator=title,Mcc="250",Mnc=mnc}}};
            RenderDetail();
        }
        try
        {
            SetOperator("T2","20");
            Lab.Require(!Shows("о пропущенных входящих"),"no other network warning");
            SetOperator("Билайн","99");
            Lab.Require(Shows("о пропущенных входящих"),"same slot new operator warning");
            SetOperator("МегаФон","02");
            Lab.Require(!Shows("о пропущенных входящих"),"old operator warning removed");
            var facts=entry with{State="cloud",PreviewFacts=true,Original=false,
                Features=new(){["Приоритет звонков"]="A",["VoWiFi"]="B"}};
            void Replace(PackageData data){chosen.Replace(data);RenderDetail();}
            Replace(facts);
            Lab.Require(Shows("Пакет ещё не сохранён"),"catalog preview available");
            var body=inspectorBody.Child;
            Replace(facts with{Features=new(){["VoWiFi"]="B",["Приоритет звонков"]="A"}});
            Lab.Require(ReferenceEquals(body,inspectorBody.Child),"equivalent map preserves focus");
            Replace(facts with{Features=new(){["Приоритет звонков"]="A\nVoWiFi=B"}});
            Lab.Require(!ReferenceEquals(body,inspectorBody.Child),"delimiter value not a map");
            Replace(facts);
            Replace(facts with{PreviewFacts=false});
            Lab.Require(!Shows("Пакет ещё не сохранён")&&Shows("Скачайте этот пакет"),"preview revoked");
            Replace(facts);
            var baseline=inspectorBody.Child;
            long allocated=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<80;i++)RenderDetail();
            Lab.Log("DETAIL steady average "+(GC.GetAllocatedBytesForCurrentThread()-allocated)/80);
            Lab.Require(ReferenceEquals(baseline,inspectorBody.Child),"stable detail preserved");
        }
        finally
        {
            connected=saved;
            chosen.Replace(entry);RenderDetail();
        }
        Lab.Require(connected==saved&&profiles.Selected==chosen&&chosen.Data==entry,"original state restored");
    }
}
#endif
