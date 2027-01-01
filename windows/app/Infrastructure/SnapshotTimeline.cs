using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace CarrierSelector;

internal sealed record SnapshotBook(string Format,int Revision,SnapshotEntry[] Items)
{
    internal const string Schema="CarrierPrism.profiles/2";
    internal const int Limit=48;
    internal static SnapshotBook Empty()=>new(Schema,0,[]);
    internal bool Valid()
    {
        if(Format!=Schema||Items is not {Length:<=Limit}||Revision<0)return false;
        int previous=0;
        foreach(var item in Items)
        {
            if(item==null||item.Id<=previous||item.Id>Revision||!item.Valid()||
                item.Mark==SnapshotMark.Earlier&&item.Id!=1)return false;
            previous=item.Id;
        }
        return true;
    }
    internal SnapshotBook Add(SnapshotEntry item)
    {
        if(Items.Length>=Limit||item.Id!=0||!item.Valid()||item.Mark==SnapshotMark.Earlier)
            throw new InvalidDataException();
        int id=checked(Revision+1);
        return new(Format,id,[..Items,item with{Id=id}]);
    }
    internal SnapshotBook Remove(int id)
    {
        if(!Items.Any(i=>i.Id==id&&!i.Pinned))throw new InvalidOperationException();
        return new(Format,checked(Revision+1),Items.Where(x=>x.Id!=id).ToArray());
    }
    internal SnapshotBook ClearUnpinned()
    {
        if(!Items.Any(x=>!x.Pinned))throw new InvalidOperationException();
        return new(Format,checked(Revision+1),Items.Where(x=>x.Pinned).ToArray());
    }
    internal SnapshotBook Pin(int id)
    {
        if(!Items.Any(i=>i.Id==id))throw new InvalidOperationException();
        return new(Format,checked(Revision+1),Items.Select(i=>i.Id==id?i with{Pinned=!i.Pinned}:i).ToArray());
    }
}

