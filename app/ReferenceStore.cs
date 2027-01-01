using CarrierPrism.Transfer;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Entry=CarrierPrism.Transfer.Entry;

namespace CarrierPrism;

// Every value is either covered by a reference record or by its field's vocabulary.
// No file, setting, device, link or executable is looked up using a pack string.
internal static class ReferenceReview
{
    sealed record Receipts(HashSet<string> Rows,HashSet<string> Catalogs,HashSet<string> Identities,
        HashSet<string>[] Vocabulary);
    static readonly Lazy<Receipts> Index=new(()=>{
        using var s=Library.Resource("Review.json");
        return JsonSerializer.Deserialize<Receipts>(s)??throw new InvalidDataException();
    });
    const RegexOptions Options=RegexOptions.CultureInvariant|RegexOptions.NonBacktracking;
    static readonly Regex Version=new(@"\A[1-9][0-9]{0,2}\.[0-9]{1,3}(?:\.[0-9]{1,3})?\z",Options);
    static readonly Regex Build=new(@"\A[1-9][0-9][A-Z][0-9]{1,5}[a-z]?\z",Options);
    static readonly Regex Channel=new(@"\A(?: (?:beta|RC)(?: [1-9][0-9]?)?)?\z",Options);

    static bool NewCatalog(Catalog c,Entry r)
    {
        var t=c.Target;
        var index=Index.Value;
        if(t.Product.Length>15||t.Hardware.Length>12||c.Title.Length>115||t.Version.Length>11||
           !Version.IsMatch(t.Version)||!Build.IsMatch(t.Build)||!Version.IsMatch(r.Version)||
           index.Catalogs.Contains(t.Product+"/"+t.Build))return false;
        var m=Library.Models.SingleOrDefault(x=>x.Product==t.Product&&x.Hardware==t.Hardware);
        if(m==null)return false;
        var record=Library.Builds[m.Product].FirstOrDefault(f=>f.Build==t.Build);
        if(record!=null&&(record.Version!=t.Version||c.Title!=m.Label+" · "+m.SystemName+" "+record.DisplayLabel+" ("+t.Build+")"))return false;
        var prefix=m.Label+" · "+m.SystemName+" "+t.Version;
        var suffix=" ("+t.Build+")";
        if(!c.Title.StartsWith(prefix,StringComparison.Ordinal)||!c.Title.EndsWith(suffix,StringComparison.Ordinal)||
           c.Title.Length<prefix.Length+suffix.Length||!Channel.IsMatch(c.Title[prefix.Length..^suffix.Length]))return false;
        // A known archive adds a stronger condition than the per-column vocabulary.
        // Entries outside the built-in examples remain labelled as externally supplied.
        if(record!=null&&Library.Archive.Match(m,record) is {} archived)
        {
            var known=Library.Archive.Find(archived,r.Name);
            return !r.Bundled&&known!=null&&known.Version==r.Version&&known.International==r.International&&
                known.Values.SequenceEqual(r.Values,StringComparer.Ordinal);
        }
        if(!index.Identities.Contains(r.Name+"/"+r.Bundled+"/"+r.International))return false;
        for(int i=0;i<r.Values.Length;i++)if(!index.Vocabulary[i].Contains(r.Values[i]))return false;
        return true;
    }

