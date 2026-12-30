using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.IO;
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
    bool logPending,logStarted,tailScheduled,followLog=true;
    int logEvicted,logUnread;
    bool accentLog;
    const int LogViewLimit=1000;
    double pendingTrim;
    int trimGeneration;
    string logError="";
    static string Now()=>DateTime.Now.ToString("HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
    void Record(string text,string kind="info")
    {
        if(string.IsNullOrWhiteSpace(text))return;
        text=text.Trim();
        string time=Now();
        if(recent.Count>0&&recent[^1].Text==text&&recent[^1].Kind==kind&&recent[^1].Time==time)return;
        recent.Add(new ArchiveLine(time,text,kind));
        if(recent.Count>1600)
        {
            // Eviction in the live buffer must never modify the archive cursor.
            if(logPage!=2&&shown>0)
            {
                var old=new HashSet<ArchiveLine>(recent.Take(200),ReferenceEqualityComparer.Instance);
                while(logEvicted<visible.Count&&old.Contains(visible[logEvicted]))logEvicted++;
                shown=Math.Max(0,shown-200);
            }
            recent.RemoveRange(0,200);
        }
        if(current==Section.Journal&&logPage!=2)AppendLog();
    }
    UIElement MakeJournal()
    {
        exportLog=Btn("Сохранить журнал",ExportJournal,"download","Basic")
            .Hint("В файл попадут только время, тип и тема видимых событий. Для ответа на 4PDA можно скопировать краткую сводку.");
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
        Locale.Preserve(logNote);
        logNote.Loaded+=(_,_)=>{Locale.Changed+=UpdateJournalStatus;UpdateJournalStatus();};
        logNote.Unloaded+=(_,_)=>Locale.Changed-=UpdateJournalStatus;
        baseRow.Put(toLatest=Btn("К последним",FollowLog,"down","QuietButton").Ink("AccentInk"),1);
        toLatest.IsEnabled=false;
        logView.ScrollChanged+=(_,e)=>{
            if(e.OriginalSource!=logView)return;
            bool end=logView.ScrollableHeight-logView.VerticalOffset<=3;
            toLatest.IsEnabled=!end;
            bool layout=e.ExtentHeightChange!=0||e.ViewportHeightChange!=0||e.ViewportWidthChange!=0;
            if(end||(!layout&&e.VerticalChange!=0)||SmoothScroll.Running(logView)||logView.IsMouseCaptureWithin)
                followLog=end;
            else if(layout&&followLog)ScheduleLogEnd();
            if(end&&logUnread!=0)ClearJournalCount();
        };
        body.Put(Divider(),0,2).VerticalAlignment=VerticalAlignment.Top;
        var page=Rows(0,-1);
        var summary=page.Put(SupportBar().Pad(0,0,0,12));
        page.Put(Card(body),0,1);
        // A new problem must not shrink a short viewport or move the event
        // being read. Include room for a two-line operation in either state.
        page.SizeChanged+=(_,e)=>{
            bool shortView=e.NewSize.Height<370;
            if(shortJournal==shortView)return;
            shortJournal=shortView;
            summary.MinHeight=shortView?72:0;
            summary.Padding=shortView?new Thickness(11,5,11,5):new Thickness(16);
            summary.Margin=new Thickness(0,0,0,shortView?6:12);
            bar.Margin=shortView?new Thickness(12,5,13,5):new Thickness(14,14,16,12);
            baseRow.Margin=shortView?new Thickness(14,2,12,2):new Thickness(18,8,15,8);
            UpdateSupport();
        };
        return page;
    }
    void ClearJournalCount()
    {
        if(logUnread==0)return;
        logUnread=0;
        UpdateJournalStatus();
    }
    void FollowLog()
    {
        SmoothScroll.Cancel(logView);
        ++trimGeneration;pendingTrim=0;
        followLog=true;
        ClearJournalCount();
        logView.ScrollToEnd();
        ScheduleLogEnd();
    }
    void ScheduleLogEnd()
    {
        if(tailScheduled||current!=Section.Journal||SmoothScroll.Running(logView)||logView.IsMouseCaptureWithin)return;
        long movement=SmoothScroll.Epoch(logView);
        tailScheduled=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
            tailScheduled=false;
            if(current==Section.Journal&&followLog&&movement==SmoothScroll.Epoch(logView)&&
                !SmoothScroll.Running(logView)&&!logView.IsMouseCaptureWithin)logView.ScrollToEnd();
        });
    }
    void TrimJournal(int amount)
    {
        if(amount<=0)return;
        // Keep the same line on screen even when the oldest rows expire.
        // Batch removals before the next layout and never compete with user input.
        if(!followLog&&!SmoothScroll.Running(logView)&&!logView.IsMouseCaptureWithin)
        {
            for(int i=0;i<amount;i++)
                pendingTrim+=((FrameworkElement)logLines.Children[i]).ActualHeight;
            var epoch=SmoothScroll.Epoch(logView);
            var stamp=++trimGeneration;
            double offset=Math.Max(0,logView.VerticalOffset-pendingTrim);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{
                if(stamp!=trimGeneration)return;
                pendingTrim=0;
                if(current==Section.Journal&&!followLog&&epoch==SmoothScroll.Epoch(logView)&&
                    !SmoothScroll.Running(logView)&&!logView.IsMouseCaptureWithin)logView.ScrollToVerticalOffset(offset);
            });
        }
        visible.RemoveRange(0,amount);logLines.Children.RemoveRange(0,amount);
    }
    async Task FetchHistory()
    {
        if(logPending||closing)return;
        // The visible selection belongs to a previous read. It must not be
        // available for export if the new read is waiting for another task.
        history=[];logError="";
        if(logPage==2&&visible.Count>0)RenderLog();
        archiveDeferred=busy||!ready;
        if(!ready||busy)
        {
            if(!ready)logError="Архив будет доступен после запуска модуля.";
            else if(busy)logError="Архив обновится после завершения операции.";
            UpdateJournalStatus();return;
        }
        logPending=true;logError="";UpdateJournalStatus();
        try
        {
            var raw=await bridge.Call<ArchiveLine[]>("journal");
            if(raw==null||raw.Length>900)throw new InvalidDataException("Проверьте журнал и повторите чтение.");
            var kept=new List<ArchiveLine>(raw.Length);
            foreach(var entry in raw)
            {
                if(entry?.Text==null||entry.Text.Length>3600||string.IsNullOrWhiteSpace(entry.Text))continue;
                string stamp=entry.Time is {Length:>0 and <=40} t&&
                    t.All(c=>char.IsAsciiDigit(c)||c is '-' or 'T' or 'Z' or ':' or '+' or '.' or ' ')?t:"—";
                kept.Add(entry with{Time=stamp,Kind=entry.Kind is "good" or "warn" or "error"?entry.Kind:"info"});
            }
            if(kept.Count==0&&raw.Length!=0)logError="В архиве нет целых записей.";
            else if(kept.Count!=raw.Length)
                kept.Add(new("—",$"Пропущено повреждённых событий · {raw.Length-kept.Count}","warn"));
            history=kept.ToArray();
        }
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
        logStarted=true;shown=logEvicted=logUnread=0;
        followLog=true;pendingTrim=0;++trimGeneration;SmoothScroll.Cancel(logView);
        for(int i=0;i<3;i++)OnOff(logTabs[i],i==logPage);
        logLines.Children.Clear();visible.Clear();
        AppendLog(true);
    }
    void AppendLog(bool fresh=false)
    {
        if(logView==null)return;
        IReadOnlyList<ArchiveLine> records=logPage==2?history:recent;
        string search=findLog.Text.Trim();
        if(!fresh&&logEvicted>0){TrimJournal(logEvicted);logEvicted=0;}
        int from=Math.Min(shown,records.Count);
        // A search must also see older matching records in the buffer.
        if((fresh||shown==0)&&search.Length==0&&logPage!=1)from=Math.Max(0,records.Count-LogViewLimit);
        for(int i=from;i<records.Count;i++)
        {
            var e=records[i];
            if(logPage==1&&e.Kind is not ("error" or "warn"))continue;
            string time=e.Time;
            if(time.Length>9&&DateTimeOffset.TryParse(time,out var date))time=date.LocalDateTime.ToString("dd.MM.yyyy HH:mm");
            if(search!=""&&!e.Text.Contains(search,StringComparison.OrdinalIgnoreCase)&&
                !time.Contains(search)&&!e.Time.Contains(search))continue;
            // Only new lines matching the current filter count. The counter
            // lives in the footer, so the button and scroll track stay still.
            if(!fresh&&!followLog&&logPage!=2)logUnread++;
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
        if(visible.Count>LogViewLimit)TrimJournal(visible.Count-(fresh?LogViewLimit:900));
        logUnread=Math.Min(logUnread,visible.Count);
        if(followLog)ScheduleLogEnd();
        UpdateJournalStatus();
    }
    void UpdateJournalStatus()
    {
        string detail=logPage==2?"Сохранённый журнал":logUnread>0?$"Новых — {logUnread}":"Текущий сеанс";
        string en=logPage==2?"Saved log":logUnread>0?$"New — {logUnread}":"Current session";
        logNote.Text=Locale.Choose($"Событий — {visible.Count}   ·   "+detail,$"Events — {visible.Count}   ·   "+en);
        if(accentLog!=(logUnread>0))
        {
            accentLog=logUnread>0;
            logNote.Ink(accentLog?"AccentInk":"Muted");
        }
        logEmpty.Show(visible.Count==0);
        logEmpty.Text=logPage==2&&logPending?"Читаем сохранённые события…":logPage==2&&logError!=""?logError:findLog.Text.Length>0?"Событий не найдено":
            logPage==1?"Ошибок и предупреждений за этот сеанс нет":"Событий пока нет";
        exportLog.IsEnabled=visible.Count>0&&!writing&&(logPage!=2||!logPending&&!archiveDeferred);
    }
    void ExportJournal()
    {
        if(writing||visible.Count==0||logPage==2&&(logPending||archiveDeferred))return;
        var text=EventDigest.Format(visible,Locale.English);
        try
        {
            var dialog=NativeDialogs.EventLog(DateTime.Now);
            if(dialog.ShowDialog(this)!=true||closing||writing)return;
            EventFile.Save(dialog.FileName,text);
            if(!busy)strip.Idle("Журнал сохранён без текста сообщений","Good");
        }
        catch(EventFile.Changed){sheet.Explain("Файл изменился","Во время сохранения файл переместили или заменили. Сохраните журнал под другим именем.");}
        catch(Exception ex)when(ex is InvalidDataException or AdapterFiles.RedirectedPath)
        {
            sheet.Explain("Выберите текстовый файл","Укажите обычный файл с расширением .txt в папке без перенаправлений. Ссылки не поддерживаются.");
        }
        catch(Exception ex){ExplainProblem("Не удалось сохранить журнал",ExplainError(ex),RememberProblem(SupportReport.Failure("journal",null,ex)));}
    }
}
