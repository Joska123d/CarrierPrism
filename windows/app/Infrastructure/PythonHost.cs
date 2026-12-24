using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.IO;
using System.Text;
using System.Reflection;

namespace CarrierSelector;

// The worker is this same WinExe with private redirected pipes. No command, user code,
// package path or module name is interpolated into the interpreter bootstrap.
internal static class PythonHost
{
    const string Lib = "python315.dll";
    private const UnmanagedType Utf8 = UnmanagedType.LPUTF8Str;
    [DllImport(Lib)] static extern IntPtr PyInitConfig_Create();
    [DllImport(Lib)] static extern void PyInitConfig_Free(IntPtr config);
    [DllImport(Lib)] static extern int PyInitConfig_GetError(IntPtr config, out IntPtr message);
    [DllImport(Lib)] static extern int PyInitConfig_SetInt(IntPtr config, [MarshalAs(Utf8)] string name, long value);
    [DllImport(Lib)] static extern int PyInitConfig_SetStr(IntPtr config, [MarshalAs(Utf8)] string name, [MarshalAs(Utf8)] string value);
    [DllImport(Lib)] static extern int PyInitConfig_SetStrList(IntPtr config, [MarshalAs(Utf8)] string name, nuint count, IntPtr[] values);
    [DllImport(Lib)] static extern int Py_InitializeFromInitConfig(IntPtr config);
    [DllImport(Lib)] static extern int PyRun_SimpleString([MarshalAs(Utf8)] string text);
    [DllImport(Lib)] static extern int Py_FinalizeEx();
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern nint AddDllDirectory(string path);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetDefaultDllDirectories(uint paths);

    static void Check(IntPtr config, int result)
    {
        if (result >= 0) return;
        _ = PyInitConfig_GetError(config,out var reason);
        throw new InvalidOperationException(Marshal.PtrToStringUTF8(reason) ?? "CPython initialization failed");
    }

    static void ListOption(IntPtr c,string option,params string[] items)
    {
        var strings = Array.ConvertAll(items, Marshal.StringToCoTaskMemUTF8);
        try { Check(c, PyInitConfig_SetStrList(c,option,(nuint)strings.Length, strings)); }
        finally { foreach (var value in strings) Marshal.FreeCoTaskMem(value); }
    }

    internal static FileStream OpenVerified(string file, string sha256)
    {
        // Each stream remains open as a read lock. HashData already uses a pooled
        // buffer. Retaining a second 64-KiB buffer per file cost around 55 MiB
        // per worker with the 879-file release.
        var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        try
        {
            AdapterFiles.RequirePrivate(stream);
            if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Проверка компонентов не пройдена.");
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    public static int Start(bool filesOnly)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 94;
        string host = Environment.ProcessPath!;
        using var inputs = AdapterFiles.Prepare();
        string directory = inputs.NativeRoot;
        string archive = Path.Combine(directory,"Adapter.zip");
        string python = Path.Combine(directory,Lib);
        string library = Path.Combine(directory, "base_library.zip");
        if (!SetDefaultDllDirectories(0x00000800 | 0x00000400) || AddDllDirectory(directory)==0)
            throw new InvalidOperationException("Недоступны компоненты Windows.");
        var handle = NativeLibrary.Load(python);
        NativeLibrary.SetDllImportResolver(typeof(PythonHost).Assembly,
          (name,assembly,path) => name==Lib ? handle : IntPtr.Zero);
        var c=PyInitConfig_Create();
        if (c==0) throw new InvalidOperationException("CPython");
        try
        {
            foreach (string flag in new[]{"write_bytecode","install_signal_handlers","user_site_directory","site_import","parse_argv","use_environment","buffered_stdio"})
                Check(c,PyInitConfig_SetInt(c,flag,0));
            Check(c,PyInitConfig_SetInt(c,"isolated",1));
            Check(c,PyInitConfig_SetInt(c,"safe_path",1));
            Check(c,PyInitConfig_SetStr(c,"stdio_encoding","utf-8"));
            Check(c,PyInitConfig_SetStr(c,"stdio_errors","replace"));
            foreach(var name in new[]{"program_name","executable","base_executable"})
                Check(c,PyInitConfig_SetStr(c,name,host));
            foreach(var name in new[]{"home","prefix","exec_prefix","base_prefix","base_exec_prefix"})
                Check(c,PyInitConfig_SetStr(c,name,directory));
            ListOption(c,"argv",host,filesOnly ? "files" : "device",AdapterFiles.LocalRoot);
            ListOption(c,"module_search_paths",library,archive,directory);
            Check(c,Py_InitializeFromInitConfig(c));
        }
        finally { PyInitConfig_Free(c); }
        var result=PyRun_SimpleString("import adapter_start\nadapter_start.run()\n");
        var finish=Py_FinalizeEx();
        return result==0 && finish==0 ? 0 : 95;
    }
}
