using System.Runtime.CompilerServices;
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
    ScrollViewer? supportPreview;
    bool shortJournal;
    const string CopyTitle="Скопировать сводку";
    const string CopyHint="Сводку можно сразу вставить на 4PDA. В ней нет номеров телефонов, идентификаторов SIM и устройства, путей и строк журнала.";

    sealed class PreviewState
    {
        internal SupportReport? Report;
        internal string Text="";
        internal int Generation;
        internal bool Submitting,English;
    }
    readonly ConditionalWeakTable<ActionButton,PreviewState> previews=new();

    SupportReport RememberProblem(SupportReport report,bool background=false)
    {
        if(!background||lastProblem==null)
        {
            lastProblem=report;
            if(current==Section.Journal)UpdateSupport();
        }
        return report;
    }
    static string CopyLabel=>Locale.Choose(CopyTitle,"Copy summary");
    static void SetPreviewHint(ActionButton button,string text)
    {
        button.Hint(text);
        // Hint() reuses a tooltip when text matches. Repair UI Automation independently.
        AutomationProperties.SetHelpText(button,text);
        if(button.ToolTip is TextBlock tip)Locale.Preserve(tip);
    }
    void SetSupportSource(ActionButton button,SupportReport? report)
    {
        var state=previews.GetOrCreateValue(button);
        state.Report=report;
        state.English=Locale.English;
        state.Text=report?.InLanguage(state.English)??"";
        state.Generation++;
        button.Tag=report; // For UI inspection only. Never read text from Tag.
        SetButton(button,CopyLabel,"copy");
        AutomationProperties.SetItemStatus(button,"");
        SetPreviewHint(button,report==null?Locale.Choose("Дождитесь проверки службы","Wait for the service check"):state.Text);
        if(ReferenceEquals(button,journalCopy))
        {
            supportSummary.Text=state.Text;
            supportPreview?.ScrollToTop();
        }
    }
    void UpdateSupport()
    {
        if(journalCopy==null)return;
        var report=lastProblem??SupportReport.Session(connected?.Target);
        supportHeading.Text=lastProblem==null?Locale.Choose("Сводка для 4PDA","Summary for 4PDA"):
            shortJournal?Locale.Choose("4PDA · Проблема","4PDA · Issue"):Locale.Choose("4PDA · Последняя проблема","4PDA · Last issue");
        if(supportPreview!=null)
        {
            supportPreview.Height=shortJournal?38:76;
            AutomationProperties.SetName(supportPreview,Locale.Choose("Текст сводки для копирования","Summary text to copy"));
        }
        var state=previews.GetOrCreateValue(journalCopy);
        if(state.English==Locale.English&&state.Text==report.InLanguage(Locale.English)&&
           state.Text==supportSummary.Text&&ReferenceEquals(journalCopy.Tag,state.Report)&&
           (lastProblem==null||ReferenceEquals(lastProblem,state.Report)))return;
        SetSupportSource(journalCopy,report);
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
    bool SendSummary(string text)
    {
        if(string.IsNullOrEmpty(text)||text.Contains('\0'))return false;
        try
        {
            var data=new System.Windows.DataObject();
            data.SetText(text,TextDataFormat.UnicodeText);
            if(!data.GetFormats(false).SequenceEqual([DataFormats.UnicodeText])||
               data.GetText(TextDataFormat.UnicodeText)!=text)return false;
            submitClipboard(data);
            return true;
        }
        catch(Exception ex)when(ex is not OutOfMemoryException){return false;}
    }
    ActionButton CopyReportButton(SupportReport report,bool primary=false,TextBlock? review=null)
    {
        var b=Btn(CopyLabel,icon:"copy",style:primary?"Primary":"Basic");
        Locale.Preserve(b);
        var state=previews.GetOrCreateValue(b);
        SetSupportSource(b,report);
        if(review!=null)review.Text=state.Text;
        AutomationProperties.SetLiveSetting(b,AutomationLiveSetting.Polite);
        void Refresh()
        {
            if(ReferenceEquals(b,journalCopy))UpdateSupport();
            else
            {
                SetSupportSource(b,state.Report);
                if(review!=null)review.Text=state.Text;
            }
        }
        b.Loaded+=(_,_)=>{Locale.Changed+=Refresh;Refresh();};
        b.Unloaded+=(_,_)=>{Locale.Changed-=Refresh;state.Generation++;};
        b.Click+=async(_,_)=>
        {
            if(closed||closing||!b.IsVisible||!b.IsEnabled||state.Submitting||state.Report is not {} snapshot)return;
            bool journal=ReferenceEquals(b,journalCopy);
            if(journal)
            {
                if(current!=Section.Journal||sheet.Active)return;
            }
            else if(!sheet.OwnsCommand(b))return;
            var latest=journal||review!=null?lastProblem??SupportReport.Session(connected?.Target):snapshot;
            // A changed issue or display requires a second click. Never
            // copy an unseen replacement, or use display text as input.
            if(state.English!=Locale.English||state.Text!=latest.InLanguage(Locale.English)||
               review!=null&&(!review.IsVisible||review.Text!=state.Text)||
               !ReferenceEquals(b.Tag,snapshot)||journal&&supportSummary.Text!=state.Text||
               b.ToolTip is not TextBlock tip||tip.Text!=state.Text||AutomationProperties.GetHelpText(b)!=state.Text)
            {
                // Source changed after display. Refresh and require a new explicit gesture.
                SetSupportSource(b,latest);
                if(journal)UpdateSupport();
                if(review!=null)review.Text=state.Text;
                SetButton(b,Locale.Choose("Проверьте текст","Review text"),"warning");
                AutomationProperties.SetItemStatus(b,Locale.Choose("Сводка обновлена. Проверьте текст и нажмите ещё раз.",
                    "Summary refreshed. Review it and click again."));
                return;
            }
            int attempt=++state.Generation;
            if(b.ActualWidth>0)b.MinWidth=b.ActualWidth;
            bool copied;
            state.Submitting=true;
            try{copied=SendSummary(state.Text);}
            finally{state.Submitting=false;}
            if(attempt!=state.Generation||closing||closed)return;
            SetButton(b,copied?Locale.Choose("Скопировано","Copied"):Locale.Choose("Не скопировано","Not copied"),
                copied?"verified":"warning");
            AutomationProperties.SetItemStatus(b,copied?Locale.Choose("Скопировано","Copied"):
                Locale.Choose("Буфер обмена недоступен. Повторите копирование перед вставкой.","Clipboard unavailable. Try copying again before pasting."));
            await Task.Delay(copied?2200:4000);
            if(attempt!=state.Generation||closing||closed||!b.IsLoaded)return;
            SetButton(b,CopyLabel,"copy");
            AutomationProperties.SetItemStatus(b,"");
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
        Locale.Preserve(supportHeading);Locale.Preserve(supportSummary);
        supportSummary.LineHeight=18;
        supportPreview=Scroll(supportSummary);
        supportPreview.Focusable=true;
        // The global track sets a 39-DIP minimum thumb, larger than this compact
        // viewport. Keep a visible, draggable thumb for this preview only.
        void AdaptGrip()
        {
            if(Descendant<System.Windows.Controls.Primitives.Track>(supportPreview) is not {} track||
               track.Thumb==null||track.Thumb.MinHeight==14)return;
            track.Resources[SystemParameters.VerticalScrollBarButtonHeightKey]=28d;
            track.Thumb.MinHeight=14;
            track.InvalidateArrange();
        }
        supportPreview.Loaded+=(_,_)=>AdaptGrip();
        supportPreview.ScrollChanged+=(_,_)=>AdaptGrip();
        var info=bar.Put(Stack(supportHeading,supportPreview.Pad(0,3)),1);
        info.VerticalAlignment=VerticalAlignment.Center;
        journalCopy=bar.Put(CopyReportButton(SupportReport.Session(null),true).Pad(14),2);
        journalCopy.VerticalAlignment=VerticalAlignment.Center;
        bar.SizeChanged+=(_,_)=>shield.Show(bar.ActualWidth>=660);
        UpdateSupport();
        return Card(bar,16,"Surface",14,"Frame");
    }
}
