using System.Runtime.CompilerServices;

namespace CarrierSelector;

// One compact set of facts per hardware variant. A visible card retains only
// the history of its own package, never the whole 65-device directory.
internal static class ArchiveStory
{
    internal sealed record Point(string Build,string Label,string Version,string Trace,
        string[] Values,int Declared,bool Alternate,ServiceRecord? Service);

    sealed class Cache
    {
        internal string? Product;
        internal string? Hardware;
        internal Dictionary<string,Point[]> Families=new();
    }
    sealed record Binding(string Build,Point Current,Point[] Editions);

    static readonly ConditionalWeakTable<ArchiveLibrary,Cache> last=new();
    static readonly ConditionalWeakTable<GuideFile,Binding> sources=new();

    static Dictionary<string,Point[]> Timeline(ArchiveLibrary archive,PhoneModel model)
    {
        var cache=last.GetValue(archive,_=>new Cache());
        lock(cache)
        {
            if(cache.Product==model.Product&&cache.Hardware==model.Hardware)return cache.Families;
            var groups=new Dictionary<string,List<Point>>(StringComparer.Ordinal);
            foreach(var p in archive.Editions(model))
            {
                string label=p.ToString();
                foreach(int id in p.Ids)
                {
                    var r=archive.Rows[id];
                    string name=archive.Names[r[0]];
                    var v=archive.Variants[r[2]];
                    if(!groups.TryGetValue(name,out var files))groups.Add(name,files=[]);
                    files.Add(new(p.Build,label,archive.Versions[r[1]],archive.Traces[v[4]],
                        archive.Values[v[5]],v[6],v[7]==1,archive.Services[v[8]]));
                }
            }
            cache.Families=groups.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal);
            cache.Product=model.Product;
            cache.Hardware=model.Hardware;
            return cache.Families;
        }
    }

    internal static void Attach(ArchiveLibrary archive,PhoneModel model,GuideSet set)
    {
        var rows=Timeline(archive,model);
        foreach(var file in set.Files)
        {
            var points=rows[file.Name];
            sources.Add(file,new(set.Target.Build,points.First(p=>p.Build==set.Target.Build),points));
        }
    }

    internal static bool FromArchive(GuideFile file)=>sources.TryGetValue(file,out _);

    // Only the exact row created by ArchiveLibrary.Show is registered here.
    // The displayed values are cloned. Recheck them against the pool in case
    // a caller edited that mutable array after loading the page.
    internal static ServiceRecord? Service(GuideFile file)
    {
        if(!sources.TryGetValue(file,out var link)||link.Current.Service is not {} fact||
           file.ArchiveTarget is not {} source||!source.Same(file.CatalogFamily)||
           source.Build!=link.Build||link.Current.Version!=file.Version||
           file.Bundled||file.Preview||file.FieldBasis!=link.Current.Trace||
           !file.Values.AsSpan().SequenceEqual(link.Current.Values))return null;
        return fact;
    }

    internal static OtherRelease? Find(GuideFile file,Firmware target,int column)
    {
        if(column is <0 or >=31||file.Bundled||!target.Same(file.ArchiveTarget)||
           !target.Same(file.CatalogFamily)||!sources.TryGetValue(file,out var link)||
           target.Build!=link.Build||link.Editions.Length<2)return null;
        int scanned=link.Editions.Length-1,found=0;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var lines=new List<string>();
        Point? oldest=null,newest=null;
        foreach(var point in link.Editions)
        {
            if(point.Build==link.Build)continue;
            newest??=point;
            oldest=point;
            if((point.Declared&(1<<column))==0)continue;
            found++;
            string value=column==26
                ?Handbook.Center(FileTrace.Parse(point.Trace))?.Lookup??"Указан центр MMS":point.Values[column];
            if(!seen.Add(value)||lines.Count==4)continue;
            string origin=point.Trace[2+column]=='b'?"дополнение для платы":"файл профиля";
            if(column==4&&point.Alternate)origin+=", PreferredTechnologyInRoaming";
            lines.Add($"{point.Label} · профиль {point.Version} · {value} ({origin})");
        }
        if(newest==null||oldest==null)return null;
        if(found==0)
        {
            string label=newest.Label+" · профиль "+newest.Version;
            if(scanned>1)label=oldest.Label+" · профиль "+oldest.Version+" → "+label;
            return new($"Эта же модель · проверено других сборок — {scanned}",
                label+"\nВ этих файлах тоже нет однозначного значения параметра.",false);
        }
        if(seen.Count>4)lines.Insert(0,$"Разных значений — {seen.Count}. Показаны четыре последних варианта.");
        else if(found>lines.Count)lines.Insert(0,lines.Count>1?"Последний пример каждого варианта":"Последний пример");
        lines.Add("В выбранной сборке настройка может отличаться.");
        return new($"Эта же модель · сборок с параметром — {found} из {scanned}",string.Join("\n",lines),true);
    }
}
