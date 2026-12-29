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
    Notification? pending;
    bool confirmed,foreignAccepted,declined;
    internal bool Mismatch {get;private set;}

    // A worker can report a completed transfer only after the user accepted
    // this exact operation. It still needs an independent read of the phone.
    internal bool Accepts(DeviceResult result)
    {
        if(Mismatch||string.IsNullOrWhiteSpace(result.Message))return false;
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

    internal string RollbackNotice()
    {
        var reset=chosen.Keys.Where(k=>!resume.Contains(k)).Order(StringComparer.Ordinal).ToArray();
        if(reset.Length==0)
            return "Сброс уже подтверждён. Осталось установить сохранённый профиль. Не отключайте кабель до конца проверки.";
        string targets=string.Join(" и ",reset.Select(k=>k=="kOne"?"SIM 1":"SIM 2"));
        return "Сначала программа сбросит привязку для "+targets+", затем вернёт сохранённые настройки. "+
               "Возможны две перезагрузки. Разблокируйте iPhone после каждой и оставьте кабель подключённым.";
    }

    bool Matches(string op,CatalogData? current,Notification msg)
    {
        if(!ReferenceEquals(device,current) || declined || Mismatch ||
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
               !device.Lines.TryGetValue(slot,out var line) || !line.Usable)return false;
            string value=string.Join(' ',pair);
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
        if(!ReferenceEquals(asked,msg)||!Matches(op,current,msg))
        {
            Mismatch=true;
            return false;
        }
        if(msg.KindName=="FOREIGN")foreignAccepted=true;
        else confirmed=true;
        return true;
    }
}
