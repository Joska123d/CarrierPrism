using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CarrierSelector;

// Closed vocabulary, embedded in this EXE. Validation and attachment are
// independent of the catalogue, filter predicates, plan, and restore path.
internal sealed record FieldAtlas(int Schema,string[] Fields,string[] Kinds,
    GuideDetails.Map[] Sets,FieldAtlas.Layer[] Layers)
{
    internal sealed record Layer(Firmware Target,string Policy);
    internal bool Attach(GuideSet set,string[] fields)
    {
        if(Schema!=1||Kinds is not {Length:>0 and <=16384}||Sets is not {Length:>0 and <=512}||
            Fields is not {Length:31}||!Fields.SequenceEqual(fields))return false;
        var matches=Sets.Where(m=>m!=null&&set.Target.Same(m.Target)).Take(2).ToArray();
        if(matches is not [var map]||map.Indices==null||map.Indices.Length!=set.Files.Length||
            map.Roster!=GuideDetails.Roster(set.Files))return false;
        // A bad index is not permission to shift a row to a neighbouring file.
        foreach(int i in map.Indices.Distinct())
            if(i<0||i>=Kinds.Length||FileTrace.Parse(Kinds[i])==null)return false;
        var system=Find(set.Target);
        var observed=Handbook.ContextFor(set.Target,system);
        for(int i=0;i<set.Files.Length;i++)
            set.Files[i]=set.Files[i] with{FieldBasis=Kinds[map.Indices[i]],SystemBasis=system,Observed=observed,ArchiveTarget=set.Target};
        return true;
    }
    internal string? Find(Firmware? firmware)
    {
        if(firmware==null||Schema!=1||Layers is not {Length:>0 and <=4096})return null;
        string? found=null;
        foreach(var layer in Layers)
        {
            if(layer==null||!firmware.Same(layer.Target))continue;
            if(found!=null||!FileTrace.ValidSystem(layer.Policy))return null;
            found=layer.Policy;
        }
        return found;
    }
}

internal static partial class Handbook
{
    static readonly Lazy<FieldAtlas?> atlas=new(()=>
    {
        try{return Read<FieldAtlas>("FieldAtlas");}
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return null;}
    });
    static readonly Lazy<string[]> labels=new(()=>
    {
        try
        {
            var names=Read<string[]>("CarrierNames");
            return names is {Length:>0 and <=8192}&&names.All(n=>n is {Length:>0 and <=24}&&
                n.Trim()==n&&!n.Any(char.IsControl))&&names.Distinct(StringComparer.Ordinal).Count()==names.Length
                ?names:[];
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException){return [];}
    });
    internal static string BaseName(FileTrace? trace,bool alternative=false)
        =>IndexedName(trace,alternative?"altbrand":"brand");
    internal static string IndexedName(FileTrace? trace,string stem)
    {
        int id=NumberTag(trace,stem);
        return id>=0&&id<labels.Value.Length?labels.Value[id]:"";
    }
    internal static int NumberTag(FileTrace? trace,string stem)
    {
        if(trace==null)return -1;
        int id=-1;
        int n0=stem.Length;
        foreach(string t in trace.Tags)
        {
            if(!t.StartsWith(stem,StringComparison.Ordinal))continue;
            if(id>=0||t.Length-n0 is <1 or >4||t.Length>n0+1&&t[n0]=='0')return -1;
            int n=0;
            foreach(char c in t.AsSpan(n0))
            {
                if(!char.IsAsciiDigit(c))return -1;
                n=n*10+(c-'0');
            }
            id=n;
        }
        return id;
    }
    internal static string? SystemFor(Firmware? firmware)=>firmware==null?null:
        atlas.Value?.Find(firmware)??OsLibrary?.For(firmware)?.Policy;
}

