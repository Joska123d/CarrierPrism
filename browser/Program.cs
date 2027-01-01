// Produce a compact index with the same labels, variant identity and comparison
// as the desktop GUI. Only the embedded public tables can be selected here.
using CarrierPrism;
using System.Text.Json;
using System.Globalization;
using System.Text.Encodings.Web;
CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture=CultureInfo.InvariantCulture;
if(args.Length!=1)throw new ArgumentException("Pass the name of a new .json file.");
Library.Check();
var glossary=ProfileGlossary.All.Select(term=>new[]{term.Id,term.Russian,term.English,
    term.BodyRu,term.BodyEn,term.Source,term.Aliases}).ToArray();
var fields=Library.Book.Fields.Select(f=>new {
    ru=f,en=ProfileGlossary.Label(f,true),terms=ProfileGlossary.ForField(f).Select(e=>e.Id).ToArray()
}).ToArray();
var tags=new Dictionary<(FieldNote,string),int>();
var rawIds=new Dictionary<string,int>(StringComparer.Ordinal);
var notes=new List<string[]>();
var itemIndex=new Dictionary<(string,string,bool?,string),int>();
var items=new List<string[]>();
var vectorIndex=new Dictionary<string,int>(StringComparer.Ordinal);
var vectors=new List<int[]>();
var rowIndex=new Dictionary<(int,int),int>();
var rows=new List<int[]>();
int Profile(ProfileRow p)
{
    if(p.Notes is null||p.Notes.Length!=fields.Length||p.Bundled)throw new InvalidDataException("Profile");
    var key=(p.Name,p.Version,p.International,p.Index);
    if(!itemIndex.TryGetValue(key,out var item))
    {
        item=items.Count;itemIndex.Add(key,item);
        items.Add([p.Name,p.Version,p.Region.Code,Library.Region(p,false),Library.Region(p,true),p.Index]);
    }
    var ids=new int[p.Notes.Length];
    for(int col=0;col<ids.Length;col++)
    {
        var note=p.Notes[col];
        var raw=p.Values[col];
        if(!rawIds.TryGetValue(raw,out var rawId))rawIds.Add(raw,rawId=rawIds.Count);
        if(!tags.TryGetValue((note,raw),out var id))
        {
            id=tags.Count;tags.Add((note,raw),id);
            notes.Add([note.Kind,note.Title(false),note.Title(true),note.Origin(false),note.Origin(true),
                rawId.ToString(),note.Incomplete?"1":"0",note.CenterKey.ToString()]);
        }
        ids[col]=id;
    }
    var vkey=string.Join(',',ids);
    if(!vectorIndex.TryGetValue(vkey,out var vector))
    {vector=vectors.Count;vectors.Add(ids);vectorIndex.Add(vkey,vector);}
    if(!rowIndex.TryGetValue((item,vector),out var row))
    {row=rows.Count;rows.Add([item,vector]);rowIndex.Add((item,vector),row);}
    return row;
}
int catalogs=0,total=0;
var devices=Library.Models.Select(device=>{
    var numbers=Library.Radios.Where(x=>x.Product==device.Product||x.OtherProduct==device.Product)
        .Select(x=>x.Model).Distinct().Order(StringComparer.Ordinal).ToArray();
    var releases=Library.Builds[device.Product].Select(rel=>{
        var page=Library.Archive.Match(device,rel);
        int[]? contents=null;
        if(page!=null)
        {
            var c=Library.Archive.Open(page);
            contents=c.Files.Select(Profile).ToArray();
            if(contents.Length!=page.Count)throw new InvalidDataException("Count");
            catalogs++;total+=contents.Length;
        }
        return new {title=rel.Describe(device.SystemName),build=rel.Build,channel=rel.Channel,date=rel.Released,contents};
    }).ToArray();
    return new{ru=device.Label,en=Library.ModelName(device.Label,true),product=device.Product,board=device.Hardware,
        tablet=device.Tablet,numbers,releases};
}).ToArray();
if(catalogs!=Library.Archive.CatalogCount||total!=Library.Archive.RowCount||fields.Length!=31||glossary.Length==0||
    devices.Length!=Library.Models.Length||devices.Any(d=>d.releases.Length==0))throw new InvalidDataException("Incomplete inventory.");
using var file=new FileStream(args[0],FileMode.CreateNew,FileAccess.Write);
JsonSerializer.Serialize(file,new {
    edition="8.14.1",catalogs,total,devices,fields,glossary,items,rows,vectors,notes
},new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
Console.WriteLine($"Archive | {catalogs} | {total} | {devices.Length} | {items.Count} | {vectors.Count} | {notes.Count} | {file.Length}");