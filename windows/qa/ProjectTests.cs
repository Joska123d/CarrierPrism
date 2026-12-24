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

    async Task OfflineSession(Func<string,double,Task> shot)
    {
        Lab.Require(Environment.GetEnvironmentVariable("CARRIER_CDN_OFFLINE")==null&&LocalOnly&&filesOnly&&
            Startup.LaunchOptions(["--offline"],out bool files,out bool software)&&files&&!software&&
            Startup.LaunchOptions(["--offline","--software","--no-device-window"],out files,out software)&&files&&software&&
            !Startup.LaunchOptions(["--offline","--offline"],out _,out _)&&
            !Startup.LaunchOptions(["--adapter","--offline"],out _,out _),"local-only launch switch independent of test environment");
        var primary=await bridge.Call<AppRelease>("app_release");
        await using var worker=CreateFilesWorker();
        var secondary=await worker.Call<AppRelease>("app_release");
        Lab.Require(primary.State=="offline"&&secondary.State=="offline"&&deviceOs.Text.Contains("Автономный")&&
            !watch.IsEnabled&&downloads.Model.Saved==4&&downloads.Model.Included==2&&!Connected&&plan.Count==0,
            "both real workers offline with saved catalogue and no USB");
        await shot("offline-window",1);
        var catalog=downloads.Model;
        var missing=catalog.Rows.First(x=>x.State=="cloud");
        Lab.Require(!missing.CanMark&&!missing.CanFetch&&missing.Badge=="Нет на ПК"&&!downloads.CloudAvailable&&
            !downloads.LabAll.IsVisible&&!getAll.IsVisible&&!getMarked.IsVisible&&!loadVersions.IsVisible&&
            !verifyDisk.IsVisible&&openFirmware.IsEnabled,"offline window has no download actions");
        downloads.Filter(ProfileFilter.Pending);UpdateLayout();
        Lab.Require(catalog.View.Count==675&&catalog.View.Cast<ProfileRow>().All(row=>!row.CanMark)&&
            !downloads.LabAll.IsVisible,"missing rows remain searchable in offline mode");
        downloads.Filter(ProfileFilter.Cached);UpdateLayout();
        Lab.Require(eraseDownloaded.IsEnabled&&downloads.LabAll.IsVisible&&downloads.LabAll.IsEnabled&&
            !getAll.IsVisible&&catalog.View.Count==4,"deletion of local copies stays available");
        await shot("offline-cached",1);
        ReferenceNotice(true);
        Lab.Require(unsupported.Text.Contains("--offline")&&!unsupported.Text.Contains("Открыть каталог"),"offline verification requires new session");
        ReferenceNotice(false);
        downloads.Reset();
        await Fetch(downloads,[missing]);
        await Versions();
        Lab.Require(!downloads.LabAll.IsVisible&&!ListingVersions&&!busy&&!sheet.Active&&
            catalog.Saved==4,"no stale marks, remote command or busy state");
        var saved=(preferences.AutoCheck,preferences.AutoPackages,preferences.Betas,preferences.Preview);
        Navigate(Section.Releases);
        await CheckReleases();
        await shot("offline-feed",1);
        Lab.Require(!checkButton.IsVisible&&!releaseClock.IsEnabled&&!ReleaseRunning&&
            releaseChannel.Text.Contains("Автономный")&&!releaseCaption.Text.Contains("F5")&&
            !pickPair.IsVisible&&!pickPair.IsEnabled&&releaseCaption.Text==OfflinePairHint&&
            ios.Items.Count==1&&ios.SelectedItem is IosChoice{Build:"24B156",Channel:"stable" or "release" or "public"},
            "offline filter keeps one real catalogue, prevents impossible comparison");
        Navigate(Section.Settings);UpdateLayout();
        Lab.Require(!autoRelease.IsEnabled&&!previewRelease.IsEnabled&&!packageRelease.IsEnabled&&
            !betaRelease.IsEnabled&&motionCheck.IsEnabled,"release preferences stay read-only");
        SaveDisplay();
        Lab.Require(saved==(preferences.AutoCheck,preferences.AutoPackages,preferences.Betas,preferences.Preview),
            "changing appearance does not change subscription");
        Navigate(Section.About);await CheckPrism();
        Lab.Require(!appCheck.IsVisible&&!appCheck.IsEnabled&&publicRelease==null,"no program update check");
        OpenProject("https://github.com/Joska123d/CarrierPrism");
        Lab.Require(sheet.Active,"offer to copy a link offline");
        await shot("offline-link",1);
        sheet.Hide();
        Lab.Require(nav[Section.Wizard].Visibility==Visibility.Collapsed&&nav[Section.Profiles].Visibility==Visibility.Collapsed&&
            nav[Section.Recovery].Visibility==Visibility.Collapsed&&current==Section.About,"no device-only routes in local mode");
        Navigate(Section.Wizard);
        Lab.Require(current==Section.About,"keyboard shortcuts respect local mode");
        var source=Handbook.Manual.Sources.First(p=>p.Value.Allowed);
        string received="";
        publishToClipboard=text=>received=text;
        BookReferences([source.Key]);await shot("offline-sources",1);
        var link=BookVisual<ActionButton>(sheet).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Скопировать ссылку на источник"));
        link.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent,link));
        Lab.Require(received==source.Value.Url,"copy source address without opening the browser");
        sheet.Hide();
    }

    async Task ProjectApi(string mode,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        Lab.Require(filesOnly&&!Connected&&plan.Count==0&&bridge is AdapterClient,"real application API in file-only mode");
        Navigate(Section.About);await wait(300);
        await CheckPrism();
        if(mode=="actualprojectoffline")
        {
            Lab.Require(publicRelease?.State=="offline"&&!checkProgramZip.IsVisible&&!appPage.IsVisible&&
                appUpdate.Text.Contains("автономном"),"no network data when offline · "+appUpdate.Text);
            await shot("offline",1);return;
        }
        Lab.Require(publicRelease?.WindowsZip!=null&&checkProgramZip.IsVisible,"published asset received · "+appUpdate.Text);
        var archive=publicRelease!.WindowsZip!;
        var home=Environment.GetEnvironmentVariable("CS_QA_HOME")!;
        var path=System.IO.Path.GetFullPath(System.IO.Path.Combine(home,"..","..","archive-real",archive.Name));
        Lab.Require(System.IO.File.Exists(path),"the selected published file is available in the QA folder");
        await CheckProgramFile(archive,path);
        Lab.Require(zipResult.IsVisible&&zipResult.Text.Contains("совпадают")&&!zipResult.Text.Contains(path)&&
            publicRelease.ReleasePage.EndsWith("/tag/v"+archive.Version)&&plan.Count==0&&!Connected&&!busy,
            "real API matched "+archive.Name+" · "+archive.Size+" bytes · "+archive.Sha256);
        await shot("verified",1);
    }

    async Task AppReleaseChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                              Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.About);await wait(120);
        await ArchiveDigestChecks();
        var builds=BuildComponents.Summary;
        Lab.Require(builds.Contains("C# 14")&&builds.Contains(".NET "+Environment.Version)&&
            builds.Contains("CPython ")&&builds.Contains("pymobiledevice3 ")&&
            RenderedItems<System.Windows.Controls.TextBlock>(pages[Section.About]).Any(t=>t.Text==builds),
            "component versions read from executable: "+builds);
        Lab.Require(BuildComponents.DescribeAdapter("pymobiledevice3 12.0.3\r\nother extra\nCPython 3.16.0")
              .SequenceEqual(new[]{"CPython 3.16.0","pymobiledevice3 12.0.3"})&&
            !BuildComponents.DescribeAdapter("CPython 3.15.3\nCPython 3.15.1\npymobiledevice3 C:\\Users\\test").Any(),
            "only unique numeric adapter versions are displayed");
        Lab.Require(fake.appChecks==0&&!appPage.IsVisible&&appCheck.IsEnabled,"no implicit project request");
        Lab.Require(new AppRelease("ready","8.10.0").Describe("8.9.9").Download,"numeric comparison");
        Lab.Require(!new AppRelease("ready","8.9.9").Describe("8.10.0").Download,"no downgrade");
        foreach(string value in new[]{"","9.0.0.1","12.0","9.1.0-b1","09.1.0","12.0.0/path","<script>"})
            Lab.Require(new AppRelease("ready",value).Describe("8.0.0").Tone=="Warning","malformed "+value);
        ActionButton? ZipLink()=>BookVisual<ActionButton>(pages[Section.About]).SingleOrDefault(b=>
            b.IsVisible&&System.Windows.Automation.AutomationProperties.GetName(b)=="Скопировать ссылку на ZIP");
        async Task CheckLink(string name)
        {
            string? captured=null;
            int requests=fake.appChecks;
            publishToClipboard=text=>captured=text;
            var button=ZipLink();
            Lab.Require(button?.IsEnabled==true,"copy command for released ZIP "+name);
            click(button!);await wait(55);
            Lab.Require(captured=="https://github.com/Joska123d/CarrierPrism/releases/download/v"+
                publicRelease!.Version+"/"+name&&fake.appChecks==requests&&!sheet.Active&&!busy,
                "copy exact ZIP address without extra request "+name);
        }
        async Task Probe(string state,string version,string fragment,bool page)
        {
            fake.appRelease=new(state,version);
            int before=fake.appChecks;
            click(appCheck);
            Lab.Require(!appCheck.IsEnabled&&!appPage.IsVisible,"double press disabled");
            await CheckPrism();
            while(busy)await wait(45);
            await wait(55);
            Lab.Require(ZipLink()==null,"never offer an unconfirmed file");
            Lab.Require(fake.appChecks==before+1&&appCheck.IsEnabled&&appPage.IsVisible==page&&
                  appUpdate.Text.Contains(fragment),"status "+state+" / "+appUpdate.Text);
        }
        await Probe("ready",SupportReport.AppVersion,"последняя версия",false);
        await Probe("pending","99.1.2","ещё загружается",false);
        await Probe("offline","","автономном",false);
        await Probe("ready","1.2.3","новее",false);
        await Probe("ready","99.1.2","Доступна версия",true);
        Lab.Require(appUpdate.Text.Contains("SHA-256")&&!checkProgramZip.IsVisible,"missing digest is clear");
        resize(480,690);theme("dark",false,false);await shot("new-release",1);
        var privateFolder=System.IO.Path.Combine(Environment.GetEnvironmentVariable("CS_QA_HOME")!,"Проверка ZIP");
        var sample=System.IO.Path.Combine(privateFolder,"Архив с пробелами (1).ZIP");
        var raw=await System.IO.File.ReadAllBytesAsync(sample);
        var digest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(raw));
        foreach(var version in new[]{"1.2.3",SupportReport.AppVersion})
        {
            fake.appRelease=new("ready",version,1,raw.Length,digest);
            await CheckPrism();await wait(60);
            Lab.Require(checkProgramZip.IsVisible&&appPage.IsVisible==(version==SupportReport.AppVersion)&&
                publicRelease!.ReleasePage.EndsWith("/tag/v"+version),"same release available without downgrade "+version);
            if(version=="1.2.3")Lab.Require(ZipLink()==null,"no suggestion to downgrade");
            else await CheckLink("CarrierPrism-"+version+"-Portable-Windows-x64.zip");
        }
        int requests=fake.appChecks;
        var help=BookVisual<ActionButton>(pages[Section.About]).Single(b=>
            System.Windows.Automation.AutomationProperties.GetName(b)=="Как обновить");
        click(help);await wait(180);
        string steps=string.Join("\n",BookVisual<System.Windows.Controls.TextBlock>(sheet).Select(x=>x.Text));
        Lab.Require(sheet.Active&&new[]{"Windows-x64","Извлечь","Приложение","CarrierPrism.exe","Data","README.txt","точки возврата","старой копией"}.All(x=>steps.Contains(x)),
            "update guide covers file types, full ZIP and preserving Data");
        await shot("update-steps",1);
        sheet.Hide();
        Lab.Require(requests==fake.appChecks&&!busy&&checkProgramZip.IsVisible,"help keeps remote receipt");
        fake.appRelease=new("ready","99.1.2",2,raw.Length,digest);
        await CheckPrism();
        await wait(140);
        Lab.Require(checkProgramZip.IsVisible&&appUpdate.Text.Contains("редакция 2"),"archive identity available");
        await CheckLink("CarrierPrism-99.1.2-Portable-Windows-x64-r2.zip");
        publishToClipboard=_=>throw new InvalidOperationException();
        click(ZipLink()!);await wait(70);
        Lab.Require(strip.Message.Contains("буфер",StringComparison.OrdinalIgnoreCase)&&ZipLink()?.IsEnabled==true,
                    "copy failure gives a retry without stale data");
        var intended=publicRelease!.WindowsZip!;
        await CheckProgramFile(intended,sample);
        Lab.Require(zipResult.IsVisible&&zipResult.Text.Contains("совпадают")&&!zipResult.Text.Contains("пробелами"),
            "receipt has no local name");
        await shot("archive-matched",1);
        raw[144]++;
        await System.IO.File.WriteAllBytesAsync(sample,raw);
        await CheckProgramFile(intended,sample);
        Lab.Require(zipResult.Text.Contains("Не запускайте")&&checkProgramZip.IsEnabled,"reject equal sized different file");
        await shot("archive-different",1);
        var launched=CheckProgramFile(intended,sample);
        Lab.Require(zipReading!=null&&!appCheck.IsEnabled,"interlock during local hash");
        await ChooseProgramZip();
        await launched;
        Lab.Require(zipReading==null&&appCheck.IsEnabled&&zipResult.Text.Contains("остановлена"),"stop takes precedence");
        await Probe("unavailable","","Не удалось",true);
        await CheckProgramFile(intended,sample);
        Lab.Require(!zipResult.IsVisible&&!checkProgramZip.IsVisible,"no stale receipt for an unavailable release");
        resize(1150,780);theme("light",false,false);await shot("unavailable",1);
        await Probe("ready",SupportReport.AppVersion,"последняя версия",false);
        await shot("current-release",1);
    }
}
#endif
