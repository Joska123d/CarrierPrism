using System.Text;
using System.Text.RegularExpressions;

namespace CarrierSelector;

// Only bundled phrases and templates are eligible for translation. Literal arguments
// stay intact, including model IDs, firmware identifiers, APNs and URLs.
internal static partial class Locale
{
    static readonly Regex Placeholder=new(@"\{(\d)\}",RegexOptions.CultureInvariant);
    static readonly Regex Boundary=new(@"(?:[\r\n]+|[ \t]*[·•][ \t]*|(?<=[.!?…])\s+|[ \t]+[—→][ \t]+|:\s+)",RegexOptions.CultureInvariant);
    static readonly Regex Words=new(@"[\u0400-\u04ff]+",RegexOptions.CultureInvariant);

    sealed class Phrase(string source,string translated)
    {
        readonly string[] pieces=Regex.Split(source,@"\{\d\}");
        readonly int[] indices=Placeholder.Matches(source).Select(m=>m.Groups[1].Value[0]-'0').ToArray();
        public string? Match(string value,int depth)
        {
            if(value.Length<source.Length-2*indices.Length||
                !value.StartsWith(pieces[0],StringComparison.Ordinal)||
                !value.EndsWith(pieces[^1],StringComparison.Ordinal))return null;
            int pos=pieces[0].Length;
            string[]? values=null;
            for(int i=0;i<indices.Length;i++)
            {
                string next=pieces[i+1];
                int end=i==indices.Length-1?value.Length-next.Length:
                    pos>=value.Length?-1:value.IndexOf(next,pos+1,StringComparison.Ordinal);
                if(end<=pos||value.AsSpan(pos,end-pos).Contains('·'))return null;
                values??=new string[10];
                values[indices[i]]=value[pos..end];
                pos=end+next.Length;
            }
            return Placeholder.Replace(translated,m=>
            {
                string field=values![m.Groups[1].Value[0]-'0'];
                return Cyrillic(field)&&!field.Contains('\\')?Render(field,depth+1):field;
            });
        }
    }

    static readonly Lazy<Phrase[]> Templates=new(()=>Table.Value.Where(p=>Placeholder.IsMatch(p.Key))
        .OrderByDescending(p=>p.Key.Length).Select(p=>new Phrase(p.Key,p.Value)).ToArray());
    static readonly Lazy<Dictionary<string,string>> Phrases=new(()=>Table.Value
        .Where(p=>!p.Key.Contains('{')&&!p.Key.Contains('\n')&&p.Key.Length<124)
        .GroupBy(p=>p.Key,StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g=>g.Key,g=>g.Last().Value,StringComparer.OrdinalIgnoreCase));

    static string Render(string raw,int depth)
    {
        if(!Cyrillic(raw)||depth>6||raw.Length>16384)return raw;
        if(Table.Value.TryGetValue(raw,out string? exact))return exact;
        var text=raw.Trim();
        if(text.Length!=raw.Length)
        {
            int left=raw.Length-raw.TrimStart().Length;
            return raw[..left]+Render(text,depth+1)+raw[(left+text.Length)..];
        }
        if(text.StartsWith(@"\\",StringComparison.Ordinal)||text.Length>2&&text[1]==':'&&text[2]=='\\')return raw;
        if(text.Contains('\n'))return string.Join('\n',text.Split('\n').Select(line=>Render(line,depth+1)));
        if(text.Length<=1024)
            foreach(var p in Templates.Value)
                if(p.Match(text,depth) is string result)return result;
        if(text.Length<124&&Phrases.Value.TryGetValue(text,out string? simple))return simple;
        if(depth<5&&Boundary.IsMatch(text))
        {
            var output=new StringBuilder(text.Length);
            int start=0;
            foreach(Match separator in Boundary.Matches(text))
            {
                string piece=text[start..separator.Index];
                if(piece.Length>0)output.Append(Render(piece,depth+1));
                output.Append(separator.Value);
                start=separator.Index+separator.Length;
            }
            output.Append(Render(text[start..],depth+1));
            return output.ToString();
        }
        if(text.Contains('\\')||text.Contains("://"))return text;
        var words=Words.Matches(text);
        var builder=new StringBuilder(text.Length);
        int offset=0;
        for(int i=0;i<words.Count;++i)
        {
            var word=words[i];
            int begin=word.Index;
            int last=word.Index+word.Length;
            builder.Append(text,offset,begin-offset);
            string? found=null;
            for(int j=Math.Min(i+10,words.Count-1);j>=i;--j)
            {
                int end=words[j].Index+words[j].Length;
                if(end-begin>120)continue;
                string part=text[begin..end];
                if(!Table.Value.TryGetValue(part,out found)&&!Phrases.Value.TryGetValue(part,out found))continue;
                last=end;i=j;break;
            }
            if(found==null)builder.Append(word.Value);
            else builder.Append(found);
            offset=last;
        }
        builder.Append(text,offset,text.Length-offset);
        return builder.ToString();
    }
}
