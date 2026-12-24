#if QA
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Text.Json;

namespace CarrierSelector;

internal sealed partial class Demo
{
    internal int setupDownloads;
    internal CatalogData? setupView;
    internal bool refusedDownload;
    internal DownloadResult SetupDownload(object? args)
    {
        if(Environment.GetEnvironmentVariable("TEST_MODE") is not ("wizard" or "handbook")||setupView==null)
            throw new InvalidOperationException("No transfer outside the catalog fixture");
        var input=JsonSerializer.SerializeToElement(args,JsonFormat.Options);
        string key=input.GetProperty("keys").EnumerateArray().Single().GetString()!;
        var target=setupView.Target!;
        var row=setupView.Rows.Single(r=>r.Key==key);
        setupDownloads++;
        if(refusedDownload)
            return new("failed","Ошибки проверки",target,1,0,0,0,[],[new(key,row.Name,"Ошибка подписи Apple")],0,"");
        var guide=Handbook.Exact(target)!.Find(row.Name+"@"+row.Version)!;
        var features=Handbook.Examples.Fields.Zip(guide.Values).ToDictionary(x=>x.First,x=>x.Second);
        return new("verified","Проверено",target,1,1,0,1,[row with{State="saved",Features=features}],[],256,"");
    }
}

internal sealed partial class ShellWindow
{
    async Task WizardTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Test(bool ok,string label)=>Lab.Require(ok,label);
        void Do(string id)=>click(setupActions[id]);
        void Set(CatalogData view)
        {
            demo.setupView=view;connected=view;
            plan.Clear();slot="kOne";AcceptProfiles(view);
            PaintConnection();UpdateAccess();ReportPhone(view);
        }
        async Task Transfer()
        {
            for(int i=0;i<200&&(busy||setupFetching);i++)await wait(22);
            await wait(95);Test(!busy&&!setupFetching,"transfer completes");
        }
        Test(current==Section.Wizard&&CanChange&&setupStep==0,"wizard is discoverable on launch");
        theme("light",true,false);resize(1220,843);await wait(155);
        var real=connected!;
        int readings=0;
        foreach(var snapshot in Handbook.Examples.Snapshots)
        {
            foreach(var file in snapshot.Files)
            {
                var testLine=new SimLine{Profile=file.Name,Version=file.Version,Usable=true};
                var view=GuidedSetup.VoicePreference(null,snapshot.Target,testLine);
                bool ok=snapshot.Target.Tablet?view=="":
                    file.Field("Приоритет звонков") switch
                    {
                        "Wi-Fi"=>view.Contains("предпочтителен Wi-Fi"),
                        "IMS"=>view.Contains("Указано IMS."),
                        "Сотовая сеть"=>view.Contains("Предпочтительна сотовая сеть."),
                        "Не задан"=>view.Contains("не задан"),
                        _=>view.Contains("нет точных данных")
                    };
                if(!ok||(!snapshot.Target.Tablet&&!view.Contains("пример")&&!view.Contains("нет точных данных")))
                    throw new InvalidOperationException("Wrong priority "+file.Id);
                readings++;
            }
        }
        Lab.Log($"Priority examples {readings}");
        var currentLine=new SimLine{Profile="MegaFon_ru",Version="73.0",Usable=true};
        var stored=new PackageData{Key=42.ToString("x32"),Name="MegaFon_ru",Version="73.0",Source="apple",State="saved",
            Features=new(){["Приоритет звонков"]="Сотовая сеть",["VoWiFi в роуминге"]="Выключено",
                ["Приоритет в роуминге"]="Wi-Fi"}};
        string Voice(PackageData? d,Firmware? fw=null)=>GuidedSetup.VoicePreference(
            d==null?null:new ProfileRow(d),fw??real.Target!,currentLine);
        Test(Voice(stored).Contains("на ПК")&&Voice(stored).Contains("сотовая сеть")&&
            Voice(stored).Contains("отключены звонки")&&!Voice(stored).Contains("предпочтителен Wi-Fi"),
            "actual file before example and disabled roaming before preference");
        Test(Voice(stored with{State="cloud",PreviewFacts=true}).Contains("из прошивки Apple")&&
            Voice(stored with{State="cloud",PreviewFacts=false}).Contains("пример")&&
            Voice(null).Contains("В роуминге предпочтителен Wi-Fi"),"preview, example and roaming");
        foreach(var change in new[]{stored with{State="error"},stored with{State="checking"},
            stored with{Name="Other"},stored with{Version="74.0"},stored with{Features=new(){["Приоритет звонков"]="other"}}})
            Test(Voice(change).Contains("нет точных данных"),"unverified label not presented as evidence");
        Test(Voice(null,real.Target! with{Hardware="D11AP"}).Contains("нет точных данных")&&
            Voice(null,real.Target! with{Build="24C69"}).Contains("нет точных данных"),
            "no cross-firmware fallback");
        await shot("01-start",1);
        Do("Wifi");await wait(135);
        Test(setupStep==1&&setupIdentity?.Slot=="kOne","line and purpose captured");
        var mtn=profiles.Model.Rows.First(s=>s.Name=="MTN_cy"&&!s.Bundled);
        var mobile=profiles.Model.Rows.First(s=>s.Name=="MobiCom_mn");
        Test(setupActions.ContainsKey(mtn.Key)&&!setupActions.ContainsKey(profiles.Model.Rows.First(s=>s.Name=="MTN_cy"&&s.Bundled).Key),"no older bundle substituted");
        await shot("02-selection",1);
        Do(mtn.Key);await wait(110);
        Test(setupStep==2&&plan.Count==0&&demo.setupDownloads==0,"comparison never installs or downloads a saved profile");
        await shot("03-review",1);
        Do("next");await wait(93);
        Test(plan.Count==1&&plan["kOne"]==mtn.Key&&slot=="kTwo"&&setupStep==0,"explicit second SIM");
        Do("Wifi");Do(mobile.Key);await wait(60);Do("continue");await wait(100);
        Test(sheet.Active&&plan.Count==2&&plan["kTwo"]==mobile.Key&&plan["kOne"]==mtn.Key,"two-line plan reviewed");
        await shot("04-plan",1);
        sheet.Dismiss();await wait(100);
        var ctx=setupIdentity!;
        connected=real with{Session=real.Session+"2"};
        plan.Clear();
        CommitSetup(ctx,SetupGoal.Wifi,mobile.Key,false);ShowSetup();
        Test(plan.Count==0&&!sheet.Active&&setupStep==0,"stale button ignored after USB change");
        Set(real with{Ready=false,Summary=null});
        Test(!setupActions.ContainsKey("Wifi"),"missing index stops selection");
        Set(real with{Lines=new(){{"kOne",new(){Operator="Example",Usable=true,Profile="MTS_ru",Version="73.0"}}}});
        Do("Both");
        Test(setupStep==1&&setupActions.Count<=2,"a foreign bundle cannot identify a SIM");
        Do("keep");
        var sample=Handbook.Examples.Snapshots.Single(s=>s.Target.Product=="iPhone19,3"&&s.Target.Build=="24C69");
        CatalogData Make(GuideSet guide,SimLine line)
        {
            return real with{Target=guide.Target,Lines=new(){{"kOne",line}},Rows=guide.Files.Select((f,i)=>new PackageData{
                Key=i.ToString("x32"),Name=f.Name,Version=f.Version,State="cloud",Source="apple",Eligible=true
            }).ToArray()};
        }
        var mt=new SimLine{Operator="МТС",Mcc="250",Mnc="01",Profile="MTS_ru",Version="74.0",Kind="eSIM",Status="готова",Usable=true};
        var usa=Make(sample,mt);
        Set(usa);
        theme("dark",true,false);await wait(180);
        Do("Both");await wait(100);
        var currentOptions=GuidedSetup.Options(setupIdentity!,SetupGoal.Both,profiles.Model.Rows);
        Test(currentOptions is [{Row.Name:"Vodafone_ro",Reference:true}],"MTS USA distinct Wi-Fi and 5G evidence");
        Test(!currentOptions.Any(x=>x.Row.Name=="MTS_ru"),"native is never an upgrade recommendation");
        Test(!GuidedSetup.Options(setupIdentity!,SetupGoal.Wifi,profiles.Model.Rows).Any(x=>x.Row.Name=="Telia_dk"),
            "68.0 requirement cannot silently turn into 74.0");
        var selected=currentOptions.Single().Row.Key;
        await shot("05-mts",1);
        Do(selected);await Transfer();
        Test(setupStep==2&&demo.setupDownloads==1&&plan.Count==0,"verified file can be compared after download");
        await shot("06-mts-review",1);
        resize(620,630);await wait(130);await shot("07-small",1.25);
        Do("back");Do("back");await wait(85);await shot("08-small-start",1.25);
        Set(usa with{Rows=usa.Rows.Select(r=>r.Key==selected?r with{Eligible=false}:r).ToArray()});
        Do("Both");Test(!setupActions.ContainsKey(selected),"ineligible profile withheld");Do("keep");
        resize(1240,835);
        var live=usa with{Rows=usa.Rows.Select(r=>r.State=="cloud"&&sample.Find(r.Name+"@"+r.Version) is {} f
            ?r with{PreviewFacts=true,Features=Handbook.Examples.Fields.Zip(f.Values).ToDictionary(x=>x.First,x=>x.Second)}:r).ToArray()};
        Set(live);await wait(150);
        var cloud=profiles.Model.Row(selected)!;
        Test(cloud.Preview&&cloud.CanCompare&&cloud.CanFetch&&!cloud.Available&&!PlanPermitted(cloud),
             "a verified preview is available for comparison only");
        Compare(profiles,cloud);await wait(125);
        Test(sheet.Active&&plan.Count==0&&demo.setupDownloads==1,"compare without downloading");
        await shot("11-preview",1);
        sheet.Dismiss();await wait(90);
        Set(usa);demo.refusedDownload=true;Do("Both");Do(selected);await Transfer();
        Test(plan.Count==0&&setupStep==1&&sheet.Active,"failed download cannot enter plan");
        sheet.Dismiss();demo.refusedDownload=false;await wait(90);
        ResetSetup();
        resize(1180,820);theme("light",true,false);await wait(170);
        var pad=Make(Handbook.Examples.Snapshots.First(s=>s.Target.Tablet),mt);
        Set(pad);await wait(130);
        Test(!setupActions.ContainsKey("Wifi")&&setupActions.ContainsKey("Data"),"iPad only offers data goals");
        await shot("09-tablet",1);
        Set(pad with{Lines=new(){{"kOne",mt},{"kTwo",mt}}});
        Test(!setupActions.ContainsKey("Data"),"iPad two lines gated");
        Disconnect("Нет устройства","Подключите устройство по USB.");
        lastState="empty";ShowSetup();strip.Idle("Подключите iPhone или iPad по USB.");
        await shot("10-welcome",1);
        Test(setupStep==0&&setupIdentity==null&&plan.Count==0,"disconnect forgets setup state");
        Test(demo.lastMethod!="bind"&&demo.answer=="","the wizard never authorizes a write");
    }
}
#endif