    internal static IEnumerable<string> Names()=>Index.Value.Identities.Select(x=>x.Split('/')[0]);
    internal static Preview Parse(byte[] bytes)
    {
        if(bytes.Length>ReferencePack.Limit)throw new Rejected(Fault.Unsupported);
        if(bytes.Length>39&&bytes.AsSpan().StartsWith("CPRX/1\n"u8)&&
           SHA256.HashData(bytes.AsSpan(39)).AsSpan().SequenceEqual(bytes.AsSpan(7,32)))
        {
            // Bound collection cardinality before allocation by the serializer.
            var tokens=new Utf8JsonReader(bytes.AsSpan(39),new JsonReaderOptions{MaxDepth=12});
            Span<int> children=stackalloc int[14];
            try
            {
                while(tokens.Read())
                {
                    if(tokens.ValueSpan.Length>1500)throw new Rejected(Fault.Corrupt);
                    if(tokens.TokenType is JsonTokenType.EndArray or JsonTokenType.EndObject)continue;
                    int level=tokens.CurrentDepth;
                    if(++children[level]>1500)throw new Rejected(Fault.Corrupt);
                    if(tokens.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject)children[level+1]=0;
                }
            }
            catch(JsonException){throw new Rejected(Fault.Corrupt);}
        }
        var result=ReferencePack.Parse(bytes,Library.Book.Fields,Index.Value.Rows,NewCatalog);
        if(result.LocalRows==0)return result;
        // Outside the example book, NewCatalog also verifies *every* entry
        // against the archive when the exact model and build exist there.
        int external=0;
        foreach(var c in result.Document.Data.Snapshots)
        {
            var t=c.Target;
            if(Library.Archive.Match(new SourceDevice(t.Product,t.Version,t.Build))==null)
                external+=c.Files.Length;
        }
        return result with{LocalRows=external};
    }
    internal static Sample[] Samples(Preview? p)
    {
        if(p==null)return Library.Book.Snapshots;
        Sample Load(Catalog catalog)
        {
            var t=catalog.Target;
            var target=new SourceDevice(t.Product,t.Version,t.Build);
            var page=Library.Archive.Match(target);
            Dictionary<(string,string,bool),ProfileRow>? local=null;
            if(page!=null&&string.Equals(t.Hardware,page.Device.Hardware,StringComparison.OrdinalIgnoreCase))
            {
                var full=Library.Book.Snapshots.FirstOrDefault(x=>x.Target==target)??Library.Archive.Open(page);
                local=full.Files.ToDictionary(x=>(x.Name,x.Version,x.Bundled));
            }
            ProfileRow Row(Entry entry)
            {
                var file=new ProfileRow(entry.Name,entry.Version,entry.Values,entry.International,entry.Bundled);
                // Only an exact, public, known row can inherit a computed note.
                if(local!=null&&local.TryGetValue((file.Name,file.Version,file.Bundled),out var same)&&
                    same.International==file.International&&same.Values.SequenceEqual(file.Values,StringComparer.Ordinal))
                    file.Notes=same.Notes;
                return file;
            }
            return new Sample(target,catalog.Title,catalog.Files.Select(Row).ToArray());
        }
        return p.Document.Data.Snapshots.Select(Load).ToArray();
    }
}

internal static class LocalData
{
    internal static byte[] Read(string raw,int limit)
    {
        var path=ReferencePack.Local(raw);
        if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.Device|
            FileAttributes.Offline))!=0)throw new Rejected(Fault.Path);
        // Reject named pipes before opening them. Unix named pipes report zero length.
        var size=new FileInfo(path).Length;
        if(size<=0||size>limit)throw new Rejected(Fault.Unsupported);
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(!stream.CanSeek||stream.Length!=size)throw new Rejected(Fault.Changed);
        var bytes=new byte[(int)size];
        try
        {
            stream.ReadExactly(bytes);
            if(stream.ReadByte()!=-1||stream.Length!=size)throw new Rejected(Fault.Changed);
            return bytes;
        }
        catch{Array.Clear(bytes);throw;}
    }
}

internal sealed record Saved(string Token,Preview? Active,bool HasBackup);
internal sealed record Candidate(byte[]? Bytes,Preview? Info,string Token,bool Returning);

