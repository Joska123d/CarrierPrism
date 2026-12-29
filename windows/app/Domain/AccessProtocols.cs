namespace CarrierSelector;

// One compact record per distinct combination of service role, layer and
// policy. There are no URLs, APN names, tokens or subscriber data here.
// The five masks retain their own scope even when one access point lists both
// internet and tethering. Values in nested configurations never fill a parent.
internal static class AccessProtocols
{
    const int Width=7;
    internal static bool Valid(string raw)
    {
        if(raw.Length==0||raw.Length>24*Width||raw.Length%Width!=0)return false;
        for(int p=0;p<raw.Length;p+=Width)
        {
            if(!"ABDTMdtm".Contains(raw[p])||!"01-".Contains(raw[p+6]))return false;
            for(int j=1;j<=5;j++)if(!"-0123x".Contains(raw[p+j]))return false;
            if(p!=0&&string.CompareOrdinal(raw,p-Width,raw,p,Width)>=0)return false;
            if(raw[p]=='A'&&(p>0||raw.Contains('B')))return false;
            if(raw[p]!='B'&&raw.AsSpan(p+1,6).SequenceEqual("------")&&
                (p+Width==raw.Length||raw[p+Width]!=raw[p]))return false;
        }
        return true;
    }

    static string Decode(string encoded,int offset)
    {
        var labels=new List<string>();
        void Add(int column,string name)
        {
            string item=encoded[offset+column] switch {
                '1'=>"IPv4", '2'=>"IPv6", '3'=>"IPv4 и IPv6",
                '0'=>"маска 0", 'x'=>"особый формат", _=>""
            };
            if(item!="")labels.Add(name+item);
        }
        Add(1,"");Add(2,"роуминг внутри страны — ");Add(3,"роуминг — ");
        Add(4,"роуминг UMTS — ");Add(5,"роуминг LTE — ");
        if(encoded[offset+6]!='-')labels.Add("XLAT464 "+(encoded[offset+6]=='1'?"вкл.":"выкл."));
        return labels.Count==0?"маски IP не указаны в этом варианте":string.Join(", ",labels);
    }

    internal static string Describe(FileTrace? trace,int field)
    {
        if(field is not (14 or 15 or 25)||trace?.AccessRules is not {Length:>0} rules)return "";
        char bit=field switch{14=>'D',15=>'T',_=>'M'};
        var sections=new List<string>();
        bool formatted=false;
        void From(char key,string title)
        {
            var values=new List<string>();
            for(int p=0;p<rules.Length;p+=Width)
            {
                if(rules[p]!=key)continue;
                formatted|=rules.AsSpan(p+1,5).IndexOfAny('x','0')>=0;
                values.Add(Decode(rules,p));
            }
            if(values.Count!=0)sections.Add(title+" — "+string.Join(" / ",values)+".");
        }
        From(bit,field switch{14=>"APN интернета",15=>"APN раздачи",_=>"APN для MMS"});
        From(char.ToLowerInvariant(bit),"Варианты в configuration");
        int count=sections.Count;
        if(field==14)
        {
            From('A',"Регистрация в сети (AttachAPN)");
            From('B',"Варианты регистрации (список AttachAPN)");
            if(sections.Count!=count)sections.Add("Регистрация задаётся отдельно от доступа в интернет.");
        }
        if(sections.Count==0)return "";
        if(formatted)sections.Add("Для маски 0 и нестандартной записи версия IP не определяется.");
        sections.Add("Маски AllowedProtocolMask в файле. Какой протокол будет у соединения, решает сеть вместе с устройством.");
        return string.Join(" ",sections);
    }
}
