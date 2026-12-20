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
            result.Items.Any(i=>i is not {State:"saved",Source:"apple"}||!left.Remove(i.Key))||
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
        body.Put(BoxedInfo("Проверить подпись пока не удалось. Архив останется в Data\\Originals отдельно от рабочего кеша. Повторить проверку и перенести подтверждённые профили в кеш можно через «Настройки → Проверить ZIP».","warning","Warning").Pad(0,12));
        if(!await sheet.Decide("Сохранить оригиналы отдельно?",body,"Сверить и сохранить ZIP",icon:"download"))return;
        if(!ReviewCurrent(source,target,approved,zip:true))return;
        var result=await Run<OriginalArchive>("originals","Сверяем оригиналы с прошивкой Apple",new{target,keys},reportTarget:target);
        if(closing||result==null)return;
        if(result.Count!=keys.Length)
        {
            RememberProblem(SupportReport.Issue("originals",target,"mismatch"));
            Say("Число профилей в архиве не соответствует выбору.","Warning");return;
        }
        if(target.Same(downloads.Model.Target))
            foreach(var key in keys)if(downloads.Model.Row(key) is {} row)row.Marked=false;
        downloads.RefreshMarked();downloads.Touch();SelectedCount();
        Say("Сверено с прошивкой Apple · "+result.Count+" · сохранено в Data\\Originals","Good");
        sheet.ShowContent("Сохранено в отдельный ZIP",Body(
            "Файлы совпали с повторно полученным оригиналом. Для повторной проверки подписи откройте «Настройки → Проверить ZIP».\n\nData\\Originals\\"+result.Filename),
            [Btn("Закрыть",sheet.Dismiss),Btn("Открыть Data",OpenData,"folder","Primary")],"folder");
    }

    async Task Fetch(CatalogPane origin,IReadOnlyList<ProfileRow> choices,bool all=false,bool queued=false,bool guided=false)
    {
        if(!ready||closing||origin.Model.Target is not {} target)return;
        if(busy)
        {
            if(!all&&!queued&&!sheet.Active)ChangeWaiting(origin,choices);
            return;
        }
        if(sheet.Active&&!queued)return;
        if(all&&origin!=downloads||!all&&choices.Count==0||all&&choices.Count!=0)return;
        choices=choices.ToArray();
        if(choices.Any(r=>!r.CanMark||origin.Model.Row(r.Key)!=r)||
            choices.Select(r=>r.Key).Distinct().Count()!=choices.Count)return;
        if(all&&(!HasIndex||!target.Same(SelectedTarget)))return;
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
                    if(eligible.Length>0)await Fetch(origin,eligible);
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
            ?0:choices.Count(r=>!origin.Model.View.Contains(r));
        if(!queued&&(all||hidden>0||choices.Count>=15))
        {
            var approved=(all?origin.Model.Rows.Where(r=>!r.Bundled):choices).Select(r=>r.Data).ToArray();
            var review=Stack(Text(TargetName(target,models),16,"Ink",true,true));
            if(all)
            {
                review.Put(Body($"В прошивке {n} {Files(n)}. На компьютере уже проверено {origin.Model.Saved}. Программа запросит недостающие данные у Apple и перепроверит файлы.").Pad(0,10));
                review.Put(Body("Загрузка всех пакетов может занять много времени. Один пакет можно скачать кнопкой в его строке.").Pad(0,8));
            }
            else
            {
                review.Put(Body($"Отмечено {n}. Вне текущего фильтра — {hidden}.",14,hidden>0?"Warning":"Secondary").Pad(0,7));
                var list=Stack();
                foreach(var c in choices)list.Put(Text(c.Caption,13.3,"Secondary").Pad(4,3));
                var scroll=Scroll(list);scroll.MaxHeight=190;review.Put(scroll.Pad(0,10));
            }
            review.Put(BoxedInfo("Пакеты сохранятся на компьютере. Настройки устройства не изменятся.","devicepc").Pad(0,15));
            if(!await sheet.Decide(all?"Скачать все пакеты?":"Проверить выбор",review,all?"Скачать все":$"Скачать ({n})",icon:"download"))return;
            if(!ReviewCurrent(origin,target,approved,all))return;
        }
        var keys=choices.Select(r=>r.Key).ToArray();
        var expected=all?origin.Model.Rows.Where(x=>!x.Bundled).Select(x=>x.Key).ToArray():keys;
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
        if(origin==downloads)remainingSelection.Clear();
        Mark(true);transferring=target;reported.Clear();
        var label=!all&&n==1?"Скачиваем "+choices[0].Caption:$"Загружаем {n} {Files(n)}";
        DownloadResult? result=null;
        stopTransferRequested=false;
        try
        {
            result=await Run<DownloadResult>("download",label,new{target,mode=all?"all":"selection",keys},reportTarget:target);
        }
        finally
        {
            Mark(false);transferring=null;reported.Clear();
            if(result?.Status!="verified"||closing||waitingForClose)ClearWaiting(target,!closing&&!waitingForClose);
            if(!closing){DisplayTotals();SelectedCount();}
        }
        if(closing||result==null)return;
        if(!MatchesDownload(target,expected,result)||result.Items.Any(d=>
            origin.Model.Row(d.Key) is not {} row||row.Name!=d.Name||row.Version!=d.Version))
        {
            RememberProblem(SupportReport.Issue("download",target,"mismatch"));
            ClearWaiting(target,true);
            Say("Результат не совпал с запросом. Проверьте кеш выбранной сборки.","Danger");return;
        }
        foreach(var r in result.Items)issues.Remove(r.Key);
        foreach(var failed in result.Issues)issues[failed.Key]=failed;
        foreach(var pane in ForFirmware(target))
        {
            var errors=result.Issues.Select(f=>pane.Model.Row(f.Key))
                .OfType<ProfileRow>().Select(r=>r.Data with {State="error",Features=[],Original=false,PreviewFacts=false});
            pane.Sync(()=>pane.Model.Apply([..result.Items,..errors]));
        }
        foreach(var key in plan.Keys.ToArray())
            if(profiles.Model.Row(plan[key]) is not {Available:true})plan.Remove(key);
        if(HasIndex&&target.Same(downloads.Model.Target)&&!ArchiveOnly&&unverifiable.Count==0)
        {
            if(result.Issues.Any(x=>x.Kind=="reference"))ReferenceNotice(true);
            else if(referenceHint&&downloads.Model.Errors==0)ReferenceNotice(false);
        }
        if(result.Status=="cancelled"&&origin==downloads&&result.Issues.Length==0)
            OfferRemainder(target,marked);
        MarkerUpdate();SetDownloadAccess();BookRefresh(target);
        var note=result.Status switch
        {
            "verified" when !all&&n==1=>choices[0].Caption+(result.Fetched>0?" · скачан и проверен":" · уже на компьютере, проверка пройдена"),
            "verified"=>$"Проверено {result.Saved} из {n}   ·   Скачано {result.Fetched}   ·   Уже было {result.Existing}",
            _=>$"{result.Message}   ·   Проверено {result.Saved} из {n}   ·   Ошибок {result.Issues.Length}"
        };
        if(stopTransferRequested&&result.Status=="verified")note+="   ·   Очередь остановлена";
        Say(note,result.Status switch{"verified"=>"Good","cancelled"=>"Muted",_=>"Warning"});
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
            if(pending>0)status+=$"   ·   В очереди осталось {pending}";
            report.Put(Body(status,13,"Secondary").Pad(0,4));
        }
        var shown=result.Issues.Take(14).ToArray();
        foreach(var issue in shown)Record(issue.Title+" · "+issue.Reason,"error");
        // Preserve distinct causes and the full log. A repeated "reference"
        // failure has the same corrective action for this exact firmware.
        var byReason=shown.GroupBy(f=>(f.Kind,Body:f.Kind=="reference"
            ?"Для этой сборки не хватает контрольных данных. Проверьте подключение к интернету и повторите загрузку. До сверки с Apple установка этих профилей недоступна."
            :f.Reason));
        foreach(var group in byReason)
        {
            report.Put(Text(string.Join(", ",group.Select(f=>f.Title)),14,"Ink",true,true).Pad(0,14));
            report.Put(Body(group.Key.Body,13.5).Pad(0,4));
        }
        if(result.Issues.Length>14)report.Put(Body("Остальные ошибки — в журнале.").Pad(0,12));
        // A stopped verification streak can leave a tail, just like a
        // shared disk failure. Recover the exact selection only on request.
        // Cancellation is intentional and never implies resuming a tail.
        bool interrupted=result.Status=="interrupted"||result.Status=="failed"&&pending>0;
        var requested=interrupted
            ? all ? origin.Model.Rows.Select(r=>r.Key) : keys.AsEnumerable()
            : result.Issues.Select(f=>f.Key);
        var retry=requested.Distinct().Select(origin.Model.Row).OfType<ProfileRow>()
            .Where(r=>r.CanFetch).ToArray();
        if(interrupted&&retry.Length>1)
            report.Put(Body($"При продолжении программа проверит ещё {retry.Length} {Files(retry.Length)}. Готовые пакеты пропустит.",13,"Secondary").Pad(0,14));
        var copy=CopyReportButton(RememberProblem(TransferReport(origin,result)));
        report.Put(Body(CopyHint,12.8,"Muted").Pad(0,15));
        var buttons=new List<ActionButton>{Btn("Закрыть",sheet.Dismiss),copy};
        if(retry.Length>0)
        {
            var approved=retry.Select(r=>r.Data).ToArray();
            var caption=retry.Length==1?"Повторить":(interrupted?"Продолжить":"Повторить")+$" ({retry.Length})";
            buttons.Add(Btn(caption,()=>{
                sheet.Hide();
                if(ReviewCurrent(origin,target,approved))_=Fetch(origin,retry);
            },"refresh","Primary"));
        }
        string heading=result.Total==1?"Не удалось скачать пакет":interrupted?"Загрузка прервана":"Загрузка не завершена";
        sheet.ShowContent(heading,report,buttons,"warning",600);
    }
}
