using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    SupportReport? lastProblem;
    ActionButton journalCopy=null!;
    readonly TextBlock supportHeading=Text("",14,"Ink",true,true);
    readonly TextBlock supportSummary=Text("",13,"Secondary",false,true);
    bool shortJournal;
    const string CopyTitle="Скопировать сводку";
    const string CopyHint="Сводку можно сразу вставить на 4PDA. В ней нет номеров телефонов, идентификаторов SIM и устройства, путей и строк журнала.";

    SupportReport RememberProblem(SupportReport report,bool background=false)
    {
        if(!background||lastProblem==null)
        {
            lastProblem=report;
            if(current==Section.Journal)UpdateSupport();
        }
        return report;
    }
    void UpdateSupport()
    {
        if(journalCopy==null)return;
        var report=lastProblem??SupportReport.Session(connected?.Target);
        supportHeading.Text=lastProblem==null?"Сводка для 4PDA":
            shortJournal?"Последняя проблема":"Последняя проблема за сеанс · "+report.Stage;
        supportSummary.Text=shortJournal?lastProblem?.Stage??"Без личных данных":
            "Можно сразу отправить на 4PDA. Без личных данных и текста журнала.";
        if(journalCopy.Tag is SupportReport old&&old.Text==report.Text)return;
        journalCopy.Tag=report;
        SetButton(journalCopy,CopyTitle,"copy");
        journalCopy.Hint(report.Text);
    }

#if QA
    // QA never accesses the user's clipboard. Simulate a busy clipboard too.
    Action<System.Windows.DataObject> submitClipboard=_=>throw new InvalidOperationException("Set up a test clipboard");
    Action<string> publishToClipboard
    {
        set=>submitClipboard=data=>value(data.GetText(TextDataFormat.UnicodeText));
    }
#else
    static void submitClipboard(System.Windows.DataObject data)=>Clipboard.SetDataObject(data,true);
#endif
    ActionButton CopyReportButton(SupportReport report,bool primary=false)
    {
        var b=Btn(CopyTitle,icon:"copy",style:primary?"Primary":"Basic").Hint(report.Text);
        b.Tag=report;
        AutomationProperties.SetLiveSetting(b,AutomationLiveSetting.Polite);
        int sequence=0;
        b.Click+=async(_,_)=>
        {
            if(closed||closing||!b.IsVisible||!b.IsEnabled||b.Tag is not SupportReport snapshot)return;
            if(ReferenceEquals(b,journalCopy))
            {
                if(current!=Section.Journal||sheet.Active)return;
            }
            else if(!sheet.OwnsCommand(b))return;
            var attempt=++sequence;
            // Keep the footer stable while the feedback is shorter than the label.
            if(b.ActualWidth>0)b.MinWidth=b.ActualWidth;
            bool copied=TryCopy(snapshot.Text);
            SetButton(b,copied?"Скопировано":"Не скопировано",copied?"verified":"warning");
            b.Hint(copied?snapshot.Text:"Буфер обмена недоступен. Повторите копирование перед вставкой.");
            await Task.Delay(copied?2200:4000);
            if(attempt!=sequence||!ReferenceEquals(b.Tag,snapshot))return;
            SetButton(b,CopyTitle,"copy");
            b.Hint(snapshot.Text);
        };
        return b;
    }
    void ExplainProblem(string title,string localDetail,SupportReport report)
    {
        var close=Btn("Понятно",sheet.Dismiss,style:"Primary");
        var content=Stack(Body(localDetail,14,"Secondary"),Body(CopyHint,12.8,"Muted").Pad(0,14));
        sheet.ShowContent(title,content,[CopyReportButton(report),close],"warning",570,focus:close);
    }
    Border SupportBar()
    {
        var bar=Cols(0,-1,0);
        var shield=bar.Put(Box("shield","Accent","Tint",38,20).Pad(0,0,13));
        var info=bar.Put(Stack(supportHeading,supportSummary.Pad(0,3)),1);
        info.VerticalAlignment=VerticalAlignment.Center;
        journalCopy=bar.Put(CopyReportButton(SupportReport.Session(null),true).Pad(14),2);
        journalCopy.VerticalAlignment=VerticalAlignment.Center;
        bar.SizeChanged+=(_,_)=>shield.Show(bar.ActualWidth>=660);
        UpdateSupport();
        return Card(bar,16,"Surface",14,"Frame");
    }
}
