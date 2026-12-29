#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task JournalSpace(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Journal);resize(430,425);theme("light",false,false);await wait(180);
        for(int i=1;i<=27;i++)Record($"Пакет {i} проверен");
        await wait(140);
        int failures=0;
        double low=double.MaxValue,high=0;
        string sent="";publishToClipboard=t=>sent=t;
        foreach(var op in new[]{"","app_release","delete_profiles","return_files","versions","inventory","reset","updates","catalog"})
        {
            if(op!="")RememberProblem(SupportReport.Issue(op,connected!.Target,"access"));
            await wait(95);
            double h=logView.ViewportHeight;
            low=Math.Min(h,low);high=Math.Max(h,high);
            Lab.Log($"Log {op} viewport {h:F1}, label {supportHeading.ActualHeight:F1}, copy {journalCopy.ActualWidth:F1}");
            if(h<114||AtStage(journalCopy).Width<journalCopy.ActualWidth-1||
               AtStage(supportHeading).Height<supportHeading.ActualHeight-1)failures++;
            if(op==""||op=="app_release")await shot(op==""?"session":"issue",1);
            click(journalCopy);await wait(55);
            Lab.Require(sent==((SupportReport)journalCopy.Tag).Text&&logView.ViewportHeight==h,"no jump while copying "+op);
        }
        resize(1240,425);theme("dark",false,false);await wait(160);await shot("wide",1);
        Lab.Log($"Log low {low:F1}, high {high:F1}, wide {logView.ViewportHeight:F1}");
        Lab.Require(logView.ViewportHeight>=114&&high-low<1.1&&failures==0,"stable room for journal on short displays");
    }

    async Task ArchiveConsistency(Demo fake,Func<int,Task> wait,Action<ButtonBase> click)
    {
        Navigate(Section.Journal);await wait(180);
        fake.sampleHistory=[new("09:10:11","Прежнее событие","warn")];
        click(logTabs[2]);await wait(160);
        Lab.Require(visible.Count==1&&exportLog.IsEnabled,"archive has public action after read");
        busy=true;
        try
        {
            await FetchHistory();
            Lab.Require(visible.Count==0&&!exportLog.IsEnabled&&archiveDeferred&&logEmpty.Text.Contains("завершения"),
                "deferred archive cannot export previous rows");
        }
        finally{busy=false;}
        fake.sampleHistory=[new("10:10:10","Первое","info"),null!,new(null!,"Второе",null!),
            new("03:04:05",null!,"error"),new("Email@example.invalid","Третье","unknown")];
        var refresh=FetchHistory();
        Lab.Require(!exportLog.IsEnabled&&visible.Count==0,"no export while loading");
        await refresh;
        Lab.Require(visible.Count==4&&exportLog.IsEnabled&&visible[3].Kind=="warn"&&visible[3].Text.EndsWith("2")&&
            visible[1].Time=="—"&&visible[2].Time=="—"&&visible[2].Kind=="info",
            "bad archive members isolated and counted");
        fake.sampleHistory=[null!];await FetchHistory();
        Lab.Require(visible.Count==0&&!exportLog.IsEnabled&&logEmpty.Text.Contains("целых"),"empty damaged file");
        fake.sampleHistory=Enumerable.Repeat(new ArchiveLine("02:01:03","Лишнее","info"),901).ToArray();
        await FetchHistory();
        Lab.Require(visible.Count==0&&!exportLog.IsEnabled,"oversize archive rejected");
        fake.sampleHistory=[new("10:10:10","Новое","info")];
        refresh=FetchHistory();click(logTabs[0]);await refresh;
        Lab.Require(logPage==0&&visible.All(x=>x.Text!="Новое"),"late archive cannot overwrite session");
        click(logTabs[2]);await wait(160);
        Lab.Require(visible.Count==1&&visible[0].Text=="Новое"&&exportLog.IsEnabled,"valid retry after partial results");
    }

    async Task JournalChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Check(bool state,string message)=>Lab.Require(state,"journal: "+message);
        Navigate(Section.Journal);resize(920,675);await wait(300);
        bool paired=false;
        for(int i=0;i<4&&!paired;i++)
        {
            string note="Проверка каталога "+i;
            string time=Now();int before=recent.Count;
            Record(note+"  ");Record("  "+note+"  ");Record(" \t ");
            Record(note,"warn");
            if(Now()!=time)continue;
            paired=true;
            Check(recent.Count==before+2&&recent[^2].Text==note&&recent[^1].Kind=="warn",
                "spaces on the same message ignored while an alert is still visible");
        }
        Check(paired,"compared in one second");
        for(int i=1;i<=90;i++)Record($"Сверка с Apple · пакет {i} из 220","warn");
        await wait(340);
        Check(logUnread==0&&followLog&&!accentLog,"tail stays clean");
        logView.ScrollToVerticalOffset(logView.ScrollableHeight*0.52);await wait(165);
        double y=logView.VerticalOffset,button=toLatest.ActualWidth,width=logView.ViewportWidth;
        for(int i=91;i<=99;i++)Record($"Сверка с Apple · пакет {i} из 220");
        await wait(210);
        Check(!followLog&&logUnread==9&&logNote.Text.EndsWith("Новых — 9")&&accentLog&&
            Math.Abs(logView.VerticalOffset-y)<1&&toLatest.ActualWidth==button&&width==logView.ViewportWidth,
            "counter does not shift rows or controls");
        await shot("new-lines",1);
        click(toLatest);await wait(170);
        Check(followLog&&logUnread==0&&!accentLog&&!toLatest.IsEnabled&&logNote.Text.EndsWith("Текущий сеанс"),
            "button marks latest as read");
        click(logTabs[1]);
        findLog.Text="СвЕрКа с Apple";
        await wait(300);
        logView.ScrollToTop();await wait(200);
        Record("Другой пакет","error");
        Record("Сверка с Apple · состояние");
        Record("Сверка с Apple · нужен интернет","warn");
        Record("Сверка с Apple · нет сети","error");
        await wait(200);
        Check(!followLog&&logUnread==2&&visible.Count==92&&logNote.Text.EndsWith("Новых — 2"),
            "count matches search and problems only");
        logView.ScrollToEnd();await wait(180);
        Check(followLog&&logUnread==0&&!accentLog,"manual return to bottom clears the count");
        logView.ScrollToTop();await wait(120);
        Record("Сверка с Apple · проверьте сеть","error");await wait(80);
        Check(logUnread==1,"reports second pause");
        findLog.Text="СвЕрКа с Apple · проверьте сеть";await wait(180);
        Check(logUnread==0&&visible.Count==1&&!toLatest.IsEnabled,"new search resets pending status");
        findLog.Text="";click(logTabs[0]);await wait(230);
        logView.ScrollToTop();await wait(120);
        Record("Обновление архива");await wait(140);
        click(logTabs[2]);await wait(410);
        int archive=visible.Count;
        for(int i=0;i<1810;i++)Record($"Список пакетов {i}");
        await wait(280);
        Check(logUnread==0&&visible.Count==archive&&logNote.Text.EndsWith("Сохранённый журнал"),
            "saved history never inherits session messages");
        click(logTabs[0]);await wait(400);
        logView.ScrollToVerticalOffset(logView.ScrollableHeight*0.74);await wait(220);
        var anchor=(FrameworkElement)logLines.Children[740];
        y=anchor.TranslatePoint(new Point(),logView).Y;
        for(int i=0;i<225;i++)Record($"Обновление кеша {i}");
        await wait(440);
        Check(logUnread==225&&Math.Abs(anchor.TranslatePoint(new Point(),logView).Y-y)<2&&
            visible.Count<=LogViewLimit&&logLines.Children.Count==visible.Count,"counts through two buffer trims without moving the reader");
        theme("dark",false,false);resize(849,616);await wait(330);
        Check(logUnread==225&&!followLog&&logNote.ActualHeight<=25&&toLatest.ActualWidth==button,
            "compact theme keeps footer on one line");
        await shot("paused",1);
    }
}
#endif
