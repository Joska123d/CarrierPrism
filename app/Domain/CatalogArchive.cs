using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace CarrierPrism;

// Labels come only from the embedded Windows data for this exact row.
// A CPRX file cannot supply its own labels or authority for device access.
internal sealed record FieldNote(string Kind,string Value,string Source,string English,string EnglishSource,bool Incomplete,int CenterKey)
{
    internal string Title(bool en)=>en && Value!="Билайн WiFiCall" ? English : Value;
    internal string Origin(bool en)=>en ? EnglishSource : Source;
    internal string Short=>Indirect?Source+" · "+Value:Value;
    internal bool Indirect=>Kind is "Region" or "System" or "Conditional" or "Companion";
}

internal sealed record ArchivedPage(PhoneModel Device,IosChoice Release,int[] Rows,int[] Notes)
{
    internal string Product=>Device.Product;
    internal string Build=>Release.Build;
    internal string Title=>Device.Label+" · "+Release.Describe(Device.SystemName);
    internal int Count=>Rows.Length;
}
internal sealed class CatalogArchive
{
    sealed record Page(string Product,string Hardware,string Version,string Build,int[] Ids);
    sealed record RawBook(int Schema,string[] Fields,string[] Names,string[] Versions,
        int[][] Variants,string[][] Values,int[][] Rows,Page[] Pages);
    sealed record Extra(string Product,string Build,string Name,string Version,int Index);
    sealed record Reference(int Schema,string Source,string[] Fields,string[][] Labels,int[][] Vectors,
        Page[] Pages,Extra[] Extras);
    readonly RawBook raw;
    readonly FieldNote[][] notes;
    readonly Dictionary<(string Product,string Build),ArchivedPage> pages=new();
    readonly Dictionary<string,ArchivedPage[]> byDevice;
    readonly Dictionary<string,int> nameIds;
    internal int CatalogCount=>pages.Count;
    internal int RowCount=>pages.Values.Sum(p=>p.Count);
    internal IEnumerable<ArchivedPage> All=>pages.Values;
    internal ArchivedPage[] For(string product)=>byDevice.GetValueOrDefault(product)??[];
    internal ArchivedPage? Match(PhoneModel model,IosChoice release)
    {
        if(!pages.TryGetValue((model.Product,release.Build),out var p))return null;
        return p.Release.Version==release.Version&&string.Equals(model.Hardware,p.Device.Hardware,StringComparison.OrdinalIgnoreCase)?p:null;
    }
    internal ArchivedPage? Match(SourceDevice target)=>
        pages.TryGetValue((target.Product,target.Build),out var p)&&p.Release.Version==target.Version?p:null;
    static T Read<T>(string name,string hash) where T:class
    {
        using var s=Library.Resource(name);
        if(!s.CanSeek||Convert.ToHexStringLower(SHA256.HashData(s))!=hash)
            throw new InvalidDataException("Embedded resource mismatch: "+name);
        s.Position=0;
        using var z=new GZipStream(s,CompressionMode.Decompress);
        return JsonSerializer.Deserialize<T>(z,new JsonSerializerOptions{PropertyNameCaseInsensitive=true,
            RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,AllowDuplicateProperties=false})
            ??throw new InvalidDataException(name);
    }
    internal static CatalogArchive Load(Examples book,PhoneModel[] devices,Dictionary<string,IosChoice[]> builds)
    {
        const string archive="a464869bb915f3ffcaac2a092a4e3e0d293f7a7e6b9db7422b25887af49c7d54";
        const string evidence="082780f216081ffbd8cccaccea1cf66546f20bb94688543aa19beb528c9ba0de";
        var data=Read<RawBook>("ArchiveProfiles.json.gz",archive);
        var refData=Read<Reference>("ArchiveNotes.json.gz",evidence);
        Require(refData.Source==archive&&data.Schema==3&&refData.Schema==2);
        return new(data,refData,book,devices,builds);
    }
    static void Require(bool good)
    {
        if(!good)throw new InvalidDataException("The built-in edition index and its sources are inconsistent.");
    }
    CatalogArchive(RawBook data,Reference references,Examples book,PhoneModel[] devices,Dictionary<string,IosChoice[]> builds)
    {
        raw=data;
        Require(book.Fields.Length==31&&data.Fields.SequenceEqual(book.Fields)&&references.Fields.SequenceEqual(book.Fields));
        nameIds=data.Names.Select((value,id)=>(value,id)).ToDictionary(x=>x.value,x=>x.id,StringComparer.Ordinal);
        Require(data.Pages.Length==references.Pages.Length&&data.Pages.Length>0);
        var labels=references.Labels.Select(a=>{
            Require(a.Length==7&&a.All(x=>!string.IsNullOrWhiteSpace(x)&&x.Length<=512&&!x.Any(char.IsControl)));
            Require(a[0] is "File" or "Board" or "Region" or "System" or "Conditional" or "Companion" or "Omitted" or "Masked");
            Require(a[5] is "0" or "1");
            if(!int.TryParse(a[6],System.Globalization.NumberStyles.None,
                   System.Globalization.CultureInfo.InvariantCulture,out var center)||center is <0 or >100000)
                throw new InvalidDataException("Invalid comparison metadata");
            Require(center==0||a[0] is "Board" or "File");
            return new FieldNote(a[0],a[1],a[2],a[3],a[4],a[5]=="1",center);
        }).ToArray();
        notes=references.Vectors.Select(v=>{
            Require(v.Length==book.Fields.Length);
            return v.Select(i=>labels[i]).ToArray();
        }).ToArray();
        foreach(var v in raw.Values)Require(v.Length==book.Fields.Length);
        foreach(var v in raw.Variants)
            Require(v.Length==9&&v[0] is >=-1 and <=1&&(uint)v[5]<(uint)raw.Values.Length);
        foreach(var r in raw.Rows)
            Require(r.Length==3&&(uint)r[0]<(uint)raw.Names.Length&&(uint)r[1]<(uint)raw.Versions.Length&&
                (uint)r[2]<(uint)raw.Variants.Length);
        var uniqueNames=new int[data.Names.Length];
        for(int i=0;i<data.Pages.Length;i++)
        {
            var p=data.Pages[i];var v=references.Pages[i];
            Require(p.Product==v.Product&&p.Build==v.Build&&p.Version==v.Version&&p.Hardware==v.Hardware&&
                p.Ids.Length>0&&p.Ids.Length==v.Ids.Length);
            var device=devices.Single(m=>m.Product==p.Product&&string.Equals(p.Hardware,m.Hardware,StringComparison.OrdinalIgnoreCase));
            var os=builds[device.Product].Single(b=>b.Build==p.Build&&b.Version==p.Version);
            for(int j=0;j<p.Ids.Length;j++)
            {
                int name=raw.Rows[p.Ids[j]][0];
                Require(uniqueNames[name]!=i+1&&(uint)v.Ids[j]<(uint)notes.Length);
                uniqueNames[name]=i+1;
            }
            pages.Add((p.Product,p.Build),new(device,os,p.Ids,v.Ids));
        }
        byDevice=pages.Values.GroupBy(p=>p.Product).ToDictionary(g=>g.Key,g=>
            g.OrderByDescending(p=>p.Release.Released,StringComparer.Ordinal)
                .ThenByDescending(p=>p.Release.Channel=="stable")
                .ThenByDescending(p=>p.Build,StringComparer.Ordinal).ToArray());
        var extras=references.Extras.ToDictionary(x=>(x.Product,x.Build,x.Name,x.Version),x=>x.Index);
        // Link examples by (product, build, name, version), never by row number.
        foreach(var s in book.Snapshots)
        {
            var page=Match(s.Target)??throw new InvalidDataException(s.Title);
            var positions=page.Rows.Select((r,i)=>(r,i)).ToDictionary(x=>raw.Names[raw.Rows[x.r][0]],x=>x.i);
            foreach(var file in s.Files)
            {
                if(file.Bundled)
                {
                    Require(extras.Remove((page.Product,page.Build,file.Name,file.Version),out var index));
                    file.Notes=notes[index];
                    continue;
                }
                Require(positions.Remove(file.Name,out var ordinal));
                var r=raw.Rows[page.Rows[ordinal]];var variant=raw.Variants[r[2]];
                Require(file.Version==raw.Versions[r[1]]&&file.International==Flag(variant[0])&&
                    file.Values.SequenceEqual(raw.Values[variant[5]]));
                file.Notes=notes[page.Notes[ordinal]];
            }
            Require(positions.Count==0);
        }
        Require(extras.Count==0);
    }
    static bool? Flag(int value)=>value==-1?null:value==1;
    ProfileRow Row(ArchivedPage page,int index)
    {
        var r=raw.Rows[page.Rows[index]];var variant=raw.Variants[r[2]];
        return new ProfileRow(raw.Names[r[0]],raw.Versions[r[1]],raw.Values[variant[5]],Flag(variant[0]))
            {Notes=notes[page.Notes[index]]};
    }
    void RequireMember(ArchivedPage page)=>Require(ReferenceEquals(pages.GetValueOrDefault((page.Product,page.Build)),page));
    internal Sample Open(ArchivedPage page)
    {
        RequireMember(page);
        var files=new ProfileRow[page.Rows.Length];
        for(int i=0;i<files.Length;i++)files[i]=Row(page,i);
        return new(new(page.Product,page.Release.Version,page.Build),page.Title,files);
    }
    internal ProfileRow? Find(ArchivedPage page,string name)
    {
        RequireMember(page);
        if(!nameIds.TryGetValue(name,out int n))return null;
        int i=Array.FindIndex(page.Rows,k=>raw.Rows[k][0]==n);
        return i<0?null:Row(page,i);
    }
}
