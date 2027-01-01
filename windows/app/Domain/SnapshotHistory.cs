using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CarrierSelector;

// Closed vocabulary. A free-form note, subscriber key, device handle or
// fingerprint of such a key is never part of a history record.
internal enum SnapshotMark { Earlier, Reading, BeforeUpdate, AfterUpdate, BeforeChange, AfterChange, BeforeReturn, AfterReturn, Check }
internal enum SnapshotLink { Unpaired, Suggested, Manual }
internal enum SnapshotFileChange { Added, Removed, Modified }
internal sealed record SnapshotPart(string Label,SnapshotFileChange Kind);

public sealed partial record SnapshotFiles(Dictionary<string,string> Files,int[] Facts)
{
    internal const int Count=11;
    [GeneratedRegex(@"\A(?:carrier\.plist|Info\.plist|supported_devices\.plist|profile\.mobileconfig|carrier\.ims|signatures/common\.plist|(?:signatures/)?overrides(?:_[A-Z][0-9]{1,3}[A-Z]?){1,16}\.(?:plist|der\.pri)|part-[0-9a-f]{64})\z",RegexOptions.CultureInvariant)]
    private static partial Regex PublicMember();
    internal bool Valid()
    {
        if(Files is not {Count:>0 and <=128}||!Files.ContainsKey("carrier.plist")||!Files.ContainsKey("Info.plist")||
           Files.Any(p=>p.Key.Length>128||!PublicMember().IsMatch(p.Key)||
              p.Value is not {Length:64}||!p.Value.All(char.IsAsciiHexDigitLower))||
           Facts is not {Length:Count})return false;
        for(int i=0;i<Count;i++)
            if(Facts[i]!=0 && !(i switch{4 or 5=>Facts[i] is 3 or 4 or 5,9 or 10=>Facts[i] is 6 or 7 or 8,_=>Facts[i] is 1 or 2}))return false;
        return true;
    }
    internal static SnapshotPart[] Changes(SnapshotFiles a,SnapshotFiles b)
    {
        var result=new List<SnapshotPart>();
        foreach(string name in a.Files.Keys.Union(b.Files.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            string? before=a.Files.GetValueOrDefault(name),after=b.Files.GetValueOrDefault(name);
            if(before==after)continue;
            result.Add(new(name,before==null?SnapshotFileChange.Added:after==null?SnapshotFileChange.Removed:SnapshotFileChange.Modified));
        }
        return result.ToArray();
    }
}

internal sealed record SnapshotContext(int Slot,string CatalogName,string CatalogVersion,bool LocalCatalog,SnapshotFiles? Local);
internal sealed record SnapshotEntry(int Id,SnapshotMark Mark,bool Pinned,int Plan,bool Partial,
    ProfileSnapshot Seen,SnapshotContext[] Context)
{
    internal SnapshotContext? For(int slot)=>Context.SingleOrDefault(x=>x.Slot==slot);
    internal bool Valid()
    {
        if(Id<0||!Enum.IsDefined(Mark)||Seen==null||!Seen.ValidHistory()||Context==null||
           Plan<0||Plan>3||(Plan!=0&&Mark is not (SnapshotMark.BeforeChange or SnapshotMark.BeforeReturn)))return false;
        if(Mark==SnapshotMark.Earlier)return Context.Length==0&&Plan==0&&Seen.IsValid();
        if(Context.Length!=Seen.Lines.Length)return false;
        int available=0;
        for(int i=0;i<Context.Length;i++)
        {
            var row=Seen.Lines[i];
            var info=Context[i];
            if(info==null||row.Slot!=info.Slot||
               info.CatalogName!=ProfileSnapshot.SafePackage(info.CatalogName)||
               (info.CatalogVersion!=""&&(!ProfileSnapshot.SafeNumber(info.CatalogVersion)||info.CatalogName==""))||
               info.Local!=null&&(!row.Known||!info.Local.Valid()))return false;
            available|=row.Slot;
        }
        return (Plan&available)==Plan;
    }

    internal static SnapshotEntry? Observe(CatalogData? view)
    {
        if(view?.Lines==null||view.Lines.Values.Any(x=>x==null)||ProfileSnapshot.Capture(view) is not {} snapshot)return null;
        List<SnapshotContext> contexts=[];
        foreach(var line in snapshot.Lines)
        {
            var raw=view.Lines[line.Slot==1?"kOne":"kTwo"];
            var label=view.Ready&&raw.CatalogSource is "firmware" or "local"?ProfileSnapshot.SafePackage(raw.CatalogProfile):"";
            var version=label!=""&&ProfileSnapshot.SafeNumber(raw.CatalogVersion)?raw.CatalogVersion:"";
            var evidence=raw.ComparisonFiles;
            if(!view.Ready||!line.Known||evidence?.Valid()!=true)evidence=null;
            contexts.Add(new(line.Slot,label,version,label!=""&&raw.CatalogSource=="local",evidence));
        }
        // The timestamp belongs to the USB reply rather than to opening/saving
        // the dialog. Previewing a catalog never creates a new observation.
        var seen=snapshot with {Taken=view.ObservedUtc};
        if(seen.Build==""&&ProfileSnapshot.PublicBuild(seen.Product,seen.Version,view.Target?.Build))
            seen=seen with{Build=view.Target!.Build};
        var partial=!view.Ready||snapshot.Lines.Length!=view.Lines.Count||snapshot.Lines.Any(x=>!x.Known);
        var item=new SnapshotEntry(0,SnapshotMark.Reading,false,0,partial,seen,[..contexts]);
        return item.Valid()?item:null;
    }

    internal static SnapshotEntry Legacy(ProfileSnapshot sample)=>new(1,SnapshotMark.Earlier,true,0,true,sample,[]);
    internal bool Same(SnapshotEntry? other)
    {
        if(other==null||Id!=other.Id||Seen.Taken!=other.Seen.Taken||Partial!=other.Partial||Plan!=other.Plan||
            Mark!=other.Mark||!Seen.SameReading(other.Seen)||Context.Length!=other.Context.Length)return false;
        foreach(var a in Context)
        {
            var b=other.For(a.Slot);
            if(b==null||a.CatalogName!=b.CatalogName||a.CatalogVersion!=b.CatalogVersion||a.LocalCatalog!=b.LocalCatalog)return false;
            if(a.Local==null||b.Local==null){if(a.Local!=b.Local)return false;continue;}
            if(!a.Local.Facts.SequenceEqual(b.Local.Facts)||SnapshotFiles.Changes(a.Local,b.Local).Length!=0)return false;
        }
        return true;
    }
}

internal sealed record SnapshotPair(WatchedProfile? Old,WatchedProfile? New,SnapshotLink Link,
    SnapshotContext? OldContext,SnapshotContext? NewContext,bool Outside)
{
    internal bool Paired=>Old!=null&&New!=null&&Link!=SnapshotLink.Unpaired;
    internal bool Moved=>Paired&&Old!.Slot!=New!.Slot;
    internal bool ChangedName=>Paired&&Old!.Profile!=""&&New!.Profile!=""&&Old.Profile!=New.Profile;
    internal bool ChangedVersion=>Paired&&Old!.Known&&New!.Known&&!ProfileSnapshot.SameVersion(Old.Version,New.Version);
    internal bool SameProfile=>Paired&&Old!.Known&&New!.Known&&!ChangedName&&!ChangedVersion;
    internal bool CatalogChanged=>Paired&&OldContext is {CatalogName.Length:>0} a&&NewContext is {CatalogName.Length:>0} b&&
        (a.CatalogName!=b.CatalogName||a.CatalogVersion!=""&&b.CatalogVersion!=""&&!ProfileSnapshot.SameVersion(a.CatalogVersion,b.CatalogVersion));
    internal bool DifferentCatalogCoverage=>Paired&&
        ((OldContext?.CatalogName is {Length:>0})!=(NewContext?.CatalogName is {Length:>0})||
         (OldContext?.CatalogVersion is {Length:>0})!=(NewContext?.CatalogVersion is {Length:>0}));
    internal bool CanCompareFiles=>Paired&&OldContext?.Local!=null&&NewContext?.Local!=null;
    internal SnapshotPart[] Changes()=>CanCompareFiles?SnapshotFiles.Changes(OldContext!.Local!,NewContext!.Local!):[];
    internal int Priority=>Outside?0:ChangedName||ChangedVersion?1:!SameProfile?2:CatalogChanged||Changes().Length>0||Moved?3:4;
}

internal sealed record SnapshotDiff(SnapshotEntry? Left, SnapshotEntry? Right,SnapshotPair[] Pairs)
{
    internal bool DifferentDevice=>Left!=null&&Right!=null&&Left.Seen.Product!=Right.Seen.Product;
    internal bool DifferentOS=>Left!=null&&Right!=null&&Left.Seen.Version!=Right.Seen.Version;
    internal bool DifferentBuild=>Left?.Seen.Build is {Length:>0} a&&Right?.Seen.Build is {Length:>0} b&&a!=b;
    internal bool MissingBuild=>Left!=null&&Right!=null&&(Left.Seen.Build==""||Right.Seen.Build=="");
    internal bool OutOfOrder=>Left!=null&&Right!=null&&Right.Seen.Taken<=Left.Seen.Taken;
    internal bool Incomplete=>Left?.Partial==true||Right?.Partial==true;
    internal bool Unpaired=>Pairs.Any(x=>!x.Paired);

