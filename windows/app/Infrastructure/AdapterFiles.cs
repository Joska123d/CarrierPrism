using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace CarrierSelector;

// Everything executable is part of the .NET single-file bundle. A seekable
// CPython archive and C extensions are mapped from its normal extraction
// directory. Never use a DLL or Python module from the writable data folder.
internal sealed class AdapterFiles:IDisposable
{
    internal sealed class RedirectedPath():IOException("Путь к данным перенаправлен.");
    internal static string LocalRoot
    {
        get
        {
#if QA
            // The test harness owns a separate folder per desktop.
            if(Environment.GetEnvironmentVariable("CS_QA_HOME") is {Length:>0} folder)
                return Path.Combine(folder,"Data");
#endif
            return Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!,"Data");
        }
    }

    internal static string EngineRoot
    {
        get
        {
            // IncludeAllContentForSelfExtract is required for WPF and set in the project.
#pragma warning disable IL3000
            string location=typeof(AdapterFiles).Assembly.Location;
#pragma warning restore IL3000
            if(location.Length==0)throw new FileNotFoundException("No extraction directory");
            return Path.Combine(Path.GetDirectoryName(location)!,"CarrierEngine");
        }
    }

    internal static void RequireLocal(string path, bool directory)
    {
        var item=directory?(FileSystemInfo?)new DirectoryInfo(path):new FileInfo(path);
        while(item!=null)
        {
            if(item.LinkTarget!=null||(item.Exists&&(item.Attributes&FileAttributes.ReparsePoint)!=0))
                throw new RedirectedPath();
            item=item is FileInfo f?f.Directory:((DirectoryInfo)item).Parent;
        }
    }

    readonly List<FileStream> held=[];
    public void Dispose()
    {
        foreach(var s in held)s.Dispose();
        held.Clear();
    }

    static Stream Resource(string key)=>typeof(AdapterFiles).Assembly.GetManifestResourceStream("CarrierSelector."+key)
        ??throw new InvalidDataException("Нет ресурса "+key);
    static string Child(string root,string relative)
    {
        if(relative.Split('/').Any(s=>s.Length==0||s is "." or ".."||s.IndexOfAny(['\\',':','\0'])!=-1))
            throw new InvalidDataException();
        var result=Path.GetFullPath(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(!result.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        return result;
    }

    // .NET can open long paths even when the native Windows DLL loader
    // refuses the same path. Use the extended spelling only for a fully
    // qualified local drive after verifying every file at its original path.
    internal string NativeRoot { get; private set; } = "";

    void LockComponents()
    {
        var folder=EngineRoot;
        bool extended=false;
        RequireLocal(folder,true);
        using var s=Resource("engine.json");
        var pinned=JsonSerializer.Deserialize<Dictionary<string,string>>(s)??throw new InvalidDataException();
        if(!pinned.ContainsKey("Adapter.zip")||!pinned.ContainsKey("python315.dll")||
           !pinned.ContainsKey("base_library.zip"))throw new InvalidDataException();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending=new Stack<string>();pending.Push(folder);
        while(pending.TryPop(out var dir))
        {
            foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
                if(item is DirectoryInfo){pending.Push(item.FullName);continue;}
                var name=Path.GetRelativePath(folder,item.FullName).Replace('\\','/');
                if(!seen.Add(name)||!pinned.TryGetValue(name,out var expected))throw new InvalidDataException();
                held.Add(PythonHost.OpenVerified(item.FullName,expected));
                extended |= item.FullName.Length >= 260;
            }
        }
        if(seen.Count!=pinned.Count)throw new InvalidDataException("Неполный комплект библиотек.");
        NativeRoot = extended && Path.IsPathFullyQualified(folder) &&
                     char.IsAsciiLetter(folder[0]) && folder[1] == ':' && folder[2] == '\\'
            ? @"\\?\" + folder : folder;
    }

    static void Seed(ZipArchiveEntry entry,string path)
    {
        // On first use of just the EXE, restore only missing factory profiles.
        // Never overwrite history, app settings, downloaded files or a modified package.
        var parent=Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(parent);
        RequireLocal(parent,true);
        string tmp=Path.Combine(parent,Guid.NewGuid().ToString("N")+".part");
        bool mine=false;
        try
        {
            using(var src=entry.Open())
            using(var dst=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                mine=true;src.CopyTo(dst);dst.Flush(true);
            }
            try{File.Move(tmp,path);mine=false;}
            catch(IOException) when(File.Exists(path)){}
        }
        finally{if(mine)try{File.Delete(tmp);}catch(IOException){}}
    }
    void LockProfiles()
    {
        var data=LocalRoot;
        RequireLocal(data,true);
        Directory.CreateDirectory(data);
        RequireLocal(data,true);
        var folder=Path.Combine(data,"Profiles");
        RequireLocal(folder,true);
        using var stream=Resource("profiles.zip");
        using var archive=new ZipArchive(stream,ZipArchiveMode.Read);
        foreach(var entry in archive.Entries)
        {
            string path=Child(folder,entry.FullName);
            RequireLocal(path,false);
            if(!File.Exists(path))Seed(entry,path);
            RequireLocal(path,false);
            using var src=entry.Open();
            held.Add(PythonHost.OpenVerified(path,Convert.ToHexString(SHA256.HashData(src))));
        }
    }
    internal static AdapterFiles Prepare()
    {
        var resources=new AdapterFiles();
        try{resources.LockComponents();resources.LockProfiles();return resources;}
        catch{resources.Dispose();throw;}
    }
}
