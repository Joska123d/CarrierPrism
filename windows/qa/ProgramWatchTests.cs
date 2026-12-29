#if QA
using System.Windows;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task ProgramWatchTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        resize(1240,846);
        theme("light",false,false);
        Navigate(Section.Settings);
        await wait(120);
        var banner=programBanner??throw new InvalidOperationException("No program update row");
        var original=connected;
        int reads=demo.readAttempts;
        int downloadsBefore=demo.saveAttempts;
        var oldFirmware=preferences.AutoCheck;
        Lab.Require(ready&&!LocalOnly&&preferences.AutoProgramCheck&&preferences.NotifyProgramUpdate&&
            programDue!=TimeSpan.Zero&&!banner.IsVisible&&demo.appChecks==0,"startup delayed, no modal check");
        async Task Due()
        {
            programDue=TimeSpan.Zero;
            await RunDueProgramCheck();
        }
        void Change(bool down)
        {
            bool before=LocalOnly;
            Lab.Require(!Network.Observe(down)&&Network.Observe(down),"stable network change");
            ApplyNetwork(before);
        }
        demo.appRelease=new("ready","99.1.2",1,1000,new string('d',64));
        // Run one real dispatcher tick on the demo adapter. The wall-clock
        // interval is checked separately so a test never needs a six-hour wait.
        programDue=TimeSpan.Zero;
        programClock.Interval=TimeSpan.FromMilliseconds(40);
        programClock.Start();
        for(int i=0;i<60&&!banner.IsVisible;i++)await wait(50);
        await wait(100);
        Lab.Require(demo.appChecks==1&&banner.IsVisible&&programNoticeText.Text.Contains("99.1.2")&&
            !sheet.Active&&current==Section.Settings&&!busy,"new version reported inline without navigation");
        Lab.Require(programDue-Uptime>TimeSpan.FromHours(5.9)&&programDue-Uptime<=ProgramInterval,
            "periodic six-hour schedule");
        await RunDueProgramCheck();
        Lab.Require(demo.appChecks==1,"no duplicate on immediate recheck");
        await shot("update-wide",1);
        notifyProgramUpdate.IsChecked=false;
        Lab.Require(!banner.IsVisible&&autoProgramCheck.IsChecked==true&&publicRelease?.Version=="99.1.2",
            "muting keeps both background checks and the About result");
        await Due();
        Lab.Require(demo.appChecks==2&&!banner.IsVisible,"no banner when muted");
        notifyProgramUpdate.IsChecked=true;
        await wait(70);
        Lab.Require(banner.IsVisible,"show cached result without another request");
        DismissProgramNotice();
        await Due();
        Lab.Require(!banner.IsVisible&&demo.appChecks==3,"dismissed version stays quiet");
        demo.appRelease=new("ready","99.1.3",1,2000,new string('d',64));
        await Due();
        theme("dark",false,false);resize(430,545);await wait(180);
        Lab.Require(banner.IsVisible&&programDetails.ActualWidth>50&&programNoticeText.ActualWidth>100&&
            banner.ActualHeight<118,"later version in a compact window");
        await shot("update-compact",1);
        OpenProgramNotice();await wait(130);
        Lab.Require(current==Section.About&&!banner.IsVisible&&!sheet.Active&&appUpdate.Text.Contains("99.1.3")&&
            demo.appChecks==4,"details stay local");
        Navigate(Section.Settings);
        autoProgramCheck.IsChecked=false;
        await FlushSettings();
        Lab.Require(!savedPreferences.AutoProgramCheck&&savedPreferences.NotifyProgramUpdate&&
            !notifyProgramUpdate.IsEnabled&&preferences.AutoCheck==oldFirmware,"independent saved preferences");
        await Due();
        Lab.Require(demo.appChecks==4&&!banner.IsVisible,"background disabled");
        await CheckPrism();
        Lab.Require(demo.appChecks==5&&!banner.IsVisible,"manual query works without automatic checking");
        autoProgramCheck.IsChecked=true;
        programFileDialog=true;
        await Due();
        programFileDialog=false;
        Lab.Require(demo.appChecks==5,"do not change ZIP metadata under the file picker");
        forceOffline.IsChecked=true;
        await Due();
        Lab.Require(LocalOnly&&demo.appChecks==5,"manual offline disables app requests");
        Change(true);Change(false);await Due();
        Lab.Require(LocalOnly&&demo.appChecks==5,"manual offline survives reconnection");
        forceOffline.IsChecked=false;
        Lab.Require(!LocalOnly&&programDue>Uptime,"program check rearmed after manual offline");
        demo.holdProgramLookup=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var job=Due();
        await wait(95);await RunDueProgramCheck();
        Lab.Require(!job.IsCompleted&&programLookup!=null&&!busy&&demo.appChecks==5,"single non-blocking request");
        Change(true);Change(false);
        await job.WaitAsync(TimeSpan.FromSeconds(3));
        Lab.Require(!banner.IsVisible&&!LocalOnly&&programLookup==null&&demo.appChecks==5,
            "late answer ignored across network transitions");
        var disabled=Due();await wait(80);
        autoProgramCheck.IsChecked=false;
        await disabled.WaitAsync(TimeSpan.FromSeconds(3));
        demo.holdProgramLookup.SetResult(true);demo.holdProgramLookup=null;
        Lab.Require(!banner.IsVisible&&demo.appChecks==5,"disabling during a background check cancels it");
        autoProgramCheck.IsChecked=true;
        foreach(var result in new AppRelease[]{
            new("ready",SupportReport.AppVersion),new("ready","1.2.3"),new("ready","not-a-version"),
            new("pending","99.1.5"),new("unavailable",""),new("offline","")})
        {
            demo.appRelease=result;await Due();
            Lab.Require(!banner.IsVisible&&!sheet.Active,"no notification for "+result.State+" "+result.Version);
        }
        demo.appRelease=new("limited","",RetryAt:DateTimeOffset.UtcNow.ToUnixTimeSeconds()+3600);
        await Due();int count=demo.appChecks;
        await Due();await CheckPrism();
        Lab.Require(publicRelease?.RetryTime!=null&&!appCheck.IsEnabled&&demo.appChecks==count&&!banner.IsVisible,
            "server delay respected by manual and scheduled checks");
        Lab.Require(ReferenceEquals(connected,original)&&demo.readAttempts==reads&&demo.saveAttempts==downloadsBefore,
            "no USB session or package download");
    }
}
#endif
