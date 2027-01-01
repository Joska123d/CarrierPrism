using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CarrierSelector;

// A user-requested comparison of two observations. It has no device identifier,
// no installation key and no path into the restore, install or support protocol.
internal sealed record WatchedProfile(int Slot,string Network,string Profile,string Version)
{
    [JsonIgnore] public bool Known=>Profile!=""&&Version!="";
    [JsonIgnore] public string Operator=>OperatorIdentity.KnownName(Network)??"Оператор не определён";
    [JsonIgnore] public string Caption=>Profile==""?"Профиль не распознан":
        Version==""?Profile+" · версия неизвестна":Profile+" "+Version;
}

internal enum LineOutcome { Current, Previous, Match, Version, Profile, Unknown, DifferentLine, NotVisible }

internal sealed record LineCheck(WatchedProfile? Before,WatchedProfile? After,LineOutcome Outcome,bool BySlot=false)
{
    public string Name
    {
        get
        {
            var line=After??Before!;
            string slot=Before is {} a&&After is {} b&&a.Slot!=b.Slot?$"SIM {a.Slot} → SIM {b.Slot}":$"SIM {line.Slot}";
            return slot+"   ·   "+line.Operator;
        }
    }
    public string Label=>Outcome switch
    {
        LineOutcome.Match=>"Название и версия совпадают",
        LineOutcome.Version=>"Изменилась версия",
        LineOutcome.Profile=>"Изменился профиль",
        LineOutcome.Unknown=>"Сравнить не удалось",
        LineOutcome.DifferentLine=>"Сейчас · нет пары в снимке",
        LineOutcome.NotVisible=>"В снимке · сейчас нет совпадения",
        LineOutcome.Previous=>"В снимке",
        _=>"Сейчас"
    };
    public string Tone=>Outcome switch
    {
        LineOutcome.Match when !BySlot=>"Good",
        LineOutcome.Unknown or LineOutcome.NotVisible or LineOutcome.DifferentLine=>"Warning",
        _=>"AccentInk"
    };
}