internal sealed class ReferenceStore(string folder)
{
    // One file, one commit. A zero-length slot means the built-in set. All payloads
    // are read through the same parser before display, activation and rollback.
    static ReadOnlySpan<byte> Magic=>"CPRS/1\n"u8;
    const int Prefix=7+4+4+32;
    static readonly Saved Original=new("",null,false);
    internal string StatePath=>Path.Combine(folder,"Reference.cprs");
    internal static string DefaultFolder=>OperatingSystem.IsMacOS()?
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"CarrierPrism-Cross"):
        Path.Combine(AppContext.BaseDirectory,"ReferenceData");
    static bool Exists(string file)
    {
        try{var attr=File.GetAttributes(file);
            if((attr&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)throw new Rejected(Fault.Path);
            return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    static Preview? Inspect(byte[]? data)=>data==null?null:ReferenceReview.Parse(data);
    (Saved Saved,byte[]? Current,byte[]? Prior) Open(bool needPrior)
    {
        if(!Exists(StatePath))return (Original,null,null);
        var bytes=LocalData.Read(StatePath,Prefix+ReferencePack.Limit*2);
        ReadOnlySpan<byte> file=bytes;
        if(file.Length<Prefix||!file.StartsWith(Magic))throw new Rejected(Fault.Corrupt);
        int a=BinaryPrimitives.ReadInt32LittleEndian(file[7..]);
        int b=BinaryPrimitives.ReadInt32LittleEndian(file[11..]);
        if(a is <0 or >ReferencePack.Limit||b is <0 or >ReferencePack.Limit||a+b!=file.Length-Prefix)
            throw new Rejected(Fault.Corrupt);
        if(!Checksum(file).AsSpan().SequenceEqual(file.Slice(15,32)))throw new Rejected(Fault.Changed);
        var current=a==0?null:file.Slice(Prefix,a).ToArray();
        var prior=!needPrior||b==0?null:file[(Prefix+a)..].ToArray();
        return (new Saved(ReferencePack.Hash(file),Inspect(current),true),current,prior);
    }
    static byte[] Checksum(ReadOnlySpan<byte> file)
    {
        using var h=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(file[..15]);h.AppendData(file[Prefix..]);
        return h.GetHashAndReset();
    }
    internal Saved Load()=>Open(false).Saved;
    internal Candidate PreviewFile(string raw,string token)
    {
        if(!Path.GetExtension(raw).Equals(".cprx",StringComparison.OrdinalIgnoreCase))throw new Rejected(Fault.Path);
        byte[] bytes=LocalData.Read(raw,ReferencePack.Limit);
        return new Candidate(bytes,Inspect(bytes),token,false);
    }
    internal Candidate Previous(string token)
    {
        var state=Open(true);
        if(!state.Saved.HasBackup||state.Saved.Token!=token)throw new Rejected(Fault.Stale);
        return new Candidate(state.Prior,Inspect(state.Prior),token,true);
    }
    internal Saved Apply(Candidate candidate)
    {
        var current=Inspect(candidate.Bytes);
        if(current?.Sha256!=candidate.Info?.Sha256)throw new Rejected(Fault.Changed);
        Directory.CreateDirectory(folder);
        var path=ReferencePack.Local(StatePath);
        var guard=Path.Combine(folder,"update.lock");
        if(Exists(guard))throw new Rejected(Fault.Busy);
        using var exclusive=new FileStream(guard,FileMode.CreateNew,FileAccess.Write,FileShare.None,
            1,FileOptions.DeleteOnClose);
        var state=Open(false);
        if(state.Saved.Token!=candidate.Token)throw new Rejected(Fault.Stale);
        if(state.Saved.Active?.Sha256==current?.Sha256)return state.Saved;
        int a=candidate.Bytes?.Length??0,b=state.Current?.Length??0;
        var file=new byte[Prefix+a+b];Magic.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(7),a);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(11),b);
        candidate.Bytes?.CopyTo(file,Prefix);state.Current?.CopyTo(file,Prefix+a);
        Checksum(file).CopyTo(file,15);
        var temporary=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
        using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            try{stream.Write(file);stream.Flush(true);}
            catch{stream.Dispose();File.Delete(temporary);throw;}
        }
        try
        {
            if(!LocalData.Read(temporary,file.Length).AsSpan().SequenceEqual(file))throw new Rejected(Fault.Changed);
            File.Move(temporary,path,true);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
        return new Saved(ReferencePack.Hash(file),current,true);
    }
}
