using System.Text.RegularExpressions;

namespace CarrierSelector;

// Independent display contract. No public_id, local path, hardware identifiers or write intent.
public sealed record ReleaseSample(string State,string? Version=null,SnapshotFiles? Evidence=null)
{
    internal bool Checked=>State=="checked";
    internal bool Valid()
    {
        if(Checked!=(Evidence!=null)||Evidence!=null&&!Evidence.Valid())return false;
        if(State is "noCatalog" or "multiple" or "unknown" or "absent")return Version is null;
        if(State=="incomplete"&&Version==null)return true;
        if(State is not ("checked" or "failed" or "missing" or "incomplete"))return false;
        return Version is {Length:>0 and <=59}&&Version.Any(c=>c is >= '1' and <= '9')&&
               Regex.IsMatch(Version,@"\A[0-9]{1,9}(?:\.[0-9]{1,9}){0,5}\z",RegexOptions.CultureInvariant);
    }
    internal bool CanLocate=>Version!=null&&State is "missing" or "failed" or "incomplete";
}

public sealed record ReleaseFocus(string Name,ReleaseSample Old,ReleaseSample New,int[]? Sections=null)
{
    internal static bool Named(string? n)=>n is {Length:>0 and <=160}&&char.IsAsciiLetterOrDigit(n[0])&&
        n.All(c=>char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '+' or '.');
    internal static bool Valid(ReleaseFocus[]? rows,bool paired)
    {
        if(rows==null)return true;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return rows.Length<=12&&rows.All(r=>r!=null&&Named(r.Name)&&seen.Add(r.Name)&&
            r.Old?.Valid()==true&&r.New?.Valid()==true&&r.New.State!="noCatalog"&&
            !(r.Old.State=="absent"&&r.New.State=="absent")&&
            (!r.Pair||r.Parts.Length!=0||r.Old.Evidence!.Facts.SequenceEqual(r.New.Evidence!.Facts))&&
            (r.Old.State=="noCatalog")==!paired&&
            (r.Sections==null||r.Old.Checked&&r.New.Checked&&
                r.Sections.Length<=19&&r.Sections.All(i=>i>=0&&i<=18)&&
                r.Sections.Distinct().Count()==r.Sections.Length&&
                (r.Sections.Length==0||r.Old.Evidence!.Files["carrier.plist"]!=r.New.Evidence!.Files["carrier.plist"])));
    }
    internal bool Pair=>Old.Checked&&New.Checked;
    // Display only. The transport accepts up to six 9-digit components.
    // Number formatting must never suppress a separate file comparison.
    internal bool NumberChanged=>Old.Version!=null&&New.Version!=null&&
        Old.Version!=New.Version&&!EquivalentNumber(Old.Version,New.Version);
    private static bool EquivalentNumber(string left,string right)
    {
        var a=left.Split('.');
        var b=right.Split('.');
        for(int i=0;i<Math.Max(a.Length,b.Length);i++)
        {
            var x=i<a.Length?a[i].TrimStart('0'):string.Empty;
            var y=i<b.Length?b[i].TrimStart('0'):string.Empty;
            if(x!=y)return false;
        }
        return true;
    }
    internal SnapshotPart[] Parts=>Pair?SnapshotFiles.Changes(Old.Evidence!,New.Evidence!):[];
    internal int[] Different=>ComparedFields(false,false);
    // A missing value in the evidence is not an "off" value. Keep one-sided
    // readings separate from actual changes and from unverified packages.
    internal static bool VisibleField(int field,bool tablet)=>!tablet||field is 4 or 5 or 7 or 8;
    internal int[] ComparedFields(bool tablet,bool oneSide)
    {
        if(!Pair)return [];
        var a=Old.Evidence!.Facts;var b=New.Evidence!.Facts;
        return Enumerable.Range(0,SnapshotFiles.Count).Where(i=>VisibleField(i,tablet)&&
            a[i]!=b[i]&&((a[i]==0||b[i]==0)==oneSide)).ToArray();
    }
    internal bool ListedChange=>Old.State=="absent"&&New.Version!=null||New.State=="absent"&&Old.Version!=null;
    internal bool Differs=>ListedChange||NumberChanged||Pair&&(Parts.Length>0||Different.Length>0);
    internal bool NeedsReview=>Differs||!Pair;
    internal bool OnlyMetadata=>Pair&&Old.Evidence!.Facts.SequenceEqual(New.Evidence!.Facts)&&Parts.Length>0&&
        Parts.All(x=>x.Label=="Info.plist"||x.Label.StartsWith("signatures/",StringComparison.Ordinal));
    internal int Rank=>Different.Length>0?0:Differs?1:!Pair?2:3;
}
