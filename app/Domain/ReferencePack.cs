using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarrierPrism.Transfer;

// Transfer objects intentionally contain no slots, SIM data, paths, history, settings,
// restore payloads, download URLs or device actions. Serializing UI objects is prohibited.
internal sealed record Target(string Product,string Hardware,string Version,string Build);
internal sealed record Entry(string Name,string Version,bool Bundled,bool? International,string[] Values);
internal sealed record Catalog(Target Target,string Title,Entry[] Files);
internal sealed record Book(string[] Fields,Catalog[] Snapshots);
internal sealed record Document(int Format,string Source,string CreatedUtc,Book Data);
internal sealed record DigestRow(Target Target,string Title,Entry Entry);
internal sealed record Selection(int Catalog,int Row);
internal sealed record Preview(Document Document,int Length,string Sha256,int LocalRows=0)
{
    internal int Count=>Document.Data.Snapshots.Sum(s=>s.Files.Length);
}
internal enum Fault { Unsupported,Changed,Corrupt,UnknownRow,Selection,Path,Stale,Busy }
internal sealed class Rejected(Fault reason):IOException
{
    internal Fault Reason=>reason;
}

internal static class ReferencePack
{
    internal const int Limit=24*1024*1024, Capacity=20000, Format=1;
    internal const string Source="CarrierPrism Windows · GuideExamples";
    static ReadOnlySpan<byte> Magic=>"CPRX/1\n"u8;
    static readonly JsonSerializerOptions Options=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=12,
        AllowDuplicateProperties=false,RespectNullableAnnotations=true,
        RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    internal static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    internal static string Fingerprint(Catalog c,Entry r)=>
        Hash(JsonSerializer.SerializeToUtf8Bytes(new DigestRow(c.Target,c.Title,r),Options));
    static T Asset<T>(Stream stream) where T:class
    {
        using(stream)return JsonSerializer.Deserialize<T>(stream,Options)??throw new InvalidDataException();
    }
    // Resource names are compiled into the program. No filesystem scanning.
    internal static Book Embedded()
    {
        var assembly=typeof(ReferencePack).Assembly;
        Stream Open(string id)=>assembly.GetManifestResourceStream(id)??throw new InvalidDataException();
        var data=Asset<Book>(Open("CarrierSelector.GuideExamples.json"));
        var extra=assembly.GetManifestResourceNames()
            .Where(s=>s.StartsWith("CarrierSelector.Example.",StringComparison.Ordinal)&&s.EndsWith(".json",StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).Select(s=>Asset<Catalog>(Open(s)));
        return data with {Snapshots=[..data.Snapshots,..extra]};
    }
    internal static byte[] Export(IEnumerable<Selection> selection)
    {
        var embedded=Embedded(); // Caller may pass coordinates only, never profile text.
        var keys=new HashSet<Selection>();
        foreach(var key in selection)
        {
            if(key is null||key.Catalog<0||key.Catalog>=embedded.Snapshots.Length||
               key.Row<0||key.Row>=embedded.Snapshots[key.Catalog].Files.Length||
               !keys.Add(key)||keys.Count>Capacity)throw new Rejected(Fault.Selection);
        }
        if(keys.Count==0)throw new Rejected(Fault.Selection);
        var chosen=embedded.Snapshots.Select((c,i)=>c with {
            Files=c.Files.Where((r,j)=>keys.Contains(new Selection(i,j))).ToArray()
        }).Where(c=>c.Files.Length>0).ToArray();
        var doc=new Document(Format,Source,DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture),
            new Book(embedded.Fields,chosen));
        InspectShape(doc,embedded.Fields,null);
        var json=JsonSerializer.SerializeToUtf8Bytes(doc,Options);
        if(json.Length+Magic.Length+32>Limit)throw new Rejected(Fault.Unsupported);
        return [..Magic,..SHA256.HashData(json),..json];
    }
    static int InspectShape(Document d,string[] fields,IReadOnlySet<string>? known,Func<Catalog,Entry,bool>? allowNext=null)
    {
        if(d.Format!=Format||d.Source!=Source||
           !DateTime.TryParseExact(d.CreatedUtc,"yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture,
               DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out _)||
           !fields.SequenceEqual(d.Data.Fields,StringComparer.Ordinal)||fields.Length!=31||
           d.Data.Snapshots.Length is <1 or >64)throw new Rejected(Fault.Unsupported);
        var seen=new HashSet<(string,string)>();
        int count=0,local=0;
        foreach(var c in d.Data.Snapshots)
        {
            if(c==null||!seen.Add((c.Target.Product,c.Target.Build))||
               c.Files.Length is <1 or >1500||(count+=c.Files.Length)>Capacity)throw new Rejected(Fault.Corrupt);
            var ids=new HashSet<(string,string)>();
            foreach(var r in c.Files)
            {
                if(r==null||r.Values.Length!=fields.Length||r.Values.Any(x=>x==null)||
                   !ids.Add((r.Name,r.Version)))throw new Rejected(Fault.Corrupt);
                if(known!=null&&!known.Contains(Fingerprint(c,r)))
                {
                    if(allowNext?.Invoke(c,r)!=true)throw new Rejected(Fault.UnknownRow);
                    local++;
                }
            }
        }
        return local;
    }
    internal static Preview Parse(ReadOnlySpan<byte> bytes,string[] fields,IReadOnlySet<string> known,Func<Catalog,Entry,bool>? allowNext=null)
    {
        if(bytes.Length>Limit||!bytes.StartsWith(Magic))throw new Rejected(Fault.Unsupported);
        if(bytes.Length<=Magic.Length+32)throw new Rejected(Fault.Corrupt);
        var json=bytes[(Magic.Length+32)..];
        if(!bytes.Slice(Magic.Length,32).SequenceEqual(SHA256.HashData(json)))throw new Rejected(Fault.Changed);
        try
        {
            var d=JsonSerializer.Deserialize<Document>(json,Options)??throw new Rejected(Fault.Corrupt);
            int local=InspectShape(d,fields,known,allowNext);
            // Do not retain whitespace, aliases or shadow data in an apparently valid document.
            if(!json.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(d,Options)))throw new Rejected(Fault.Corrupt);
            return new Preview(d,bytes.Length,Hash(bytes),local);
        }
        catch(JsonException){throw new Rejected(Fault.Corrupt);}
    }
    internal static string Local(string raw)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.IndexOf('\0')>=0||!Path.IsPathFullyQualified(raw)||
           raw.StartsWith("//",StringComparison.Ordinal)||raw.StartsWith(@"\\",StringComparison.Ordinal)||
           raw.Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).Any(p=>p is "." or ".."))
            throw new Rejected(Fault.Path);
        var full=Path.GetFullPath(raw);
        if(OperatingSystem.IsWindows()&&
           (full.Length<4||full[1]!=':'||full.AsSpan(2).Contains(':')||full.StartsWith(@"\\",StringComparison.Ordinal)||
            new DriveInfo(Path.GetPathRoot(full)!).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)))
            throw new Rejected(Fault.Path);
        for(var dir=Directory.GetParent(full);dir!=null;dir=dir.Parent)
            if(!dir.Exists||dir.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new Rejected(Fault.Path);
        return full;
    }
    internal static void SaveNew(string destination,byte[] pack)
    {
        var path=Local(destination);
        if(!Path.GetExtension(path).Equals(".cprx",StringComparison.OrdinalIgnoreCase)||File.Exists(path)||
           Directory.Exists(path)||new FileInfo(path).LinkTarget!=null)throw new Rejected(Fault.Path);
        var tmp=Path.Combine(Path.GetDirectoryName(path)!,Guid.NewGuid().ToString("N")+".part");
        using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            try{file.Write(pack);file.Flush(true);}
            catch{file.Dispose();File.Delete(tmp);throw;}
        }
        try{File.Move(tmp,path);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
}