internal sealed record SnapshotJournal(SnapshotBook Book,string RevisionTag,int Bytes,bool LegacyOnly=false);
internal static class SnapshotTimeline
{
    const int MaxBytes=4*1024*1024;
    internal static string Folder=>AdapterFiles.LocalRoot;
    internal static string PathName=>Path.Combine(Folder,"ProfileTimeline.json");
    internal static string LegacyCopy=>Path.Combine(Folder,"ProfileSnapshot.v1.backup");
    internal static string LockName=>SnapshotStore.Location+".lock"; // Cooperate with older builds.
    static readonly JsonSerializerOptions Strict=new()
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true,
        RespectNullableAnnotations=true,
        TypeInfoResolver=new DefaultJsonTypeInfoResolver{Modifiers={SnapshotStore.PersistedFieldsOnly}},
        MaxDepth=12
    };
    // Keep an open read handle until Replace. A sync client can replace a
    // pathname without participating in our lock. Check its file identity
    // after flushing the pending data, not only when the dialog was opened.
    static FileStream? Hold(string path)
    {
        AdapterFiles.RequireLocal(path,false);
        try
        {
            var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            try{AdapterFiles.RequirePrivate(stream);return stream;}
            catch{stream.Dispose();throw;}
        }
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }
    static byte[]? ReadHeld(FileStream? input,int bound)
    {
        if(input==null)return null;
        if(input.Length<1||input.Length>bound)throw new InvalidDataException();
        byte[] data=new byte[(int)input.Length];
        input.ReadExactly(data);
        if(input.ReadByte()!=-1)throw new InvalidDataException();
        return data;
    }
    static byte[]? BytesOf(string path,int bound)
    {
        using var stream=Hold(path);
        return ReadHeld(stream,bound);
    }
    static void CheckFile(FileStream? original,FileStream? current)
    {
        if(original==null?current!=null:current==null||!AdapterFiles.SameExecutable(original,current))
            throw new SnapshotStore.Changed();
    }
    static SnapshotJournal Decode(byte[] data)
    {
        var book=JsonSerializer.Deserialize<SnapshotBook>(data,Strict);
        if(book?.Valid()!=true)throw new InvalidDataException();
        return new(book,Convert.ToHexString(SHA256.HashData(data)),data.Length);
    }
    static SnapshotBook Legacy(byte[] bytes)
    {
        var seen=JsonSerializer.Deserialize<ProfileSnapshot>(bytes,Strict);
        if(seen?.IsValid()!=true)throw new InvalidDataException();
        return new(SnapshotBook.Schema,1,[SnapshotEntry.Legacy(seen)]);
    }
    static FileStream Lock()
    {
        AdapterFiles.RequireLocal(Folder,true);
        Directory.CreateDirectory(Folder);
        AdapterFiles.RequireLocal(Folder,true);
        AdapterFiles.RequireLocal(LockName,false);
        return new FileStream(LockName,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
    }
    static void Write(string path,byte[] data,FileStream? original=null,
                      bool legacy=false,FileStream? migrateFrom=null)
    {
        if(!legacy&&data.Length>MaxBytes)throw new InvalidDataException();
        string pending=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".part");
        bool own=false;
        try
        {
            using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                own=true;
                output.Write(data);
                output.Flush(true);
            }
            byte[] restored=BytesOf(pending,legacy?4096:MaxBytes)??throw new InvalidDataException();
            if(!restored.AsSpan().SequenceEqual(data))throw new InvalidDataException();
            if(legacy)_=Legacy(restored);
            else _=Decode(restored);
            using var current=Hold(path);
            CheckFile(original,current);
            using var previous=original==null&&!legacy?Hold(SnapshotStore.Location):null;
            if(original==null&&!legacy)CheckFile(migrateFrom,previous);
            if(original==null)File.Move(pending,path);
            else File.Replace(pending,path,null);
            own=false;
        }
        finally
        {
            if(own)try{File.Delete(pending);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    // Migrate once, only when history is opened. Do not remove, replace or
    // use the legacy file for future writes. Never overwrite the backup.
    internal static SnapshotJournal Open()
    {
        if(BytesOf(PathName,MaxBytes) is {} data)return Decode(data);
        if(BytesOf(SnapshotStore.Location,4096) is not {} bytes)
            return new(SnapshotBook.Empty(),"",0);
        var book=Legacy(bytes);
        try
        {
            using var gate=Lock();
            if(BytesOf(PathName,MaxBytes) is {} ready)return Decode(ready);
            using var source=Hold(SnapshotStore.Location);
            if(ReadHeld(source,4096) is not {} fresh||!fresh.AsSpan().SequenceEqual(bytes))
                throw new SnapshotStore.Changed();
            if(BytesOf(LegacyCopy,4096) is {} copy)
            {
                if(!copy.AsSpan().SequenceEqual(bytes))return new(book,"legacy-"+Convert.ToHexString(SHA256.HashData(bytes)),bytes.Length,true);
            }
            else Write(LegacyCopy,bytes,legacy:true);
            byte[] output=JsonSerializer.SerializeToUtf8Bytes(book,Strict);
            Write(PathName,output,migrateFrom:source);
            return Decode(output);
        }
        catch(SnapshotStore.Changed){throw;}
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Even a full disk or a conflicting backup must leave V1 readable.
            return new(book,"legacy-"+Convert.ToHexString(SHA256.HashData(bytes)),bytes.Length,true);
        }
    }
    internal static SnapshotJournal Commit(SnapshotJournal expected,Func<SnapshotBook,SnapshotBook> change)
    {
        if(expected.LegacyOnly)throw new InvalidOperationException();
        using var gate=Lock();
        using var held=Hold(PathName);
        var original=ReadHeld(held,MaxBytes);
        var live=original!=null?Decode(original):new SnapshotJournal(SnapshotBook.Empty(),"",0);
        if(live.RevisionTag!=expected.RevisionTag||original==null&&BytesOf(SnapshotStore.Location,4096)!=null)
            throw new SnapshotStore.Changed();
        var next=change(live.Book);
        if(!next.Valid()||next.Revision!=checked(live.Book.Revision+1))throw new InvalidDataException();
        byte[] output=JsonSerializer.SerializeToUtf8Bytes(next,Strict);
        var saved=Decode(output);
        Write(PathName,output,held);
        return saved;
    }
}
