using System;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PrismCheck;

// Only linked with -Lab. Uses isolated EXE copies and scratch directories.
// No launcher branch that opens a device window is ever executed here.
internal static class Smoke
{
    static string log;
    static void Check(bool success,string label)
    {
        if(!success)throw new Exception(label);
        File.AppendAllText(log,"OK "+label+Environment.NewLine,new UTF8Encoding(false));
    }
    static void Frame(StartupWindow window,string file,int width,int height,double scale)
    {
        window.Width=width;window.Height=height;
        var body=(FrameworkElement)window.Content;
        body.Measure(new Size(width,height));
        body.Arrange(new Rect(0,0,width,height));body.UpdateLayout();
        var img=new RenderTargetBitmap((int)Math.Round(width*scale),(int)Math.Round(height*scale),
            96*scale,96*scale,PixelFormats.Pbgra32);
        img.Render(body);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
        using(var target=File.Create(file))encoder.Save(target);
        var scroll=(ScrollViewer)body;
        Check(scroll.ScrollableWidth==0&&scroll.ExtentWidth<=scroll.ViewportWidth+1&&
            new FileInfo(file).Length>6000,"layout "+Path.GetFileName(file));
    }
    internal static int Run(string root)
    {
        log=Path.Combine(root,"lab.log");
        try
        {
            if(!Path.IsPathRooted(root)||File.Exists(log))return 98;
            Environment.CurrentDirectory=root;
            Probe.TestRoot=Path.Combine(root,"local");Directory.CreateDirectory(Probe.TestRoot);
            string fake=Path.Combine(root,"личное Иванов +79170000000");
            Directory.CreateDirectory(fake);
            var app=Path.Combine(fake,"CarrierPrism.exe");
            Check(Probe.Run(Path.Combine(fake,"CarrierSelector.exe")).Status==State.WrongFile,"original name never launched");
            Check(Probe.Run(app).Status==State.WrongFile&&Probe.Run("").Status==State.WrongFile,"missing file and empty selection");
            Check(!Probe.Physical(null)&&!Probe.Physical(@"\\example.invalid\test")&&!Probe.Physical("C:temp")&&!Probe.Physical(@"..\temp"),
                "nonlocal and relative rejected early");
            File.WriteAllText(app,"not an executable");
            Check(Probe.Run(app).Status==State.Unknown&&Probe.Run(app,false).Status==State.Unknown,
                "unrecognized file rejected for test and launch");
            Check(!File.Exists(Path.Combine(fake,"Data","gui-settings.json"))&&!Directory.Exists(Path.Combine(fake,"Data")),
                "failed verification made no Data");
            File.SetLastWriteTimeUtc(app,DateTime.UtcNow);
            using(var locked=new FileStream(app,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                Check(Probe.Run(app).Status==State.NoAccess,"locked local file is handled");
            Check(!File.Exists(Path.Combine(Probe.TestRoot,"CarrierPrism","StartCheck","net")),"no runtime before identity confirmed");
            var simple=Probe.Scratch(Probe.TestRoot);
            Check(simple!=null&&simple==Probe.Scratch(Probe.TestRoot)&&Probe.Physical(simple),"short private folder reusable");
            string deep=Path.Combine(root,new string('d',Math.Max(1,159-root.Length)));
            Directory.CreateDirectory(deep);
            Check(Probe.Scratch(deep)==null&&!Directory.Exists(Path.Combine(deep,"CarrierPrism")),"long base rejected early");
            var standard=Probe.Options(app,simple,false,false);
            var noUsb=Probe.Options(app,simple,false,true);
            var opt=Probe.Options(app,simple,true,false);
            Check(!opt.UseShellExecute&&opt.FileName==app&&opt.WorkingDirectory==fake&&opt.Arguments=="--self-test"&&
                opt.EnvironmentVariables["CARRIER_CDN_OFFLINE"]=="1"&&opt.EnvironmentVariables["USBMUXD_SOCKET_ADDRESS"]=="127.0.0.1:0",
                "files-only test command in real application directory");
            Check(standard.Arguments==""&&noUsb.Arguments=="--no-device-window"&&!standard.UseShellExecute&&
                !noUsb.UseShellExecute&&!standard.CreateNoWindow,"launch options are distinct");
            Check(Probe.SupportsSoftware("8.8.0")&&!Probe.SupportsSoftware("8.7.0")&&Probe.SupportsSoftware("8.9.0")&&
                !Probe.SupportsSoftware("8.8b")&&!Probe.SupportsSoftware(null),"software switch only on supported releases");
            Check(Probe.Options(app,simple,false,false,true).Arguments=="--software"&&
                Probe.Options(app,simple,false,true,true).Arguments=="--no-device-window --software"&&
                Probe.Options(app,simple,true,false,true).Arguments=="--self-test","software option never alters the self-test");
            Check(opt.EnvironmentVariables["TEMP"]==simple&&opt.EnvironmentVariables["TMP"]==simple&&
                opt.EnvironmentVariables["DOTNET_BUNDLE_EXTRACT_BASE_DIR"]==Path.Combine(simple,"net"),"all three temporary paths are process local");
            Check(opt.RedirectStandardError&&!standard.RedirectStandardError&&!noUsb.RedirectStandardError,
                "only self-test reads the fixed diagnostic line");
            Failure Parse(string code)=>Probe.ReadError(new StringReader(code)).GetAwaiter().GetResult();
            var allowed=new Dictionary<string,Failure>{{"integrity",Failure.Integrity},{"access",Failure.Access},
                {"redirect",Failure.Redirect},{"path",Failure.Path},{"runtime-clr",Failure.Clr}};
            foreach(var pair in allowed)
            {
                var response=Parse("CarrierPrism/"+pair.Key+Environment.NewLine);
                var publicInfo=new Finding(State.Failed,"8.8.0",2,response);
                Check(response==pair.Value&&!publicInfo.Report.Contains("CarrierPrism/")&&
                    publicInfo.Description!=new Finding(State.Failed,"8.8.0",2).Description,
                    "specific action "+pair.Key);
            }
            Check(Parse(fake)==Failure.None&&Parse("CarrierPrism/redirect "+fake)==Failure.None&&
                    Parse("CarrierPrism/path"+Environment.NewLine+"secret")==Failure.None&&
                    Parse("CarrierPrism/unknown")==Failure.None&&Parse(new string('f',1000000))==Failure.None,
                    "untrusted diagnostic private or large discarded");
            var denied=new Finding(State.Failed,"8.8.0",2,Failure.Start);
            Check(denied.Report.Contains("Код Windows")&&!denied.Description.Contains("встроенного"),
                    "Win32 code is distinct from self-test code");
            var fatal=new Finding(State.Failed,"8.6.5",-2146233082);
            Check(fatal.Code=="0x80131506"&&fatal.Report.Contains("0x80131506")&&!fatal.Report.Contains("папк"),"negative CLR exit preserves hex code without guessing");
            foreach(State key in Enum.GetValues(typeof(State)))
            {
                string report=new Finding(key,"8.8.0",key==State.Ready?0:2).Report;
                Check(!report.Contains(fake)&&!report.Contains("Иванов")&&!report.Contains("+7917")&&!report.Contains(Environment.MachineName+"\\")
                    &&!report.Contains(":\\")&&!report.Contains("USERPROFILE")&&!report.Contains(root),"private report "+key);
            }
            Check(new Finding(State.Failed,"8.7.0",2).Description!=new Finding(State.Failed,"8.7.0",3).Description&&
                new Finding(State.Waiting).Description.Contains("90 секунд"),"worker, inventory and timeout distinct");
            var junction=Path.Combine(root,"redirect");
            if(Directory.Exists(junction))
                Check(!Probe.Physical(junction)&&Probe.Scratch(junction)==null,"redirected local folder rejected");
            foreach(var pair in new[]{("day",false),("night",true)})
            {
                var demo=new StartupWindow(pair.Item2);
                demo.SetFile(app);
                Frame(demo,Path.Combine(root,pair.Item1+"-new.png"),615,580,1);
                demo.Display(fatal);
                Frame(demo,Path.Combine(root,pair.Item1+"-failure.png"),425,564,1.25);
                demo.Display(new Finding(State.Ready,Pinned.Version,0));
                Frame(demo,Path.Combine(root,pair.Item1+"-ready.png"),615,602,1.25);
                demo.Display(new Finding(State.Ready,"8.7.0",0));
                Frame(demo,Path.Combine(root,pair.Item1+"-previous.png"),415,560,1);
                demo.Close();
            }
            string input=Path.Combine(root,"inputs");
            if(Directory.Exists(input))
            {
                string oldTemp=Environment.GetEnvironmentVariable("TEMP");
                string oldTmp=Environment.GetEnvironmentVariable("TMP");
                string oldNet=Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
                foreach(var folder in Directory.EnumerateDirectories(input).OrderBy(f=>f,StringComparer.Ordinal))
                {
                    var path=Path.Combine(folder,"CarrierPrism.exe");
                    var label=Path.GetFileName(folder);
                    if(!File.Exists(path))continue;
                    Check(Probe.Run(path,false).Status==State.Replaced&&
                        Probe.Run(path,false,expectedVersion:"0.0.0").Status==State.Replaced,
                        "launch requires the exact tested version "+label);
                    var actual=Probe.Run(path);
                    Check(actual.Good&&actual.Version==label&&actual.Exit==0&&actual.Code=="0x00000000",
                        "known "+label+" exited "+actual.Code+" "+actual.Status);
                    Check(!actual.Report.Contains(folder)&&!actual.Report.Contains(fake)&&!actual.Report.Contains(app),
                        "actual output never includes application path "+label);
                    Check(!Directory.Exists(Path.Combine(folder,"Data","cdn"))||
                        !Directory.GetDirectories(Path.Combine(folder,"Data","cdn"),"*.bundle.entry",SearchOption.AllDirectories).Any(),
                        "no download "+label);
                }
                var damaged=Path.Combine(input,Pinned.Version,"Data","Profiles","catalog.json");
                // Only change our own newly created copy, never an installed
                // user folder or a profile outside the isolated QA directory.
                if(File.Exists(damaged)&&Probe.Physical(Path.GetDirectoryName(damaged))&&
                    (File.GetAttributes(damaged)&FileAttributes.ReparsePoint)==0)
                {
                    var extra=Path.Combine(root,"synthetic-damaged");
                    Directory.CreateDirectory(extra);
                    var executable=Path.Combine(extra,"CarrierPrism.exe");
                    File.Copy(Path.Combine(input,Pinned.Version,"CarrierPrism.exe"),executable,false);
                    var copy=Path.Combine(extra,"Data","Profiles");
                    Directory.CreateDirectory(copy);
                    string catalog=Path.Combine(copy,"catalog.json");
                    using(var broken=new FileStream(catalog,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        broken.WriteByte(32);
                    var rejection=Probe.Run(executable);
                    Check(!rejection.Good&&rejection.Exit==2&&rejection.Reason==Failure.Integrity&&
                        rejection.Report.Contains("папки Data")&&!rejection.Report.Contains(root),
                        "corrupt bundled file has the correct public result");
                    Check(new FileInfo(catalog).Length==1,"the app never replaced the disputed copy");
                }
                Check(oldTemp==Environment.GetEnvironmentVariable("TEMP")&&oldTmp==Environment.GetEnvironmentVariable("TMP")&&
                    oldNet==Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR"),"parent environment unmodified");
            }
            File.AppendAllText(log,"PASS startup"+Environment.NewLine);
            return 0;
        }
        catch(Exception ex)
        {
            File.AppendAllText(log,"QA failure "+ex+Environment.NewLine);return 11;
        }
    }
}
