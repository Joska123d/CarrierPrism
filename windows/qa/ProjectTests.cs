#if QA
using System.Windows;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task ProjectNames(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        resize(486,602);Navigate(Section.About);await wait(170);
        var root=(System.Windows.Controls.ScrollViewer)pages[Section.About];
        root.ScrollToEnd();await wait(135);await shot("credits",1);
        string TextIn(DependencyObject area)=>string.Join(" ",BookVisual<System.Windows.Controls.TextBlock>(area).Select(t=>t.Text));
        Lab.Require(TextIn(root).Contains("yvl86")&&TextIn(root).Contains("CarrierSelector")&&TextIn(root).Contains("CarrierPrism"),"original author and independent edition");
        var sent=new List<string>();
        publishToClipboard=text=>throw new System.Runtime.InteropServices.COMException();
        int reads=demo.readAttempts;
        const string first="https://github.com/carrierselector/CarrierSelector";
        const string second="https://github.com/Joska123d/CarrierPrism";
        ActionButton Copy()=>BookVisual<ActionButton>(sheet).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Скопировать");
        OfferProjectLink(first,false);await wait(150);
        var stale=Copy();click(stale);await wait(110);
        Lab.Require(sheet.Active&&TextIn(sheet).Contains(first)&&TextIn(sheet).Contains("занят"),"recover after busy clipboard");
        await shot("retry",1);
        publishToClipboard=sent.Add;
        OfferProjectLink(second,true);await wait(120);
        click(stale);await wait(110);
        Lab.Require(sheet.Active&&sent.Count==0&&TextIn(sheet).Contains(second),"old dialog cannot copy a superseded URL");
        click(Copy());await wait(120);
        Lab.Require(!sheet.Active&&sent.SequenceEqual(new[]{second})&&demo.readAttempts==reads,"retry copies only selected URL");
    }

    async Task NoticeTitles(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        resize(430,570);theme("dark",false,false);Navigate(Section.About);Licenses();await wait(190);
        var picker=BookVisual<System.Windows.Controls.ComboBox>(sheet).Single();
        var input=BookVisual<System.Windows.Controls.TextBox>(sheet).Single(b=>b.Name=="SearchBox");
        var names=picker.Items.Cast<string>().ToArray();
        using var docs=new System.IO.Compression.ZipArchive(typeof(ShellWindow).Assembly.GetManifestResourceStream("CarrierSelector.Transport")!);
        int system=names.Count(n=>n.Contains(".dist-info")||n.Contains(" / ")||n=="Versions.txt");
        Lab.Log($"Documents {names.Length}, source paths {system}, longest {names.Max(n=>n.Length)}");
        input.Text="cryptography BSD";await wait(125);
        var name=picker.SelectedItem as string;
        string TextIn()=>string.Join(" ",BookVisual<System.Windows.Controls.TextBlock>(sheet).Select(x=>x.Text));
        bool note=name!=null&&name.Contains("BSD")&&TextIn().Contains("Copyright");
        await shot("license",1);
        input.Text="pywin32 isapi README";await wait(145);
        bool included=picker.Items.Count==1&&TextIn().Contains("Blackdog");
        await shot("isapi",1);
        input.Text="версии компонентов";await wait(115);
        bool versions=picker.Items.Count==1&&TextIn().Contains("CPython");
        Lab.Log($"BSD {note}, pywin32 {included}, versions {versions}");
        Lab.Require(names.Length==6+docs.Entries.Count&&names.Distinct().Count()==names.Length&&
            system==0&&note&&included&&versions&&names.Max(n=>n.Length)<78,"readable captions, original notice and path lookup");
    }

    async Task LicenseSearch(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        resize(620,690);Activate();Navigate(Section.About);Licenses();await wait(190);
        var picker=BookVisual<System.Windows.Controls.ComboBox>(sheet).Single();
        int all=picker.Items.Count;
        var input=BookVisual<System.Windows.Controls.TextBox>(sheet).FirstOrDefault(b=>b.Name=="SearchBox");
        Lab.Log($"Licenses {all}, search {input!=null}");
        await shot("initial",1);
        Lab.Require(input!=null&&all>100,"searchable component notices");
        input!.Text="PYMOBILE";await wait(115);
        Lab.Require(picker.Items.Count==1&&picker.SelectedItem!.ToString()!.Contains("pymobiledevice3"),"Python module");
        var chosen=picker.SelectedItem;
        input.Clear();await wait(115);
        Lab.Require(picker.Items.Count==all&&Equals(chosen,picker.SelectedItem),"selection survives clearing query");
        theme("dark",false,false);resize(430,533);input.Text="cryptography BSD";await wait(130);
        Lab.Require(picker.Items.Count==1&&picker.SelectedItem!.ToString()!.Contains("BSD"),"all words match");
        await shot("component",1);
        input.Text="ZZZ-НЕИЗВЕСТНЫЙ";await wait(140);
        Lab.Require(picker.Items.Count==0&&!picker.IsEnabled&&BookVisual<System.Windows.Controls.TextBlock>(sheet)
            .Any(s=>s.Text.Contains("Ничего не найдено")),"no stale license");
        input.Focus();Press(input,System.Windows.Input.Key.Escape);await wait(130);
        Lab.Require(sheet.Active&&picker.Items.Count==all&&picker.IsEnabled&&
            picker.SelectedItem!.ToString()!.Contains("BSD"),"Esc restores previous notice");
        Press(input,System.Windows.Input.Key.Escape);await wait(120);
        Lab.Require(!sheet.Active,"second Esc closes");
    }

    async Task ReleaseViewport(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=fake.readAttempts;
        MinWidth=430;MinHeight=425;
        resize(430,425);theme("dark",false,false);Navigate(Section.About);await wait(170);
        var panel=(System.Windows.Controls.ScrollViewer)pages[Section.About];
        fake.appRelease=new("ready",SupportReport.AppVersion,1,32768,new string('d',64));
        await CheckPrism();await wait(145);
        double y=appCheck.TranslatePoint(new Point(),panel).Y+panel.VerticalOffset-7;
        panel.ScrollToVerticalOffset(y);await wait(135);
        fake.appRelease=new("unavailable","");
        await CheckPrism();await wait(190);
        double result=appUpdate.TranslatePoint(new Point(),panel).Y;
        bool seen=result>=0&&result+appUpdate.ActualHeight<=panel.ViewportHeight+1;
        Lab.Log($"Application check offset {y} to {panel.VerticalOffset}, result y {result}, view {panel.ViewportHeight}");
        await shot("error",1);
        panel.ScrollToHome();await wait(125);
        fake.holdProgramLookup=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var job=CheckPrism();await wait(130);
        panel.ScrollToEnd();await wait(110);
        double last=panel.VerticalOffset;
        fake.holdProgramLookup.SetResult(true);await job;fake.holdProgramLookup=null;await wait(160);
        bool kept=last>0&&Math.Abs(panel.ScrollableHeight-panel.VerticalOffset)<1;
        Lab.Log($"While looking up version {last}->{panel.VerticalOffset}, end {panel.ScrollableHeight}, kept {kept}");
        Lab.Require(seen&&kept&&reads==fake.readAttempts,"visible lookup, no capture after the user leaves");
    }

    async Task ZipViewport(Demo fake,string folder,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=fake.readAttempts;
        var path=System.IO.Path.Combine(folder,"release-check.zip");
        var bytes=new byte[32768];
        await System.IO.File.WriteAllBytesAsync(path,bytes);
        var sha=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
        fake.appRelease=new("ready","99.1.2",1,bytes.Length,sha);
        Navigate(Section.About);await CheckPrism();
        var panel=(System.Windows.Controls.ScrollViewer)pages[Section.About];
        int failed=0;MinWidth=430;MinHeight=425;
        foreach(var (w,h,dark) in new[]{(430,425,false),(485,441,true),(620,512,true),(915,559,false)})
        {
            theme(dark?"dark":"light",false,false);resize(w,h);await wait(140);
            ShowZipCheck("","Secondary");panel.ScrollToHome();await wait(115);
            checkProgramZip.BringIntoView();await wait(125);
            var before=panel.VerticalOffset;
            bytes[0]=(byte)(dark?1:0);await System.IO.File.WriteAllBytesAsync(path,bytes);
            await CheckProgramFile(publicRelease!.WindowsZip!,path);await wait(185);
            double y=zipResult.TranslatePoint(new Point(),panel).Y;
            var end=y+zipResult.ActualHeight;
            bool visible=y>=-1&&end<=panel.ViewportHeight+1&&zipResult.Text.Contains(dark?"Не запускайте":"совпадают");
            Lab.Log($"ZIP width {w}, view {panel.ViewportHeight}, y {y}-{end}, scroll {before}->{panel.VerticalOffset}, visible {visible}");
            await shot("zip-"+w,1);if(!visible)failed++;
        }
        Lab.Require(failed==0&&fake.readAttempts==reads&&fake.appChecks==1,"ZIP result in view after an explicit check");
        panel.ScrollToEnd();await wait(110);
        double last=panel.VerticalOffset;
        await CheckProgramFile(publicRelease!.WindowsZip!,path);await wait(130);
        Lab.Require(Math.Abs(last-panel.VerticalOffset)<2,"keep distant content steady");
    }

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
        UpdateGuide();await shot("offline-how",1);
        string localHelp=string.Join("\n",BookVisual<System.Windows.Controls.TextBlock>(sheet).Select(x=>x.Text));
        Lab.Require(sheet.Active&&localHelp.Contains("--offline")&&localHelp.Contains("8.3.0")&&
            localHelp.Contains("8.13.1")&&localHelp.Contains("Распознать ZIP программы")&&
            !localHelp.Contains("нажмите «Проверить обновления»")&&
            !appCheck.IsVisible&&publicRelease==null,"offline help never requests a hidden command");
        sheet.Hide();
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
            Lab.Require(publicRelease?.State=="offline"&&checkProgramZip.IsVisible&&checkProgramZip.IsEnabled&&
                !appPage.IsVisible&&!copyProgramZip.IsVisible&&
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
        // Keep the published archive read-only. Work only on our private copy
        // inside the disposable desktop created by qa/desktop.py.
        var probe=System.IO.Path.Combine(home,"Проверка комплекта (1).ZIP");
        await Task.Run(()=>System.IO.File.Copy(path,probe,overwrite:false));
        try
        {
            await using(var open=System.IO.File.Open(probe,System.IO.FileMode.Open,
                System.IO.FileAccess.ReadWrite,System.IO.FileShare.None))
            {
                await CheckProgramFile(archive,probe);
                Lab.Require(zipResult.Text.Contains("прочитать")&&!zipResult.Text.Contains("совпадают")&&
                    appCheck.IsEnabled,"busy local file does not keep a successful result");
                open.Position=archive.Size/2;
                int original=open.ReadByte();
                Lab.Require(original>=0,"copied archive has a middle byte");
                open.Position--;open.WriteByte((byte)(original^1));
            }
            await CheckProgramFile(archive,probe);
            Lab.Require(zipResult.Text.Contains("Не запускайте")&&!zipResult.Text.Contains("Проверка комплекта"),
                "reject changed bytes at the published length after a real API query");
            await shot("different",1);
            using(var shortCopy=System.IO.File.OpenWrite(probe))shortCopy.SetLength(archive.Size-1);
            await CheckProgramFile(archive,probe);
            Lab.Require(zipResult.Text.Contains("Размер отличается"),"detect interrupted download");
            var launched=CheckProgramFile(archive,path);
            await ChooseProgramZip();
            await launched;
            Lab.Require(zipReading==null&&appCheck.IsEnabled&&zipResult.Text.Contains("остановлена"),
                "cancel the real local archive without discarding the release identity");
            await CheckProgramFile(archive,path);
            Lab.Require(zipResult.Text.Contains("совпадают")&&publicRelease.WindowsZip==archive&&
                plan.Count==0&&!Connected&&!busy,"retry with the original published ZIP without a second request");
        }
        finally{System.IO.File.Delete(probe);}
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
        string Advice()
        {
            UpdateGuide();UpdateLayout();
            var value=string.Join(" ",BookVisual<System.Windows.Controls.TextBlock>(sheet).Select(x=>x.Text));
            sheet.Hide();
            return value;
        }
        Lab.Require(Advice().Contains("Проверить обновления")&&fake.appChecks==0,"initial check explained");
        fake.holdProgramLookup=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldDevice=connected;
        var lookup=CheckPrism();
        await wait(85);
        bool independent=!busy&&!appCheck.IsEnabled&&!lookup.IsCompleted;
        UpdateGuide();await wait(80);
        string CurrentHelp()=>string.Join(" ",BookVisual<System.Windows.Controls.TextBlock>(sheet).Select(x=>x.Text));
        Lab.Require(CurrentHelp().Contains("Дождитесь ответа")&&fake.appChecks==0&&!lookup.IsCompleted,"lookup is still pending");
        await CheckPrism().WaitAsync(TimeSpan.FromSeconds(2));
        fake.holdProgramLookup.SetResult(true);
        await lookup.WaitAsync(TimeSpan.FromSeconds(3));
        await wait(95);
        Lab.Require(sheet.Active&&!CurrentHelp().Contains("Дождитесь ответа")&&CurrentHelp().Contains("не передал SHA-256"),
            "open help reflects a completed request without closing or a second call");
        sheet.Hide();
        fake.holdProgramLookup=null;
        Lab.Require(independent&&ReferenceEquals(oldDevice,connected)&&fake.appChecks==1&&appCheck.IsEnabled,
            "delayed GitHub check leaves the device and command queue available, no duplicate");
        fake.holdProgramLookup=new(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.holdProgramLookup.SetException(new TimeoutException());
        await CheckPrism();
        fake.holdProgramLookup=null;
        Lab.Require(publicRelease==null&&appCheck.IsEnabled&&!busy&&!sheet.Active&&
            ReferenceEquals(connected,oldDevice)&&appUpdate.Text.Contains("Не удалось"),
            "release failure is local to About and does not invalidate a USB plan");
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
            for(int i=0;i<50&&!appCheck.IsEnabled;i++)await wait(45);
            await wait(55);
            Lab.Require(ZipLink()==null,"never offer an unconfirmed file");
            Lab.Require(fake.appChecks==before+1&&appCheck.IsEnabled&&appPage.IsVisible==page&&
                  appUpdate.Text.Contains(fragment),"status "+state+" / "+appUpdate.Text);
        }
        await Probe("ready",SupportReport.AppVersion,"последняя версия",false);
        long due=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+2;
        fake.appRelease=new("limited","",RetryAt:due);
        await CheckPrism();
        int atLimit=fake.appChecks;
        var local=DateTimeOffset.FromUnixTimeSeconds(due).ToLocalTime();
        Lab.Require(appPage.IsVisible&&!appCheck.IsEnabled&&appUpdate.Text.Contains(local.ToString("HH:mm:ss"))&&
            publicRelease!.WindowsZip==null&&publicRelease.ReleasePage.EndsWith("/latest"),
            "release limit in local time with manual release page");
        Lab.Require(Advice().Contains("ограничил")&&fake.appChecks==atLimit,"limited API does not suggest a forced check");
        await CheckPrism();
        await shot("limited",1);
        for(int i=0;i<60&&!appCheck.IsEnabled;i++)await wait(65);
        Lab.Require(appCheck.IsEnabled&&appUpdate.Text.Contains("снова")&&fake.appChecks==atLimit&&
            programRetry?.IsEnabled==false,"check enabled without automatic request");
        foreach(var value in new[]{long.MinValue,-1,0,long.MaxValue})
            Lab.Require(new AppRelease("limited","",RetryAt:value).RetryTime==null,"invalid reset ignored");
        await Probe("limited","","временно ограничил",true);
        await Probe("pending","99.1.2","ещё загружается",false);
        Lab.Require(Advice().Contains("ещё не готов")&&!Advice().Contains("Сверить ZIP программы"),"await upload");
        await Probe("pending",SupportReport.AppVersion,"ещё не готов",false);
        Lab.Require(checkProgramZip.IsVisible&&publicRelease?.WindowsZip==null&&!appUpdate.Text.Contains("последняя версия"),
            "a tag without a Windows build is not proof of an up-to-date archive");
        await Probe("offline","","автономном",false);
        await Probe("ready","1.2.3","новее",false);
        Lab.Require(Advice().Contains("старше")&&!Advice().Contains("Установите"),"don't encourage a downgrade");
        await Probe("ready","99.1.2","Доступна версия",true);
        Lab.Require(Advice().Contains("не передал SHA-256"),"why only local recognition is offered");
        Lab.Require(appUpdate.Text.Contains("SHA-256")&&checkProgramZip.IsVisible&&publicRelease?.WindowsZip==null,
                    "missing digest allows local history only");
        resize(480,690);theme("dark",false,false);await shot("new-release",1);
        var privateFolder=System.IO.Path.Combine(Environment.GetEnvironmentVariable("CS_QA_HOME")!,"Проверка ZIP");
        var sample=System.IO.Path.Combine(privateFolder,"Архив с пробелами (1).ZIP");
        var raw=await System.IO.File.ReadAllBytesAsync(sample);
        var digest=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(raw));
        foreach(var version in new[]{"1.2.3",SupportReport.AppVersion})
        {
            var known=PublishedArchives.All.SingleOrDefault(x=>x.Version==version&&x.Revision==1);
            fake.appRelease=new("ready",version,1,known?.Size??raw.Length,known?.Sha256??digest);
            await CheckPrism();await wait(60);
            Lab.Require(checkProgramZip.IsVisible&&appPage.IsVisible==(version==SupportReport.AppVersion)&&
                publicRelease!.ReleasePage.EndsWith("/tag/v"+version),"same release available without downgrade "+version);
            if(version=="1.2.3")Lab.Require(ZipLink()==null,"no suggestion to downgrade");
            else await CheckLink("CarrierPrism-"+version+"-Portable-Windows-x64.zip");
        }
        fake.appRelease=new("ready",SupportReport.AppVersion,2,raw.Length,digest);
        await CheckPrism();
        await wait(60);
        Lab.Require(appUpdate.Text.Contains("Номер версии совпадает")&&appUpdate.Text.Contains("редакция 2")&&
            !appUpdate.Text.Contains("последняя версия")&&checkProgramZip.IsVisible&&appPage.IsVisible,
            "same version can have a revised package");
        await CheckLink("CarrierPrism-"+SupportReport.AppVersion+"-Portable-Windows-x64-r2.zip");
        await shot("same-version-revision",1);
        fake.appRelease=new("ready",SupportReport.AppVersion,12);
        await CheckPrism();await wait(80);
        Lab.Require(appUpdate.Text.Contains("редакция 12")&&appUpdate.Text.Contains("SHA-256")&&
            !appUpdate.Text.Contains("последняя версия")&&checkProgramZip.IsVisible&&publicRelease?.WindowsZip==null&&appPage.IsVisible&&
            ZipLink()==null&&publicRelease!.ReleasePage.EndsWith("/tag/v"+SupportReport.AppVersion),
            "revised release without a digest keeps its notice but no ZIP actions");
        await shot("same-version-without-digest",1);
        fake.appRelease=new("ready",SupportReport.AppVersion,2,raw.Length,digest);
        await CheckPrism();await wait(60);
        int requests=fake.appChecks;
        var help=BookVisual<ActionButton>(pages[Section.About]).Single(b=>
            System.Windows.Automation.AutomationProperties.GetName(b)=="Как обновить");
        click(help);await wait(180);
        string steps=string.Join("\n",BookVisual<System.Windows.Controls.TextBlock>(sheet).Select(x=>x.Text));
        Lab.Require(steps.Contains("редакция 2")&&steps.Contains("Сверить ZIP программы"),
            "help follows the exact Windows revision");
        Lab.Require(sheet.Active&&new[]{"Windows-x64","Извлечь","Приложение","CarrierPrism.exe","Data","README.txt",
            "точки возврата","старой копией","8.9.0","8.10.0","повреждёнными",ReturnCompatibility}.All(x=>steps.Contains(x)),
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
        Lab.Require(Advice().Contains("Не запускайте")&&!Advice().Contains("Извлечь всё"),"unsafe ZIP has no install steps");
        await shot("archive-different",1);
        var launched=CheckProgramFile(intended,sample);
        Lab.Require(zipReading!=null&&!appCheck.IsEnabled,"interlock during local hash");
        await ChooseProgramZip();
        await launched;
        Lab.Require(zipReading==null&&appCheck.IsEnabled&&zipResult.Text.Contains("остановлена"),"stop takes precedence");
        await Probe("unavailable","","Не удалось",true);
        await CheckProgramFile(intended,sample);
        Lab.Require(!zipResult.IsVisible&&checkProgramZip.IsVisible&&!copyProgramZip.IsVisible&&publicRelease?.WindowsZip==null,
                    "no stale receipt or link for an unavailable release");
        resize(1150,780);theme("light",false,false);await shot("unavailable",1);
        await Probe("ready",SupportReport.AppVersion,"последняя версия",false);
        await shot("current-release",1);
    }
}
#endif
