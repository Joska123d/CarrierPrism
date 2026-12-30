using System.Collections.Concurrent;
using System.Globalization;

namespace CarrierSelector;

// Extra syntax is local to Profiles and Downloads. Comparison tables, the
// guide, device matching and installation must never interpret this query.
internal sealed class CatalogSearch
{
    // Bounded by the country codes in the bundled Regions resource.
    static readonly ConcurrentDictionary<string,string> regionNames=new(StringComparer.Ordinal);
    readonly record struct Term(ProfileSearch Search,string Normal,bool English);
    readonly Term[] terms;
    readonly string? country,profile,brand;
    readonly bool impossible;

    internal CatalogSearch(string raw)
    {
        if(string.IsNullOrWhiteSpace(raw)){terms=[];return;}
        string[] input=Separate(raw).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        List<Term> found=[];
        // A pasted column often repeats the same word hundreds of times.
        // De-duplicate after pairing the MCC with the MNC, never before.
        var seen=input.Length>1?new HashSet<string>(StringComparer.OrdinalIgnoreCase):null;
        for(int i=0;i<input.Length;i++)
        {
            string word=input[i];
            if(word[0]=='=')
            {
                string name=word[1..];
                if(name.Length==0||profile!=null&&!name.Equals(profile,StringComparison.OrdinalIgnoreCase))
                    impossible=true;
                profile=name;
                continue;
            }
            if(word[0]=='@')
            {
                var code=word[1..].ToUpperInvariant();
                if(code=="UK")code="GB";
                if(code.Length!=2||!code.All(char.IsAsciiLetter)||country!=null&&code!=country)
                    impossible=true;
                country=code;
                continue;
            }

            // Only recognize complete local PLMNs. Never treat version numbers,
            // a single digit or an incomplete country code as a carrier.
            if((word is "250" or "257")&&i+1<input.Length&&input[i+1].Length==2&&input[i+1].All(char.IsAsciiDigit))
                word+=input[++i];
            if(word.Length==6&&(word[3] is '-' or '–' or '‑')&&IsLocal(word))
                word=word.Remove(3,1);
            if(seen!=null&&!seen.Add(word))continue;
            if(word.Length==5&&IsLocal(word)&&word.All(char.IsAsciiDigit))
            {
                // Use the display-only map already used by the app. No connected
                // SIM, installed profile, carrier support or eligibility is inferred.
                var id=OperatorIdentity.Line(new SimLine{Mcc=word[..3],Mnc=word[3..],Usable=true});
                if(id.Length==0||brand!=null&&brand!=id)impossible=true;
                brand=id;
                continue;
            }

            if(word.StartsWith("1&1",StringComparison.Ordinal))word="1and1"+word[3..];
            string normal=ProfileRow.Normalize(word);
            if(normal.Length==0)continue;
            found.Add(new(new ProfileSearch(word),normal,
                normal.Length>=3&&normal.Length<96&&normal.All(char.IsAsciiLetter)));
        }
        terms=found.ToArray();
    }
    static bool IsLocal(string word)=>word.StartsWith("250",StringComparison.Ordinal)||
                                      word.StartsWith("257",StringComparison.Ordinal);

    static string Separate(string text)
    {
        // Preserve comma decimals (73,0) and punctuation used by the alternate
        // keyboard layout. Split common separators in pasted lists of fields.
        char[]? copy=null;
        for(int i=0;i<text.Length;i++)
        {
            char ch=text[i];
            if(ch is ';' or '|' or '/' or '·' ||
               ch==','&&i>0&&i<text.Length-1&&
               !(char.IsDigit(text[i-1])&&char.IsDigit(text[i+1])))
                (copy??=text.ToCharArray())[i]=' ';
        }
        return copy==null?text:new string(copy);
    }

    static string RegionNames(string code)
    {
        string synonyms=code switch
        {
            "GB"=>" greatbritain unitedkingdom",
            "US"=>" unitedstates usa",
            "RU"=>" russia russianfederation",
            "AE"=>" uae unitedarabemirates",
            "BY"=>" belarus",
            _=>""
        };
        try
        {
            var region=new RegionInfo(code);
            return ProfileRow.Normalize(region.EnglishName)+" "+
                   region.ThreeLetterISORegionName.ToLowerInvariant()+synonyms;
        }
        catch(ArgumentException){return synonyms;}
    }

    internal bool Match(ProfileRow row)
    {
        if(impossible||profile!=null&&!row.Name.Equals(profile,StringComparison.OrdinalIgnoreCase)||
           country!=null&&country!=row.Region.Code||brand!=null&&brand!=OperatorIdentity.Profile(row.Name))
            return false;
        foreach(var term in terms)
        {
            if(term.Search.Match(row.Index))continue;
            if((term.Normal,row.Region.Code) is ("рф","RU") or ("рб","BY"))continue;
            if(term.Normal=="эпик"&&row.Name=="MTN_cy")continue;
            if(term.English)
            {
                if(row.Region.International&&"international".Contains(term.Normal,StringComparison.Ordinal))continue;
                if(row.Region.Code.Length==2&&regionNames.GetOrAdd(row.Region.Code,RegionNames)
                        .Contains(term.Normal,StringComparison.Ordinal))continue;
            }
            return false;
        }
        return true;
    }
}
