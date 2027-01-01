using CarrierPrism.Transfer;
using System.Text.Json;

if(args.Length!=2)throw new ArgumentException("Expected a new receipt path and a new export folder.");
var book=ReferencePack.Embedded();
var index=book.Snapshots.SelectMany(c=>c.Files.Select(f=>ReferencePack.Fingerprint(c,f))).Order(StringComparer.Ordinal).ToArray();
if(index.Distinct().Count()!=index.Length)throw new InvalidDataException("Duplicate row");
using(var output=new FileStream(args[0],FileMode.CreateNew,FileAccess.Write))JsonSerializer.Serialize(output,new {
    Rows=index,
    Catalogs=book.Snapshots.Select(s=>s.Target.Product+"/"+s.Target.Build).Order(StringComparer.Ordinal).ToArray(),
    Identities=book.Snapshots.SelectMany(s=>s.Files.Select(f=>f.Name+"/"+f.Bundled+"/"+f.International))
        .Distinct().Order(StringComparer.Ordinal).ToArray(),
    Vocabulary=Enumerable.Range(0,book.Fields.Length).Select(i=>book.Snapshots.SelectMany(s=>s.Files.Select(f=>f.Values[i]))
        .Distinct().Order(StringComparer.Ordinal).ToArray()).ToArray()
});
Console.WriteLine($"{book.Snapshots.Length} catalogs, {index.Length} reviewed rows");
var all=book.Snapshots.SelectMany((c,i)=>c.Files.Select((_,j)=>new Selection(i,j))).ToArray();
var target=Directory.CreateDirectory(args[1]).FullName;
void Write(string name,IEnumerable<Selection> selected)
{
    var bytes=ReferencePack.Export(selected);
    var preview=ReferencePack.Parse(bytes,book.Fields,index.ToHashSet());
    ReferencePack.SaveNew(Path.Combine(target,name+".cprx"),bytes);
    Console.WriteLine($"{name} · {preview.Count} rows · {bytes.Length} bytes · {preview.Sha256}");
}
Write("Full",all);
Write("Pair",all.Where(k=>k.Catalog==0&&book.Snapshots[0].Files[k.Row].Name is "Tele2_ru" or "MobiCom_mn"));
Write("Tablet",all.Where(k=>k.Catalog==4&&book.Snapshots[4].Files[k.Row].Name=="MegaFon_ru"));
