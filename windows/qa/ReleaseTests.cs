#if QA
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task ReleaseChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize,bool automatic)
    {
        theme("light",false,false);
        await wait(120);
        Lab.Require(WatchModel?.Product=="iPhone18,1","uses connected model");
        if(automatic)
        {
            SetReleaseOptions(true,true);
            releaseClock.Stop();releaseClock.Interval=TimeSpan.FromMilliseconds(300);releaseClock.Start();
            await wait(900);
            Lab.Require(checking==null&&fake.newsCalls==1&&diff?.Total==681&&releaseDot.IsVisible,"automatic notification");
            Lab.Require(SelectedTarget!.Build=="24B156"&&Connected&&plan.Count==0,"automatic check keeps active selection");
            SetReleaseOptions(false,true);
            Lab.Require(!releaseClock.IsEnabled,"timer disabled");
            return;
        }
        Navigate(Section.Releases);
        Lab.Require(ReleaseRunning&&releasePhone.IsEnabled&&releaseStep.Visibility==Visibility.Visible,"entry starts a check synchronously");
        UpdateLayout();
        Lab.Require(releaseStep.IsVisible,"progress visible as soon as the page is laid out");
        await UntilPicker(()=>!ReleaseRunning,wait);
        if(Environment.GetEnvironmentVariable("TEST_MODE")=="stable273")
        {
            Lab.Require(fake.newsCalls==1&&feed is {Newer:true,Fresh:true}&&feed.Latest?.Build=="24C69"&&
                        feed.Latest.Channel=="stable"&&diff is {Total:681},"final public iOS 27.3");
            await shot("news",1);
            theme("dark",false,false);
            resize(1350,870);fake.latest=true;
            await ShowRelease("MobiCom_mn");await wait(360);
            Lab.Require(current==Section.Downloads&&SelectedTarget?.Build=="24C69"&&downloads.Model.Total==684&&
                        downloads.Model.Included==3&&downloads.Model.Saved==1,"latest stable catalog");
            Lab.Require(downloads.Selected is {Name:"MobiCom_mn",Version:"74.0"}&&downloads.Model.View.Count==1,"one stable profile selected");
            Lab.Require(connected!.Target!.Build=="24B156"&&plan.Count==0,"stable catalog does not change the connected phone");
            await shot("newer-profile",1);
            return;
        }
        await shot("new-ios",1);
        Lab.Require(fake.newsCalls==1&&feed is {Newer:false,Fresh:true} &&diff is {Total:679},"entry checks even an unchanged public release");
        await CheckReleases();await wait(200);
        Lab.Require(fake.newsCalls==2&&diff is {Total:679},"manual check still works");
        await shot("stable",1);
        Navigate(Section.Settings);await wait(170);
        previewRelease.IsChecked=true;
        Lab.Require(preferences.Preview,"preview enabled");
        await shot("settings",1);
        Navigate(Section.Releases);await UntilPicker(()=>!ReleaseRunning,wait);
        Lab.Require(diff?.Total==681&&feed?.Newer==true&&fake.newsCalls==3,"reopening with RC enabled checks automatically");
        Lab.Require(SelectedTarget!.Build=="24B156"&&Connected&&plan.Count==0,"page check preserves download model and plan");
        await shot("news",1);
        theme("dark",false,false);
        releaseQuery.Text="мегафон";
        await wait(260);
        Lab.Require(releaseRows.Children.Count==1,"operator alias differentiated from host brand");
        await shot("news-dark",1);
        resize(505,650);releaseQuery.Text="mobicom";await wait(270);
        Lab.Require(releaseRows.Children.Count==1,"one match");
        await shot("news-small",1);
        resize(1350,870);fake.latest=true;
        await ShowRelease("MobiCom_mn");await wait(360);
        Lab.Require(current==Section.Downloads&&SelectedTarget.Build=="24C65"&&downloads.Model.Total==684&&downloads.Model.Included==3&&downloads.Model.Saved==1,"opens exactly the requested build");
        Lab.Require(downloads.Selected is {Name:"MobiCom_mn",Version:"74.0"}&&downloads.Model.View.Count==1,"one profile selected");
        Lab.Require(connected!.Target!.Build=="24B156"&&plan.Count==0,"no effect on device");
        await shot("newer-profile",1);
        fake.networkDown=true;
        Navigate(Section.Releases);await UntilPicker(()=>!ReleaseRunning,wait);
        Lab.Require(feed?.Fresh==false&&releaseCaveat.IsVisible&&!releaseDot.IsVisible,"no fresh state on connection error");
        await shot("news-offline",1);
        fake.networkDown=false;
        var pending=CheckReleases();StopVisibleCheck();await pending;
        Lab.Require(checking==null&&releaseIssue=="Проверка остановлена.","stop");
    }
}
#endif
