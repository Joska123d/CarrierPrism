using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;
using static CarrierSelector.Locale;
using ST=CarrierSelector.SnapshotText;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    ActionButton openSnapshot=null!;

    UIElement SnapshotCard()
    {
        const string note="Выберите два снимка для сравнения. Для возврата нужен сохранённый пакет.";
        openSnapshot=Btn("История SIM",ShowSnapshot).Hint(note);
        System.Windows.Automation.AutomationProperties.SetHelpText(openSnapshot,note);
        return RecoveryAction("compare","Что изменилось на моих SIM",Body(note,13.5),openSnapshot);
    }

    ProfileSnapshot? CurrentSnapshot()=>Connected&&!adapterUncertain?ProfileSnapshot.Capture(connected):null;
    SnapshotEntry? LatestSnapshot()=>Connected&&!adapterUncertain?SnapshotEntry.Observe(connected):null;
    void SnapshotFailure(Exception error)
    {
        string message=error switch
        {
            SnapshotStore.Changed=>Choose("Файл истории изменился. Откройте историю заново и проверьте последние снимки.",
                "The history file changed. Reopen SIM history and check the latest snapshots."),
            JsonException or InvalidDataException=>Choose("Не удалось проверить формат снимков в Data. Исходные файлы оставлены без изменений.",
                "The snapshot file in Data could not be validated. The original files were left unchanged."),
            AdapterFiles.RedirectedPath=>Choose("Папка снимка перенаправлена или у файла несколько имён. Используйте обычную копию файла.",
                "A link or a file with multiple names was detected. Use a regular local copy."),
            _=>Choose("Проверьте свободное место и доступ к Data. Закройте другую копию программы и повторите.",
                "Check available space and access to Data. Close other copies and try again.")
        };
        sheet.Explain(Choose("История недоступна","History unavailable"),message,"warning");
    }

    sealed class SnapshotScreen(SnapshotJournal journal,SnapshotEntry? live,CatalogData? owner)
    {
        internal readonly SnapshotJournal Journal=journal;
        internal readonly SnapshotEntry? Live=live;
        internal readonly CatalogData? Owner=owner;
        internal SnapshotEntry? Left=live==null?journal.Book.Items.SkipLast(1).LastOrDefault():journal.Book.Items.LastOrDefault(x=>x.Seen.Taken!=live.Seen.Taken||!x.Seen.SameReading(live.Seen));
        internal SnapshotEntry? Right=live??journal.Book.Items.LastOrDefault();
        internal Dictionary<int,int>? Map;
        internal bool UsesLive=>Live!=null&&(Left?.Id==0||Right?.Id==0);
        internal void Select(bool left,SnapshotEntry entry)
        {
            if(left){if(Right?.Id==entry.Id)Right=Left;Left=entry;}
            else {if(Left?.Id==entry.Id)Left=Right;Right=entry;}
            Map=null;
        }
    }

    static bool HistoryError(Exception e)=>e is IOException or InvalidDataException or JsonException or
        UnauthorizedAccessException or OverflowException or InvalidOperationException;
    void ShowSnapshot()
    {
        if(busy||closing||writing||sheet.Active)return;
        try {PresentSnapshot(new(SnapshotTimeline.Open(),LatestSnapshot(),connected));}
        catch(Exception ex) when(HistoryError(ex)){SnapshotFailure(ex);}
    }
    bool HistoryCurrent(SnapshotScreen state,bool checkData)
    {
        if(closing||closed||busy||writing)return false;
        try
        {
            if(checkData&&SnapshotTimeline.Open().RevisionTag!=state.Journal.RevisionTag)throw new SnapshotStore.Changed();
            if(!state.UsesLive||ReferenceEquals(connected,state.Owner)&&state.Live!.Same(LatestSnapshot()))return true;
            sheet.Explain(Choose("Данные изменились","Data changed"),
                Choose("Прочитайте устройство заново и проверьте список линий.","Read the device again and check the lines."),"warning");
        }
        catch(Exception ex) when(HistoryError(ex)){SnapshotFailure(ex);}
        return false;
    }
    static ActionButton HistoryButton(Panel panel,string title,Action action,bool selected=false)
    {
        var b=panel.Put(Btn(title,action).Pad(0,5,7,0));
        if(selected)OnOff(b,true);
        return b;
    }
    ActionButton HistoryBack(SnapshotScreen state)=>Btn(Choose("К сравнению","Back to comparison"),()=>PresentSnapshot(state));
    void PresentSnapshot(SnapshotScreen state)
    {
        if(closing||closed||busy||writing)return;
        var body=Stack();
        var diff=SnapshotDiff.Compare(state.Left,state.Right,state.Map);
        var book=state.Journal.Book;
        bool currentReading=state.UsesLive&&ReferenceEquals(connected,state.Owner)&&state.Live!.Same(LatestSnapshot());
        bool canPick=book.Items.Length+(state.Live==null?0:1)>1;
        if(diff.Pairs.Length>0)
        {
            var head=body.Put(Cols(-1,9,-1));
            void Heading(SnapshotEntry? entry,bool left)
            {
                var cell=Stack();
                var label=left?Choose("Раньше","First"):Choose("Сравнить с","Compare with");
                if(canPick)cell.Put(Btn(label+"…",()=>HistoryPicker(state,left),"compare").Pad(0,0,0,5));
                else cell.Put(Text(label,13,"Muted",true,true));
                if(entry==null)
                    cell.Put(Body(book.Items.Length==0?Choose("Сохраните первое чтение","Save the first reading"):
                        Choose("Для сравнения нужно ещё одно чтение.","Another reading is needed for comparison."),13).Pad(0,3));
                else
                {
                    cell.Put(Text(ST.Title(entry),14,"Ink",true,true));
                    cell.Put(Body(ST.System(entry),13,"Secondary").Pad(0,3));
                    cell.Put(Body(ST.When(entry),12.8));
                    if(entry.Pinned)cell.Put(Text(Choose("Защищён","Protected"),12.6,"AccentInk",true,true));
                    if(entry.Plan>0)cell.Put(Body(Choose("План · SIM ","Plan · SIM ")+(entry.Plan==3?"1 + 2":entry.Plan),13,"AccentInk"));
                }
                head.Put(Card(cell,12,"Subtle",12,null),left?0:2);
            }
            Heading(state.Left,true);Heading(state.Right,false);
            var markers=new List<string>();
            if(diff.DifferentOS)markers.Add(Choose("Другая версия ОС","OS version differs"));
            if(diff.DifferentBuild)markers.Add(Choose("Другая сборка","Build differs"));
            if(diff.Incomplete)markers.Add(Choose("Частичные или прежние данные","Partial or legacy data"));
            if(diff.OutOfOrder)markers.Add(Choose("Проверьте порядок дат","Check the dates"));
            if(markers.Count>0)body.Put(Body(string.Join("  ·  ",markers),13,"Secondary").Pad(0,7));
            bool warning=diff.DifferentDevice||diff.Pairs.Any(p=>p.Outside)||diff.Left!=null&&diff.Unpaired;
            body.Put(Card(Body(ST.Hint(diff),13.5,warning?"Warning":"AccentInk"),11,warning?"WarningTint":"Tint",12,null).Pad(0,9,0,10));
            foreach(var pair in diff.Pairs)HistoryLine(body,state,diff,pair);
            if(!diff.DifferentDevice&&state.Left!=null&&state.Right!=null)
            {
                body.Put(Body(Choose("В том же слоте у того же оператора может быть другая SIM. Если меняли устройство или eSIM, оставьте сомнительные строки без пары.",
                    "A different SIM can use the same network and slot. After changing devices or replacing an eSIM, leave uncertain rows unpaired."),13));
                var links=body.Put(new WrapPanel());
                HistoryButton(links,Choose("Сопоставить вручную","Pair manually"),()=>HistoryPairing(state));
                if(state.Map!=null)HistoryButton(links,Choose("Вернуть подсказки","Restore suggestions"),()=>{state.Map=null;PresentSnapshot(state);});
            }
        }
        else body.Put(BoxedInfo(Choose("Подключите iPhone или iPad по USB и прочитайте данные. Вы сами выбираете, когда сохранить снимок.",
            "Connect an iPhone or iPad via USB and read it. You decide when to save a snapshot."),"phoneCable"));

        if(state.Journal.LegacyOnly)body.Put(Body(Choose("Старый снимок открыт только для просмотра. Проверьте доступ к Data, место и копию ProfileSnapshot.v1.backup.",
            "The old snapshot is read-only. Check space, access to Data and ProfileSnapshot.v1.backup."),13,"Warning").Pad(0,9));
        if(book.Items.Length>=SnapshotBook.Limit)body.Put(Body(Choose("История заполнена. Освободите место в списке снимков.",
            "History is full. Free up space in the list of snapshots."),13,"Warning").Pad(0,9));
        if(state.Live==null||!CanChange)body.Put(Body(state.Live==null?
            Choose("Нет свежего чтения по USB. Доступны только сохранённые снимки.","No recent USB reading. Only saved snapshots are available."):
            Choose("Сейчас доступен только просмотр. История не разрешает запись на устройство.","Read-only. History never authorises changes on the device."),13,"Secondary").Pad(0,8));
        var controls=body.Put(new WrapPanel().Pad(0,8));
        if(ready&&!filesOnly&&!trustPaused&&(currentReading||state.Left==null||state.Right==null))HistoryButton(controls,Choose("Прочитать снова","Read again"),()=>_=HistoryRefresh(state));
        if(currentReading&&CanChange&&state.Right?.Id==0&&current==Section.Recovery)
            HistoryButton(controls,Choose("Проверить файлы возврата","Check restore files"),()=>
            {
                if(!sheet.Owns(body)||!HistoryCurrent(state,true))return;
                sheet.Hide();_=InspectReturns();
            });
        if(diff.Pairs.Length>0)HistoryButton(controls,Choose("Сводка для 4PDA","Summary for 4PDA"),()=>HistoryPreview(state,diff));
        bool tablet=state.Left?.Seen.Tablet==true||state.Right?.Seen.Tablet==true;
        if(!tablet&&diff.Pairs.Length>0)HistoryButton(controls,"Номер в iMessage",()=>ShowActivationHelp(()=>PresentSnapshot(state)));
        HistoryButton(controls,"Справка Apple",()=>BookReferences(tablet?["settingsApple"]:["settingsApple","phoneApple","smsApple"]));
        body.Put(Body(Choose("На компьютере","On this computer")+" · "+book.Items.Length+" / "+SnapshotBook.Limit+" · "+
            state.Journal.Bytes.ToString("N0")+Choose(" Б"," B")+
            Choose("  ·  Снимок не заменяет файл для возврата.","  ·  A snapshot cannot restore a profile."),12.8).Pad(0,8));
        List<ActionButton> footer=[Btn(Choose("Закрыть","Close"),sheet.Dismiss)];
        if(book.Items.Length>0)footer.Add(Btn(Choose("Все снимки","All snapshots"),()=>HistoryPicker(state,null)));
        if(!state.Journal.LegacyOnly&&currentReading&&book.Items.Length<SnapshotBook.Limit)
            footer.Add(Btn(Choose("Сохранить снимок","Save snapshot"),()=>HistorySave(state),style:"Primary"));
        sheet.ShowContent(Choose("Что изменилось на моих SIM","What changed on my SIMs"),body,footer,"compare",820);
    }

    async Task HistoryRefresh(SnapshotScreen state)
    {
        if(closing||busy||filesOnly||trustPaused||!ready||!sheet.Active)return;
        sheet.Hide();
        await RefreshExplicit();
        if(closing||closed||sheet.Active||busy||writing)return;
        var next=new SnapshotScreen(state.Journal,LatestSnapshot(),connected);
        if(next.Live!=null&&state.Left is {Id:>0})next.Left=state.Left;
        PresentSnapshot(next);
    }
    void HistoryLine(Panel target,SnapshotScreen state,SnapshotDiff diff,SnapshotPair pair)
    {
        var pane=Stack();
        pane.Put(Text(ST.Name(pair),15,"Ink",true,true));
        pane.Put(Text(ST.Value(pair),14,"Secondary",false,true).Pad(0,4));
        pane.Put(Text(ST.Change(pair,diff)+(pair.Paired?"  ·  "+ST.Link(pair):""),13.4,
            pair.Outside?"Warning":pair.SameProfile?"Secondary":"AccentInk",true,true).Pad(0,5));
        if(pair.Outside)pane.Put(Body(ST.OffPlan(pair),13.3,"Warning").Pad(0,4));
        if(pair.CatalogChanged)pane.Put(Body(Choose("Изменился эталон в каталоге ОС.","The OS catalog reference changed."),13.3,"AccentInk"));
        else if(pair.DifferentCatalogCoverage)pane.Put(Body(Choose("Эталон каталога известен не для обеих сторон.","The reference is missing on one side."),13.3));
        if(pair.CanCompareFiles&&pair.Changes().Length>0)pane.Put(Body(ST.FileStatus(pair),13.3,"AccentInk"));
        var tools=pane.Put(new WrapPanel());
        if(pair.Old!=null||pair.New!=null)
            HistoryButton(tools,Choose("Подробности","Details"),()=>HistoryDetails(state,diff,pair))
                .NameAs(Choose("Подробности · ","Details · ")+ST.Name(pair));
        if(pair.Paired)
        {
            var report=new LineCheck(pair.Old,pair.New,pair.ChangedName?LineOutcome.Profile:
                pair.ChangedVersion?LineOutcome.Version:LineOutcome.Match);
            if(ProfileSnapshot.Examples(state.Left!.Seen,state.Right!.Seen,report) is {} examples)
            {
                var facts=new ProfileComparison(examples.Left,examples.Right,tablet:state.Right.Seen.Tablet);
                HistoryButton(tools,Choose("Сравнить по гиду","Compare guide data"),()=>
                {
                    var first=new BookRevision(examples.Left,ReferenceOs:state.Left.Seen.SystemLabel);
                    var last=new BookRevision(examples.Right,ReferenceOs:state.Right.Seen.SystemLabel);
                    ShowComparison([first,last],0,1,false,"Примеры гида · "+state.Left.Seen.Model,
                        intro:BoxedInfo("Это параметры из каталогов для тех же сборок ОС и версий профилей. Файлы с устройства не считывались.","book").Pad(0,0,0,12),
                        product:state.Right.Seen.Product,back:()=>PresentSnapshot(state));
                }).NameAs(Choose("Сравнить по гиду · SIM ","Compare guide data · SIM ")+pair.New!.Slot);
                tools.Put(Body(facts.Differences==0?Choose("По данным гида различий нет","No differences in the guide"):
                    Choose($"Различий в гиде   {facts.Differences} из {facts.Total}",$"Guide differences   {facts.Differences} of {facts.Total}"),
                    12.8,"Secondary").Pad(1,13,0,3));
            }
        }
        target.Put(Card(pane,13,"Surface",13,"Stroke").Pad(0,0,0,9));
    }
    void ShowActivationHelp(Action back)
    {
        var body=Stack();
        BookInfo(body,"sim","Проверьте линию","Убедитесь, что нужная SIM активна. В «Настройки → Приложения → Сообщения → Отправка/прием» проверьте галочку у номера. Выбор почты для переписки сам по себе не останавливает проверку номера.");
        body.Put(Body("Для активации могут потребоваться платные SMS. Если возле номера крутится индикатор, не переключайте iMessage повторно. Проверка может занять до 24 часов.",14,"Secondary").Pad(29,9,0,12));
        BookInfo(body,"info","Если номер не активировался","Уточните у оператора, доступны ли входящие и исходящие международные SMS. Доставка SMS через Wi-Fi не подтверждает активацию номера в iMessage.");
        BookInfo(body.Put(Stack().Pad(0,10)),"sim","Если недавно заменили SIM","В первые сутки после замены SIM или eSIM оператор может ограничить приём и отправку SMS. Обычное сообщение внутри страны не проверяет международную связь.");
        BookInfo(body.Put(Stack().Pad(0,10)),"journal","При повторных списаниях","Проверьте детализацию каждой SIM у оператора. Служебные SMS могут не отображаться в переписке. Проверьте и FaceTime, для него тоже может потребоваться SMS.");
        BookInfo(body.Put(Stack().Pad(0,10)),"settings","Если нужно остановить попытки","В разделе «Настройки → Приложения» можно выключить iMessage в «Сообщениях» и отдельно FaceTime. Тогда оба сервиса на этом iPhone будут недоступны и по почте. CarrierPrism не меняет эти настройки.");
        sheet.ShowContent("Номер в iMessage",body,[Btn("К снимку",back),
            Btn("Справка Apple",()=>BookReferences(["phoneApple","smsApple"]),"external","Primary")],"info",580);
    }
}
