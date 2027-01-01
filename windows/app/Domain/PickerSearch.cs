namespace CarrierSelector;

// Search is a view over the current picker. Never invent models, channels or versions.
internal static class PickerSearch
{
    internal const int Limit=80;
    internal static bool Valid(string s)=>s.Length<=Limit&&!s.Any(char.IsControl);
    static string Key(string value)
    {
        var buffer=value.ToLowerInvariant().Where(c=>!char.IsWhiteSpace(c)).ToArray();
        int length=0;
        for(int i=0;i<buffer.Length;i++)
        {
            char c=buffer[i];
            if(char.IsLetterOrDigit(c)||c is '.' or ',')buffer[length++]=c;
            // Preserve a capacity range (1–2 TB), but allow Pro-Max or Wi-Fi.
            else if(c=='·')buffer[length++]='|';
            else if(c is '-' or '–' or '—' or '‑' && i>0&&i+1<buffer.Length&&
                    char.IsAsciiDigit(buffer[i-1])&&char.IsAsciiDigit(buffer[i+1]))buffer[length++]='-';
        }
        var text=new string(buffer,0,length);
        return text.Replace(',','.').Replace("|сша","сша").Replace("|международная","международная")
            .Replace("|usa","usa").Replace("|international","international")
            .Replace("айфон","iphone").Replace("айпад","ipad").Replace("айпэд","ipad")
            .Replace("про","pro").Replace("макс","max").Replace("мини","mini").Replace("плюс","plus")
            .Replace("эйр","air").Replace("3rdgeneration","3").Replace("3гопоколения","3")
            .Replace("сша","usa").Replace("международная","global").Replace("international","global")
            .Replace("гб","gb").Replace("тб","tb").Replace("бета","beta").Replace("releasecandidate","rc");
    }

    static bool NameMatch(string text,string term)
    {
        int index=0;
        while((index=text.IndexOf(term,index,StringComparison.Ordinal))>=0)
        {
            int end=index+term.Length;
            bool insideNumber=char.IsAsciiDigit(term[0])&&index>0&&(char.IsAsciiDigit(text[index-1])||text[index-1]=='.')||
                char.IsAsciiDigit(term[^1])&&end<text.Length&&(char.IsAsciiDigit(text[end])||text[end]=='.');
            if(!insideNumber)return true;
            index++;
        }
        return false;
    }

    static string ModelKey(string value)
    {
        return Key(value.Replace("≤","до")).Replace("upto512gb","до512gb");
    }

    static bool ModelMatch(string value,string term)
    {
        var key=ModelKey(value);
        if(NameMatch(key,term))return true;
        // A year in parentheses is not part of the screen diagonal.
        if(value.Contains('(')&&NameMatch(ModelKey(value.Replace('(', '·')),term))return true;
        // Also accept a full capacity label typed without the middle dot.
        return key.Contains('|')&&term.Any(char.IsLetter)&&
               NameMatch(key.Replace("|",""),term.Replace("|",""));
    }

    internal static PhoneModel[] Models(IEnumerable<PhoneModel> source,string query)
    {
        if(!Valid(query)||query.Contains('+')||query.Contains('/'))return [];
        var term=ModelKey(query);
        if(term.Length==0||term.All(c=>c=='.'))return [];
        // Keep the market alongside the abbreviated name. A regional qualifier
        // is never discarded when the resulting model does not exist.
        int pm=term.IndexOf("pm",StringComparison.Ordinal);
        if(pm>0&&char.IsAsciiDigit(term[pm-1])&&term[(pm+2)..] is "" or "usa" or "global")
            term=term[..pm]+"promax"+term[(pm+2)..];
        // A ProductType identifies an exact board. Never let iPad13,1 match iPad13,10.
        int prefix=term.StartsWith("iphone",StringComparison.Ordinal)?6:term.StartsWith("ipad",StringComparison.Ordinal)?4:0;
        bool id=prefix>0&&term.Length>prefix&&char.IsAsciiDigit(term[prefix])&&term.Contains('.');
        return source.Where(m=>PhoneModel.MatchesBoard(m.Product,m.Hardware)&&
            (id?ModelKey(m.Product)==term:
                ModelMatch(m.Name,term)||ModelMatch(m.Label,term)||ModelKey(m.Hardware)==term))
            .OrderByDescending(m=>ModelKey(m.Name)==term||ModelKey(m.Label)==term).ToArray();
    }

    internal static IosChoice[] Versions(IEnumerable<IosChoice> source,string system,string query)
    {
        if(!Valid(query))return [];
        if(string.IsNullOrWhiteSpace(query))return source.ToArray();
        // Keep the pasted build in its own field so 27.12 (4B156) cannot
        // silently become 27.1 (24B156). Reissued betas can share a label.
        int open=query.IndexOf('('),close=query.IndexOf(')');
        if((open>=0||close>=0)&&(open<0||close<open||query.LastIndexOf('(')!=open||query.LastIndexOf(')')!=close))return [];
        // The model search can ignore punctuation in a name. Doing this for
        // a build number would make a damaged paste look like an exact hit.
        var phrase=open<0?query:query[..open];
        if(phrase.Any(c=>!char.IsLetterOrDigit(c)&&!char.IsWhiteSpace(c)&&c is not ('.' or ',')))return [];
        var term=Key(phrase);
        var build="";
        bool ota=false;
        if(open>=0)
        {
            var code=query[(open+1)..close];
            if(code.Any(c=>!char.IsAsciiLetterOrDigit(c)&&!char.IsWhiteSpace(c)))return [];
            build=Key(code);
            if(build.Length==0)return [];
            var tail=query[(close+1)..].Trim();
            if(tail.Length!=0)
            {
                if(tail[0]=='·')tail=tail[1..].TrimStart();
                if(!tail.Equals("OTA",StringComparison.OrdinalIgnoreCase))return [];
                ota=true;
            }
        }
        if(term.StartsWith("ios")||term.StartsWith("ipados"))
        {
            if(!term.StartsWith(Key(system),StringComparison.Ordinal))return [];
            term=term[system.Length..];
        }
        if(term.Length==0||term.All(c=>c=='.'))return [];
        bool Match(IosChoice row)
        {
            var name=Key(row.DisplayLabel);
            var code=Key(row.Build);
            if(open>=0)return code==build&&(term==name||term==row.Version)&&
                (!ota||row.BuildSuffix.EndsWith(" · OTA",StringComparison.Ordinal));
            if(term is "beta" or "rc")return row.Channel==term;
            if(term.Any(char.IsAsciiLetter)&&code.StartsWith(term,StringComparison.Ordinal))return true;
            if(name.StartsWith(term,StringComparison.Ordinal)&&
               (name.Length==term.Length||!char.IsAsciiDigit(term[^1])||!char.IsAsciiDigit(name[term.Length])))return true;
            return (term.StartsWith("beta")||term.StartsWith("rc"))&&name.EndsWith(term,StringComparison.Ordinal);
        }
        return source.Where(Match).ToArray();
    }

    internal static bool ExactVersion(IosChoice row,string system,string query)
    {
        if(query.Contains('('))return true; // Versions already checked both halves.
        var key=Key(query);
        if(key.StartsWith(Key(system),StringComparison.Ordinal))key=key[system.Length..];
        return key==Key(row.Build)||key==Key(row.DisplayLabel);
    }
}