internal sealed record FileTrace(string Sources,HashSet<string> Tags,string[] Conditional)
{
    internal int CenterId {get;init;}=-1;
    internal string ConnectionId {get;init;}="";
    internal string AccessRules {get;init;}="";
    internal NetworkNotes? Notes {get;init;}
    static readonly string[] WifiEndings=["WiFiCall","WiFi","Wi-Fi","WLAN Call","WiFi Call","VoWiFi","WiFi Calling"];
    internal string WifiSuffix {get;init;}="";
    internal string Xcap {get;init;}="";
    internal bool EvsRate {get;init;}
    internal readonly record struct AccessCount(int Roles,int Primary,int Options);
    internal AccessCount? Access {get;init;}
    internal bool OnlyAmr {get;init;}
    internal string SmsDomains {get;init;}="";
    // Do not display arbitrary strings received from the worker. Unknown tags
    // have no UI meaning, and an APN can only be an innocuous public label.
    static bool AccessPoint(string value)
    {
        if(value is "" or "*")return true;
        if(value.Length>194)return false;
        var names=value.Split(',');
        return names.Length<=3&&names.All(n=>n.Length is >0 and <=64&&n.Any(char.IsAsciiLetterOrDigit)&&
            n.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.')&&
            n[0]!='-'&&ComparisonText.Cell(n)==n);
    }
    internal Dictionary<int,string>? SimRules {get;init;}
    static Dictionary<int,string>? Variations(string text)
    {
        if(text.Length is 0 or >480)return null;
        var result=new Dictionary<int,string>();
        foreach(string value in text.Split(';'))
        {
            var pair=value.Split('=');
            if(pair.Length!=2||pair[0].Length is 0 or >2||!pair[0].All(char.IsAsciiDigit)||
                !int.TryParse(pair[0],out int i)||i is <0 or >29 or 27||result.ContainsKey(i))return null;
            var choices=pair[1].Split(',');
            if(choices.Length>3||choices.Distinct().Count()!=choices.Length)return null;
            var labels=new List<string>();
            foreach(string token in choices)
            {
                if(i is 14 or 15 or 16 or 25)
                {
                    if(token.Length is 0 or >63||!char.IsAsciiLetterOrDigit(token[0])||
                        !token.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_' or '.' or ' ')||
                        ComparisonText.Cell(token)!=token||
                        System.Text.RegularExpressions.Regex.IsMatch(token,"[0-9]{6,}|[0-9a-fA-F]{16}"))return null;
                    labels.Add(token);
                    continue;
                }
                string? title=token switch
                {
                    "on"=>"Включено","off"=>"Выключено","4g"=>"4G","lte"=>"LTE",
                    "sim"=>"По коду сети SIM","short"=>"Короткий номер","number"=>"Номер задан",
                    "yes"=>"Есть","swb"=>"До SWB","wifi"=>"Wi-Fi","cell"=>"Сотовая сеть","ims"=>"IMS",
                    _=>null
                };
                if(title==null)return null;
                labels.Add(title);
            }
            result.Add(i,string.Join(" / ",labels));
        }
        return result;
    }
    internal static FileTrace? Parse(string? raw)
    {
        if(raw is not {Length:>=37 and <=1200})return null;
        var parts=raw.Split('|');
        if(parts.Length is not (6 or 7 or 8 or 9)||parts[0]!="1"||parts[1].Length!=31||parts[1].Any(c=>c is not ('p' or 'b' or '-' or '?'))||
            parts[2].Length>512||!parts.Skip(3).Take(3).All(AccessPoint))return null;
        var tags=parts[2].Split(',',StringSplitOptions.RemoveEmptyEntries);
        // The same 512-character bound covers up to 64 bounded observations from all sources.
        if(tags.Length>64||tags.Any(t=>t.Length>22||!t.All(c=>char.IsAsciiLetterOrDigit(c)||c is '+' or '-')))return null;
        var known=tags.ToHashSet(StringComparer.Ordinal);
        if(known.Count!=tags.Length||tags.Any(t=>t.StartsWith('+')&&known.Contains("-"+t[1..])))return null;
        string policy=parts.Length>=8?parts[7]:"";
        if((parts.Length==8||policy.Length>0)&&!AccessProtocols.Valid(policy))return null;
        var notes=parts.Length==9?NetworkNotes.Parse(parts[8]):null;
        if(parts.Length==9&&notes==null)return null;
        bool hasSim=parts.Length==7||parts.Length>=8&&parts[6].Length>0;
        var rules=hasSim?Variations(parts[6]):null;
        if(hasSim&&rules==null)return null;
        // Z00…Zzz fit exactly in the space of the older 'mms' marker.
        // Old traces remain usable, new references never contain a raw URL.
        int center=-1;
        string pair="",wifi="",xcap="";
        bool rate=false,amrOnly=false;
        string domains="";
        AccessCount? access=null;
        foreach(var tag in tags)
        {
            if(tag[0]=='D')
            {
                if(domains!=""||known.Contains("domains")||!known.Contains("msg")||tag.Length!=6||
                   tag=="D-----"||tag.Skip(1).Any(c=>c is not ('1' or '0' or '-')))return null;
                string[] marker=["sms2","sms3","sms4","sms5","smse"];
                for(int c=0;c<marker.Length;c++)
                    if(known.Contains("+"+marker[c])!=(tag[c+1]=='1')||
                       known.Contains("-"+marker[c])!=(tag[c+1]=='0'))return null;
                domains=tag[1..];
                known.Remove(tag);known.Add("domains");
                continue;
            }
            if(tag[0]=='C')
            {
                if(tag!="C1"||known.Contains("clist")||!known.Contains("amr")||
                   known.Overlaps(["amrwb","pcmu","pcma"])||parts[1][6] is not ('p' or 'b'))return null;
                amrOnly=true;
                known.Remove(tag);known.Add("clist");
                continue;
            }
            if(tag[0] is 'R' or 'P')
            {
                bool variants=tag[0]=='P';
                string keyword=variants?"routes":"roles";
                if(access.HasValue||known.Contains("techonly")||known.Contains("cap")||
                    known.Any(t=>t.StartsWith(keyword,StringComparison.Ordinal))||
                    tag.Length!=(variants?7:4)||tag[1] is <'0' or >'7'||!variants&&tag[1]=='7'||
                    tag.Skip(2).Any(c=>!char.IsAsciiHexDigit(c)||char.IsAsciiLetterUpper(c))||
                    parts[1][14] is not ('p' or 'b')||parts[1][14]!=parts[1][15]||parts[1][14]!=parts[1][25])return null;
                const System.Globalization.NumberStyles hex=System.Globalization.NumberStyles.AllowHexSpecifier;
                var culture=System.Globalization.CultureInfo.InvariantCulture;
                int main=int.Parse(tag.AsSpan(2,2),hex,culture);
                int extra=variants?int.Parse(tag.AsSpan(4,3),hex,culture):0;
                if(main>64||variants&&(extra is <1 or >512)||!variants&&main==0)return null;
                access=new AccessCount(tag[1]-'0',main,extra);
                known.Remove(tag);known.Add(keyword+tag[1]);
                continue;
            }
            if(tag[0]=='W')
            {
                if(wifi!=""||known.Contains("suffix")||tag.Length!=2||tag[1] is <'1' or >'7')return null;
                wifi=WifiEndings[tag[1]-'1'];
                known.Remove(tag);known.Add("suffix");
                continue;
            }
            if(tag[0]=='X')
            {
                if(xcap!=""||known.Contains("stack")||tag.Length!=5||tag[1]=='-'||
                   tag.Skip(1).Any(c=>c is not ('1' or '0' or '-')))return null;
                xcap=tag[1..];
                known.Remove(tag);known.Add("stack");
                continue;
            }
            if(tag[0]=='L')
            {
                if(rate||known.Contains("wb")||known.Contains("swb")||tag is not ("Lw" or "Ls"))return null;
                rate=true;
                known.Remove(tag);known.Add(tag=="Lw"?"wb":"swb");
                continue;
            }
            if(tag[0]=='T'&&tag.Length==3)
            {
                if(pair!=""||known.Contains("tech")||!"mbgoxABC-".Contains(tag[1])||!"mbgoxABC-".Contains(tag[2]))return null;
                pair=tag[1..];known.Remove(tag);known.Add("tech");
                continue;
            }
            if(tag[0]!='Z'||tag.Length!=3)continue;
            int id=MessageCenter.Index(tag);
            if(id<0)continue;
            if(center>=0||known.Contains("mms")||parts[1][26] is not ('p' or 'b'))return null;
            center=id;known.Remove(tag);known.Add("mms");
        }
        return new(parts[1],known,parts[3..6])
        {
            SimRules=rules,CenterId=center,ConnectionId=pair,AccessRules=policy,Notes=notes,
            WifiSuffix=wifi,Xcap=xcap,EvsRate=rate,
            SmsDomains=domains,OnlyAmr=amrOnly,Access=access
        };
    }
    internal static bool ValidSystem(string? raw)
    {
        if(raw is not {Length:95})return false;
        for(int i=0;i<raw.Length;i++)
        {
            char c=raw[i];
            int column=i%32;
            if(column==31){if(c!='|')return false;continue;}
            if(c=='-')continue;
            bool valid=column switch
            {
                3 or 4=>c is 'i' or 'w' or 'c',
                22=>c is 'l' or '4',
                0 or 1 or 2 or 5 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 17 or 19 or 20 or 21 or 23 or 24=>c is '1' or '0',
                _=>false
            };
            if(!valid)return false;
        }
        return true;
    }

    // The full guide may have tens of thousands of references. Materialize
    // supplementary strings only for the cards actually opened by the user.
    sealed class Reading(GuideFile file)
    {
        internal readonly FileTrace? Trace=Parse(file.FieldBasis);
        internal readonly string? System=ValidSystem(file.SystemBasis)?file.SystemBasis:null;
    }
    static readonly ConditionalWeakTable<GuideFile,Reading> traces=new();
    internal static (FileTrace? Trace,string? System) Read(GuideFile file)
    {
        var row=traces.GetValue(file,static f=>new Reading(f));
        return (row.Trace,row.System);
    }
}
