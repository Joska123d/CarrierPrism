#if QA
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task WatchTests(Func<int,Task> wait,Func<string,double,Task> shot,Action<string,bool,bool> theme,Action<double,double> resize,Action<ActionButton> click)
    {
        var before=new Firmware("iPhone18,1","V53AP","27.2.1","24B156");
        var target=new Firmware(before.Product,before.Hardware,"27.3","24C69");
        var list=JsonSerializer.Deserialize<ReleaseFocus[]>(EvidenceSample,JsonFormat.Options)!;
        Lab.Require(ReleaseFocus.Valid(list,true)&&!ReleaseFocus.Valid(list,false),"watched data belongs to a comparison");
        var m=list.Single(x=>x.Name=="MTN_cy");
        Lab.Require(m.Pair&&m.Parts.Any(x=>x.Label=="carrier.plist")&&m.Sections!.SequenceEqual(new[]{0,3,7,8,9})&&m.Different.Length==0,"APN section differs without invented service switch");
        Lab.Require(list.Single(x=>x.Name=="VimpelCom_ru").Old.CanLocate&&!list.Single(x=>x.Name=="VimpelCom_ru").Pair,"one missing side can be located");
        Lab.Require(!ReleaseFocus.Valid([m,m with{Name="mtn_CY"}],true)&&
                !ReleaseFocus.Valid([m with{Sections=[19]}],true)&&!ReleaseFocus.Valid([m with{Old=m.New}],true)&&
                !ReleaseFocus.Valid([m with{Name="x/path"}],true)&&!ReleaseFocus.Valid([m with{New=m.New with{Version="0.0"}}],true),
                "reject ambiguous, invalid, contradictory and placeholder evidence");
        var noProof=new ReleaseSample("missing",m.New.Version);
        var unchanged=m with{New=m.Old,Sections=[]};
        Lab.Require(!unchanged.Differs&&unchanged.Pair&&unchanged.Parts.Length==0,"identical inspected bytes");
        var facts=m.Old.Evidence!.Facts.ToArray();facts[0]=1;facts[1]=2;
        var partial=m with{New=m.New with{Evidence=m.New.Evidence! with{Facts=facts}}};
        Lab.Require(partial.Different.SequenceEqual(new[]{1}),"never compare unspecified values as off");
        var unverified=m with{Old=noProof,Sections=null};
        Lab.Require(!unverified.Pair&&!unverified.Differs,"missing is neither match nor difference");
        Lab.Require(list.Last().NumberChanged&&!list.Last().Pair,"a new version stays visible when files are missing");
        SetReleaseOptions(false,false);
        Navigate(Section.Releases);await wait(300);
        foreach(var item in list)favorites.Add(item.Name);
        var pair=new ReleaseDiff(target,before,list.Length,list.Length,true,
            list.Select(x=>new PackageChange(x.Name,x.Old.Version!,x.New.Version!,"newer")).ToArray(),[],
            FilesCompared:0,FilesUnknown:0){Watch=list};
        Lab.Require(pair.Matches(before,target,true),"production contract accepted");
        chosenPair=pair;RenderReleases();ShowChanges();await wait(160);
        StackPanel Pane()=>(StackPanel)((Border)watchPane.Children[0]).Child;
        foreach(string language in new[]{"ru","en"})
        {
            Locale.SetLanguage(language);
            theme(language=="ru"?"light":"dark",false,false);
            resize(language=="ru"?1150:745,720);await wait(170);
            chosenPair=pair;watchOpen=false;RenderFocus(pair,true);ShowChanges();watchPane.BringIntoView();await wait(160);
            var prior=plan.Count;
            click((ActionButton)Pane().Children[0]);await wait(190);
            watchPane.BringIntoView();await wait(130);
            Lab.Require(watchOpen&&Pane().Children.OfType<ActionButton>().Count()==7,"summary, local recheck and five relevant rows "+language);
            var row=Pane().Children.OfType<ActionButton>().First(b=>b.Content is Grid g&&g.Children[0] is StackPanel s&&s.Children[0] is TextBlock t&&t.Text=="MTN_cy");
            await shot("my-profiles-"+language,1);
            click(row);await wait(170);
            Lab.Require(sheet.Active&&!sheet.Critical&&sheet.Title=="MTN_cy","review with no confirmation "+language);
            await shot("my-files-"+language,1);
            sheet.Dismiss();await wait(140);
            click((ActionButton)Pane().Children[0]);await wait(160);
            Lab.Require(!watchOpen&&prior==plan.Count&&Pane().Children.OfType<ActionButton>().Count()==1,"second activation closes and preserves plan "+language);
            click(row);await wait(120);
            Lab.Require(!sheet.Active,"detached command is inert "+language);
        }
    }
    // Generated from two public catalog fixtures. No paths or device records.
    const string EvidenceSample="""
[{"name":"MobiCom_mn","old":{"version":"73.0","state":"checked","evidence":{"files":{"Info.plist":"b2df9b0a2f99ecb5531573d13677fc1aeb87eb509583806265b438306ea6ad9a","carrier.plist":"2ed50b96899f95dd555722061e00697556d4c696149525e092589bdc17943469","overrides_V53_V54_V57.der.pri":"e188ac9f226579bbd4c6a6b478dbb8dbe35fd615f3c60c5e78e76a39f85208f8","overrides_V53_V54_V57.plist":"fcad420d011323923bd186e2a092e1dabf1cf0feffaead3754970a66ab88845e","profile.mobileconfig":"22658c9a94cb701afa02996269b626b36ec4877d730d526ce8aa3230803d1d57","signatures/common.plist":"3c57ae6c7c0f4340ad73486447af3fe928b14976dbaa67570c5877efa66f0d0e","signatures/overrides_V53_V54_V57.plist":"6ec6df7d949efd59c8293b1e571dc051ab59c21c2d6751935efe0b75696a4817"},"facts":[0,1,0,1,5,5,0,0,0,0,0]}},"new":{"version":"74.0","state":"checked","evidence":{"files":{"Info.plist":"b248dbbf9f74131ede839b04db7585e079b764c447946557e5cfb164f111f750","carrier.plist":"2ed50b96899f95dd555722061e00697556d4c696149525e092589bdc17943469","overrides_V53_V54_V57.der.pri":"e188ac9f226579bbd4c6a6b478dbb8dbe35fd615f3c60c5e78e76a39f85208f8","overrides_V53_V54_V57.plist":"fcad420d011323923bd186e2a092e1dabf1cf0feffaead3754970a66ab88845e","profile.mobileconfig":"22658c9a94cb701afa02996269b626b36ec4877d730d526ce8aa3230803d1d57","signatures/common.plist":"dcf502605072ed15c80be5f21277684b20d45ffb1e4971417b8ea1dda69f73c7","signatures/overrides_V53_V54_V57.plist":"82750dc711ee2cf580eec3bd69728ddf8b64803c6d681f1f72c052d6875bb778"},"facts":[0,1,0,1,5,5,0,0,0,0,0]}},"sections":[]},{"name":"MTN_cy","old":{"version":"73.0","state":"checked","evidence":{"files":{"Info.plist":"8ac09673f19bcf54fe5ae1c9df68a484e092752d144833c447656b1ec42e39bd","carrier.plist":"8cc725eeda01d73624319764db7dbf52eca7b40652bf76a83d324eb2216bb455","overrides_V53_V54_V57.der.pri":"fbc8eb0af8875c6ece7aa113eb6abe4b88a58dafaceea2477690e7dd5b57aff1","overrides_V53_V54_V57.plist":"58c6bf5732602a9cd5c4d414f08ee18f3a39b63de90ddfd98a36dae8ad8a3d4c","signatures/common.plist":"6c09cc929c0fa2b0afc5df56e714eaba54d547e5bc7c0234faa57860b0eeeab0","signatures/overrides_V53_V54_V57.plist":"a7e1082ec8e1af6ba925971a223af69632f946e1a0e209b081fdbb3e8ba151b0"},"facts":[0,1,0,0,3,3,0,0,1,0,0]}},"new":{"version":"74.0","state":"checked","evidence":{"files":{"Info.plist":"f01bea33ffc7ee67d7703ca1e00b348131314efc3d4822978af2e05bfc686ad6","carrier.plist":"377fc825bcf4a5b1ae26fa72b9bdea2a648f47773cd4b2b16a06cbf6f8ef5fc7","overrides_V53_V54_V57.der.pri":"fbc8eb0af8875c6ece7aa113eb6abe4b88a58dafaceea2477690e7dd5b57aff1","overrides_V53_V54_V57.plist":"58c6bf5732602a9cd5c4d414f08ee18f3a39b63de90ddfd98a36dae8ad8a3d4c","signatures/common.plist":"c392d3073a8faf27bbf43b29bd833f5acdb1a0937e248658c6b7770f46722a50","signatures/overrides_V53_V54_V57.plist":"68b1083fb13647065116f137706348f79a0e4ebfe6178be17a1a0e6b53790f6b"},"facts":[0,1,0,0,3,3,0,0,1,0,0]}},"sections":[0,3,7,8,9]},{"name":"MegaFon_ru","old":{"version":"73.0","state":"checked","evidence":{"files":{"Info.plist":"442311ea759ae7fac96e5479f6ed111db035f3a42419c9a01df136f211b2a1c4","carrier.plist":"5753051bfb03900dcaae8110e886ba4a9d63b5940fd022d5c8d3ed6f80479dd1","signatures/common.plist":"e78f9791cf74636149ff8543eccb725120b85fec532e12d7ca97276b6fa36f21","supported_devices.plist":"e979407d2b3e0615999efa27646b8169a46f005468c5b804c5c0fa3ca1771b4a"},"facts":[1,1,0,2,3,3,1,0,0,8,6]}},"new":{"version":"74.0","state":"checked","evidence":{"files":{"Info.plist":"5ede5b32d8a7e4b600f27b2cec2eaca7cd6c2de58e40d30b90eef6118cfd9fce","carrier.plist":"5753051bfb03900dcaae8110e886ba4a9d63b5940fd022d5c8d3ed6f80479dd1","signatures/common.plist":"5bcb0ee48e3ccd28304107f5c8cec7d3ad7ec48b0efd5e8b99b194ed4b551d0a","supported_devices.plist":"e979407d2b3e0615999efa27646b8169a46f005468c5b804c5c0fa3ca1771b4a"},"facts":[1,1,0,2,3,3,1,0,0,8,6]}},"sections":[]},{"name":"Tele2_ru","old":{"version":"73.0","state":"checked","evidence":{"files":{"Info.plist":"a363648736cc96b90421b09c121b913638a9eca536f697077c3c47bba5c66d33","carrier.plist":"082bc7f8c69a1041906d8fc01c296e57c33f03f7cde27085132147e594fe7a18","signatures/common.plist":"eb027ea56bbe4ecb103a05844e28066a4b0e6bf2b32128e12ee51b80ff66c149","supported_devices.plist":"e979407d2b3e0615999efa27646b8169a46f005468c5b804c5c0fa3ca1771b4a"},"facts":[0,0,0,0,3,3,0,0,0,0,0]}},"new":{"version":"74.0","state":"checked","evidence":{"files":{"Info.plist":"cbeb18b47f04235c1fc7969218c45cabd7dddb41c00aaad4f01103462eb4b7db","carrier.plist":"082bc7f8c69a1041906d8fc01c296e57c33f03f7cde27085132147e594fe7a18","signatures/common.plist":"f4e5b9aa355eaea376a4c586c611a5cc60424d23e0a00ead5a08f9c4ee39151d","supported_devices.plist":"e979407d2b3e0615999efa27646b8169a46f005468c5b804c5c0fa3ca1771b4a"},"facts":[0,0,0,0,3,3,0,0,0,0,0]}},"sections":[]},{"name":"VimpelCom_ru","old":{"version":"73.0","state":"missing"},"new":{"version":"74.0","state":"checked","evidence":{"files":{"Info.plist":"09514037034aaac29be760a2540ce088250ea4ae28192bc2dd7517db34d1dda8","carrier.plist":"37fe721376c131850afb73015ab4b5324de4dc55101743fe764db268800ede09","signatures/common.plist":"7e018a8625fb9e93d20d1a5d3c87cd223b5ffc5db08510f33db694b63293a0a4","supported_devices.plist":"e979407d2b3e0615999efa27646b8169a46f005468c5b804c5c0fa3ca1771b4a"},"facts":[1,1,0,0,3,3,0,0,0,8,6]}},"sections":null}]
""";
}
#endif
