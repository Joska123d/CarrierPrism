using System.IO;
using System.Text;

namespace CarrierSelector;

internal static class EventFile
{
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
        bool exists=File.Exists(full);
        if(exists&&File.GetAttributes(full).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Выберите обычный текстовый файл без перенаправления.");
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
            if(exists)File.Replace(pending,full,null);
            else File.Move(pending,full);
            owned=false;
        }
        finally
        {
            if(owned)try{File.Delete(pending);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
