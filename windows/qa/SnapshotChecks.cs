#if QA
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    static bool FailsSnapshot<T>(Action action) where T:Exception
    {
        try {action();return false;}
        catch(T){return true;}
    }

    async Task SnapshotChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                              Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        string filename=SnapshotStore.Location;
        if(Environment.GetEnvironmentVariable("CS_QA_HOME") is not {Length:>0} folder||
           filename!=Path.Combine(folder,"Data","ProfileSnapshot.json")||File.Exists(filename))
            throw new InvalidOperationException("QA must own a new data directory");
        Navigate(Section.Recovery);await wait(100);
        int reads=fake.reads;
        var before=plan.ToArray();
        var original=connected!;
        var sim1=original.Lines["kOne"];
        var sim2=original.Lines["kTwo"];
        var release=original.Target! with {Version="27.3",Build="24C69"};
        var beta=original.Target! with {Version="27.4",Build="24D5036h"};
        var changed=original with{Target=release,Lines=new(){
            ["kOne"]=sim1 with{Version="74.0"},
            ["kTwo"]=sim2 with{Profile="MobiCom_mn",Version="74.0"}}};
        var stamp=ProfileSnapshot.Capture(original)!;
        var now=ProfileSnapshot.Capture(changed)!;
        void Require(bool good,string name)=>Lab.Require(good,"snapshot: "+name);
        Require(stamp.IsValid()&&stamp.Model=="iPhone 17 Pro"&&stamp.SystemLabel=="iOS 27.2.1 (24B156)"&&stamp.Lines.Length==2,
            "two usable lines, public version labels");
        Require(SnapshotStore.Read()==null&&!File.Exists(filename),"no passive capture");
        var delta=ProfileSnapshot.Compare(stamp,now);
        Require(delta.Length==2&&delta[0].Outcome==LineOutcome.Version&&delta[1].Outcome==LineOutcome.Profile,
            "profile switch and version update distinguished");
        var migrated=ProfileSnapshot.Capture(original with{Target=beta})!;
        Require(migrated.SystemLabel=="iOS 27.4 beta 1 (24D5036h)"&&
            ProfileSnapshot.Compare(stamp,migrated).All(x=>x.Outcome==LineOutcome.Match),"exact beta build, profiles unchanged");
        var swapped=ProfileSnapshot.Capture(original with{Lines=new(){["kTwo"]=sim1,["kOne"]=sim2}});
        var inv=ProfileSnapshot.Compare(stamp,swapped);
        Require(inv.All(x=>x.Outcome==LineOutcome.Match&&!x.BySlot)&&inv[0].Name.Contains("SIM 2 → SIM 1")&&
            inv[1].Name.Contains("SIM 1 → SIM 2"),"different operators reordered");
        var twin=original with{Lines=new(){["kOne"]=sim1,["kTwo"]=sim1 with{Profile="MTN_cy"}}};
        var pair=ProfileSnapshot.Capture(twin);
        var changedPair=ProfileSnapshot.Capture(twin with{Lines=new(){["kOne"]=twin.Lines["kTwo"],["kTwo"]=sim1}});
        var positions=ProfileSnapshot.Compare(pair,changedPair);
        Require(positions.Length==2&&positions.All(x=>x.BySlot&&x.Outcome==LineOutcome.Profile),"same network only by slot");
        var only2=ProfileSnapshot.Capture(original with{Lines=new(){["kTwo"]=sim2,["kOne"]=sim1 with{Usable=false}}});
        var partial=ProfileSnapshot.Compare(stamp,only2);
        Require(partial is [{Outcome:LineOutcome.Match},{Outcome:LineOutcome.NotVisible}]&&only2!.Lines[0].Slot==2,
            "second SIM alone and unreadable first");
        var nextProvider=ProfileSnapshot.Capture(original with{Lines=new(){["kOne"]=sim1 with{Operator="МТС",Mcc="250",Mnc="01"}}});
        Require(ProfileSnapshot.Compare(stamp,nextProvider).All(x=>x.Outcome is LineOutcome.NotVisible or LineOutcome.DifferentLine),
            "different carrier is not a change of package");
        var floating=ProfileSnapshot.Capture(original with{Lines=new(){["kOne"]=sim1 with{Profile="Unknown"},["kTwo"]=sim2}});
        Require(floating!.IsValid()&&ProfileSnapshot.Compare(stamp,floating)[0].Outcome==LineOutcome.Unknown&&
            !floating.Lines[0].Caption.Contains("Unknown"),"unknown never treated as rollback");
        var pad=original with{Target=new("iPad13,2","J308AP","27.4","24D5036h"),Lines=new(){["kOne"]=sim1}};
        var tablet=ProfileSnapshot.Capture(pad);
        Require(tablet is {Tablet:true}&&tablet.IsValid()&&tablet.SystemLabel=="iPadOS 27.4 beta 1 (24D5036h)"&&
            ProfileSnapshot.Capture(pad with{Lines=original.Lines})==null&&
            ProfileSnapshot.Compare(stamp,tablet).All(x=>x.Outcome is LineOutcome.Current or LineOutcome.Previous),
            "iPad separated from iPhone, one cellular line");
        Require(ProfileSnapshot.Capture(original with{Target=beta with{Product="iPhone666,7"}})==null&&
            ProfileSnapshot.Capture(original with{Lines=new(){["kThree"]=sim1}})==null&&
            ProfileSnapshot.Capture(original with{Target=beta with{Version="not a version"}})==null,
            "rejects unrecognized models, slots and OS values");
        var canary="PRIVATE-MARK-890";
        var safe=ProfileSnapshot.Capture(original with{Session=canary,Context=canary,Handle=canary,Target=release with{Version="29.2",Build=canary,Hardware=canary},Lines=new(){
            ["kOne"]=sim1 with{Operator=canary,Mcc=canary,Mnc=canary,Profile=canary,Version=canary,Kind=canary,Status=canary},
            ["kTwo"]=sim2 with{Native=canary,Original=canary,History=canary}}})!;
        Require(safe.IsValid()&&safe.SystemLabel=="iOS 29.2"&&safe.Build==""&&safe.Lines[0].Network==""&&
            !JsonSerializer.Serialize(safe).Contains(canary),"no raw device fields or unknown build retained");
        SnapshotStore.Change(null,safe);
        var file=File.ReadAllText(filename);
        var opened=SnapshotStore.Read()!;
        Require(!file.Contains(canary)&&opened.Taken==safe.Taken&&safe.SameReading(opened)&&
            !file.Contains("Session")&&!file.Contains("History")&&!file.Contains("Operator")&&!file.Contains("Caption"),
            "strict stored representation and roundtrip");
        Require(FailsSnapshot<SnapshotStore.Changed>(()=>SnapshotStore.Change(null,stamp))&&
            FailsSnapshot<SnapshotStore.Changed>(()=>SnapshotStore.Change(stamp,null))&&
            File.ReadAllText(filename)==file,"stale save and delete refused");
        using(var locked=new FileStream(filename,FileMode.Open,FileAccess.Read,FileShare.None))
            Require(FailsSnapshot<IOException>(()=>SnapshotStore.Change(opened,now)),"sharing error preserves previous observation");
        Require(File.ReadAllText(filename)==file&&!File.Exists(filename+".lock"),"write guard released after sharing error");
        SnapshotStore.Change(opened,now);
        Require(SnapshotStore.Read()!.SameReading(now)&&!Directory.GetFiles(Path.GetDirectoryName(filename)!,"*.part").Any(),
            "replacement leaves no staging file");
        Require(FailsSnapshot<InvalidDataException>(()=>SnapshotStore.Change(now,now with{Lines=[now.Lines[0],now.Lines[0]]}))&&
            SnapshotStore.Read()!.SameReading(now),"repeated slot rejected without overwrite");
        SnapshotStore.Change(now,null);
        Require(!File.Exists(filename),"explicit deletion");
        foreach(var bad in new[]{"{}",file.Replace("\"Product\":","\"Product\":\"iPhone18,1\",\"Product\":"),
            file.Replace("\"Product\":","\"UnknownKey\":11,\"Product\":"),file.Replace("MegaFon_ru",canary),
            file.Replace("iPhone18,1",canary),file.Replace("CarrierPrism.profiles/1","CarrierPrism.profiles/99"),new string('x',4097)})
        {
            if(file==bad)throw new InvalidOperationException("Invalid corruption fixture");
            File.WriteAllText(filename,bad);
            try {SnapshotStore.Change(null,stamp);throw new InvalidOperationException("unexpected replacement");}
            catch(Exception e) when(e is JsonException or InvalidDataException){}
            Require(File.ReadAllText(filename)==bad,"unrecognized JSON preserved "+bad.Length);
        }
        File.Delete(filename);
        ActionButton Button(string text)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==text);
        bool Has(string text)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(text));
        bool HasButton(string text)=>BookVisual<ActionButton>(sheet).Any(b=>AutomationProperties.GetName(b)==text);
        void Set(CatalogData? data){connected=data;PaintConnection();RenderRecovery();UpdateAccess();}
        resize(1240,880);
        click(openSnapshot);await wait(110);
        Require(Has("Tele2_ru 73.0")&&Has("MegaFon_ru 73.0")&&HasButton("Сохранить снимок")&&!HasButton("Удалить")&&
            !File.Exists(filename),"preview, no implicit save");
        await shot("snapshot-preview",1);
        click(Button("Сохранить снимок"));await wait(80);
        Require(!sheet.Active&&SnapshotStore.Read()!.SameReading(stamp),"first user save");
        Set(changed);
        click(openSnapshot);await wait(120);
        Require(Has("Изменился профиль")&&Has("Изменилась версия")&&Has("MobiCom_mn 74.0")&&Has("iOS 27.3 (24C69)"),
            "visible line changes after upgrade");
        await shot("snapshot-after",1);
        var exact=ProfileSnapshot.Examples(stamp,now,delta[1])!.Value;
        Require(exact.Left.Id=="MegaFon_ru@73.0"&&exact.Right.Id=="MobiCom_mn@74.0"&&
            new ProfileComparison(exact.Left,exact.Right).Differences==17&&
            new ProfileComparison(exact.Left with{DeviceEvidence=null},exact.Right).Differences==15,"exact public guide pair");
        Require(Has("Различий в гиде   17 из 34")&&Has("По данным гида различий нет"),"two guide summaries");
        var badBoard=ProfileSnapshot.Capture(changed with{Target=release with{Hardware="V999AP"}});
        var oldName=ProfileSnapshot.Capture(original with{Lines=new(){["kOne"]=sim1 with{Version="98.7"}}});
        var stock=ProfileSnapshot.Capture(original with{Lines=new(){["kOne"]=sim1 with{Profile="MTN_cy",Version="72.0"}}});
        Require(ProfileSnapshot.Examples(stamp,badBoard,delta[1])==null&&
            ProfileSnapshot.Examples(oldName,now,ProfileSnapshot.Compare(oldName,now)[0])==null&&
            ProfileSnapshot.Examples(stock,now,ProfileSnapshot.Compare(stock,now)[0])==null&&
            ProfileSnapshot.Examples(stamp,stamp,ProfileSnapshot.Compare(stamp,stamp)[0])==null&&
            ProfileSnapshot.Examples(stamp,tablet,delta[0])==null,
            "wrong board, missing version, included bundle, identical pair and other model have no inferred values");
        click(Button("Сравнить по гиду · SIM 2"));await wait(100);
        Require(sheet.Title=="Сравнение профилей"&&Has("Различий   17 из 34")&&Has("Примеры гида")&&
            Has("Файлы с устройства не считывались"),"reference values are labelled as examples");
        var selected=BookVisual<ComboBox>(sheet).Select(x=>x.SelectedItem?.ToString()??"").ToArray();
        Require(selected.Length==2&&selected[0]=="MegaFon_ru 73.0 · iOS 27.2.1 (24B156)"&&
            selected[1]=="MobiCom_mn 74.0 · iOS 27.3 (24C69)","package, version and build retained in comparison");
        await shot("snapshot-compare",1);
        click(Button("К снимку"));await wait(120);
        click(Button("Сравнить по гиду · SIM 1"));await wait(120);
        Require(Has("Различий   0 из 33")&&HasButton("Показать все значения"),"stable settings across release versions");
        click(Button("К снимку"));await wait(90);
        click(Button("Номер в iMessage"));await wait(90);
        Require(Has("24 часов")&&Has("международные SMS")&&Has("не переключайте"),"iMessage activation guidance");
        click(Button("К снимку"));await wait(120);
        click(Button("Заменить"));await wait(80);
        Require(sheet.Title=="Заменить снимок?","replace requires confirmation");
        sheet.Dismiss();await wait(80);
        Require(SnapshotStore.Read()!.SameReading(stamp),"cancel keeps former data");
        click(openSnapshot);await wait(80);click(Button("Заменить"));await wait(80);
        Set(original);sheet.ChooseForLab();await wait(110);
        Require(sheet.Title=="Данные изменились"&&SnapshotStore.Read()!.SameReading(stamp),"changed reading blocks stale acceptance");
        sheet.Dismiss();await wait(100);
        Set(twin);theme("dark",false,false);resize(510,694);await wait(160);
        click(openSnapshot);await wait(120);
        Require(Has("Сверьте порядок SIM")&&Has("по позиции SIM"),"dual carrier hint");
        await shot("snapshot-narrow",1.3);
        sheet.Dismiss();await wait(90);
        Set(pad);click(openSnapshot);await wait(120);
        Require(Has("другая модель")&&!HasButton("Номер в iMessage")&&Has("iPadOS"),"iPad comparison omits iPhone SMS");
        await shot("snapshot-pad",1.25);
        sheet.Dismiss();await wait(70);
        Set(null);resize(1070,715);await wait(80);click(openSnapshot);await wait(90);
        Require(Has("подключите устройство")&&!HasButton("Заменить")&&HasButton("Удалить"),"manage snapshot without USB");
        click(Button("Удалить"));await wait(90);
        Require(sheet.Title=="Удалить снимок?","delete requires confirmation");
        sheet.ChooseForLab();await wait(100);
        Require(!File.Exists(filename)&&!sheet.Active,"offline deletion approved");
        Set(original);adapterUncertain=true;
        click(openSnapshot);await wait(100);
        Require(!HasButton("Сохранить снимок"),"uncertain operation cannot save");
        sheet.Dismiss();adapterUncertain=false;
        Set(original);theme("light",false,false);resize(1230,860);await wait(200);
        await shot("snapshot-entry",1);
        Require(reads==fake.reads&&plan.SequenceEqual(before)&&!writing&&decision==""&&fake.answer=="",
            "no device request, approval or installation plan");
    }
}
#endif
