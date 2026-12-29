using System.Windows;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Interop;

namespace CarrierSelector;

// Read just appearance before rendering the first frame. The adapter owns migration,
// validation and atomic writes, including unknown keys saved by earlier versions.
internal static class Startup
{
    // Whitelist only Windows I/O failures. Never send an exception message,
    // local path or arbitrary HRESULT across the support-report boundary.
    internal static string ComponentCode(Exception reason)=>reason switch
    {
        UnauthorizedAccessException or IOException {HResult: unchecked((int)0x80070005)}=>"access",
        AdapterFiles.RedirectedPath=>"redirect",
        PortablePath.TemporaryPathError=>"temp-path",
        PathTooLongException=>"path",
        InvalidDataException or FileNotFoundException or DllNotFoundException or BadImageFormatException=>"integrity",
        IOException {HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027)}=>"space",
        IOException {HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021)}=>"file-busy",
        _=>"runtime"
    };
    internal const string SpaceHelp="Недостаточно места. Освободите место на диске с программой и на диске временных файлов Windows. Папку Data сохраните.";
    internal const string LockedHelp="Файл программы занят. Закройте другие копии CarrierPrism и дождитесь завершения копирования файлов.";
    internal const string TemporaryHelp="Не удалось использовать временную папку Windows. Если меняли имя приложения, верните CarrierPrism.exe. Проверьте TMP и TEMP. Если задана папка распаковки .NET (DOTNET_BUNDLE_EXTRACT_BASE_DIR), проверьте и её. Нужен короткий локальный путь без точки с запятой. Папку Data сохраните.";
    internal const string AccessHelp="Нет доступа к файлам. Проверьте права на запись в папке программы и временной папке Windows. Сохраните Data перед переносом.";
    internal const string RedirectHelp="В пути есть ссылка или у файла несколько имён. Проверьте папку программы и временную папку Windows. Распакуйте ZIP в обычную локальную папку без ссылок. Сохраните прежнюю Data отдельно.";
    internal static bool LaunchOptions(string[] args,out bool filesOnly,out bool software)
    {
        filesOnly=args.Contains("--no-device-window")||args.Contains("--offline");
        software=args.Contains("--software");
        return args.Length==args.Distinct(StringComparer.Ordinal).Count()&&
            args.All(s=>s is "--no-device-window" or "--software" or "--offline");
    }
    // Error reporting must also work if app resources or the translator failed to load.
    static bool launchEnglish;
    internal static string StartupMessage(Exception error,bool software,bool english=false)
    {
        var reason=error.GetBaseException();
        string Choose(string ru,string en)=>english?en:ru;
        string hint=reason switch
        {
            PortablePath.TemporaryPathError=>Choose(TemporaryHelp,
                "The Windows temporary folder is unavailable. If you renamed the app, restore the name CarrierPrism.exe. Check TMP and TEMP. If you set DOTNET_BUNDLE_EXTRACT_BASE_DIR, check that folder too. Use a short local path without semicolons. Keep the Data folder."),
            IOException io when ComponentCode(io)=="space"=>Choose(SpaceHelp,
                "Free up space on the drives containing the app and the Windows temporary folder. Keep the Data folder."),
            IOException io when ComponentCode(io)=="file-busy"=>Choose(LockedHelp,
                "An app file is in use. Close other copies of CarrierPrism and wait for any files to finish copying."),
            AdapterFiles.RedirectedPath=>Choose(RedirectHelp,
                "The path contains a link or the file has multiple names. Check the app and Windows temporary folders. Extract the ZIP to a local folder without links. Keep your original Data folder separately."),
            UnauthorizedAccessException or IOException {HResult: unchecked((int)0x80070005)}=>Choose(AccessHelp,
                "Access denied. Check that you can write to the app and Windows temporary folders. Back up Data before moving the app."),
            PathTooLongException=>Choose("Закройте приложение. Перенесите всю папку вместе с Data в каталог с коротким путём.",
                "Close the app. Move the entire folder, including Data, to a location with a shorter path."),
            FileNotFoundException or FileLoadException or BadImageFormatException or DllNotFoundException or InvalidDataException
                =>Choose("Распакуйте исходный ZIP в новую папку. Сохраните прежнюю папку Data.",
                    "Extract the original ZIP to a new folder. Keep your existing Data folder."),
            IOException=>Choose("Проверьте свободное место и доступ к файлам. Закройте другие копии программы.",
                "Check available disk space and file permissions. Close any other copies of the app."),
            _=>software?Choose("Перезапустите Windows и проверьте, открывается ли свежая копия программы в новой папке.",
                        "Restart Windows and try opening a fresh copy of the app in a new folder."):
                        Choose("Для проверки запустите CarrierPrism.exe --software. Графическое ускорение отключится только для этого запуска.",
                        "Try running CarrierPrism.exe --software. This disables graphics acceleration for this session only.")
        };
        // Reason.Message, paths, command line and stack traces can contain personal details.
        return Choose("Не удалось открыть","Could not open")+$" CarrierPrism {SupportReport.AppVersion}.\n\n{hint}\n\n"+
            Choose("Код для обращения в поддержку","Support code")+$" · 0x{reason.HResult:X8}";
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ShowError(Exception error,bool software)=>MessageBox.Show(
        StartupMessage(error,software,launchEnglish),"CarrierPrism",MessageBoxButton.OK,MessageBoxImage.Error);
    // Validate text and numbers even in extensions we don't interpret.
    // The full settings reader rejects invalid Unicode and non-finite numbers.
    static bool Readable(JsonElement node)
    {
        switch(node.ValueKind)
        {
            case JsonValueKind.String: _=node.GetString();break;
            case JsonValueKind.Number:
                if(node.TryGetDouble(out var n)&&double.IsFinite(n))return true;
                // The isolated CPython reader also accepts exact JSON integers
                // beyond the floating point range, up to 4300 decimal digits.
                // Leave overflowing decimal fractions and exponents invalid.
                var digits=node.GetRawText().AsSpan();
                if(digits[0]=='-')digits=digits[1..];
                return digits.Length<=4300&&!digits.ContainsAnyExceptInRange('0','9');
            case JsonValueKind.Object:
                foreach(var field in node.EnumerateObject())
                {
                    _=field.Name;
                    if(!Readable(field.Value))return false;
                }
                break;
            case JsonValueKind.Array:
                foreach(var child in node.EnumerateArray())if(!Readable(child))return false;
                break;
        }
        return true;
    }

    internal static Preferences InitialAppearance()
    {
        var p=new Preferences();
        try
        {
            string path=Path.Combine(AdapterFiles.LocalRoot,"gui-settings.json");
            AdapterFiles.RequireLocal(path,false);
            if(!File.Exists(path))return p;
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            AdapterFiles.RequirePrivate(file);
            if(file.Length>2_097_152)return p;
            // One root + 127 nested containers, matching storage_safety.json_document.
            using var doc=JsonDocument.Parse(file,new JsonDocumentOptions{MaxDepth=128,AllowDuplicateProperties=false});
            var top=doc.RootElement;
            if(top.ValueKind!=JsonValueKind.Object||!Readable(top))return p;
            JsonElement Get(string key)=>top.TryGetProperty(key,out var value)?value:default;
            var schema=Get("settings_schema");
            if(schema.ValueKind!=JsonValueKind.Undefined&&
               (schema.ValueKind!=JsonValueKind.Number||!schema.TryGetInt32(out int n)||n is <0 or >2))return p;
            if(Get("theme") is { ValueKind:JsonValueKind.String } theme&&theme.GetString() is "light" or "dark")
                p.Theme=theme.GetString()!;
            p.Animations=Get("motion_enabled").ValueKind!=JsonValueKind.False;
            p.Compact=Get("compact_rows").ValueKind==JsonValueKind.True;
            p.Conserve=Get("memory_saver").ValueKind==JsonValueKind.True;
            p.ForceOffline=Get("force_offline").ValueKind is not (JsonValueKind.False or JsonValueKind.Undefined);
            p.AutoProgramCheck=Get("program_auto").ValueKind is JsonValueKind.True or JsonValueKind.Undefined;
            p.NotifyProgramUpdate=Get("program_notify").ValueKind is JsonValueKind.True or JsonValueKind.Undefined;
            p.Language=Get("language") is { ValueKind:JsonValueKind.String } lang&&lang.GetString()=="en"?"en":"ru";
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) {}
        return p;
    }
    internal static RenderMode DrawingMode(Preferences p,bool software=false)=>software||p.Conserve?RenderMode.SoftwareOnly:RenderMode.Default;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Open(bool filesOnly,bool software=false,bool offline=false)
    {
        var p=InitialAppearance();
        launchEnglish=p.Language=="en";
        RenderOptions.ProcessRenderMode=DrawingMode(p,software);
        filesOnly|=offline;
        var network=new NetworkMode();
        if(!offline)network.Initialize(p.ForceOffline);
        var adapter=new AdapterClient(filesOnly,offline,network);
        try
        {
            // Initialize the read-only local catalog and the visuals concurrently.
            // USB probing starts only once the window is open.
            var welcome=adapter.Call<Initialization>("hello",new{includeVersions=true,onlyStored=offline});
            var app=Program.StartApp(p);
            var main=new ShellWindow(adapter,filesOnly,welcome,software);
            app.DispatcherUnhandledException+=(_,e)=>{
                e.Handled=true;
                main.HandleFailure(e.Exception);
            };
            return app.Run(main);
        }
        finally{adapter.DisposeAsync().AsTask().GetAwaiter().GetResult();}
    }
}
