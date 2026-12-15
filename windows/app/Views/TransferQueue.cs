using static CarrierSelector.Ui;

namespace CarrierSelector;

// One user-controlled queue for the exact build that is already downloading.
// A click on a second cloud never starts another simultaneous IPSW session.
// Queued rows are not available for installation until the final disk check.
internal sealed partial class ShellWindow
{
    readonly HashSet<string> later=new(StringComparer.Ordinal);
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
    void ChangeWaiting(CatalogPane pane,IReadOnlyList<ProfileRow> choices)
    {
        if(!CanQueue(pane)||transferring is not {} target || choices.Count==0)return;
        if(choices.Any(r=>!CanRequest(pane,r)))return;
        if(choices.Count==1&&later.Remove(choices[0].Key))
        {
            SetWaiting(target,choices[0].Key,false);
            Record("Убрано из очереди · "+choices[0].Caption);
        }
        else
        {
            foreach(var r in choices)if(later.Add(r.Key))SetWaiting(target,r.Key,true);
            Record(choices.Count==1?"В очереди · "+choices[0].Caption:$"В очереди · {later.Count} {Files(later.Count)}");
        }
        strip.Waiting(later.Count);
        downloads.Touch();SetProfileAccess();SelectedCount();
    }

    ProfileRow[] TakeWaiting(Firmware target,CatalogPane fallback,out CatalogPane pane)
    {
        pane=target.Same(downloads.Model.Target)&&later.All(x=>downloads.Model.Row(x)!=null)?downloads:fallback;
        var source=pane;
        var result=later.Select(k=>source.Model.Row(k)).OfType<ProfileRow>().Where(r=>r.CanFetch&&!r.Busy).ToArray();
        foreach(var key in later)SetWaiting(target,key,false);
        later.Clear();strip.Waiting(0);
        return result;
    }

    void ClearWaiting(Firmware target,bool keepChecked)
    {
        if(later.Count==0)return;
        int n=later.Count;
        foreach(string key in later)
        {
            SetWaiting(target,key,false);
            if(keepChecked&&target.Same(downloads.Model.Target)&&downloads.Model.Row(key) is {CanMark:true} row)row.Marked=true;
        }
        later.Clear();
        strip.Waiting(0);
        if(!closing)
        {
            Record($"Очередь остановлена · пропущено {n}","warn");
            downloads.Touch();SelectedCount();SetProfileAccess();
        }
    }
}
