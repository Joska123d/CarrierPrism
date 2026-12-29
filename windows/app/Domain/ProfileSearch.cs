using System.Text;

namespace CarrierSelector;

// Parse once per keystroke. A second layout is considered only for words,
// never for short country codes, version numbers or single-letter filters.
internal sealed class ProfileSearch(string text)
{
    const string English="\u0060qwertyuiop[]asdfghjkl;'zxcvbnm,.";
    const string Russian="ёйцукенгшщзхъфывапролджэячсмитьбю";
    readonly record struct Word(string Literal,string Alternate);
    readonly Word[] words=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)
        .Select(Parse).Where(w=>w.Literal.Length>0).Distinct().ToArray();
    internal int Length=>words.Length;
    static Word Parse(string token)
    {
        string literal=ProfileRow.Normalize(token);
        if(token.Length>96||literal.Length<3)return new(literal,"");
        var lower=token.ToLowerInvariant();
        bool latin=lower.Any(c=>c is >= 'a' and <= 'z');
        bool cyrillic=lower.Any(c=>c is >= 'а' and <= 'я' or 'ё');
        if(latin==cyrillic)return new(literal,"");
        var from=latin?English:Russian;
        var to=latin?Russian:English;
        var buffer=new StringBuilder(lower.Length);
        int letters=0;
        foreach(char ch in lower)
        {
            if(char.IsLetter(ch))letters++;
            int i=from.IndexOf(ch);
            buffer.Append(i>=0?to[i]:ch);
        }
        var alt=letters>=3?ProfileRow.Normalize(buffer.ToString()):"";
        return new(literal,alt.Length>=3?alt:"");
    }
    // Search the extra text only if no primary row matches. A routine query
    // such as APN must not pull in every suggestion mentioning mobile data.
    internal bool WithNotes(string index,params FieldReading[] readings)=>
        Length>0&&Match(index+" "+string.Join(" ",readings.Select(v=>ProfileRow.Normalize(v.Display+" "+v.Help))));
    // Retain full paragraphs. Shortening a sentence can remove an important
    // restriction (for example, a network claim is not a SIM test).
    internal string Focus(FieldReading cell)
    {
        var spans=cell.Help.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        var matches=spans.Where(s=>Match(ProfileRow.Normalize(s))).ToArray();
        if(matches.Length>0)return string.Join('\n',matches);
        return string.Join('\n',spans.Where(s=>{
            var text=ProfileRow.Normalize(s);
            return words.Any(w=>text.Contains(w.Literal,StringComparison.Ordinal)||
                w.Alternate.Length!=0&&text.Contains(w.Alternate,StringComparison.Ordinal));
        }));
    }
    internal bool Match(string field)
    {
        foreach(var word in words)
            if(!field.Contains(word.Literal,StringComparison.Ordinal)&&
               (word.Alternate.Length==0||!field.Contains(word.Alternate,StringComparison.Ordinal)))return false;
        return true;
    }
}
