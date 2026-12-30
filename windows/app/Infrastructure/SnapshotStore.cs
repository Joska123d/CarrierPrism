using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace CarrierSelector;

// One optional user-managed comparison file. It is never consumed by the
// engine. Treat an unrecognized file as foreign and leave it alone.
internal sealed class SnapshotStore
{
    internal sealed class Changed():IOException;
    const int MaxBytes=4096;
    static readonly JsonSerializerOptions Strict=new()
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false,
        RespectRequiredConstructorParameters=true,
        TypeInfoResolver=new DefaultJsonTypeInfoResolver { Modifiers={PersistedFieldsOnly} },
        MaxDepth=5
    };
    // Ignored display properties are still recognized by the default reader.
    // Exclude them from the file schema so a newer or unrelated document with
    // extra fields cannot be silently reduced and subsequently overwritten.
    internal static void PersistedFieldsOnly(JsonTypeInfo info)
    {
        if(info.Type!=typeof(ProfileSnapshot)&&info.Type!=typeof(WatchedProfile))return;
        for(int i=info.Properties.Count-1;i>=0;i--)
            if(info.Properties[i] is {Get:null,Set:null})info.Properties.RemoveAt(i);
    }
    static string Folder=>AdapterFiles.LocalRoot;
    internal static string Location=>Path.Combine(Folder,"ProfileSnapshot.json");

    internal static ProfileSnapshot? Read()
    {
        AdapterFiles.RequireLocal(Location,false);
        FileStream input;
        try {input=new(Location,FileMode.Open,FileAccess.Read,FileShare.Read);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
        using(input)
        {
            AdapterFiles.RequirePrivate(input);
            if(input.Length is <1 or >MaxBytes)throw new InvalidDataException();
            byte[] data=new byte[(int)input.Length];
            input.ReadExactly(data);
            if(input.ReadByte()!=-1)throw new InvalidDataException();
            var value=JsonSerializer.Deserialize<ProfileSnapshot>(data,Strict);
            return value?.IsValid()==true?value:throw new InvalidDataException();
        }
    }

    // Serialize cooperating instances. Check the exact observation again
    // under the lock so a stale dialog cannot silently replace a later save.
    internal static void Change(ProfileSnapshot? expected,ProfileSnapshot? next)
    {
        if(next!=null&&!next.IsValid())throw new InvalidDataException();
        AdapterFiles.RequireLocal(Folder,true);
        Directory.CreateDirectory(Folder);
        AdapterFiles.RequireLocal(Folder,true);
        using var guard=new FileStream(Location+".lock",FileMode.CreateNew,FileAccess.Write,FileShare.None,
            1,FileOptions.DeleteOnClose);
        var actual=Read();
        if(expected==null?actual!=null:actual?.Taken!=expected.Taken||!expected.SameReading(actual))
            throw new Changed();
        if(next==null)
        {
            if(actual!=null)File.Delete(Location);
            return;
        }

        string pending=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".part");
        bool own=false;
        try
        {
            using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                own=true;
                JsonSerializer.Serialize(output,next,Strict);
                output.Flush(true);
            }
            AdapterFiles.RequireLocal(Location,false);
            if(actual==null)File.Move(pending,Location);
            else File.Replace(pending,Location,null);
            own=false;
        }
        finally
        {
            if(own)try{File.Delete(pending);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
