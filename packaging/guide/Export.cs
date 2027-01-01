// Compiled in a clean staging copy of the public, versioned Windows sources.
// Never starts the WPF entry point, device/transport engine or a USB session.
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Diagnostics;
using System.Security.Cryptography;

namespace CarrierSelector;

internal static class CrossEvidence
{
    static string Hash(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
    internal sealed record Caption(string Kind,string Value,string Source,bool Incomplete,int Center);
    sealed record Example(string Product,string Build,string A,string B,int[] Fields);
    sealed record Lookup(string Product, string Hardware, string Version, string Build, int[] Ids);
    [STAThread]
    public static void Main(string[] args)
    {
        if(args is ["--guide",var filename])
        {
            // Route the entire public set through the same export as Windows.
            var book = CarrierPrism.Transfer.ReferencePack.Embedded();
            var all = book.Snapshots.SelectMany((catalog,i) =>
                catalog.Files.Select((_,j) => new CarrierPrism.Transfer.Selection(i,j)));
            var bytes = CarrierPrism.Transfer.ReferencePack.Export(all);
            using var stream = new FileStream(filename, FileMode.CreateNew, FileAccess.Write);
            stream.Write(bytes);
            Console.WriteLine($"CPRX/1 | {book.Snapshots.Length} | {book.Snapshots.Sum(x=>x.Files.Length)} | {bytes.Length}");
            return;
        }
        if(args.Length is not (2 or 3))throw new ArgumentException("Expected the output, archive and optional test fixture paths.");
        var start=Stopwatch.StartNew();
        var library=ProfileArchive.Open();
        var fields=Handbook.Examples.Fields;
        var pages=new List<Lookup>();
        var words=new Dictionary<Caption,int>();
        var centers=new Dictionary<string,int>(StringComparer.Ordinal);
        var examples=new List<Example>();
        void Pair(string product,string build,GuideFile a,GuideFile b)
        {
            // Compare the 31 common columns using the original Windows GUI rule.
            // Device-specific filters do not change the meaning of a column.
            var result=new ProfileComparison(a,b);
            var common=result.Groups.SelectMany(g=>g.Items).Where(x=>Array.IndexOf(fields,x.Name)>=0).ToArray();
            if(common.Select(x=>x.Name).Distinct().Count()!=fields.Length)throw new InvalidDataException("Column set");
            var ids=common.Where(result.VisibleChange).Select(x=>Array.IndexOf(fields,x.Name)).Order().ToArray();
            examples.Add(new(product,build,a.Name,b.Name,ids));
        }
        var series=new Dictionary<string,int>();
        var vectors=new List<int[]>();
        var counts=new long[Enum.GetValues<ReadingSource>().Length];
        int total=0;
        int Encode(GuideFile file)
        {
            var vector=new int[fields.Length];
            for(int i=0;i<fields.Length;i++)
            {
                var cell=FieldReading.For(file,fields[i]);
                // Use ordinal equality to compare MMSC metadata without exporting URLs.
                int center=0;
                if(i==26&&cell.Direct&&cell.Secondary.Length!=0)
                {
                    if(!centers.TryGetValue(cell.Secondary,out center))centers.Add(cell.Secondary,center=centers.Count+1);
                }
                var key=new Caption(cell.Kind.ToString(),cell.Value,cell.Source,
                    ComparedValue.Incomplete(fields[i],file.Values[i]),center);
                if(!words.TryGetValue(key,out var code))words.Add(key,code=words.Count);
                vector[i]=code;
                counts[(int)cell.Kind]++;
            }
            total++;
            string id=string.Join(',',vector);
            if(!series.TryGetValue(id,out var pos))
            {
                series.Add(id,pos=vectors.Count);
                vectors.Add(vector);
            }
            return pos;
        }
        foreach(var page in library.Pages)
        {
            var target=page.Target;
            var system=Handbook.SystemFor(target);
            var context=Handbook.ContextFor(target,system);
            var ids=new int[page.Ids.Length];
            var files=page.Ids.Select(i=>library.Entry(i,target,system,context)).ToArray();
            for(int i=0;i<ids.Length;i++)ids[i]=Encode(files[i]);
            if(args.Length==3&&files.Length>1)
            {
                Pair(page.Product,page.Build,files[0],files[^1]);
                if(files.FirstOrDefault(x=>x.Name=="Tele2_ru") is {} t2&&
                   files.FirstOrDefault(x=>x.Name=="MobiCom_mn") is {} mob)
                    Pair(page.Product,page.Build,t2,mob);
                var withCenter=files.Where(f=>f.Values[26]=="Есть").Take(4).ToArray();
                if(withCenter.Length>1)Pair(page.Product,page.Build,withCenter[0],withCenter[^1]);
            }
            pages.Add(new(page.Product,page.Hardware,page.Version,page.Build,ids));
            if(pages.Count%50==0||pages.Count==1)
                Console.WriteLine($"{pages.Count} / {library.Pages.Length} · {total} rows · {vectors.Count} vectors · {start.Elapsed.TotalSeconds:F2}s");
        }
        var extras=Handbook.Examples.Snapshots.SelectMany(s=>s.Files.Where(file=>file.Bundled)
            .Select(f=>new {s.Target.Product,s.Target.Build,f.Name,f.Version,Index=Encode(f)})).ToArray();
        if(args.Length==3)
        {
            using var fixture=new FileStream(args[2],FileMode.CreateNew,FileAccess.Write);
            JsonSerializer.Serialize(fixture,examples);
            Console.WriteLine($"Pairs {examples.Count} · center groups {centers.Count}");
        }
        Locale.Attach("en");
        var labels=words.OrderBy(x=>x.Value).Select(p=>{
            var k=p.Key;
            return new[]{k.Kind,k.Value,k.Source,Locale.Display(k.Value),Locale.Display(k.Source),
                k.Incomplete?"1":"0",k.Center.ToString(System.Globalization.CultureInfo.InvariantCulture)};
        }).ToArray();
        using var output=new FileStream(args[0],FileMode.CreateNew,FileAccess.Write);
        using var zipped=new GZipStream(output,CompressionLevel.SmallestSize);
        JsonSerializer.Serialize(zipped,new{Schema=2,Source=Hash(args[1]),Fields=fields,Labels=labels,Vectors=vectors,Pages=pages,Extras=extras});
        Console.WriteLine($"OK {pages.Count} {total} {vectors.Count} {words.Count} extra {extras.Length} {start.Elapsed.TotalSeconds:F1}s");
        Console.WriteLine(string.Join(' ',Enum.GetValues<ReadingSource>().Select(k=>k+"="+counts[(int)k])));
    }
}
