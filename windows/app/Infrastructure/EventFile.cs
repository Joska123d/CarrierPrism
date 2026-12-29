using System.IO;
using System.Text;

namespace CarrierSelector;

internal static class EventFile
{
    internal sealed class Changed():IOException;

    static FileStream Existing(string path)
    {
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        try { AdapterFiles.RequirePrivate(file);return file; }
        catch {file.Dispose();throw;}
    }

    internal static void Save(string path,string digest)
    {
        Publish(path,file=>
        {
            using var writer=new StreamWriter(file,new UTF8Encoding(true),leaveOpen:true);
            writer.Write(digest);
        });
    }

    // Saving over a previous export must never truncate it before the new
    // content has reached disk. The temporary file lives on the same volume.
    internal static void Publish(string path,Action<Stream> write)
    {
        var full=Path.GetFullPath(path);
        if(!string.Equals(Path.GetExtension(full),".txt",StringComparison.OrdinalIgnoreCase)||
            Path.GetFileName(full).Contains(':'))throw new InvalidDataException("Выберите текстовый файл с расширением .txt.");
        AdapterFiles.RequireLocal(full,false);
        // Keep the destination closed to other writers until Replace. A user
        // can still rename it, so compare the actual file again after flushing.
        using var original=File.Exists(full)?Existing(full):null;
        string pending=Path.Combine(Path.GetDirectoryName(full)!,Guid.NewGuid().ToString("N")+".part");
        bool owned=false;
        try
        {
            using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                owned=true;
                write(output);
                output.Flush(true);
            }
            AdapterFiles.RequireLocal(full,false);
            if(original==null)File.Move(pending,full);
            else
            {
                if(!File.Exists(full))throw new Changed();
                using var current=Existing(full);
                if(!AdapterFiles.SameExecutable(original,current))throw new Changed();
                File.Replace(pending,full,null);
            }
            owned=false;
        }
        finally
        {
            if(owned)try{File.Delete(pending);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