    // Null mapping = labels only, never identity. An explicit mapping replaces
    // ALL suggestions. It lives only for the current ordered pair of observations.
    internal static SnapshotDiff Compare(SnapshotEntry? left,SnapshotEntry? right,
                                       IReadOnlyDictionary<int,int>? manual=null)
    {
        var a=left?.Seen.Lines??[];var b=right?.Seen.Lines??[];
        bool same=left!=null&&right!=null&&left.Seen.Product==right.Seen.Product;
        if(manual!=null&&(!same||manual.Any(p=>!b.Any(x=>x.Slot==p.Key)||!a.Any(x=>x.Slot==p.Value))||
               manual.Values.Distinct().Count()!=manual.Count))throw new ArgumentException("Invalid comparison");
        List<SnapshotPair> rows=[];
        HashSet<int> used=[];
        foreach(var line in b)
        {
            WatchedProfile? first=null;
            if(same&&manual!=null)first=a.SingleOrDefault(x=>x.Slot==manual.GetValueOrDefault(line.Slot));
            if(same&&manual==null&&line.Network!=""&&b.Count(x=>x.Network==line.Network)==1)
            {
                var possible=a.Where(x=>x.Network==line.Network).ToArray();
                if(possible.Length==1)first=possible[0];
            }
            if(first!=null)used.Add(first.Slot);
            var pair=new SnapshotPair(first,line,first==null?SnapshotLink.Unpaired:
                manual!=null?SnapshotLink.Manual:SnapshotLink.Suggested,first==null?null:left!.For(first.Slot),right!.For(line.Slot),false);
            if(left is {Plan:>0}&&first!=null&&right.Seen.Taken>left.Seen.Taken&&
               (first.Slot&left.Plan)==0&&(pair.ChangedName||pair.ChangedVersion))
                pair=pair with{Outside=true};
            rows.Add(pair);
        }
        foreach(var line in a.Where(x=>!used.Contains(x.Slot)))
            rows.Add(new(line,null,SnapshotLink.Unpaired,left!.For(line.Slot),null,false));
        return new(left,right,[..rows.OrderBy(r=>r.Priority)]);
    }
}
