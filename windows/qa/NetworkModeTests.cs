#if QA
using System.Windows;
using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task TestNetworkMode(Func<int,Task> wait,Func<string,double,Task> shot,
                               Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Lab.Require(NetworkMode.IsDisconnected(0)==null&&NetworkMode.IsDisconnected(1)==true&&
            NetworkMode.IsDisconnected(2)==true&&NetworkMode.IsDisconnected(3)==false&&
            NetworkMode.IsDisconnected(4)==true&&NetworkMode.IsDisconnected(5)==null,
            "network policies, including local Wi-Fi without internet");
        Lab.Require(!Network.Observe(true)&&!Network.Observe(false)&&!Network.Local,
            "ignore isolated changes to the route");
        var model=SelectedTarget;
        var phone=connected;
        var chosen=profiles.Selected;
        var row=profiles.Model.Rows.FirstOrDefault(x=>x.Missing);
        using var test=JsonDocument.Parse(WorkerCommand.Encode(1,"probe",new{},true).WrittenMemory[..^1]);
        Lab.Require(test.RootElement.GetProperty("offline").GetBoolean(),"worker receives network restriction");
        void Change(bool down)
        {
            bool before=LocalOnly;
            Lab.Require(!Network.Observe(down)&&Network.Observe(down),"stable change confirmed");
            ApplyNetwork(before);
        }
        resize(1240,820);theme("light",false,false);
        Navigate(Section.Settings);await wait(150);
        Lab.Require(ready&&!LocalOnly&&forceOffline.IsEnabled&&forceOffline.IsChecked==false&&appCheck.IsEnabled,"automatic default");
        await shot("NetworkAuto",1);
        Change(true);await wait(70);
        Lab.Require(LocalOnly&&forceOffline.IsChecked==false&&!appCheck.IsEnabled&&
            !downloads.CloudAvailable&&!profiles.CloudAvailable&&networkZipButton.Visibility==Visibility.Collapsed&&
            !releaseClock.IsEnabled&&!preferences.ForceOffline,"connectivity loss never persisted");
        Lab.Require(row==null||!row.CanFetch,"cloud row action disabled");
        Lab.Require(connected==phone&&profiles.Selected==chosen&&model==SelectedTarget&&
            !NeedsDeviceWindow(Section.Wizard),"selection and USB stay available");
        await shot("NetworkLost",1);
        Change(false);
        Lab.Require(!LocalOnly&&appCheck.IsEnabled&&networkZipButton.IsEnabled&&model==SelectedTarget,"resumed without resetting the picker");
        forceOffline.IsChecked=true;
        await FlushSettings();
        Lab.Require(savedPreferences.ForceOffline&&LocalOnly&&!appCheck.IsEnabled&&Network.Forced,"persistent override");
        Change(true);Change(false);
        Lab.Require(LocalOnly&&Network.Forced&&forceOffline.IsChecked==true,"reconnection respects override");
        theme("dark",false,false);await shot("NetworkManual",1);
        resize(480,600);await shot("NetworkSmall",1);
        Change(true);forceOffline.IsChecked=false;
        Lab.Require(LocalOnly&&!preferences.ForceOffline,"clearing override with Wi-Fi still down");
        Change(false);await FlushSettings();
        Lab.Require(!LocalOnly&&!savedPreferences.ForceOffline&&networkZipButton.IsEnabled&&
            !LockedOffline&&profiles.Selected==chosen&&model==SelectedTarget,"manual reset and automatic return");
        Lab.Require(row==null||row.CanFetch,"same cloud row now downloadable");
    }
}
#endif
