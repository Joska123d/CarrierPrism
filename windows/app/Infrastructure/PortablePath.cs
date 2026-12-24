using System.IO;
using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace CarrierSelector;

internal static class PortablePath
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern uint GetShortPathNameW(string full,StringBuilder target,uint length);

    // Keep the same existing directory. Never create an alias, edit Windows
    // policy, follow a junction, or silently redirect to a shared TEMP folder.
    internal static string ShortDirectory(string original)
    {
        if(!Path.IsPathFullyQualified(original)||
           original.Length<3||!char.IsAsciiLetter(original[0])||original[1]!=':'||
           original[2]!='\\'||original[3..].Contains(':'))throw new PathTooLongException();
        string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(original));
        AdapterFiles.RequireLocal(full,true);
        if(!Directory.Exists(full))throw new DirectoryNotFoundException();
        var result=new StringBuilder(260);
        uint written=GetShortPathNameW(full,result,(uint)result.Capacity);
        if(written==0||written>=result.Capacity)throw new PathTooLongException();
        string shortPath=result.ToString();
        if(!Path.IsPathFullyQualified(shortPath)||
           !string.Equals(Path.GetFullPath(shortPath),full,StringComparison.Ordinal))
            throw new PathTooLongException();
        AdapterFiles.RequireLocal(shortPath,true);
        return shortPath;
    }

    internal sealed class TemporaryPathError():IOException();

    internal static void PrepareTemporary()
    {
        // CreateProcess inspects the calling process too. Changing only
        // ProcessStartInfo.Environment is too late on a long TMP path.
        var temp=Environment.GetEnvironmentVariable("TMP");
        string key=string.IsNullOrEmpty(temp)?"TEMP":"TMP";
        if(key=="TEMP")temp=Environment.GetEnvironmentVariable(key);
        if(temp is not {Length:>=259})return;
        try
        {
            string alias=ShortDirectory(temp);
            if(alias.Length>=259)throw new PathTooLongException();
            Environment.SetEnvironmentVariable(key,alias,EnvironmentVariableTarget.Process);
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or
                                   UnauthorizedAccessException or NotSupportedException)
        {
            throw new TemporaryPathError();
        }
    }

    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern uint WaitForSingleObject(SafeProcessHandle process,uint milliseconds);

    internal static int? OpenSameFile(string[] args)
    {
        string? path=Environment.ProcessPath;
        if(path is not {Length:>=260})return null;
        bool probe=args is ["--self-test"];
        if(!probe&&!Startup.LaunchOptions(args,out _,out _))return null;
        const string guard="_CARRIERPRISM_SHORT_LAUNCH";
        if(Environment.GetEnvironmentVariable(guard)=="1")throw new PathTooLongException();

        // An explicit Windows launch can reach Main, while COM waits and
        // Process.Start still fail on the original long command-line token.
        // Reopen only this same file, and only through an existing directory
        // spelling. Keep both handles locked until CreateProcess has returned.
        string normal=path.StartsWith(@"\\?\",StringComparison.Ordinal)?path[4..]:path;
        string folder=ShortDirectory(Path.GetDirectoryName(normal)!);
        string alias=Path.Combine(folder,Path.GetFileName(normal));
        if(alias.Length>=260||!string.Equals(Path.GetFullPath(alias),Path.GetFullPath(normal),StringComparison.Ordinal))
            throw new PathTooLongException();
        AdapterFiles.RequireLocal(normal,false);
        AdapterFiles.RequireLocal(alias,false);
        using var owner=File.OpenRead(path);
        using var second=File.OpenRead(alias);
        if(!AdapterFiles.SameExecutable(owner,second))throw new AdapterFiles.RedirectedPath();
        var options=new ProcessStartInfo(alias){
            UseShellExecute=false,WorkingDirectory=folder,CreateNoWindow=probe,
            RedirectStandardOutput=probe,RedirectStandardError=probe,
            WindowStyle=probe?ProcessWindowStyle.Hidden:ProcessWindowStyle.Normal};
        foreach(string value in args)options.ArgumentList.Add(value);
        options.Environment[guard]="1";
        using var child=Process.Start(options)??throw new IOException();
        if(!probe)return 0;
        // The self-test emits one small JSON object or one public failure
        // code. Do not enter a COM message loop in the long-path parent.
        if(WaitForSingleObject(child.SafeHandle,110000)!=0)
            throw new IOException();
        Console.Out.Write(child.StandardOutput.ReadToEnd());
        Console.Error.Write(child.StandardError.ReadToEnd());
        return child.ExitCode;
    }
}
