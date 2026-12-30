using System.IO;
// Read exactly one explicitly selected regular local file, with no path probes
// outside the requested drive and no searches for adjacent evidence.
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;
using System.Security;

namespace CarrierSelector;

internal static class ReadOne
{
    internal enum Failure { None, Path, Local, Access, LinkOrOffline, Limit, Changed, Unsupported }
    internal readonly record struct Response(Failure Error, HistoryBySlot.Record? Event=null);
    const uint ShareRead=1,ShareWrite=2,OpenExisting=3,Attributes=0x80,Read=0x80000000;
    const uint OpenLink=0x00200000,NoRecall=0x00100000,DirectorySemantics=0x02000000;
    const uint NotLocal=0x0400|0x1000|0x40000|0x400000|0x0040; // reparse, offline, recall, device
    const uint DirectoryBit=0x10;
    [StructLayout(LayoutKind.Sequential)]
    struct Metadata
    {
        public uint Attr,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WroteLow,WroteHigh;
        public uint Volume,LengthHigh,LengthLow,Links,IndexHigh,IndexLow;
    }

    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern uint QueryDosDeviceW(string device,[Out] char[] buffer,uint chars);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern uint GetDriveTypeW(string root);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint sharing,IntPtr security,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h,out Metadata data);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern uint GetFileType(SafeFileHandle handle);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle h,[Out] char[] buffer,uint length,uint flags);

    static bool LocalDrive(string drive)
    {
        // Reject named redirectors and SUBST before following a potentially remote path.
        var target=new char[512];
        uint used=QueryDosDeviceW(drive,target,(uint)target.Length);
        if(used==0||used>=target.Length)return false;
        int n=Array.IndexOf(target,'\0');
        const string prefix=@"\Device\HarddiskVolume";
        if(n<=prefix.Length||!target.AsSpan(0,prefix.Length).SequenceEqual(prefix.AsSpan()))return false;
        for(int i=prefix.Length;i<n;i++)if(!char.IsAsciiDigit(target[i]))return false;
        return GetDriveTypeW(drive+@"\") is 2 or 3;
    }
    static bool Part(string part)
    {
        if(part.Length is 0 or >255||part[^1] is ' ' or '.'||part[0]==' ')return false;
        if(part.Any(c=>char.IsControl(c)||c is '<' or '>' or ':' or '"' or '/' or '|' or '?' or '*'||
                char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))return false;
        string stem=part.Split('.')[0].TrimEnd().ToUpperInvariant();
        if(stem is "CON" or "NUL" or "AUX" or "PRN" or "CLOCK$" or "CONIN$" or "CONOUT$")return false;
        return !(stem.Length==4&&stem[..3] is "COM" or "LPT"&&"0123456789¹²³".Contains(stem[^1]));
    }
    static bool PathShape(string path,out string[] parts,out string leaf)
    {
        parts=[];leaf="";
        if(path.Length is <8 or >4096||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2]!='\\')return false;
        parts=path[3..].Split('\\');
        if(parts.Length>80||!parts.All(Part))return false;
        string final=parts[^1];
        if(!final.All(char.IsAscii))return false;
        leaf=final.ToLowerInvariant();
        return leaf is "plan.json" or "result.json" or "journal.json";
    }
    static bool SameLocation(SafeFileHandle h,string expected)
    {
        var normalized=new char[4108];
        uint n=GetFinalPathNameByHandleW(h,normalized,(uint)normalized.Length,0);
        return n==expected.Length&&normalized.AsSpan(0,(int)n).Equals(expected.AsSpan(),StringComparison.OrdinalIgnoreCase);
    }
    static bool Unchanged(Metadata a,Metadata b)=>a.Volume==b.Volume&&a.IndexLow==b.IndexLow&&a.IndexHigh==b.IndexHigh&&
        a.LengthLow==b.LengthLow&&a.LengthHigh==b.LengthHigh&&a.WroteLow==b.WroteLow&&a.WroteHigh==b.WroteHigh&&
        a.Links==b.Links&&a.Attr==b.Attr;
    internal static Response Inspect(string path)
    {
        var held=new List<SafeFileHandle>();
        byte[]? bytes=null;
        try
        {
            if(!OperatingSystem.IsWindows()||!PathShape(path,out var parts,out var leaf))return new(Failure.Path);
            string drive=path[..2];
            if(!LocalDrive(drive))return new(Failure.Local);
            string cursor=@"\\?\"+drive;
            uint? volume=null;
            for(int i=0;i<parts.Length;i++)
            {
                bool file=i==parts.Length-1;
                cursor+="\\"+parts[i];
                using var lifetime=new Opened(cursor,file);
                var h=lifetime.Handle;
                if(h.IsInvalid||GetFileType(h)!=1||!GetFileInformationByHandle(h,out var first))
                    return new(Failure.Access);
                if((first.Attr&NotLocal)!=0||file==((first.Attr&DirectoryBit)!=0)||
                   file&&first.Links!=1||volume!=null&&first.Volume!=volume||!SameLocation(h,cursor))
                    return new(Failure.LinkOrOffline);
                if(!file)
                {
                    volume=first.Volume;
                    held.Add(lifetime.Keep());
                    continue;
                }
                if(first.LengthHigh!=0||first.LengthLow is 0 or > AssignmentHistory.Limit)
                    return new(Failure.Limit);
                bytes=new byte[(int)first.LengthLow];
                int offset=0;
                while(offset<bytes.Length)
                {
                    int n=RandomAccess.Read(h,bytes.AsSpan(offset),offset);
                    if(n==0)return new(Failure.Changed);
                    offset+=n;
                }
                if(!GetFileInformationByHandle(h,out var last)||!Unchanged(first,last)||
                   !SameLocation(h,cursor))return new(Failure.Changed);
                var result=StrictEvidence.Read(leaf,bytes);
                return result==null?new(Failure.Unsupported):new(Failure.None,result);
            }
            return new(Failure.Path);
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException or
                NotSupportedException or SecurityException or InvalidOperationException)
        {return new(Failure.Access);}
        finally
        {
            if(bytes!=null)Array.Clear(bytes);
            for(int i=held.Count-1;i>=0;i--)held[i].Dispose();
        }
    }

    // Keep parent directory handles without sharing deletion, so the path cannot
    // be silently redirected by an ordinary rename while the data is read.
    sealed class Opened(string path,bool file):IDisposable
    {
        bool held;
        public SafeFileHandle Handle{get;}=CreateFileW(path,file?Read:Attributes,
            file?ShareRead:ShareRead|ShareWrite,IntPtr.Zero,OpenExisting,
            OpenLink|NoRecall|(file?0:DirectorySemantics),IntPtr.Zero);
        public SafeFileHandle Keep(){held=true;return Handle;}
        public void Dispose(){if(!held)Handle.Dispose();}
    }
}
