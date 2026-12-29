using static CarrierSelector.Ui;

namespace CarrierSelector;

// One user-controlled queue for the exact build that is already downloading.
// A click on a second cloud never starts another simultaneous IPSW session.
// Queued rows are not available for installation until the final disk check.
internal sealed partial class ShellWindow
{
    // A stopped batch is an editable selection, scoped to this catalogue.
    // It never survives a model switch and never starts by itself.
    readonly HashSet<string> remainingSelection=new(StringComparer.Ordinal);
    void OfferRemainder(Firmware target,IEnumerable<string> batch)
    {
        if(!HasIndex||!target.Same(downloads.Model.Target)||!target.Same(SelectedTarget)||
            closing||waitingForClose||ArchiveOnly)return;
        var pending=batch.Select(downloads.Model.Row).OfType<ProfileRow>()
            .Where(r=>r.CanMark&&!NeedsZip(r)).ToArray();
        if(pending.Length==0)return;
        // Don't widen a separate user selection made while this job was running.
        var keys=pending.Select(r=>r.Key).ToHashSet(StringComparer.Ordinal);
        // CancelNow moves the explicitly queued rows back first. These
        // belong to this stop too, unlike other selections in the pane.
        if(downloads.Model.Marked.Any(r=>!keys.Contains(r.Key)&&!remainingSelection.Contains(r.Key)))return;
        remainingSelection.UnionWith(keys);
        foreach(var r in pending)r.Marked=true;
        downloads.RefreshMarked();
        downloads.Touch();
        SelectedCount();
    }

    // Keep the user's order even when a middle item is removed and added
    // again. The same key must not authorize a different catalogue row.
    readonly OrderedDictionary<string,PackageData> later=new(StringComparer.Ordinal);
    bool CanQueue(CatalogPane pane)=>ready&&!closing&&!waitingForClose&&operation=="download"&&
        activeCancel is {IsCancellationRequested:false}&&transferring?.Same(pane.Model.Target)==true;

    bool CanRequest(CatalogPane pane,ProfileRow row)=>ready&&row.CanFetch&&!row.Busy&&!closing&&
        (!busy||CanQueue(pane))&&pane.Model.Row(row.Key)==row;

    void SetWaiting(Firmware firmware,string key,bool value)
    {
        foreach(var pane in ForFirmware(firmware))
            if(pane.Model.Row(key) is {} r)
            {
                r.Queued=value;
                if(value)r.Marked=false;
            }
    }
    async Task QueueSelection(CatalogPane pane,IReadOnlyList<ProfileRow> choices)
    {
        if(!CanQueue(pane)||transferring is not {} target||choices.Count==0)return;
        if(choices.Count==1){ChangeWaiting(pane,choices);return;}
        var batch=choices.ToArray();
        bool Eligible()=>batch.All(row=>CanRequest(pane,row)&&!row.Queued)&&pane.Model.OutsideView(batch)==0;
        if(batch.Select(r=>r.Key).Distinct().Count()!=batch.Length||!Eligible())return;
        if(batch.Length>=ReviewBatchSize)
        {
            var session=activeCancel;
            var approved=batch.Select(r=>r.Data).ToArray();
            var review=Ui.Stack(Ui.Text(TargetName(target,models),16,"Ink",true,true));
            AddReviewList(review,batch,0);
            review.Put(BoxedInfo("Загрузка начнётся после текущей. Пакеты сохранятся на компьютере.","devicepc").Pad(0,15));
            if(!await sheet.Decide("Добавить в очередь?",review,$"Добавить ({batch.Length})",icon:"queue"))return;
            if(closing||waitingForClose)return;
            if(activeCancel!=session||!CanQueue(pane))
            {
                Record("Предыдущая загрузка завершена. Отметки сохранены. Повторите выбор, чтобы скачать пакеты.");
                return;
            }
            if(!Eligible()||approved.Any(d=>!ReferenceEquals(pane.Model.Row(d.Key)?.Data,d)))
            {
                Record("Каталог изменился. Проверьте выбор в очереди ещё раз.","warn");
                return;
            }
        }
        ChangeWaiting(pane,batch);
    }
    void ChangeWaiting(CatalogPane pane,IReadOnlyList<ProfileRow> choices)
    {
        if(!CanQueue(pane)||transferring is not {} target || choices.Count==0)return;
        if(choices.Any(r=>!CanRequest(pane,r)))return;
        if(choices.Any(r=>RequiresArchive(pane,r)))
        {
            Record("Сохраните эти оригиналы отдельно в ZIP после текущей загрузки.","warn");
            if(!sheet.Active)sheet.Explain("Нужен отдельный ZIP","Дождитесь конца загрузки и выберите сохранение в ZIP. В очередь для кеша такие пакеты не добавляются.");
            return;
        }
        if(choices.Count==1&&later.Remove(choices[0].Key))
        {
            SetWaiting(target,choices[0].Key,false);
            Record("Убрано из очереди · "+choices[0].Caption);
        }
        else
        {
            foreach(var r in choices)if(later.TryAdd(r.Key,r.Data))SetWaiting(target,r.Key,true);
            Record(choices.Count==1?"В очереди · "+choices[0].Caption:$"В очереди · {later.Count} {Files(later.Count)}");
        }
        downloads.RefreshMarked();
        strip.Waiting(later.Count);
        downloads.Touch();SetProfileAccess();SelectedCount();
    }

    static bool SameRequest(PackageData data,ProfileRow row)=>
        data.Key==row.Key&&data.Name==row.Name&&data.Version==row.Version&&data.Source==row.Data.Source;

    ProfileRow[] TakeWaiting(Firmware target,CatalogPane fallback,out CatalogPane pane)
    {
        bool Matches(CatalogPane p)=>target.Same(p.Model.Target)&&(p!=downloads||HasIndex)&&
            later.Values.All(data=>p.Model.Row(data.Key) is {Queued:true,CanFetch:true,Busy:false} row&&
                SameRequest(data,row)&&!RequiresArchive(p,row));
        pane=Matches(downloads)?downloads:fallback;
        if(!Matches(pane))
        {
            ClearWaiting(target,false);
            Say("Состав очереди изменился. Проверьте выбор в каталоге и начните загрузку заново.","Warning");
            return [];
        }
        var source=pane;
        var result=later.Keys.Select(k=>source.Model.Row(k)!).ToArray();
        foreach(var key in later.Keys)SetWaiting(target,key,false);
        later.Clear();strip.Waiting(0);
        return result;
    }

    void ClearWaiting(Firmware target,bool keepChecked)
    {
        if(later.Count==0)return;
        int n=later.Count;
        foreach(string key in later.Keys)
        {
            SetWaiting(target,key,false);
            if(keepChecked&&HasIndex&&target.Same(downloads.Model.Target)&&target.Same(SelectedTarget)&&
                downloads.Model.Row(key) is {CanMark:true} row&&SameRequest(later[key],row)&&
                !RequiresArchive(downloads,row))
            {
                row.Marked=true;
                if(stopTransferRequested)remainingSelection.Add(key);
            }
        }
        later.Clear();
        strip.Waiting(0);
        if(!closing)
        {
            Record($"Очередь остановлена · пропущено {n}","warn");
            downloads.RefreshMarked();downloads.Touch();SelectedCount();SetProfileAccess();
        }
    }
}
