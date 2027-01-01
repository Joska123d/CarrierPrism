using System.Text.Json.Serialization;

namespace CarrierSelector;

// Local observations only. No path, installation key, USB identity or device command.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ReturnFact(string State,string Name="",string Version="")
{
    internal string Caption=>Name+" "+Version;
    internal bool Shaped()=>State is "record" or "prepared" or "listed" or "included" or "both" or "draft" or "stored"
        ? !string.IsNullOrEmpty(Name)&&!string.IsNullOrEmpty(Version)&&
          !ConfirmationCheck.General(Name)&&ConfirmationCheck.ValidPackageLabel(Caption)
        : Name==""&&Version=="";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ReturnLine(ReturnFact Baseline,ReturnFact Package,ReturnFact Point)
{
    // The local record may have been moved or corrected since the USB read.
    // Keep the new observation visible but never reuse the old write context.
    internal bool ChangedSince(SimLine line)=>Baseline.State=="changed"||line.BaselineState switch
    {
        "saved"=>Baseline.State!="record"||line.Original!=Baseline.Caption,
        "missing"=>Baseline.State!="missing",
        "incomplete"=>Baseline.State!="general",
        "unreadable"=>Baseline.State!="unreadable",
        "" or "unchecked"=>false,
        _=>true
    };

    internal bool Consistent()
    {
        if(Baseline?.Shaped()!=true||Package?.Shaped()!=true||Point?.Shaped()!=true||
           Point.State is not ("draft" or "stored" or "damaged" or "absent" or "interrupted" or
                               "unsupported" or "legacy" or "other" or "general" or "tablet"))return false;
        if(Baseline.State!="record")
            return Baseline.State is ("missing" or "unreadable" or "general" or "changed")&&Package.State=="unchecked";
        return Package.State switch
        {
            "listed"=>Baseline.Caption==Package.Caption,
            "included" or "both"=>Point.State!="tablet"&&Baseline.Caption==Package.Caption,
            "prepared"=>Point.State!="tablet"&&Baseline.Name==Package.Name&&
                        ConfirmationCheck.CompareVersions(Baseline.Version,Package.Version) is >=0,
            "unconfirmed"=>Point.State!="tablet",
            "absent"=>true,
            _=>false
        };
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ReturnInventory(Dictionary<string,ReturnLine> Lines)
{
    internal bool Consistent()=>Lines is {Count:1 or 2}&&
        Lines.All(p=>p.Key is ("kOne" or "kTwo")&&p.Value?.Consistent()==true);

    internal bool Matches(CatalogData? device)
    {
        if(!Consistent()||device is not {Ready:true,Target:{} target,Handle:{Length:>0}}||
           Lines.Count!=device.Lines.Count(p=>p.Value.Usable)||target.Tablet&&Lines.Count!=1)return false;
        foreach(var (slot,value) in Lines)
        {
            if(device.Lines.GetValueOrDefault(slot) is not {Usable:true} line||
               (value.Point.State=="tablet")!=target.Tablet)return false;
            if(value.Baseline.State=="record"&&line.BaselineState=="saved"&&
               line.Original!=value.Baseline.Caption)return false;
        }
        return true;
    }
}
