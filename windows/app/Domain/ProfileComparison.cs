namespace CarrierSelector;

// One immutable view of an ordered pair. Results, counts and clipboard
// output always come from the same fields, including new engine fields.
internal sealed record ComparedValue(string Name,string Left,string Right)
{
    internal bool Changed=>Left!=Right;
}
internal sealed record ComparisonGroup(string Title,ComparedValue[] Items);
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
            title=="Звонки по Wi-Fi"?"звонки по wi-fi vowifi вайфай вызовы wi-fi calling":"",
            row.Name.Contains("SMS")?"смс":"",row.Left,row.Right));
    }
    internal ProfileComparison(GuideFile a,GuideFile b,PackageData? left=null,PackageData? right=null)
    {
        var labels=Handbook.Examples.Fields;
        var known=labels.ToHashSet(StringComparer.Ordinal);
        var groups=new List<ComparisonGroup>();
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
