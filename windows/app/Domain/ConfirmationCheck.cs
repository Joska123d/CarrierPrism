using System.Text.RegularExpressions;

namespace CarrierSelector;

// A damaged prompt must never reach the decision UI. The worker checks
// the same profile identifiers again against the actual prepared package.
internal static partial class ConfirmationCheck
{
    [GeneratedRegex(@"\A[A-Za-z0-9_+-][A-Za-z0-9_.+-]{0,139}\z")]
    private static partial Regex PackageName();
    [GeneratedRegex(@"[0-9]{7}")]
    private static partial Regex LongNumber();
    [GeneratedRegex(@"\A[0-9]{1,6}(?:\.[0-9]{1,6}){0,6}\z")]
    private static partial Regex Version();

    internal static bool Identifier(string? id,int length) =>
        id!=null && id.Length==length && id.All(char.IsAsciiHexDigitLower);

    internal static bool General(string? name)=>
        name is not null&&(name.Equals("Unknown",StringComparison.OrdinalIgnoreCase)
            ||name.Equals("Carrier",StringComparison.OrdinalIgnoreCase)
            ||name.Equals("None",StringComparison.OrdinalIgnoreCase)
            ||name.Equals("Null",StringComparison.OrdinalIgnoreCase));

    internal static bool ValidPackageLabel(string? value)=>
        value is {Length:>0 and <=189}&&Target(value.Split(' '),false,fileOnly:true);

    static bool Target(string[]? pair,bool reset,bool fileOnly=false)
    {
        if(pair is not [string name,string version])return false;
        if(reset && name=="" && version=="")return true;
        if(!fileOnly&&General(name))return false;
        return PackageName().IsMatch(name) && !name.EndsWith('.') && !name.Contains("..") &&
            !LongNumber().IsMatch(name) && ((reset && version=="0") ||
            Version().IsMatch(version) && version.Any(c=>c is >= '1' and <= '9'));
    }

    // The engine compares integer components and ignores trailing zeroes.
    // A changed package or a reset belongs to a different operation.
    static bool Newer(SimLine line,string[] proposed)=>
        line.Profile==proposed[0]&&CompareVersions(line.Version,proposed[1]) is >0;

    // Positive when the proposed version is newer. Do not treat unreadable
    // components as a tie, even for an informational inventory.
    internal static int? CompareVersions(string? version,string? proposed)
    {
        if(version==null||proposed==null||!Version().IsMatch(version)||!Version().IsMatch(proposed))
            return null;
        var old=version.Split('.');
        var next=proposed.Split('.');
        for(int i=0;i<Math.Max(old.Length,next.Length);i++)
        {
            int current=i<old.Length?int.Parse(old[i],System.Globalization.CultureInfo.InvariantCulture):0;
            int candidate=i<next.Length?int.Parse(next[i],System.Globalization.CultureInfo.InvariantCulture):0;
            if(current!=candidate)return candidate.CompareTo(current);
        }
        return 0;
    }

    internal static bool ValidOffer(string method,CatalogData? device,UpdatePlan plan)
    {
        if(method is not ("updates" or "rollback") || method!=plan.Action ||
           device is not {Ready:true} || device.Target?.Tablet!=false ||
           plan.Choices is not {Length:<=2} choices ||
           plan.Blockers==null || plan.Notes==null || plan.Blockers.Any(s=>s==null) || plan.Notes.Any(s=>s==null) ||
           (choices.Length==0?plan.Ticket!="":!Identifier(plan.Ticket,36)))return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var option in choices)
        {
            if(option?.Slot is not ("kOne" or "kTwo") || !seen.Add(option.Slot) ||
               !device.Lines.TryGetValue(option.Slot,out var line) || line is not {Usable:true} ||
               option.Current!=line.Now || option.Proposed is not {Length:>0 and <=189} name ||
               option.Changes is not {Length:<=45} changes || changes.Any(s=>s is not {Length:<=640}))return false;
            var pair=name.Split(' ');
            if(!Target(pair,false) || method=="updates" && (option.Resume || !Newer(line,pair)))return false;
        }
        return true;
    }

    internal static bool Complete(Notification msg)
    {
        if(msg.Id<=0 || !Identifier(msg.Nonce,36) || msg.Success || msg.Renew ||
           msg.ProfileKeys is not {Length:<=5000} keys || msg.Targets is not {Count:<=2} lines ||
           msg.Servers is not {Count:<=2} servers || msg.Prompt is not {Length:<=1800} ||
           msg.Summary is not {Length:<=16000} || msg.Details is not {Length:<=24000})return false;
        if(msg.KindName is "DELETE_CACHE" or "DELETE_PROFILES")
        {
            static bool Field(string? s)=>s is {Length:>0 and <=48}&&!string.IsNullOrWhiteSpace(s)&&!s.Any(char.IsControl);
            if(msg.CacheTarget is not {} t||!Field(t.Product)||!Field(t.Hardware)||!Field(t.Version)||!Field(t.Build))return false;
        }
        else if(msg.CacheTarget!=null)return false;
        if(msg.KindName is "CLEAR" or "DELETE_CACHE" or "DELETE_PROFILES")
            return lines.Count==0 && servers.Count==0 &&
                (msg.KindName!="DELETE_PROFILES" ? keys.Length==0 :
                 keys.Length>0 && keys.All(k=>Identifier(k,32)) &&
                 keys.Distinct(StringComparer.Ordinal).Count()==keys.Length);
        if(msg.KindName is not ("INSTALL" or "RESTORE" or "UPDATE" or "ROLLBACK" or "FOREIGN" or "RETRY" or "RESET")
           || keys.Length!=0 || lines.Count==0)return false;
        return lines.All(p=>p.Key is "kOne" or "kTwo" && Target(p.Value,msg.KindName=="RESET")) &&
               servers.All(p=>lines.ContainsKey(p.Key) && p.Value is {Length:>0 and <=110}
                   && !p.Value.Any(char.IsControl));
    }
}
