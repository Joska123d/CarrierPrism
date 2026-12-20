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
    internal static bool LaunchOptions(string[] args,out bool filesOnly,out bool software)
    {
        filesOnly=args.Contains("--no-device-window");
        software=args.Contains("--software");
        return args.Length==(filesOnly?1:0)+(software?1:0);
    }
    internal static string StartupMessage(Exception error,bool software)
    {
        var reason=error.GetBaseException();
        string hint=reason switch
        {
            UnauthorizedAccessException=>"Проверьте доступ на запись к папке приложения и временной папке Windows.",
            PathTooLongException=>"Закройте приложение. Перенесите всю папку вместе с Data в каталог с коротким путём.",
            FileNotFoundException or FileLoadException or BadImageFormatException or DllNotFoundException or InvalidDataException
                =>"Распакуйте исходный ZIP в новую папку. Сохраните прежнюю папку Data.",
            IOException=>"Проверьте свободное место и доступ к файлам. Закройте другие копии программы.",
            _=>software?"Перезапустите Windows и проверьте, открывается ли свежая копия программы в новой папке.":
                        "Для проверки запустите CarrierPrism.exe --software. Графическое ускорение отключится только для этого запуска."
        };
        // Reason.Message, paths, command line and stack traces can contain personal details.
        return $"Не удалось открыть CarrierPrism {SupportReport.AppVersion}.\n\n{hint}\n\nКод для обращения в поддержку · 0x{reason.HResult:X8}";
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ShowError(Exception error,bool software)=>MessageBox.Show(
        StartupMessage(error,software),"CarrierPrism",MessageBoxButton.OK,MessageBoxImage.Error);
    internal static Preferences InitialAppearance()
    {
        var p=new Preferences();
        try
        {
            string path=Path.Combine(AdapterFiles.LocalRoot,"gui-settings.json");
            AdapterFiles.RequireLocal(path,false);
            if(!File.Exists(path))return p;
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(file.Length>2_097_152)return p;
            using var doc=JsonDocument.Parse(file,new JsonDocumentOptions{MaxDepth=35});
            var top=doc.RootElement;
            if(top.ValueKind!=JsonValueKind.Object)return p;
            JsonElement Get(string key)=>top.TryGetProperty(key,out var value)?value:default;
            var schema=Get("settings_schema");
            if(schema.ValueKind==JsonValueKind.Number&&schema.TryGetInt32(out int n)&&n==2&&
                Get("theme") is { ValueKind:JsonValueKind.String } theme&&theme.GetString() is "light" or "dark")
                p.Theme=theme.GetString()!;
            p.Animations=Get("motion_enabled").ValueKind!=JsonValueKind.False;
            p.Compact=Get("compact_rows").ValueKind==JsonValueKind.True;
            p.Conserve=Get("memory_saver").ValueKind==JsonValueKind.True;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) {}
        return p;
    }
    internal static RenderMode DrawingMode(Preferences p,bool software=false)=>software||p.Conserve?RenderMode.SoftwareOnly:RenderMode.Default;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Open(bool filesOnly,bool software=false)
    {
        var p=InitialAppearance();
        RenderOptions.ProcessRenderMode=DrawingMode(p,software);
        var adapter=new AdapterClient(filesOnly);
        try
        {
            // Initialize the read-only local catalog and the visuals concurrently.
            // USB probing starts only once the window is open.
            var welcome=adapter.Call<Initialization>("hello",new{includeVersions=true});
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
