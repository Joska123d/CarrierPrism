namespace CarrierSelector;

// Only public, built-in help. These records are never read from a SIM or sent
// to the phone. Null means "not in the instructions", empty means "leave blank".
internal sealed record AccessField(string Label,string Value);
// The two columns were measured independently for every listed board on this build.
// Other fields, including calling features, cannot be inferred from this sample.
internal sealed record TabletFindings(string Version,string Build,Dictionary<string,string> Boards,
    Dictionary<string,string> Profiles);
internal sealed record TabletApnPair(string Name,string Version,string Cellular,string Modem)
{
    internal static TabletApnPair? Read(Firmware? target,string name)
    {
        if(target is not {Tablet:true}||string.IsNullOrWhiteSpace(name)||name.Contains('@'))return null;
        var set=Handbook.Exact(target);
        if(set==null&&Handbook.Manual.TabletApn is {} sample&&target.Build==sample.Build&&target.Version==sample.Version&&
            sample.Boards.TryGetValue(target.Product,out var board)&&StringComparer.OrdinalIgnoreCase.Equals(target.Hardware,board)&&
            sample.Profiles.TryGetValue(name,out var version))
        {
            set=Handbook.Examples.Snapshots.FirstOrDefault(x=>x.Target.Product=="iPad17,2"&&
                x.Target.Version==sample.Version&&x.Target.Build==sample.Build);
            if(set?.Find(name)?.Version!=version)return null;
        }
        if(set?.Find(name) is not {Bundled:false} file)return null;
        string line=file.Field("APN интернета"),share=file.Field("Режим модема");
        return line=="Нет данных"&&share=="Нет данных"?null:new(file.Name,file.Version,line,share);
    }
}
internal sealed record AccessPointAdvice(string Network,string Scope,string[] Refs,
    string? Cellular=null,string? Modem=null,string? Login=null,AccessField[]? Other=null)
{
    static bool Clean(string? text,int max)=>!string.IsNullOrWhiteSpace(text)&&text.Length<=max&&
        text.Trim()==text&&!text.Any(char.IsControl);
    static bool Address(string? name)=>name==null||Clean(name,100)&&
        name.Split('.').All(v=>v.Length is >=1 and <=63&&v[0]!='-'&&v[^1]!='-'&&
            v.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'));

    internal bool ValidFor(GuideOperator owner,IReadOnlyDictionary<string,GuideLink> sources)=>
        owner.Id==Network&&Network!="other"&&Clean(Scope,280)&&
        (Cellular!=null||Modem!=null)&&Address(Cellular)&&Address(Modem)&&
        (Login is null or ""||Clean(Login,48))&&
        Refs is {Length:>0 and <=6}&&Refs.Distinct().Count()==Refs.Length&&
        Refs.All(k=>k!=null&&owner.Refs.Contains(k)&&sources.TryGetValue(k,out var item)&&item.Allowed&&
            !item.Url.StartsWith("https://4pda.to/",StringComparison.Ordinal)&&
            !item.Url.StartsWith("https://github.com/",StringComparison.Ordinal))&&
        (Other==null||Other.Length<=8&&Other.All(x=>x!=null&&Clean(x.Label,64)&&Clean(x.Value,190)));

    internal IEnumerable<AccessField> Fields()
    {
        if(Cellular!=null)yield return new("Сотовые данные · APN",Cellular);
        if(Modem!=null)yield return new("Режим модема · APN",Modem);
        if(Login!=null)yield return new("Имя пользователя и пароль",Login==""?"Оставьте оба поля пустыми":Login+" в обоих полях");
        if(Other!=null)foreach(var row in Other)yield return row;
    }

    internal string Message(GuideOperator op)=>string.Join(Environment.NewLine,
        new[]{op.Caption+" · по инструкции оператора",Scope}.Concat(Fields().Select(x=>x.Label+" — "+x.Value)));
}
