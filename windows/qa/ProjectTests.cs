#if QA
using System.Windows;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task GraphicChecks(Func<int,Task> wait,Func<string,double,Task> shot,
                              Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Lab.Require(softwareOnly&&Startup.LaunchOptions(["--software"],out var files,out var sw)&&!files&&sw,
                    "software does not change USB policy");
        Lab.Require(Startup.LaunchOptions(["--no-device-window","--software"],out files,out sw)&&sw&&files,
                    "files only with one-shot renderer");
        Lab.Require(!Startup.LaunchOptions(["--software","--software"],out _,out _)&&
                    !Startup.LaunchOptions(["--software","--other"],out _,out _),"unexpected flags refused");
        foreach(var mode in new string[][]{[],["--no-device-window"],["--software"],
                ["--software","--no-device-window"],["--no-device-window","--software"]})
        {
            Lab.Require(Startup.LaunchOptions(mode,out files,out sw)&&
                        sw==mode.Contains("--software")&&files==mode.Contains("--no-device-window"),
                        "all five window modes retain GUI errors "+string.Join(" ",mode));
        }
        foreach(var cmd in new[]{"--self-test","--adapter","--adapter-files","--unknown"})
            Lab.Require(!Startup.LaunchOptions([cmd],out _,out _),"noninteractive failures avoid message boxes "+cmd);
        var pref=new Preferences{Conserve=false};
        Lab.Require(Startup.DrawingMode(pref,true)==System.Windows.Interop.RenderMode.SoftwareOnly&&
                    Startup.DrawingMode(pref)==System.Windows.Interop.RenderMode.Default&&!pref.Conserve,"one launch only");
        const string privateText="C:\\Users\\PrivateExample";
        var error=new InvalidOperationException(privateText,new UnauthorizedAccessException(privateText));
        var note=Startup.StartupMessage(error,false);
        Lab.Require(!note.Contains(privateText)&&note.Contains("0x")&&note.Contains("доступ"),"safe launch code");
        Lab.Require(!Startup.StartupMessage(new Exception(),true).Contains("--software"),"no retry loop");
        Navigate(Section.Settings);resize(1000,835);theme("dark",false,false);await wait(100);
        Lab.Require(!preferences.Conserve&&conserveCheck.IsChecked==false,"persistent preference intact");
        await shot("one-launch",1);
    }

    async Task AppReleaseChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                              Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.About);await wait(120);
        Lab.Require(fake.appChecks==0&&!appPage.IsVisible&&appCheck.IsEnabled,"no implicit project request");
        Lab.Require(new AppRelease("ready","8.10.0").Describe("8.9.9").Download,"numeric comparison");
        Lab.Require(!new AppRelease("ready","8.9.9").Describe("8.10.0").Download,"no downgrade");
        foreach(string value in new[]{"","9.0.0.1","12.0","9.1.0-b1","09.1.0","12.0.0/path","<script>"})
            Lab.Require(new AppRelease("ready",value).Describe("8.0.0").Tone=="Warning","malformed "+value);
        async Task Probe(string state,string version,string fragment,bool page)
        {
            fake.appRelease=new(state,version);
            int before=fake.appChecks;
            click(appCheck);
            Lab.Require(!appCheck.IsEnabled&&!appPage.IsVisible,"double press disabled");
            await CheckPrism();
            while(busy)await wait(45);
            await wait(55);
            Lab.Require(fake.appChecks==before+1&&appCheck.IsEnabled&&appPage.IsVisible==page&&
                  appUpdate.Text.Contains(fragment),"status "+state+" / "+appUpdate.Text);
        }
        await Probe("ready",SupportReport.AppVersion,"последняя версия",false);
        await Probe("pending","99.1.2","ещё загружается",false);
        await Probe("offline","","автономном",false);
        await Probe("ready","1.2.3","новее",false);
        await Probe("ready","99.1.2","Доступна версия",true);
        resize(480,690);theme("dark",false,false);await shot("new-release",1);
        await Probe("unavailable","","Не удалось",true);
        resize(1150,780);theme("light",false,false);await shot("unavailable",1);
        await Probe("ready",SupportReport.AppVersion,"последняя версия",false);
        await shot("current-release",1);
    }
}
#endif
