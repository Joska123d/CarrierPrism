#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task WizardDeviceChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Require(bool ok,string text)=>Lab.Require(ok,"goals: "+text);
        bool Visible(DependencyObject host,string name)=>BookVisual<TextBlock>(host).Any(row=>row.Text.Contains(name));
        void Do(string id)=>click(setupActions[id]);
        var old=connected!;
        GuideSet Data(string product,string build)=>Handbook.Examples.Snapshots.Single(x=>x.Target.Product==product&&x.Target.Build==build);
        CatalogData Make(GuideSet guide,string active="MTS_ru",string? version=null)
        {
            var line=new SimLine{Operator="МТС",Mcc="250",Mnc="01",Profile=active,Version=version??guide.Find(active)!.Version,Kind="eSIM",Status="готова",Usable=true};
            return old with{Target=guide.Target,Lines=new(){{"kOne",line}},Rows=guide.Files.Select((f,i)=>new PackageData{
                Key=i.ToString("x32"),Name=f.Name,Version=f.Version,State="saved",Source="apple",Eligible=true,Original=true,
                Features=Handbook.Examples.Fields.Zip(f.Values).ToDictionary(x=>x.First,x=>x.Second)
            }).ToArray(),Summary=new(guide.Files.Length,guide.Files.Length,0,0)};
        }
        void Present(CatalogData view)
        {
            fake.setupView=view;connected=view;
            plan.Clear();slot="kOne";AcceptProfiles(view);
            PaintConnection();UpdateAccess();ReportPhone(view);
        }
        Navigate(Section.Wizard);
        int reads=fake.reads,count=0;
        foreach(var product in BuiltInReleases.All.Keys)
        {
            var target=new Firmware(product,"","27.3","24C69");
            bool lte=NetworkGuide.For(product)==RadioClass.LteOnly;
            foreach(var goal in Enum.GetValues<SetupGoal>())
            {
                bool allows=GuidedSetup.Allows(target,goal);
                var fields=GuidedSetup.Fields(target,goal);
                if(allows!=(fields.Length>0)||fields.Length!=fields.Distinct().Count()||
                    target.Tablet&&fields.Any(x=>x.Contains("VoWiFi")||x.Contains("звонков"))||
                    lte&&fields.Any(x=>x.Contains("5G"))||
                    !fields.All(Handbook.Examples.Fields.Contains))
                    throw new InvalidOperationException(product+" "+goal);
                count++;
            }
        }
        Require(count==325,"all 65 models, 5 goals and exact field names");
        var pad=Make(Data("iPad13,2","24D5036h"));
        theme("light",true,false);resize(1160,780);
        Present(pad);await wait(180);
        Require(!setupActions.ContainsKey("FiveG")&&!setupActions.ContainsKey("Wifi")&&
            !setupActions.ContainsKey("Both")&&setupActions.ContainsKey("Data")&&setupActions.ContainsKey("Tether")&&Visible(setupPage,"до LTE"),
            "Air 4 explains LTE and offers only data or tethering");
        var tablet=SetupSession.Capture(connected,slot)!;
        foreach(var blocked in new[]{SetupGoal.Both,SetupGoal.FiveG,SetupGoal.Wifi})
        {
            StartSetup(blocked);
            Require(setupStep==0&&GuidedSetup.Options(tablet,blocked,profiles.Model.Rows).Count==0,"can't select "+blocked+" on LTE-only iPad");
        }
        await shot("air-lte",1);
        var pro=Make(Data("iPad17,2","24C69"));
        Present(pro);await wait(180);
        Require(setupActions.ContainsKey("FiveG")&&!setupActions.ContainsKey("Both")&&
                setupActions.ContainsKey("Tether")&&!Visible(setupPage,"до LTE"),"iPad Pro has 5G without calling goals");
        Do("FiveG");await wait(80);Do("network");await wait(95);
        Require(Visible(sheet,"Модем · есть поддержка 5G")&&Visible(sheet,"Сотовых данных")&&!Visible(sheet,"Голос и данные"),
            "Cellular tablet uses data instructions");
        sheet.Dismiss();await wait(100);
        var phone=Make(Data("iPhone14,5","24C5049f"));
        Present(phone);await wait(180);
        StartSetup(SetupGoal.Data);
        Require(setupStep==0,"tablet-specific data action ignored on iPhone");
        Do("FiveG");await wait(160);
        Require(setupStep==1&&Visible(setupPage,"Отдельно добавить 5G нельзя")&&Visible(setupPage,"Vodafone_ro"),
            "iPhone 13 scope before selection");
        await shot("voice-or-5g",1);
        Do("network");await wait(110);
        Require(Visible(sheet,"iOS 27.3 beta 2 (24C5049f)")&&Visible(sheet,"A2635")&&
            Visible(sheet,"n79")&&Visible(sheet,"MTS_ru 74.0")&&Visible(sheet,"не найдено"),"exact current MTS profile from setup");
        await shot("mts-13",1);
        sheet.Dismiss();await wait(100);
        var key=profiles.Model.Rows.Single(x=>x.Name=="Vodafone_ro").Key;
        Do(key);await wait(100);
        Require(setupStep==2&&Visible(setupPage,"Приоритет звонков")&&Visible(setupPage,"VoWiFi в роуминге")&&
            Visible(setupPage,"роуминге отключены")&&Visible(setupPage,"Что учесть")&&
            setupActions["continue"].IsEnabled&&plan.Count==0,"5G preview calls out roaming impact before any plan");
        resize(1240,928);await wait(150);
        await shot("5g-review",1);
        theme("dark",true,false);resize(515,630);await wait(200);
        setupActions["continue"].BringIntoView();await wait(120);
        var rect=AtStage(setupActions["continue"]);
        Require(rect.X>=0&&rect.Right<stage.ActualWidth&&rect.Y>0&&rect.Bottom<stage.ActualHeight&&rect.Width>60,"reachable on small screens");
        await shot("small-review",1);
        var ctx=setupIdentity!;
        var actual=Data("iPhone14,5","24C5049f").Find("Vodafone_ro")!;
        var altered=actual with{Values=[..actual.Values]};
        altered.Values[Array.IndexOf(Handbook.Examples.Fields,"VoWiFi в роуминге")]="Включено";
        var notices=GuidedSetup.Notices(ctx,null,altered,"example");
        Require(notices.All(n=>!n.Text.Contains("отключены"))&&
            GuidedSetup.Notices(ctx,null,actual,"example").Count(x=>x.Key=="roaming-off")==1,
            "actual variant overrides old example and warns without a baseline");
        Require(BookVisual<ReviewPanel>(setupPage).Count()==1&&
                BookVisual<TextBlock>(setupPage).Count(t=>t.Text.Contains("роуминге отключены"))==1,"one warning panel");
        var staleKeep=setupActions["keep"];
        plan["kOne"]=key;
        click(staleKeep);
        Require(plan.GetValueOrDefault("kOne")==key&&setupStep==2,"stale discard cannot remove a new plan");
        ShowSetup();await wait(100);
        Do("keep");await wait(130);
        Require(setupStep==0&&plan.Count==0&&!sheet.Active,"decline and keep current selection");
        Present(Make(Data("iPhone14,5","24C5049f"),version:"72.0"));
        Do("Both");Do("network");await wait(130);
        Require(!Visible(sheet,"MTS_ru 74.0")&&Visible(sheet,"не прочитаны"),"never substitute a different installed version");
        sheet.Dismiss();await wait(130);
        Require(fake.reads==reads&&fake.setupDownloads==0&&plan.Count==0&&fake.answer=="","no device or transfer side effects");
    }
}
#endif
