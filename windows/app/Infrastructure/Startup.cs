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
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void ShowError(string reason)=>MessageBox.Show(
        "Не удалось открыть CarrierSelector. Проверьте комплектность папки приложения. Код "+reason,
        "CarrierSelector",MessageBoxButton.OK,MessageBoxImage.Error);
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
    internal static RenderMode DrawingMode(Preferences p)=>p.Conserve?RenderMode.SoftwareOnly:RenderMode.Default;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Open(bool filesOnly)
    {
        var p=InitialAppearance();
        RenderOptions.ProcessRenderMode=DrawingMode(p);
        var adapter=new AdapterClient(filesOnly);
        try
        {
            // Initialize the read-only local catalog and the visuals concurrently.
            // USB probing starts only once the window is open.
            var welcome=adapter.Call<Initialization>("hello",new{includeVersions=true});
            var app=Program.StartApp(p);
            var main=new ShellWindow(adapter,filesOnly,welcome);
            app.DispatcherUnhandledException+=(_,e)=>{
                e.Handled=true;
                main.HandleFailure(e.Exception);
            };
            return app.Run(main);
        }
        finally{adapter.DisposeAsync().AsTask().GetAwaiter().GetResult();}
    }
}
