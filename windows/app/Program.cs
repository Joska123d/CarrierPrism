using System.Windows;
using System.IO;
using System.Globalization;
using System.Text.Json;
using System.Windows.Threading;

namespace CarrierSelector;

internal static class Program
{
    static async Task<int> Test()
    {
        await using var core=new AdapterClient(true);
        var status=await core.Call<Diagnostics>("health");
        var data=await core.Call<Initialization>("hello");
        Console.WriteLine(JsonSerializer.Serialize(status,JsonFormat.Options));
        return status.FilesOnly&&!status.OldUi&&status.Models>0&&status.Models==data.Models.Length?0:3;
    }
    [STAThread] public static int Main(string[] args)
    {
        if(args is ["--adapter-files"] or ["--adapter"])
        {
            try {return PythonHost.Start(args[0]=="--adapter-files");}
            catch(Exception ex)
            {
#if QA
                Console.Error.WriteLine(ex.ToString());
#endif
                var cause=Startup.ComponentCode(ex);
                Console.Error.WriteLine("ADAPTER:"+cause);
                return 2;
            }
        }
        try
        {
            PortablePath.PrepareTemporary();
            if(PortablePath.OpenSameFile(args) is int status)return status;
            if(args is ["--self-test"])return Test().GetAwaiter().GetResult();
#if QA
            if(args is ["--lab",var path])return Lab.Run(path);
            if(args is ["--lab-pipe"])return AdapterLife.Respond();
#endif
            if(!Startup.LaunchOptions(args,out bool filesOnly,out bool software))return 64;
            return Startup.Open(filesOnly,software,args.Contains("--offline"));
        }
        catch(Exception ex)
        {
#if QA
            Console.Error.WriteLine(ex.ToString());return 2;
#else
            // The offline and software-rendered windows are also GUI
            // launches. A WinExe user normally cannot see stderr.
            if(!Startup.LaunchOptions(args,out _,out bool software))
            {
                if(args is ["--self-test"]&&ex is PortablePath.TemporaryPathError)
                    Console.Error.WriteLine("CarrierPrism/temp-path");
                else if(args is ["--self-test"]&&ex is PathTooLongException or AdapterFiles.RedirectedPath)
                    Console.Error.WriteLine("CarrierPrism/"+Startup.ComponentCode(ex));
                else if(args is ["--self-test"]&&ex is AdapterException failure)
                    Console.Error.WriteLine("CarrierPrism/"+AdapterClient.TestCode(failure.Code));
                else Console.Error.WriteLine(ex.GetType().Name);
            }
            else Startup.ShowError(ex,software);
            return 2;
#endif
        }
    }
    internal static Application StartApp(Preferences? initial=null)
    {
        CultureInfo.DefaultThreadCurrentCulture=CultureInfo.GetCultureInfo("ru-RU");
        CultureInfo.DefaultThreadCurrentUICulture=CultureInfo.GetCultureInfo("ru-RU");
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        Palette.Apply(initial??new Preferences());
        foreach(var name in new[]{"Styles","Rows"})
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("pack://application:,,,/Views/"+name+".xaml",UriKind.Absolute)});
        return app;
    }
}
