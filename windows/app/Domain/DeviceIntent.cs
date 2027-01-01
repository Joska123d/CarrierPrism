namespace CarrierSelector;

// Per-operation snapshot. A service can omit an already active line from
// install/restore, never add one. Retries must match the confirmed subset.
internal sealed class DeviceIntent(CatalogData device,string action,Dictionary<string,string?> choices,
    IEnumerable<string>? alreadyReset=null)
{
    readonly Dictionary<string,string?> chosen=new(choices,StringComparer.Ordinal);
    readonly HashSet<string> resume=new(alreadyReset??[],StringComparer.Ordinal);
    readonly HashSet<string> seen=new(StringComparer.Ordinal);
    Dictionary<string,string>? reviewed;
    // A re-read can replace one row in the same CatalogData dictionary. A
    // pending consent covers the whole observed set, including the other SIM.
    readonly KeyValuePair<string,SimLine>[] original=device.Lines.ToArray();
    internal bool ContextMatches(CatalogData? current)=>ReferenceEquals(device,current)&&
        current.Lines.Count==original.Length&&
        original.All(p=>ReferenceEquals(p.Value,current.Lines.GetValueOrDefault(p.Key)));
    Dictionary<string,string>? pendingServers;
    Notification? pending;
    internal void Invalidate()=>Mismatch=true;

    // The receipt does not override the visible rows. An unselected SIM
    // must keep its profile. Only reset allows a newer native version.
    internal bool AgreesWith(CatalogData current)
    {
        if(!confirmed||declined||Mismatch||pending!=null||reviewed==null||
           device.Target?.Same(current.Target)!=true)return false;
        foreach(var (slot,before) in original)
        {
            if(before.Identified!=true&&!reviewed.ContainsKey(slot))continue;
            if(!current.Lines.TryGetValue(slot,out var now)||now.Identified!=true||
                now.Mcc!=before.Mcc||now.Mnc!=before.Mnc||
                !ConfirmationCheck.ValidPackageLabel(now.Now)||ConfirmationCheck.General(now.Profile))return false;
            if(!reviewed.TryGetValue(slot,out var selected))
            {
                if(now.Profile!=before.Profile||now.Version!=before.Version)return false;
            }
            else if(now.Now!=selected &&
                (action!="RESET"||selected.Split(' ') is not [string name,string version]||
                 name!=now.Profile||ConfirmationCheck.CompareVersions(version,now.Version) is not >=0))return false;
        }
        return current.Lines.All(row=>row.Value.Identified!=true||
            original.Any(old=>old.Key==row.Key&&old.Value.Identified==true));
    }
    bool confirmed,foreignAccepted,declined;
    internal bool Mismatch {get;private set;}

    // A worker can report a completed transfer only after the user accepted
    // this exact operation. It still needs an independent read of the phone.
    internal bool Accepts(DeviceResult result)
    {
        if(Mismatch||string.IsNullOrWhiteSpace(result.Message))return false;
        // An auxiliary receipt never grants authority or confirms a transfer.
        if(result.ReceiptIssue&&(action=="RESET"||!confirmed||result.Status is not ("reported" or "unconfirmed" or "failed")))return false;
        if(result.ProfileMismatch)
            return result is {Status:"unconfirmed",Token:"",TrustDenied:false,LocalIssue:false,ReturnIssue:false}
                && action=="RESET" && confirmed && !declined && pending==null;
        if(result.Status=="unconfirmed")
            return result.Token==""&&!(result.TrustDenied&&(result.LocalIssue||result.ReturnIssue));
        if(result.TrustDenied||result.ReturnIssue||result.LocalIssue)return false;
        return result.Status switch
        {
            "reported"=>confirmed&&!declined&&pending==null&&ConfirmationCheck.Identifier(result.Token,36),
            "failed" or "unchanged" or "cancelled"=>result.Token=="",
            _=>false
        };
    }

    internal string RollbackNotice(bool english=false)
    {
        var reset=chosen.Keys.Where(k=>!resume.Contains(k)).Order(StringComparer.Ordinal).ToArray();
        if(english)
        {
            if(reset.Length==0)
                return "Reset already confirmed. The saved profile still needs to be installed. Keep the cable connected until the check finishes.";
            string lines=string.Join(" and ",reset.Select(k=>k=="kOne"?"SIM 1":"SIM 2"));
            return "CarrierPrism will reset the assignment for "+lines+" and restore the saved settings. "+
                   "Your iPhone may restart twice. Unlock it after each restart and keep the cable connected.";
        }
        if(reset.Length==0)
            return "Сброс уже подтверждён. Осталось установить сохранённый профиль. Не отключайте кабель до конца проверки.";
        string targets=string.Join(" и ",reset.Select(k=>k=="kOne"?"SIM 1":"SIM 2"));
        return "Сначала программа сбросит привязку для "+targets+", затем вернёт сохранённые настройки. "+
               "Возможны две перезагрузки. Разблокируйте iPhone после каждой и оставьте кабель подключённым.";
    }

    bool Matches(string op,CatalogData? current,Notification msg)
    {
        if(!ContextMatches(current) || declined || Mismatch ||
           (op,action) is not (("bind","INSTALL") or ("restore","RESTORE") or ("reset","RESET")
               or ("apply","UPDATE") or ("apply","ROLLBACK")))return false;
        if(confirmed)
        {
            if(msg.KindName!="RETRY" || action=="RESET")return false;
        }
        else if(msg.KindName=="FOREIGN")
        {
            if(foreignAccepted || action is not ("INSTALL" or "RESTORE"))return false;
        }
        else if(msg.KindName!=action)return false;
        if(msg.Targets.Count==0 || (reviewed!=null && reviewed.Count!=msg.Targets.Count) ||
           (action is "UPDATE" or "ROLLBACK" or "RESET" && chosen.Count!=msg.Targets.Count))return false;
        bool foreign=false;
        foreach(var (slot,pair) in msg.Targets)
        {
            if(!chosen.TryGetValue(slot,out var expected) ||
               !device.Lines.TryGetValue(slot,out var line) || !line.Usable || line.Identified==false ||
               pair is not [string,string])return false;
            string value=string.Join(' ',pair);
            if(action=="RESTORE")
            {
                if(line.HistoryState is "pending" or "unreadable"||
                   line.BaselineState=="unreadable")return false;
                if(device.Target?.Tablet==true&&(line.BaselineState!="saved"||
                    !string.Equals(line.Original,value,StringComparison.Ordinal)))return false;
                if(line.BaselineState=="saved")
                {
                    if(!ConfirmationCheck.ValidPackageLabel(line.Original)||
                       line.Original.Split(' ') is not [string name,string version]||
                       name!=pair[0]||ConfirmationCheck.General(name)||
                       (version!=pair[1]&&ConfirmationCheck.CompareVersions(version,pair[1]) is not >0))return false;
                }
            }
            if((expected!=null && expected!=value) || (reviewed!=null && reviewed.GetValueOrDefault(slot)!=value))
                return false;
            foreign|=line.Mcc is not ("250" or "257");
        }
        return action is not ("INSTALL" or "RESTORE") || foreignAccepted || foreign==(msg.KindName=="FOREIGN");
    }

    internal bool Begin(string op,CatalogData? current,Notification msg)
    {
        if(pending==null && Matches(op,current,msg) && seen.Add(msg.Nonce))
        {
            pending=msg;
            pendingServers=new(msg.Servers,StringComparer.Ordinal);
            reviewed??=msg.Targets.ToDictionary(p=>p.Key,p=>string.Join(' ',p.Value),StringComparer.Ordinal);
            return true;
        }
        Mismatch=true;
        return false;
    }

    internal bool Resolve(string op,CatalogData? current,Notification msg,bool approved)
    {
        if(!approved){pending=null;declined=true;return false;}
        var asked=pending;
        pending=null;
        if(!ReferenceEquals(asked,msg)||!Matches(op,current,msg)||pendingServers==null||
           msg.Servers.Count!=pendingServers.Count||
           pendingServers.Any(p=>p.Value!=msg.Servers.GetValueOrDefault(p.Key)))
        {
            Mismatch=true;
            return false;
        }
        if(msg.KindName=="FOREIGN")foreignAccepted=true;
        else confirmed=true;
        return true;
    }
}
