namespace CarrierSelector;

// One immutable view of an ordered pair. Results, counts and clipboard
// output always come from the same fields, including new engine fields.
internal sealed record ComparedValue(string Name,string Left,string Right)
{
    internal bool Changed=>Left!=Right;
}
internal sealed record ComparisonGroup(string Title,ComparedValue[] Items);
// The older reference tables contain no observations about these fields.
// Compare the additional observations only when every file was examined.
internal sealed record ProfileAttribute(string Group,string Name,Func<GuideFile,string> Value)
{
    internal const string DeviceGroup="Модель и настройки";
    internal const string Listed="Модель в списке";
    internal const string Scope="Параметры платы";
    internal const string Conditions="Условия для SIM";
    internal const string SpeechGroup="Режимы речи EVS";
    internal static IEnumerable<ProfileAttribute> Available(bool tablet,params GuideFile[] files)
    {
        if(files.Length==0||files.Any(f=>f.DeviceEvidence==null))yield break;
        yield return new(DeviceGroup,Listed,f=>f.DeviceEvidence! switch
        {
            {List:"listed"} d=>d.Exact?"Есть в точном":"Есть в общем",
            {List:"outside"} d=>d.Exact?"Нет в точном":"Нет в общем",
            {List:"none"}=>"Списка нет",
            _=>"Нет данных"
        });
        yield return new(DeviceGroup,Scope,f=>f.DeviceEvidence!.Scope switch
        {
            "board"=>"Для этой платы", "other"=>"Для других плат", "common"=>"Общие", _=>"Нет данных"
        });
        if(files.Any(f=>f.DeviceEvidence!.Conditions))
            yield return new(DeviceGroup,Conditions,f=>f.DeviceEvidence! switch
            {
                {List:"unknown"}=>"Нет данных", {Conditions:true}=>"Указаны", _=>"Не найдены"
            });
        if(tablet||files.Any(f=>f.VoiceModes is {Length:>8}||f.VoiceModes?.Any(m=>m is null)==true))yield break;
        // Keep each codec entry intact. A rate from the second mode does not
        // apply to the bandwidth or loss protection of the first one.
        int count=files.Max(f=>f.VoiceModes?.Length??0);
        for(int i=0;i<count;i++)
        {
            int position=i;
            yield return new(SpeechGroup,$"Режим EVS {i+1}",f=>
                f.VoiceModes?.ElementAtOrDefault(position)?.Description??"Нет данных");
        }
    }
}
internal sealed class ProfileComparison
{
    internal ComparisonGroup[] Groups {get;}
    internal int Total {get;}
    internal int Differences {get;}
    internal ComparisonGroup[] Filter(bool onlyChanges,ProfileSearch query)
    {
        if(!onlyChanges&&query.Length==0)return Groups;
        return Groups.Select(g=>new ComparisonGroup(g.Title,g.Items.Where(row=>
            (!onlyChanges||row.Changed)&&(query.Length==0||query.Match(SearchIndex(g.Title,row)))).ToArray()))
            .Where(block=>block.Items.Length>0).ToArray();
    }
    internal static string SearchIndex(string title,ComparedValue row)
    {
        var alias=row.Name switch
        {
            ProfileAttribute.Listed=>"устройства supporteddevices exactmatch",
            ProfileAttribute.Scope=>"настройки board overrides плата",
            ProfileAttribute.Conditions=>"исключения supportedsimoverrides условия сим",
            "Режим модема"=>"раздача hotspot tethering точка доступа apn",
            "APN интернета" or "APN для MMS"=>"точка доступа апн",
            "Имя при Wi-Fi-звонке"=>"звонки по wi-fi",
            "EVS"=>"звук кодек голос hd voice",
            "Передача звонка между сетями"=>"переход handover",
            "Приоритет звонков" or "Приоритет в роуминге"=>"предпочтение preferredtechnology",
            Handbook.Server=>"entitlement server адрес проверка",
            _=>""
        };
        return ProfileRow.Normalize(string.Join(' ',row.Name,alias,
            title==ProfileAttribute.SpeechGroup?"ch-aw-recv br bw речь кодек evs битрейт резервирование":"",
            title=="Звонки по Wi-Fi"?"звонки по wi-fi vowifi вайфай вызовы wi-fi calling":"",
            row.Name.Contains("SMS")?"смс":"",row.Left,row.Right));
    }
    internal ProfileComparison(GuideFile a,GuideFile b,PackageData? left=null,PackageData? right=null,bool tablet=false)
    {
        var labels=Handbook.Examples.Fields;
        var known=labels.ToHashSet(StringComparer.Ordinal);
        var groups=new List<ComparisonGroup>();
        foreach(var attributes in ProfileAttribute.Available(tablet,a,b).GroupBy(x=>x.Group))
        {
            var items=attributes.Select(attr=>new ComparedValue(attr.Name,attr.Value(a),attr.Value(b))).ToArray();
            groups.Add(new(attributes.Key,items));
            known.UnionWith(items.Select(item=>item.Name));
        }
        ComparedValue Read(string key)=>new(key,left?.Features.GetValueOrDefault(key,"Нет данных")??a.Field(key),
            right?.Features.GetValueOrDefault(key,"Нет данных")??b.Field(key));
        bool Present(string key)=>left==null||right==null||left.Features.ContainsKey(key)||right.Features.ContainsKey(key);
        foreach(var group in Handbook.Groups)
        {
            var items=group.Index.Select(i=>labels[i]).Where(Present).Select(Read).ToArray();
            if(items.Length>0)groups.Add(new(group.Title,items));
        }
        if(left!=null&&right!=null)
        {
            var other=left.Features.Keys.Union(right.Features.Keys).Where(key=>!known.Contains(key))
                .Order(StringComparer.Ordinal).Select(Read).ToArray();
            if(other.Length>0)groups.Add(new("Другие параметры",other));
        }
        Groups=groups.ToArray();
        Total=Groups.Sum(g=>g.Items.Length);
        Differences=Groups.Sum(g=>g.Items.Count(r=>r.Changed));
    }
}
