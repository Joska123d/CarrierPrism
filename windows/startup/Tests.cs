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
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern bool CreateHardLinkW(string added,string existing,IntPtr opt);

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
        bool result=file.EndsWith("-cpu.png")||file.EndsWith("-narrow.png");
        if(result)
        {
            window.RevealResult();
            body.UpdateLayout();
            var host=(ScrollViewer)body;
            var content=(StackPanel)host.Content;
            var output=content.Children.OfType<Border>().Last();
            var area=(StackPanel)output.Child;
            var text=area.Children.OfType<TextBlock>().Take(2).ToArray();
            var bottom=text.Last().TranslatePoint(new Point(0,text.Last().ActualHeight),host).Y;
            Check(text[0].TranslatePoint(new Point(),host).Y>=0&&bottom<=host.ViewportHeight+1,
                "result text and heading visible "+Path.GetFileName(file));
            Check(area.Children.OfType<CheckBox>().All(c=>c.Content is TextBlock t&&
                t.TextWrapping==TextWrapping.Wrap&&System.Windows.Automation.AutomationProperties.GetName(c)==t.Text),
                "checkboxes wrap and expose accessible labels");
        }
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
            string link=Path.Combine(root,"second-name.exe");
            Check(CreateHardLinkW(link,app,IntPtr.Zero),"isolated sample second name created on NTFS");
            try
            {
                Check(Probe.Run(app).Status==State.Redirected&&Probe.Run(app,false).Status==State.Redirected&&
                    File.ReadAllText(link)=="not an executable","second names rejected before trust lookup");
            }
            finally { File.Delete(link); }
            Check(Probe.Run(app).Status==State.Unknown,"single-name sample can be inspected again");
            Check(!File.Exists(Path.Combine(fake,"Data","gui-settings.json"))&&!Directory.Exists(Path.Combine(fake,"Data")),
                "failed verification made no Data");
            File.SetLastWriteTimeUtc(app,DateTime.UtcNow);
            using(var locked=new FileStream(app,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                var refused=Probe.Run(app);
                Check(!refused.Good&&refused.VerifiedHash==null&&refused.Description.Contains("занят")&&
                    !refused.Report.Contains(fake)&&!refused.Report.Contains("прав")&&
                    refused.Status!=State.NoAccess,"sharing violation has specific action");
                Check(Probe.Run(app,false).Status==refused.Status,"blocked file stays blocked for interactive launch");
            }
            Check(Probe.Run(app).Status==State.Unknown&&File.ReadAllText(app)=="not an executable",
                "read succeeds again after writer releases the file");
            Check(!Directory.Exists(Path.Combine(Probe.TestRoot,"CarrierPrism","StartCheck","net")),"no runtime before identity confirmed");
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
            Check(Probe.SupportsSoftware("8.8.0")&&!Probe.SupportsSoftware("8.7.0")&&Probe.SupportsSoftware("8.9.0")&&Probe.SupportsSoftware("8.9.1")&&
                Probe.SupportsSoftware("8.10.0")&&!Probe.SupportsSoftware("8.8b")&&!Probe.SupportsSoftware(null),"software switch only on supported releases");
            Check(Probe.Options(app,simple,false,false,true).Arguments=="--software"&&
                Probe.Options(app,simple,false,true,true).Arguments=="--no-device-window --software"&&
                Probe.Options(app,simple,true,false,true).Arguments=="--self-test","software option never alters the self-test");
            Check(!Probe.SupportsOffline(null)&&!Probe.SupportsOffline("8.9.1")&&Probe.SupportsOffline("8.10.0")&&Probe.SupportsOffline(Pinned.Version),
                "offline is offered only on releases containing the option");
            foreach(bool usb in new[]{true,false})
            {
                var local=Probe.Options(app,simple,false,usb,false,true);
                Check(local.Arguments=="--offline"&&local.EnvironmentVariables["CARRIER_CDN_OFFLINE"]=="1"&&
                    local.EnvironmentVariables["USBMUXD_SOCKET_ADDRESS"]=="127.0.0.1:0"&&
                    Probe.Options(app,simple,false,usb,true,true).Arguments=="--offline --software"&&
                    Probe.Options(app,simple,true,usb,true,true).Arguments=="--self-test",
                    "offline request supersedes USB and software remains independent");
            }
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
            foreach(var pair in new Dictionary<string,string>{{"temp-path","TEMP"},{"file-busy","занят"},{"space","места"}})
            {
                string signal="CarrierPrism/"+pair.Key;
                var reason=Parse(signal+Environment.NewLine);
                var message=new Finding(State.Failed,Pinned.Version,2,reason);
                Check(reason!=Failure.None&&message.Report.Contains(pair.Value)&&!message.Report.Contains(signal)&&
                     Parse(signal+" "+fake)==Failure.None&&Parse(signal+"\nnoise")==Failure.None&&
                     Parse("extra "+signal)==Failure.None&&Parse(signal+new string('\n',49))==Failure.None,
                     "exact private diagnostic for "+pair.Key);
            }

            Check(Parse(fake)==Failure.None&&Parse("CarrierPrism/redirect "+fake)==Failure.None&&
                    Parse("CarrierPrism/path"+Environment.NewLine+"secret")==Failure.None&&
                    Parse("CarrierPrism/unknown")==Failure.None&&Parse(new string('f',1000000))==Failure.None,
                    "untrusted diagnostic private or large discarded");
            var denied=new Finding(State.Failed,"8.8.0",2,Failure.Start);
            foreach(var pair in new[]{(0x800080a0u,"временн"),(0x8000809fu,"распаковать"),
                (0xc0000135u,"не нашла"),(0xc000007bu,"формат"),(0xc0000142u,"инициализац")})
            {
                foreach(bool old in new[]{true,false})
                foreach(var kind in new[]{Failure.None,Failure.Process,Failure.Start})
                {
                    var item=new Finding(State.Failed,old?"8.6.5":Pinned.Version,unchecked((int)pair.Item1),kind,old,false);
                    Check(item.Description.Contains(pair.Item2)==(kind!=Failure.Start)&&!item.Description.Contains("SSE4.2")&&
                        item.Report.Contains(item.Code)&&!item.Report.Contains(fake)&&!item.Report.Contains(root)&&
                        item.Report.Contains(kind==Failure.Start?"Код Windows":kind==Failure.Process?"Код программы":"Код самопроверки"),
                        "loader phase "+kind+" "+item.Code+" "+old);
                }
            }
            Check(opt.EnvironmentVariables["DOTNET_DISABLE_GUI_ERRORS"]=="1"&&
                standard.EnvironmentVariables["DOTNET_DISABLE_GUI_ERRORS"]==Environment.GetEnvironmentVariable("DOTNET_DISABLE_GUI_ERRORS"),
                "self-test returns the runtime code to the helper, ordinary launch preserves Windows dialogs");
            Check(denied.Report.Contains("Код Windows")&&!denied.Description.Contains("встроенного"),
                    "Win32 code is distinct from self-test code");
            var fatal=new Finding(State.Failed,"8.6.5",-2146233082);
            Check(fatal.Code=="0x80131506"&&fatal.Report.Contains("0x80131506")&&!fatal.Report.Contains("папк"),"negative CLR exit preserves hex code without guessing");
            foreach(int exit in new[]{unchecked((int)0x80131506),unchecked((int)0xc000001d)})
            {
                var legacy=new Finding(State.Failed,"8.9.0",exit,Failure.None,true,false);
                Check(legacy.Description.Contains(".NET 10 LTS")&&legacy.Report.Contains("SSE4.2")&&
                    legacy.Report.Contains(legacy.Code),"legacy runtime failure and missing SSE4.2");
                foreach(bool? flag in new bool?[]{null,false,true})
                {
                    var current=new Finding(State.Failed,Pinned.Version,exit,Failure.Process,false,flag);
                    Check(!current.Report.Contains("SSE4.2"),"new runtime never diagnoses SSE4.2");
                    if(flag!=false)
                        Check(!new Finding(State.Failed,"8.9.0",exit,Failure.Process,true,flag).Description.Contains("SSE4.2"),
                            "no processor guess for available or unknown flag");
                }
            }
            Check(!new Finding(State.Ready,"8.9.0",0,Failure.None,true,false).Description.Contains("SSE4.2")&&
                !new Finding(State.Failed,"8.9.0",2,Failure.Integrity,true,false).Description.Contains("SSE4.2"),
                "feature flag cannot block launch or hide integrity errors");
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
                demo.Display(new Finding(State.Failed,"8.9.0",-2146233082,Failure.None,true,false));
                Frame(demo,Path.Combine(root,pair.Item1+"-cpu.png"),405,445,2);
                demo.Display(new Finding(State.Failed,Pinned.Version,2,Failure.Scratch));
                Frame(demo,Path.Combine(root,pair.Item1+"-temp-narrow.png"),340,350,2.5);
                demo.Display(new Finding(State.Ready,Pinned.Version,0));
                Frame(demo,Path.Combine(root,pair.Item1+"-ready.png"),615,602,1.25);
                var page=(StackPanel)((ScrollViewer)demo.Content).Content;
                var switches=((StackPanel)page.Children.OfType<Border>().Last().Child).Children.OfType<CheckBox>().ToArray();
                Check(switches.Length==3&&switches.All(c=>c.Visibility==Visibility.Visible)&&switches[0].IsChecked==true&&
                    switches[1].IsChecked==false&&switches[2].IsChecked==false,"three launch options with original defaults");
                foreach(var outcome in new[]{State.Started,State.Replaced,State.Locked,State.Unknown,State.Failed,State.Waiting})
                {
                    switches[0].IsChecked=false;
                    switches[2].IsChecked=true;
                    demo.Display(new Finding(State.Busy));
                    demo.Display(new Finding(outcome));
                    demo.Display(new Finding(State.Busy));
                    demo.Display(new Finding(State.Ready,Pinned.Version,0));
                    Check(switches[0].IsChecked==true&&switches[0].IsEnabled&&switches.Skip(1).All(c=>c.IsChecked==false),
                        "one-shot USB and graphics choices consumed after "+outcome);
                }
                switches[1].IsChecked=true;
                switches[2].IsChecked=true;
                demo.Display(new Finding(State.Busy));
                demo.Display(new Finding(State.Started));
                demo.Display(new Finding(State.Busy));
                demo.Display(new Finding(State.Ready,Pinned.Version,0));
                Check(switches[0].IsEnabled&&switches[0].IsChecked==true&&switches.Skip(1).All(c=>c.IsChecked==false),
                    "one-time offline launch restores visible safe defaults for the next explicit launch");
                var name=((StackPanel)page.Children.OfType<Border>().First().Child).Children.OfType<TextBlock>()
                    .Single(c=>c.Text=="CarrierPrism.exe");
                Check(name.ToolTip is not string hint||!hint.Contains(fake),
                    "no private parent folder when hovering during a support capture");
                demo.SetFile(Path.Combine(fake,"Иванов.exe"));
                Check(!name.Text.Contains("Иванов")&&!name.ToolTip.ToString().Contains("Иванов"),
                    "wrong file does not reveal a custom name");
                demo.SetFile(app);
                demo.Display(new Finding(State.Ready,Pinned.Version,0));
                switches[0].IsChecked=false;
                switches[1].IsChecked=true;
                Check(!switches[0].IsEnabled&&switches[0].IsChecked==true,"offline disables the device path");
                Frame(demo,Path.Combine(root,pair.Item1+"-offline.png"),585,640,1.25);
                demo.Display(new Finding(State.Ready,"8.7.0",0));
                Check(switches[0].IsEnabled&&switches[0].IsChecked==true&&switches[1].IsChecked==false&&
                    switches[1].Visibility==Visibility.Collapsed&&switches[2].Visibility==Visibility.Collapsed,"older program has no unsupported controls");
                Frame(demo,Path.Combine(root,pair.Item1+"-previous.png"),415,560,1);
                demo.Display(new Finding(State.Ready,Pinned.Version,0));
                switches[1].IsChecked=true;
                demo.SetFile(app);
                Check(switches.All(c=>c.Visibility==Visibility.Collapsed)&&switches[0].IsEnabled&&
                    switches[1].IsChecked==false,"new selection resets local mode");
                demo.Display(new Finding(State.Ready,Pinned.Version,0));
                Frame(demo,Path.Combine(root,pair.Item1+"-narrow.png"),340,350,2.5);
                demo.Close();
            }
            string input=Path.Combine(root,"inputs");
            if(Directory.Exists(input))
            {
                string oldTemp=Environment.GetEnvironmentVariable("TEMP");
                string oldTmp=Environment.GetEnvironmentVariable("TMP");
                string oldNet=Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
                var previousRoot=Probe.TestRoot;
                foreach(string release in new[]{"8.6.5","8.10.0","8.11.0","8.12.0","8.13.0","8.13.1","8.14.0","8.14.1"})
                {
                    var verifiedPath=Path.Combine(input,release,"CarrierPrism.exe");
                    if(!File.Exists(verifiedPath))continue;
                    Probe.TestRoot=Path.Combine(root,"probe"+release);
                    try
                    {
                        Directory.CreateDirectory(Probe.TestRoot);
                        var net=Directory.CreateDirectory(Path.Combine(Probe.Scratch(Probe.TestRoot),"net"));
                        string obstacle=Path.Combine(net.FullName,"CarrierPrism");
                        using(var output=new FileStream(obstacle,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            output.WriteByte(123);
                        var occupied=Probe.Run(verifiedPath);
                        Check(occupied.Status==State.Failed&&occupied.Code=="0x800080A0"&&
                            occupied.VerifiedHash==null&&occupied.Report.Contains("временн")&&
                            !occupied.Report.Contains(root)&&!occupied.Description.Contains("SSE4.2")&&
                            File.ReadAllBytes(obstacle).SequenceEqual(new byte[]{123}),
                            "actual extraction refused "+release+" "+occupied.Status+" "+occupied.Code);
                    }
                    finally{Probe.TestRoot=previousRoot;}
                }
                foreach(var folder in Directory.EnumerateDirectories(input).OrderBy(f=>f,StringComparer.Ordinal))
                {
                    var path=Path.Combine(folder,"CarrierPrism.exe");
                    var label=Path.GetFileName(folder);
                    if(!File.Exists(path))continue;
                    Check(Probe.Run(path,false).Status==State.Replaced&&
                        Probe.Run(path,false,expectedHash:label).Status==State.Replaced&&
                        Probe.Run(path,false,expectedHash:new string('0',64)).Status==State.Replaced,
                        "launch requires the exact tested binary "+label);
                    var actual=Probe.Run(path);
                    bool requires42=Version.Parse(label)<new Version(8,10,0);
                    Check(actual.Report.Contains("SSE4.2")==requires42,
                        "processor requirements match the runtime of the tested EXE "+label);
                    Check(actual.Good&&actual.Version==label&&actual.Exit==0&&actual.Code=="0x00000000",
                        "known "+label+" exited "+actual.Code+" "+actual.Status);
                    Check(actual.VerifiedHash?.Length==64&&!actual.Report.Contains(actual.VerifiedHash)&&
                        new Finding(State.Failed,label,exit:2,verifiedHash:actual.VerifiedHash).VerifiedHash==null,
                        "only successful checks keep a private exact file reference");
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
