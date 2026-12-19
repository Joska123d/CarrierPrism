using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.IO;
using System.Text;
using Microsoft.Win32;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// Render journal lines incrementally. A new message follows the end only if
// the reader was there already, never while dragging or scrolling upwards.
internal sealed partial class ShellWindow
{
    readonly List<ArchiveLine> recent=[];
    readonly StackPanel logLines=Stack();
    readonly List<ArchiveLine> visible=[];
    readonly ActionButton[] logTabs=new ActionButton[3];
    readonly TextBlock logNote=Text("",13,"Muted",true);
    readonly TextBlock logEmpty=Text("",14,"Muted",false,true).Center();
    ScrollViewer logView=null!;
    TextBox findLog=null!;
    ActionButton exportLog=null!,toLatest=null!;
    ArchiveLine[] history=[];
    int logPage,shown;
    bool logPending,logStarted,tailScheduled;
    string logError="";
    static string Now()=>DateTime.Now.ToString("HH:mm:ss");
    void Record(string text,string kind="info")
    {
        if(string.IsNullOrWhiteSpace(text))return;
        if(recent.Count>0 && recent[^1].Text==text&&recent[^1].Kind==kind&&recent[^1].Time==Now())return;
        recent.Add(new ArchiveLine(Now(),text.Trim(),kind));
        if(recent.Count>1600){recent.RemoveRange(0,200);shown=Math.Max(0,shown-200);}
        if(current==Section.Journal&&logPage!=2)AppendLog();
    }
    UIElement MakeJournal()
    {
        exportLog=Btn("Сохранить журнал",ExportJournal,"download","Basic")
            .Hint("Сохранить видимые события в файл для себя. Для отправки на 4PDA используйте «Скопировать сводку».");
        pageButtons[Section.Journal]=exportLog;
        var body=Rows(0,-1,0);
        var bar=body.Put(Cols(-1,0).Pad(14,14,16,12));
        var tabs=bar.Put(Line());
        for(int i=0;i<3;i++)
        {
            var id=i;
            logTabs[i]=tabs.Put(Btn(new[]{"Сеанс","Проблемы","Архив"}[i],()=>{
                logPage=id;RenderLog();if(id==2)_=FetchHistory();
            },style:"FilterButton").Pad(0,0,4));
        }
        var find=bar.Put(Search("Поиск по событиям",out findLog,_=>RenderLog()),1);
        bar.SizeChanged+=(_,_)=>
        {
            find.Width=bar.ActualWidth<500?140:bar.ActualWidth<590?165:bar.ActualWidth<800?220:280;
            foreach(var tab in logTabs)
                if(bar.ActualWidth<500)tab.Padding=new Thickness(6,5,6,5);
                else tab.ClearValue(PaddingProperty);
        };
        body.Put(Divider(),0,0).VerticalAlignment=VerticalAlignment.Bottom;
        logView=body.Put(Scroll(logLines,true).Pad(18,0,5),0,1);
        body.Put(logEmpty.Pad(20,15,20,20),0,1);
        var baseRow=body.Put(Cols(-1,0).Pad(18,8,15,8),0,2);
        baseRow.Put(logNote);
        baseRow.Put(toLatest=Btn("К последним",()=>logView.ScrollToEnd(),"down","QuietButton").Ink("AccentInk"),1);
        toLatest.IsEnabled=false;
        logView.ScrollChanged+=(_,_)=>toLatest.IsEnabled=logView.ScrollableHeight-logView.VerticalOffset>3;
        body.Put(Divider(),0,2).VerticalAlignment=VerticalAlignment.Top;
        var page=Rows(0,-1);
        page.Put(SupportBar().Pad(0,0,0,12));
        page.Put(Card(body),0,1);
        return page;
    }
    async Task FetchHistory()
    {
        archiveDeferred=busy||!ready;
        if(!ready||busy||closing||logPending)
        {
            if(!ready)logError="Архив будет доступен после запуска модуля.";
            else if(busy)logError="Архив обновится после завершения операции.";
            UpdateJournalStatus();return;
        }
        logPending=true;logError="";UpdateJournalStatus();
        try{history=await bridge.Call<ArchiveLine[]>("journal");}
        catch(Exception e)
        {
            history=[];
            logError=ExplainError(e);
            RememberProblem(SupportReport.Failure("journal",null,e));
        }
        finally{logPending=false;}
        if(!closing&&logPage==2)RenderLog();
    }
    void JournalOpened()
    {
        UpdateSupport();
        if(!logStarted)RenderLog();
        else if(logPage==2)_=FetchHistory();
        else AppendLog();
    }
    void RenderLog()
    {
        logStarted=true;shown=0;
        for(int i=0;i<3;i++)OnOff(logTabs[i],i==logPage);
        logLines.Children.Clear();visible.Clear();
        AppendLog(true);
    }
    void AppendLog(bool fresh=false)
    {
        if(logView==null)return;
        IReadOnlyList<ArchiveLine> records=logPage==2?history:recent;
        string search=findLog.Text.Trim();
        bool follow=fresh || logView.ScrollableHeight-logView.VerticalOffset<3;
        int from=Math.Min(shown,records.Count);
        if(fresh||shown==0)from=Math.Max(0,records.Count-900);
        for(int i=from;i<records.Count;i++)
        {
            var e=records[i];
            if(logPage==1&&e.Kind is not ("error" or "warn"))continue;
            string time=e.Time;
            if(time.Length>9&&DateTimeOffset.TryParse(time,out var date))time=date.LocalDateTime.ToString("dd.MM.yyyy HH:mm");
            if(search!=""&&!e.Text.Contains(search,StringComparison.OrdinalIgnoreCase)&&
                !time.Contains(search)&&!e.Time.Contains(search))continue;
            visible.Add(e);
            var row=Cols(logPage==2?135:80,29,-1);
            string tone=e.Kind switch{"error"=>"Danger","warn"=>"Warning","good"=>"Good",_=>"Secondary"};
            string icon=e.Kind switch{"error" or "warn"=>"warning","good"=>"verified",_=>"info"};
            row.Put(Text(time,12.5,"Muted").Pad(0,10,5,10));
            row.Put(Glyph(icon,16,tone=="Secondary"?"Muted":tone),1);
            row.Put(Body(e.Text,13.4,tone).Pad(0,10,9,10),2);
            row.Put(Divider(),0,0,3).VerticalAlignment=VerticalAlignment.Bottom;
            logLines.Put(row);
        }
        shown=records.Count;
        if(visible.Count>1000&&follow)
        {
            int amount=visible.Count-900;
            visible.RemoveRange(0,amount);logLines.Children.RemoveRange(0,amount);
        }
        if(follow&&!tailScheduled)
        {
            long movement=SmoothScroll.Epoch(logView);
            tailScheduled=true;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
                tailScheduled=false;
                if(current==Section.Journal&&movement==SmoothScroll.Epoch(logView)&&!SmoothScroll.Running(logView))logView.ScrollToEnd();
            });
        }
        UpdateJournalStatus();
    }
    void UpdateJournalStatus()
    {
        logNote.Text=$"Событий — {visible.Count}   ·   "+(logPage==2?"Сохранённый журнал":"Текущий сеанс");
        logEmpty.Show(visible.Count==0);
        logEmpty.Text=logPage==2&&logPending?"Читаем сохранённые события…":logPage==2&&logError!=""?logError:findLog.Text.Length>0?"Событий не найдено":
            logPage==1?"Ошибок и предупреждений за этот сеанс нет":"Событий пока нет";
        exportLog.IsEnabled=visible.Count>0&&!writing;
    }
    void ExportJournal()
    {
        if(writing||visible.Count==0)return;
        var text=string.Join(Environment.NewLine,visible.Select(record=>$"{record.Time}   {record.Text}"));
        var dialog=new SaveFileDialog {DefaultExt="txt",Filter="Текстовый документ (*.txt)|*.txt",
            Title="Сохранить журнал для себя · для 4PDA используйте сводку",FileName=$"CarrierPrism-{DateTime.Now:yyyyMMdd-HHmmss}.txt",OverwritePrompt=true,AddExtension=true};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            File.WriteAllText(dialog.FileName,text,new UTF8Encoding(true));
            if(!busy)strip.Idle("Видимые события сохранены","Good");
        }
        catch(Exception ex){ExplainProblem("Не удалось сохранить журнал",ExplainError(ex),RememberProblem(SupportReport.Failure("journal",null,ex)));}
    }
}
