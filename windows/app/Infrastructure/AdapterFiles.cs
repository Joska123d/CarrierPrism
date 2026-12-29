using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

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
            // Windows can launch the EXE via an 8.3 directory spelling.
            // Normalize that existing directory like Child does on an entry,
            // without dereferencing any links or dropping the prefix check.
            return Path.Combine(Path.GetFullPath(Path.GetDirectoryName(Environment.ProcessPath!)!),"Data");
        }
    }

    internal static string EngineRoot
    {
        get
        {
            // In a split development build Assembly.Location is available.
            // This self-contained WPF build has one native directory in its
            // probe list. Never try the working directory, PATH, Data,
            // or another fallback. LockComponents pins the entire tree.
#pragma warning disable IL3000
            string location=typeof(AdapterFiles).Assembly.Location;
#pragma warning restore IL3000
            string? folder=location.Length>0?Path.GetDirectoryName(location):BundleDirectory();
            if(string.IsNullOrEmpty(folder)||!Path.IsPathFullyQualified(folder)||
               (location.Length==0&&string.Equals(Path.TrimEndingDirectorySeparator(folder),
                    Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),StringComparison.OrdinalIgnoreCase)))
                throw new FileNotFoundException("No extraction directory");
            return Path.Combine(Path.GetFullPath(folder),"CarrierEngine");
        }
    }

    internal static string? BundleDirectory()
    {
#pragma warning disable IL3000
        if(typeof(AdapterFiles).Assembly.Location.Length!=0)return null;
#pragma warning restore IL3000
        return ExtractionDirectory(AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string);
    }

    // On Windows a semicolon in a folder name is legal. Splitting at
    // the first one can select a completely unrelated sibling folder.
    // Consume only the terminator. Refuse ambiguous multi-root lists.
    internal static string ExtractionDirectory(string? native)
    {
        if(string.IsNullOrEmpty(native))throw new DirectoryNotFoundException();
        var path=native.EndsWith(Path.PathSeparator)?native[..^1]:native;
        if(!path.Contains(Path.PathSeparator))return Path.TrimEndingDirectorySeparator(path);
        if(path.Length<4||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2]!='\\'||
           path.AsSpan(3).Contains(':')||!Path.IsPathFullyQualified(path))
            throw new RedirectedPath();
        // A second absolute drive root would contain a colon. Reject
        // network and device roots too, including mixed separators.
        // A single slash next to ';' is legal at a folder boundary.
        foreach(var part in path.AsSpan().Split(Path.PathSeparator))
        {
            var segment=path.AsSpan(part).TrimStart();
            if(segment.Length>=2 && segment[0] is '\\' or '/' && segment[1] is '\\' or '/')
                throw new RedirectedPath();
        }
        return Path.TrimEndingDirectorySeparator(path);
    }

    internal static void RequireLocal(string path, bool directory)
    {
        var item=directory?(FileSystemInfo?)new DirectoryInfo(path):new FileInfo(path);
        while(item!=null)
        {
            // Windows reports attributes of the link itself. Reject *every*
            // reparse point. Reuse the metadata already read for Exists on
            // ordinary files; still check for a dangling or mistyped link.
            if(item.Exists ? (item.Attributes&FileAttributes.ReparsePoint)!=0 : item.LinkTarget!=null)
                throw new RedirectedPath();
            item=item is FileInfo f?f.Directory:((DirectoryInfo)item).Parent;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInformation
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
        internal uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInformation info);

    // Test the opened object. A second name for the same file does not
    // cause FileInfo.LinkTarget to be set on Windows.
    internal static void RequirePrivate(FileStream file)=>RequirePrivate(file.SafeFileHandle);
    static void RequirePrivate(SafeFileHandle file)
    {
        if(!GetFileInformationByHandle(file,out var info))throw new IOException();
        if(info.Links!=1||(info.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
            throw new RedirectedPath();
    }

    internal static bool SameExecutable(FileStream original,FileStream alias)
    {
        RequirePrivate(original);
        RequirePrivate(alias);
        return GetFileInformationByHandle(original.SafeFileHandle,out var a)&&
               GetFileInformationByHandle(alias.SafeFileHandle,out var b)&&
               (a.IndexLow!=0||a.IndexHigh!=0)&&a.Volume==b.Volume&&
               a.IndexLow==b.IndexLow&&a.IndexHigh==b.IndexHigh;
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

    static HashSet<string> ExpectedDirectories(string root,Dictionary<string,string> pinned)
    {
        var dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase){root};
        foreach(string name in pinned.Keys)
        {
            var parent=Path.GetDirectoryName(Child(root,name))!;
            while(dirs.Add(parent))parent=Path.GetDirectoryName(parent)!;
        }
        return dirs;
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,FileShare share,IntPtr security,
                                              FileMode mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref byte disposition,uint size);

    static IOException StagingFailure()=>new("Не удалось открыть или очистить временные файлы.",
        unchecked((int)0x80070000)|(Marshal.GetLastPInvokeError()&0xffff));

    // Validate the entire interrupted set before marking any item for
    // deletion. Pin the opened objects so a moved or busy file can't
    // cause a different object to be deleted by its former path.
    static void RemoveStageFiles(List<FileInfo> files)
    {
        const uint Delete=0x10000,ReadAttributes=0x80,OpenReparsePoint=0x200000;
        const int DispositionInfo=4;
        var locks=new List<SafeFileHandle>(files.Count);
        try
        {
            foreach(var file in files)
            {
                string path=file.FullName;
                RequireLocal(path,false);
                if(path.Length>=260&&char.IsAsciiLetter(path[0])&&path[1]==':'&&path[2]=='\\')
                    path=@"\\?\"+path;
                var handle=CreateFileW(path,Delete|ReadAttributes,FileShare.Read,IntPtr.Zero,
                                       FileMode.Open,OpenReparsePoint,IntPtr.Zero);
                locks.Add(handle);
                if(handle.IsInvalid)throw StagingFailure();
                RequirePrivate(handle);
                if((file.Attributes&FileAttributes.ReadOnly)!=0)throw new UnauthorizedAccessException();
            }
            byte remove=1;
            foreach(var handle in locks)
            {
                RequirePrivate(handle);
                if(!SetFileInformationByHandle(handle,DispositionInfo,ref remove,1))throw StagingFailure();
            }
        }
        finally{foreach(var handle in locks)handle.Dispose();}
    }

    // Only the staging directory can be incomplete after a crash. Never
    // repair or delete anything from the active runtime. No wildcard cleanup.
    static void ClearStage(string stage,Dictionary<string,string> pinned)
    {
        if(!Directory.Exists(stage))return;
        var dirs=ExpectedDirectories(stage,pinned);
        var files=new List<FileInfo>();
        foreach(string path in dirs)
        {
            RequireLocal(path,true);
            if(!Directory.Exists(path))continue;
            foreach(var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new RedirectedPath();
                if(item is DirectoryInfo)
                {
                    if(!dirs.Contains(item.FullName))throw new InvalidDataException();
                    continue;
                }
                var key=Path.GetRelativePath(stage,item.FullName).Replace('\\','/');
                if(!pinned.ContainsKey(key))throw new InvalidDataException();
                files.Add((FileInfo)item);
            }
        }
        RemoveStageFiles(files);
        foreach(var path in dirs.OrderByDescending(x=>x.Length))
            if(Directory.Exists(path))Directory.Delete(path);
    }

    static void Materialize(string folder,Dictionary<string,string> pinned)
    {
        if(Directory.Exists(folder))return;
        var parent=Path.GetDirectoryName(folder)??throw new InvalidDataException();
        RequireLocal(parent,true);
        if(!Directory.Exists(parent))throw new DirectoryNotFoundException();
        // Keep a single writer even when several independent copies start
        // together. The OS releases the mutex when its owner exits abruptly.
        var id=SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder.ToUpperInvariant()));
        using var gate=new Mutex(false,@"Local\CarrierPrism.Extract."+Convert.ToHexString(id));
        try{if(!gate.WaitOne(TimeSpan.FromSeconds(60)))throw new IOException();}
        catch(AbandonedMutexException){} // the next owner now holds it
        try
        {
            if(Directory.Exists(folder))return;
            string stage=Path.Combine(parent,".cp-preparing");
            RequireLocal(stage,true);
            ClearStage(stage,pinned);
            try{Extract(stage,folder,pinned);}
            finally
            {
                try{ClearStage(stage,pinned);}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){}
            }
        }
        finally{gate.ReleaseMutex();}
    }

    static void Extract(string stage,string folder,Dictionary<string,string> pinned)
    {
        using var input=Resource("EnginePayload.zip");
        using var archive=new ZipArchive(input,ZipArchiveMode.Read);
        if(archive.Entries.Count!=pinned.Count)throw new InvalidDataException();
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Directory.CreateDirectory(stage);
        foreach(var entry in archive.Entries)
        {
            if(!paths.Add(entry.FullName)||!pinned.ContainsKey(entry.FullName))
                throw new InvalidDataException();
            string path=Child(stage,entry.FullName);
            var dir=Path.GetDirectoryName(path)!;
            RequireLocal(dir,true);
            Directory.CreateDirectory(dir);
            RequireLocal(dir,true);
            using(var data=entry.Open())
            using(var to=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                data.CopyTo(to);
        }
        // Keep writes together. Reopening each binary immediately after its
        // creation stalls the first run on Windows. The staging tree stays
        // private until every entry has been checked against the manifest.
        foreach(var pair in pinned)
        {
            string path=Child(stage,pair.Key);
            RequireLocal(path,false);
            using var verified=PythonHost.OpenVerified(path,pair.Value);
        }
        Directory.Move(stage,folder);
    }

    void LockComponents()
    {
        var folder=EngineRoot;
        bool extended=false;
        RequireLocal(folder,true);
        using var s=Resource("engine.json");
        var pinned=JsonSerializer.Deserialize<Dictionary<string,string>>(s)??throw new InvalidDataException();
        if(!pinned.ContainsKey("Adapter.zip")||!pinned.ContainsKey("python315.dll")||
           !pinned.ContainsKey("base_library.zip"))throw new InvalidDataException();
        Materialize(folder,pinned);
        RequireLocal(folder,true);
        var dirs=ExpectedDirectories(folder,pinned);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending=new Stack<string>();pending.Push(folder);
        while(pending.TryPop(out var dir))
        {
            foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new RedirectedPath();
                if(item is DirectoryInfo)
                {
                    if(!dirs.Remove(item.FullName))throw new InvalidDataException();
                    pending.Push(item.FullName);
                    continue;
                }
                var name=Path.GetRelativePath(folder,item.FullName).Replace('\\','/');
                if(!seen.Add(name)||!pinned.TryGetValue(name,out var expected))throw new InvalidDataException();
                held.Add(PythonHost.OpenVerified(item.FullName,expected));
                extended |= item.FullName.Length >= 260;
            }
        }
        if(seen.Count!=pinned.Count)throw new InvalidDataException("Неполный комплект библиотек.");
        // CPython and native dependencies also use semicolon-delimited
        // search lists. GetFullPath expands the validated .NET alias, so
        // obtain an equivalent spelling again after locking the files.
        if(folder.Contains(Path.PathSeparator))
        {
            NativeRoot=PortablePath.UsableDirectory(folder);
            return;
        }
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
        // Check the whole installed set first. A conflict at the end of the
        // archive must not cause earlier missing files to be written.
        var missing=new List<(ZipArchiveEntry Entry,string Path)>();
        foreach(var entry in archive.Entries)
        {
            string path=Child(folder,entry.FullName);
            RequireLocal(path,false);
            if(!File.Exists(path))
            {
                if(Directory.Exists(path))throw new InvalidDataException();
                missing.Add((entry,path));
                continue;
            }
            LockTemplate(entry,path);
        }
        foreach(var (entry,path) in missing)
        {
            RequireLocal(path,false);
            Seed(entry,path);
            LockTemplate(entry,path);
        }
        void LockTemplate(ZipArchiveEntry entry,string path)
        {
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
