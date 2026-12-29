using System.Globalization;
using System.IO;
using System.Text.Json;

namespace CarrierSelector;

// One bundle may represent several territories, and a territory can be
// referenced by more than one file. No reverse mapping from a title or a
// filename suffix to a customer's current network is performed here.
internal sealed record RegionBundle(string Key,string Label,string[] Codes,string[] Carriers)
{
    internal string Bundle=>Key+".bundle";
    internal string Id=>"com.apple."+Key;
    internal string Countries=>Codes.Length==0?"Регион не определён":string.Join(" · ",Codes);
    internal string Caption=>Key=="Unknown"?"Служебное правило для неопределённого региона":Label;
    internal string Query=>ProfileRow.Normalize(string.Join(' ',Key,Label,Id,Bundle,Countries,string.Join(" ",Carriers)));
}

internal sealed record MarketEvidence(int Schema,RegionBundle[] Items,Dictionary<string,string> Providers,
    Dictionary<string,string> Codes,string[] HighDataOff)
{
    static bool Country(string s)=>s is {Length:2}&&s.All(char.IsAsciiLetterUpper);
    static bool Clean(string s)=>s is {Length:>0 and <=96}&&s.Trim()==s&&s.All(c=>!char.IsControl(c)&&c is not ('|' or '<' or '>' or '@'));
    internal bool Valid()
    {
        if(Schema!=1||Items is not {Length:225}||Codes is not {Count:>=1 and <=320}||
           Providers is not {Count:238}||HighDataOff==null||!HighDataOff.SequenceEqual(["Belarus","Russia"])||
           Codes.Any(p=>!Country(p.Key)||!Clean(p.Value))||
           Providers.Any(p=>p.Key.Length!=3||!p.Key.All(char.IsAsciiDigit)||!Country(p.Value)||!Codes.ContainsKey(p.Value)))return false;
        string previous="";
        foreach(var b in Items)
        {
            if(b?.Key is not {Length:>0 and <=64}||!b.Key.All(char.IsAsciiLetter)||
               string.CompareOrdinal(previous,b.Key)>=0||!Clean(b.Label)||b.Codes==null||b.Carriers==null||
               b.Codes.Length>8||b.Carriers.Length>32||b.Codes.Any(c=>!Country(c)||!Codes.ContainsKey(c))||
               b.Carriers.Any(v=>v is not {Length:3 or 5 or 6}||!v.All(char.IsAsciiDigit))||
               b.Codes.Distinct().Count()!=b.Codes.Length||b.Carriers.Distinct().Count()!=b.Carriers.Length||
               (b.Key=="Unknown")!=(b.Codes.Length==0)||(b.Key=="Unknown")!=(b.Carriers.Length==0))return false;
            previous=b.Key;
        }
        return Items.Any(b=>b.Key=="Unknown");
    }

    internal RegionBundle? Home(FileTrace? trace)
    {
        if(trace==null)return null;
        int n=Handbook.NumberTag(trace,"home");
        return n>=0&&n<Items.Length?Items[n]:null;
    }
    internal string NetworkCountry(FileTrace? trace)
    {
        if(trace==null||Home(trace)!=null)return "";
        string? prefix=null;
        foreach(var tag in trace.Tags)
        {
            if(!tag.StartsWith("market",StringComparison.Ordinal))continue;
            if(prefix!=null)return "";
            prefix=tag[6..];
        }
        if(prefix==null||prefix.Length is not (3 or 6 or 9 or 12)||!prefix.All(char.IsAsciiDigit))return "";
        string? code=null;
        for(int i=0;i<prefix.Length;i+=3)
        {
            string key=prefix.Substring(i,3);
            if(!Providers.TryGetValue(key,out var iso)||code!=null&&code!=iso)return "";
            code=iso;
        }
        return code!=null&&Codes.TryGetValue(code,out var title)?title:"";
    }
    internal RegionBundle[] Select(string text,bool noted,bool tablet,OsObservations? edition=null)
    {
        var query=new ProfileSearch(text);
        var available=Items.Where(x=>!noted||Policy(x,tablet,edition).Any());
        // Match a complete network code. The country code 250 is not part
        // of a different PLMN just because its decimal digits occur there.
        string key=text.Trim();
        if(key.Length is 3 or 5 or 6&&key.All(char.IsAsciiDigit))
            return available.Where(r=>r.Carriers.Contains(key)).ToArray();
        if(key.Length==2&&key.All(char.IsAsciiLetter)&&Codes.ContainsKey(key.ToUpperInvariant()))
            return available.Where(r=>r.Codes.Contains(key.ToUpperInvariant())).ToArray();
        return available.Where(x=>query.Length==0||query.Match(x.Query+" "+
            ProfileRow.Normalize(string.Join(' ',x.Codes.Select(c=>Codes[c]))+" "+
            string.Join(' ',Policy(x,tablet,edition).Select(z=>z.Label+" "+z.Path)))))
            .OrderBy(x=>x.Label,StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"),true)).ToArray();
    }
    internal readonly record struct Mark(string Label,string Path,bool Active)
    {
        internal string Shown=>Active?"Включено":"Выключено";
    }
    internal static readonly (int Index,string Label)[] Pick=[
        (0,"VoLTE по умолчанию"),(1,"Переключатель VoLTE"),(2,"VoWiFi без проверки услуги"),
        (7,"5G по умолчанию"),(8,"5G Авто по умолчанию"),(9,"Выбор 5G в меню")];
    internal IEnumerable<Mark> Policy(RegionBundle item,bool tablet,OsObservations? edition=null)
    {
        var measured=edition?.EditionRegions;
        if(tablet&&measured==null)yield break;
        if((measured??Handbook.RegionalSettings)?.GetValueOrDefault(item.Key) is not {Length:2} flags||
           flags[0] is not {Length:31} main||!SystemEvidence.Flags(flags[1],2))yield break;
        foreach(var (i,label) in Pick)
        {
            if(main[i] is '1' or '0')yield return new(label,FieldReading.Rules[i].Key,main[i]=='1');
        }
        string[] labels=["Входящий роуминг в 5G NSA","Wi-Fi-звонки в авиарежиме"];
        for(int n=0;n<2;n++)
            if(flags[1][n] is '+' or '-')yield return new(labels[n],SystemEvidence.ExpectedAdditional[n],flags[1][n]=='+');
        if(measured==null&&HighDataOff.Contains(item.Key))yield return new("Меню увеличенного расхода данных","ShowHighDataModeSwitch",false);
    }
    internal string HomeDescription(GuideFile f,FileTrace? trace)
    {
        if(trace==null)return "";
        if(Home(trace) is {} home)return "Регион в файле · "+home.Caption;
        if(f.Observed is {Regions:true,EditionRegions:null}&&NetworkCountry(trace) is {Length:>0} name)return "По коду сети · "+name;
        return "";
    }
}

internal static partial class Handbook
{
    static readonly Lazy<MarketEvidence?> market=new(()=>
    {
        try
        {
            var directory=Read<MarketEvidence>("MarketEvidence");
            return directory!=null&&directory.Valid()?directory:null;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or ArgumentException)
        {return null;}
    });
    internal static MarketEvidence? Markets=>market.Value;
    internal static Dictionary<string,string[]>? RegionalSettings=>observations.Value?.Regions;
}
