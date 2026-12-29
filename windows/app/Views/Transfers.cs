using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    // Every returned key must belong to this exact request, and can appear
    // only once, across successes and failures together. Never turn partial
    // or duplicated responses into a green status or apply them to a plan.
    static bool MatchesDownload(Firmware target,IEnumerable<string> expected,DownloadResult result)
    {
        if(!target.Same(result.Target)||result.Total<=0||result.Items==null||result.Issues==null||
            result.Saved!=result.Items.Length||result.Saved>result.Total||result.Bytes<0||
            result.Fetched<0||result.Existing<0||result.Fetched!=result.Saved-result.Existing)return false;
        var left=new HashSet<string>(StringComparer.Ordinal);
        foreach(var key in expected)if(string.IsNullOrEmpty(key)||!left.Add(key))return false;
        if(left.Count!=result.Total||
            result.Items.Any(i=>i is not {State:"saved",Source:"apple"}||!i.ValidEntry()||!left.Remove(i.Key))||
            result.Issues.Any(i=>i==null||!left.Remove(i.Key)))return false;
        return result.Status switch
        {
            "verified"=>left.Count==0&&result.Issues.Length==0,
            "interrupted" or "failed"=>result.Issues.Length>0,
            "cancelled"=>true,
            _=>false
        };
    }

    void IndicateTransfer(ItemState[] items)
    {
        if(transferring is not {} target)return;
        foreach(var item in items)
        {
            if(item is not {State:"saved",Key:{Length:>0}}||!reported.Add(item.Key))continue;
            foreach(var pane in ForFirmware(target))
                if(pane.Model.Row(item.Key) is {Busy:true} r)r.ReadBack=true;
        }
        // While the operation is running keep the list view and its scroll anchor stable.
        // Never allow provisional readbacks in a phone plan.
        DisplayTotals();
    }
    IEnumerable<CatalogPane> ForFirmware(Firmware t)
    {
        if(t.Same(downloads.Model.Target))yield return downloads;
        if(t.Same(profiles.Model.Target))yield return profiles;
    }

    // Both views can show the same firmware with different SIM recommendations.
    // Validate both patches before changing either view or a pending selection.
    bool ApplyTransfer(Firmware target,DownloadResult result)
    {
        var updates=new List<(CatalogPane Panel,PackageData[] Items)>();
        foreach(var pane in ForFirmware(target))
        {
            var errors=result.Issues.Select(f=>pane.Model.Row(f.Key))
                .OfType<ProfileRow>().Select(r=>r.Data.Rejected());
            PackageData[] items=[..result.Items,..errors];
            try{pane.Model.ValidatePatch(items);}
            catch(System.IO.InvalidDataException){return false;}
            updates.Add((pane,items));
        }
        foreach(var (panel,items) in updates)panel.Sync(()=>
        {
            panel.Model.Apply(items);
            foreach(var failed in result.Issues)panel.Model.Row(failed.Key)?.ExplainFailure(failed.Kind);
        });
        if(HasIndex&&target.Same(downloads.Model.Target)&&!ArchiveOnly&&unverifiable.Count==0)
        {
            if(result.Issues.Any(x=>x.Kind=="reference"))ReferenceNotice(true);
            else if(referenceHint&&downloads.Model.Errors==0)ReferenceNotice(false);
        }
        MarkerUpdate();SetDownloadAccess();BookRefresh(target);
        return true;
    }
    // A row can keep the same key across a reread. Review the exact entries the
    // user saw and their destination again after each await, before any I/O.
    bool ReviewCurrent(CatalogPane pane,Firmware target,PackageData[] approved,bool all=false,bool zip=false)
    {
        if(busy||closing||!ready)return false;
        bool active=target.Same(pane.Model.Target)&&(pane!=downloads||HasIndex)
            &&(!all||pane.Model.Dynamic==approved.Length)
            &&approved.All(data=>pane.Model.Row(data.Key) is {} row&&ReferenceEquals(row.Data,data)&&
                !row.Queued&&!row.Busy&&(all||row.CanFetch)&&
                (!row.CanFetch||RequiresArchive(pane,row)==zip));
        if(!active)Say("Каталог изменился. Проверьте выбор ещё раз.","Warning");
        return active;
    }

    void SplitSelection(Firmware target,IReadOnlyList<ProfileRow> choices)
    {
        var regular=choices.Where(r=>!NeedsZip(r)).ToArray();
        var archive=choices.Where(NeedsZip).ToArray();
        var snapshot=choices.Select(r=>r.Data).ToDictionary(d=>d.Key);
        var view=Stack(Body(TargetName(target,models),13.5,"Secondary"));
        void Group(string label,ProfileRow[] rows,string hint)
        {
            view.Put(Text($"{label} · {rows.Length}",15,"Ink",true,true).Pad(0,15,0,4));
            view.Put(Body(hint,13.3,"Secondary"));
            view.Put(Body(string.Join(", ",rows.Take(5).Select(r=>r.Caption))+
                (rows.Length>5?$" и ещё {rows.Length-5}":""),13).Pad(0,6));
        }
        Group("В кеш",regular,"Программа скачает пакеты и проверит подписи.");
        Group("Отдельно в ZIP",archive,"Подписи пока не подтверждены. Файлы можно сверить с оригиналами Apple. Установка недоступна.");
        view.Put(Body("Выберите одну группу. Вторая останется отмеченной.",13.5,"Secondary").Pad(0,16));
        void Continue(ProfileRow[] group,bool zip)
        {
            sheet.Hide();
            if(!ReviewCurrent(downloads,target,group.Select(r=>snapshot[r.Key]).ToArray(),zip:zip))return;
            _=Fetch(downloads,group);
        }
        sheet.ShowContent("Как сохранить подборку?",view,
            [Btn("Отмена",sheet.Dismiss),Btn($"В ZIP ({archive.Length})",()=>Continue(archive,true)),
            Btn($"Скачать ({regular.Length})",()=>Continue(regular,false),"download","Primary")],"folder",580);
    }
    async Task ArchiveOriginals(CatalogPane source,Firmware target,IReadOnlyList<ProfileRow> choices)
    {
        if(choices.Count==0||closing||busy||!target.Same(source.Model.Target)||
            !choices.All(r=>RequiresArchive(source,r)))return;
        var approved=choices.Select(x=>x.Data).ToArray();
        var keys=approved.Select(x=>x.Key).ToArray();
        if(keys.Distinct().Count()!=keys.Length)return;
        var body=Stack(Text(TargetName(target,models),16,"Ink",true,true));
        body.Put(Body($"Выбрано пакетов — {keys.Length}. Дважды получим их из прошивки Apple и побайтно сверим файлы.").Pad(0,10));
        if(source==downloads&&source.Model.OutsideView(choices) is >0 and var outside)
            body.Put(Body($"Вне текущего фильтра — {outside} из {keys.Length}. Они тоже попадут в архив.",13.5,"Warning").Pad(0,8));
        body.Put(BoxedInfo("Проверить подпись пока не удалось. Архив останется в Data\\Originals отдельно от рабочего кеша. Повторить проверку и перенести подтверждённые профили в кеш можно через «Настройки → Проверить ZIP».","warning","Warning").Pad(0,12));
        if(!await sheet.Decide("Сохранить оригиналы отдельно?",body,"Сверить и сохранить ZIP",icon:"download"))return;
        if(!ReviewCurrent(source,target,approved,zip:true))return;
        var result=await Run<OriginalArchive>("originals","Сверяем оригиналы с прошивкой Apple",new{target,keys},reportTarget:target);
        if(closing||result==null)return;
        if(!result.Matches(target,keys,automatic:false))
        {
            RememberProblem(SupportReport.Issue("originals",target,"mismatch"));
            Say("Данные архива не соответствуют выбору. Проверьте папку Data\\Originals.","Warning");return;
        }
        if(target.Same(downloads.Model.Target))
            foreach(var key in keys)if(downloads.Model.Row(key) is {} row)row.Marked=false;
        downloads.RefreshMarked();downloads.Touch();SelectedCount();
        Say("Сверено с прошивкой Apple · "+result.Count+" · сохранено в Data\\Originals","Good");
        sheet.ShowContent("Сохранено в отдельный ZIP",Body(
            "Файлы совпали с повторно полученным оригиналом. Для повторной проверки подписи откройте «Настройки → Проверить ZIP».\n\nData\\Originals\\"+result.Filename),
            [Btn("Закрыть",sheet.Dismiss),Btn("Открыть Data",OpenData,"folder","Primary")],"folder");
    }

    const int ReviewBatchSize=15;
    static void AddReviewList(StackPanel review,IReadOnlyList<ProfileRow> choices,int hidden)
    {
        review.Put(Body($"Отмечено {choices.Count}. Вне текущего фильтра — {hidden}.",14,hidden>0?"Warning":"Secondary").Pad(0,7));
        var list=Stack();
        foreach(var c in choices)list.Put(Text(c.Caption,13.3,"Secondary").Pad(4,3));
        var scroll=Scroll(list);scroll.MaxHeight=190;review.Put(scroll.Pad(0,10));
    }

    async Task Fetch(CatalogPane origin,IReadOnlyList<ProfileRow> choices,bool all=false,bool queued=false,bool guided=false,
        int archiveExcluded=0)
    {
        if(LocalOnly||!ready||closing||origin.Model.Target is not {} target)return;
        if(busy)
        {
            if(!all&&!queued&&!sheet.Active)await QueueSelection(origin,choices);
            return;
        }
        if(sheet.Active&&!queued)return;
        if(all&&origin!=downloads||!all&&choices.Count==0||all&&choices.Count!=0)return;
        choices=choices.ToArray();
        if(choices.Any(r=>!r.CanMark||origin.Model.Row(r.Key)!=r)||
            choices.Select(r=>r.Key).Distinct().Count()!=choices.Count)return;
        if(all&&(!HasIndex||!target.Same(SelectedTarget)))return;
        // A click can arrive before the search debounce. Explain the scope
        // against the filter the user just entered, even for the full set.
        if(all)origin.CommitPendingSearch();
        if(origin==profiles&&choices.Any(r=>RequiresArchive(origin,r)))
        {
            if(choices.All(r=>RequiresArchive(origin,r)))await ArchiveOriginals(origin,target,choices);
            else Say("Для части профилей доступен только ZIP. Разделите выбор в «Загрузках».","Warning");
            return;
        }
        if(origin==downloads&&(ArchiveOnly||unverifiable.Count>0&&HasIndex))
        {
            var chosen=all?origin.Model.Rows.Where(x=>x.CanFetch).ToList():choices;
            if(chosen.Any(NeedsZip))
            {
                if(all&&!ArchiveOnly)
                {
                    var eligible=chosen.Where(r=>!NeedsZip(r)).ToArray();
                    if(eligible.Length>0)await Fetch(origin,eligible,archiveExcluded:chosen.Count-eligible.Length);
                    return;
                }
                if(!chosen.All(NeedsZip))
                {
                    SplitSelection(target,chosen);
                    return;
                }
                await ArchiveOriginals(origin,target,chosen);
                return;
            }
        }
        int n=all?origin.Model.Dynamic:choices.Count;
        if(n==0)return;
        // In the wizard one explicitly named row is visible independently of
        // the catalog's filters. Bulk/hidden selections still require review.
        int hidden=guided&&choices.Count==1&&!all&&
            ((origin==profiles&&current==Section.Wizard)||
             (current==Section.Library&&bookActive?.Pane==origin&&BookSet.Target.Same(target)&&
              bookKey==choices[0].Name+"@"+choices[0].Version))
            ?0:origin.Model.OutsideView(choices);
        if(!queued&&(all||hidden>0||choices.Count>=ReviewBatchSize||archiveExcluded>0))
        {
            var approved=(all?origin.Model.Rows.Where(r=>!r.Bundled):choices).Select(r=>r.Data).ToArray();
            var review=Stack(Text(TargetName(target,models),16,"Ink",true,true));
            if(all)
            {
                var model=origin.Model;
                var pending=model.Rows.Where(row=>row.CanFetch).ToArray();
                int outside=model.OutsideView(pending);
                review.Put(Body($"В каталоге {model.Total}   ·   В комплекте {model.Included}   ·   На компьютере {model.Saved}",13.5,"Secondary").Pad(0,10));
                review.Put(Text($"Нужно скачать {pending.Length}",18,"AccentInk",true,true).Pad(0,12));
                if(outside>0)
                    review.Put(BoxedInfo($"Вне текущего фильтра — {outside} из {pending.Length}. Команда охватывает весь каталог. Для одного пакета нажмите «Скачать» в его строке.",
                        "info","Warning","WarningTint").Pad(0,9));
                review.Put(Body($"Программа проверит {n} {Files(n)}. Подходящие файлы возьмёт из кеша, остальные запросит у Apple. Для полного каталога может потребоваться время.").Pad(0,10));
            }
            else if(archiveExcluded>0)
            {
                review.Put(Text($"Доступно для кеша {n}   ·   Только в ZIP {archiveExcluded}",15,"Ink",true,true).Pad(0,10));
                review.Put(Body("Загрузятся только пакеты для кеша. Для остальных потребуется отдельная сверка с Apple и сохранение в ZIP.",13.5,"Secondary").Pad(0,7));
                if(n<=ReviewBatchSize)AddReviewList(review,choices,hidden);
                else if(hidden>0)review.Put(Body($"Вне текущего фильтра — {hidden} из {n}. Они тоже загрузятся.",13.5,"Warning").Pad(0,9));
            }
            else AddReviewList(review,choices,hidden);
            review.Put(BoxedInfo("Пакеты сохранятся на компьютере. Настройки устройства не изменятся.","devicepc").Pad(0,15));
            if(!await sheet.Decide(all?"Скачать все пакеты?":"Проверить выбор",review,all?"Скачать все":$"Скачать ({n})",icon:"download"))return;
            if(!ReviewCurrent(origin,target,approved,all))return;
        }
        var keys=choices.Select(r=>r.Key).ToArray();
        // A refresh can reuse a row object and its key during the transfer.
        // Pin every requested entry, including failures and unprocessed items.
        var sent=(all?origin.Model.Rows.Where(r=>!r.Bundled):choices).Select(r=>r.Data).ToArray();
        bool StillCurrent()=>target.Same(origin.Model.Target)&&(!all||origin.Model.Dynamic==sent.Length)
            &&sent.All(data=>ReferenceEquals(origin.Model.Row(data.Key)?.Data,data));
        var marked=all?origin.Model.Rows.Where(x=>x.CanFetch).Select(x=>x.Key).ToHashSet():keys.ToHashSet();
        void Mark(bool v)
        {
            foreach(var pane in ForFirmware(target))
                foreach(var key in marked)if(pane.Model.Row(key) is {} row)
                {
                    if(!v)row.ReadBack=false;
                    row.Busy=v;
                }
            downloads.Touch();
        }
        if(origin==downloads||target.Same(downloads.Model.Target))remainingSelection.Clear();
        Mark(true);transferring=target;reported.Clear();
        var label=all?$"Проверяем и загружаем · {n} {Files(n)}":n==1?"Скачиваем "+choices[0].Caption:$"Загружаем {n} {Files(n)}";
        DownloadResult? result=null;
        stopTransferRequested=false;
        waitingAtStop=0;
        try
        {
            result=await Run<DownloadResult>("download",label,new{target,mode=all?"all":"selection",keys},reportTarget:target);
        }
        finally
        {
            Mark(false);transferring=null;reported.Clear();
            if(result?.Status!="verified"||closing||waitingForClose)ClearWaiting(target,!closing&&!waitingForClose&&StillCurrent());
            if(!closing){DisplayTotals();SelectedCount();}
        }
        if(closing||waitingForClose||result==null)return;
        if(!StillCurrent()||!MatchesDownload(target,sent.Select(d=>d.Key),result)||result.Items.Any(d=>
            origin.Model.Row(d.Key) is not {} row||row.Name!=d.Name||row.Version!=d.Version)||!ApplyTransfer(target,result))
        {
            RememberProblem(SupportReport.Issue("download",target,"mismatch"));
            ClearWaiting(target,StillCurrent());
            Say("Результат не совпал с запросом. Проверьте кеш выбранной сборки.","Danger");return;
        }
        if(result.Status=="cancelled"&&origin==downloads&&result.Issues.Length==0)
            OfferRemainder(target,marked);
        var note=result.Status switch
        {
            "verified" when !all&&n==1=>choices[0].Caption+(result.Fetched>0?" · скачан и проверен":" · уже на компьютере, проверка пройдена"),
            "verified"=>$"Проверено {result.Saved} из {n}   ·   Скачано {result.Fetched}   ·   Уже было {result.Existing}",
            _=>$"{result.Message}   ·   Проверено {result.Saved} из {n}   ·   Ошибок {result.Issues.Length}"
        };
        // Count only rows still queued when Stop was pressed. The first
        // response can arrive as verified after the stop request has won.
        bool stoppedQueue=stopTransferRequested&&waitingAtStop>0&&result.Status is "verified" or "cancelled";
        if(stoppedQueue)
        {
            note=$"Остановлено   ·   Проверено {result.Saved} из {n+waitingAtStop}   ·   В очереди было {waitingAtStop}";
            if(result.Issues.Length>0)note+=$"   ·   Ошибок {result.Issues.Length}";
        }
        else if(stopTransferRequested&&result.Status=="verified")note+="   ·   Завершено до остановки";
        Say(note,result.Issues.Length>0?"Warning":stoppedQueue?"Muted":
            result.Status switch{"verified"=>"Good","cancelled"=>"Muted",_=>"Warning"});
        if(later.Count>0)
        {
            var next=TakeWaiting(target,origin,out var source);
            if(next.Length>0&&!waitingForClose)
            {
                await Fetch(source,next,queued:true);
                return;
            }
        }
        if(current==Section.Storage&&!waitingForClose)await LoadStorage(true);
        if(result.Issues.Length>0)
        {
            if(!sheet.Active)ShowTransferIssues(origin,result,keys,all);
            else RememberProblem(TransferReport(origin,result));
        }
    }

    static SupportReport TransferReport(CatalogPane origin,DownloadResult result)=>
        SupportReport.Transfer(result,key=>origin.Model.Row(key)?.Data);

    void ShowTransferIssues(CatalogPane origin,DownloadResult result,string[] keys,bool all)
    {
        var target=result.Target;
        var report=Stack(Body(TargetName(target,models),14,"Secondary"));
        int pending=result.Total-result.Items.Length-result.Issues.Length;
        if(result.Total>1)
        {
            var status=$"Готово {result.Saved} из {result.Total}   ·   Ошибок {result.Issues.Length}";
            if(pending>0)status+=$"   ·   Не обработано {pending}";
            report.Put(Body(status,13,"Secondary").Pad(0,4));
        }
        // A stopped verification streak can leave a tail, just like a
        // shared disk failure. Recover the exact selection only on request.
        // Cancellation is intentional and never implies resuming a tail.
        bool interrupted=result.Status=="interrupted"||result.Status=="failed"&&pending>0;
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss)};
        string heading=result.Total==1?"Не удалось скачать пакет":interrupted?"Загрузка прервана":"Загрузка не завершена";
        void Summary()=>sheet.ShowContent(heading,report,buttons,"warning",600);
        AddTransferProblems(report,result.Issues.Select(f=>f.ForDisplay(origin.Model.Row(f.Key)?.Caption)).ToArray(),Summary);
        var requested=interrupted
            ? all ? origin.Model.Rows.Select(r=>r.Key) : keys.AsEnumerable()
            : result.Issues.Select(f=>f.Key);
        var retry=requested.Distinct().Select(origin.Model.Row).OfType<ProfileRow>()
            .Where(r=>r.CanFetch).ToArray();
        if(interrupted&&retry.Length>1)
            report.Put(Body($"При продолжении программа проверит ещё {retry.Length} {Files(retry.Length)}. Готовые пакеты пропустит.",13,"Secondary").Pad(0,14));
        var copy=CopyReportButton(RememberProblem(TransferReport(origin,result)));
        report.Put(Body(CopyHint,12.8,"Muted").Pad(0,15));
        buttons.Add(copy);
        if(retry.Length>0)
        {
            var approved=retry.Select(r=>r.Data).ToArray();
            var caption=retry.Length==1?"Повторить":(interrupted?"Продолжить":"Повторить")+$" ({retry.Length})";
            buttons.Add(Btn(caption,()=>{
                if(!sheet.Active||!report.IsVisible||!report.IsEnabled)return;
                sheet.Hide();
                if(ReviewCurrent(origin,target,approved))_=Fetch(origin,retry);
            },"refresh","Primary"));
        }
        Summary();
    }
}