internal sealed partial record ProfileSnapshot(string Format,DateTimeOffset Taken,string Product,
                                              string Version,string Build,bool HasReference,WatchedProfile[] Lines)
{
    const string Schema="CarrierPrism.profiles/1";

    // Capture only names from the embedded public vocabulary. Never save a
    // raw operator label, SIM number, USB handle, ID, path or user-entered text.
    static string Name(string? value)=>value is not (null or "" or "Unknown" or "Carrier") &&
        PublicVocabulary.IsPackage(value)?value:"";
    [GeneratedRegex(@"\A[1-9][0-9]{0,2}\.[0-9]{1,3}(?:\.[0-9]{1,3})?\z",RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();
    static bool Numeric(string? value)=>value is {Length:>0 and <=11}&&NumberPattern().IsMatch(value);
    [GeneratedRegex(@"\A[1-9][0-9][A-Z][0-9]{2,5}[a-z]?\z",RegexOptions.CultureInvariant)]
    private static partial Regex BuildPattern();
    internal static bool PublicBuild(string product,string version,string? build)=>
        build is {Length:>=5 and <=9}&&BuildPattern().IsMatch(build)&&
        !((BuiltInReleases.All.GetValueOrDefault(product)?.Any(v=>v.Build==build&&v.Version!=version))??false);
    static IosChoice? Find(string product,string version,string? build)=>
        BuiltInReleases.All.GetValueOrDefault(product)?.FirstOrDefault(v=>v.Build==build&&v.Version==version);
    [JsonIgnore] public string Model=>PublicVocabulary.Model(Product)??"Устройство Apple";
    [JsonIgnore] public bool Tablet=>Product.StartsWith("iPad",StringComparison.Ordinal);
    [JsonIgnore] public string SystemLabel=>(Tablet?"iPadOS ":"iOS ")+(Find(Product,Version,Build)?.ToString()??(Build==""?Version:$"{Version} ({Build})"));
    internal static string SafePackage(string? value)=>Name(value);
    internal static bool SafeNumber(string? value)=>Numeric(value);
    // Display comparison only. Keep the original reading, file checks and write guards exact.
    internal static bool SameVersion(string a,string b)=>ConfirmationCheck.CompareVersions(a,b)==0;
    public bool IsValid()=>ValidHistory()&&(Build==""||Find(Product,Version,Build)!=null)&&Lines.Any(x=>x.Known);
    internal bool ValidHistory()
    {
        if(Format!=Schema||Product is null||PublicVocabulary.Model(Product)==null||!Numeric(Version)||
           Taken==default||Taken.Offset!=TimeSpan.Zero||Build==null||
           Build!=""&&Find(Product,Version,Build)==null&&!PublicBuild(Product,Version,Build)||Lines is not {Length:1 or 2}||
           Tablet&&Lines.Length!=1)return false;
        int previous=0;
        foreach(var line in Lines)
        {
            if(line==null||line.Slot<=previous||line.Slot>2||line.Network is null or "other"||
               line.Network!=""&&Handbook.Manual.ById(line.Network)==null||
               line.Profile!=Name(line.Profile)||line.Version!=""&&!Numeric(line.Version))return false;
            previous=line.Slot;
        }
        return true;
    }

    public static ProfileSnapshot? Capture(CatalogData? data)
    {
        if(data?.Target is not {} target||string.IsNullOrEmpty(target.Product)||
           PublicVocabulary.Model(target.Product)==null||!Numeric(target.Version)||
           data.Lines.Keys.Any(k=>k is not ("kOne" or "kTwo")))return null;
        var lines=new List<WatchedProfile>();
        foreach(string key in new[]{"kOne","kTwo"})
        {
            if(data.Lines.GetValueOrDefault(key) is not {} line||!(line.Identified??line.Usable))continue;
            var network=OperatorIdentity.Line(line);
            lines.Add(new(key=="kOne"?1:2,network,Name(line.Profile),Numeric(line.Version)?line.Version:""));
        }
        if(lines.Count==0||target.Tablet&&lines.Count!=1)return null;
        var build=Find(target.Product,target.Version,target.Build)?.Build??"";
        return new(Schema,DateTimeOffset.UtcNow,target.Product,target.Version,build,build!=""&&Handbook.Reference(target)!=null,[..lines]);
    }

    public GuideSet? ReferenceSet()
    {
        if(!HasReference||Build=="")return null;
        var possible=Handbook.Examples.Snapshots.Concat(Handbook.Matches).Where(g=>
            g.Target.Product==Product&&g.Target.Version==Version&&g.Target.Build==Build).Take(2).ToArray();
        return possible.Length==1?possible[0]:null;
    }

    public static (GuideFile Left,GuideFile Right)? Examples(ProfileSnapshot? old,ProfileSnapshot? now,LineCheck item)
    {
        if(old==null||now==null||old.Product!=now.Product||
           item.Before is not {Known:true} first||item.After is not {Known:true} second||
           item.Outcome is not (LineOutcome.Profile or LineOutcome.Version or LineOutcome.Match)||
           !old.Lines.Contains(first)||!now.Lines.Contains(second)||
           old.Build==now.Build&&first.Profile==second.Profile&&first.Version==second.Version)return null;
        if(old.ReferenceSet() is not {} a||now.ReferenceSet() is not {} b||
            !StringComparer.OrdinalIgnoreCase.Equals(a.Target.Hardware,b.Target.Hardware))return null;
        static GuideFile? Exact(GuideSet data,WatchedProfile line)
        {
            var possible=data.Files.Where(f=>!f.Bundled&&f.Name==line.Profile&&f.Version==line.Version&&
                f.Values.Length==Handbook.Examples.Fields.Length).Take(2).ToArray();
            return possible.Length==1?possible[0]:null;
        }
        if(Exact(a,first) is {} l&&Exact(b,second) is {} r)return (l,r);
        return null;
    }

    public bool SameReading(ProfileSnapshot? other)=>other is not null&&other.Product==Product&&
        other.HasReference==HasReference&&other.Build==Build&&other.Version==Version&&Lines.SequenceEqual(other.Lines);

    public static LineCheck[] Compare(ProfileSnapshot? old,ProfileSnapshot? now)
    {
        var result=new List<LineCheck>();
        if(old==null||now==null||old.Product!=now.Product)
        {
            if(old!=null)result.AddRange(old.Lines.Select(x=>new LineCheck(x,null,LineOutcome.Previous)));
            if(now!=null)result.AddRange(now.Lines.Select(x=>new LineCheck(null,x,LineOutcome.Current)));
            return [..result];
        }
        var used=new HashSet<int>();
        foreach(var line in now.Lines)
        {
            // Names and versions can change. They must never be used to
            // identify a SIM. Duplicate brands require manual pairing.
            var possible=old.Lines.Where(x=>line.Network!=""&&x.Network==line.Network).ToArray();
            bool bySlot=possible.Length>1||now.Lines.Count(x=>x.Network==line.Network)>1;
            var before=bySlot?null:possible.SingleOrDefault();
            if(before==null)
            {
                result.Add(new(null,line,LineOutcome.DifferentLine));
                continue;
            }
            used.Add(before.Slot);
            var outcome=!line.Known||!before.Known?LineOutcome.Unknown:
                before.Profile!=line.Profile?LineOutcome.Profile:
                SameVersion(before.Version,line.Version)?LineOutcome.Match:LineOutcome.Version;
            result.Add(new(before,line,outcome,bySlot));
        }
        foreach(var missing in old.Lines.Where(l=>!used.Contains(l.Slot)))
            result.Add(new(missing,null,LineOutcome.NotVisible));
        return [..result];
    }
}
