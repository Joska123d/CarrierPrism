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
    async Task ReturnRecordChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                                  Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=fake.reads;
        var original=connected!;
        var good=original.Lines["kTwo"] with {BaselineState="saved",Original="MegaFon_ru 73.0"};
        var bad=original.Lines["kOne"] with {BaselineState="unreadable"};
        void Set(SimLine first,bool offline=false)
        {
            connected=original with{Handle=offline?"":original.Handle,Ready=!offline,Lines=new(){
                ["kOne"]=first,["kTwo"]=good}};
            PaintConnection();RenderRecovery();UpdateAccess();
        }
        bool Has(string value)=>BookVisual<TextBlock>(restoreChoices).Any(t=>t.Text.Contains(value));
        resize(1240,880);
        Navigate(Section.Recovery);
        Set(bad);await wait(100);
        chosenLines["kOne"].IsChecked=true;
        await shot("record-unreadable",1);
        Lab.Require(Has("не читается")&&Has("MegaFon_ru 73.0")&&!repairs["restore"].IsEnabled,
                    "damaged baseline cannot be mistaken for missing");
        chosenLines["kTwo"].IsChecked=true;
        Lab.Require(!repairs["restore"].IsEnabled,"do not silently reduce invalid selection");
        chosenLines["kOne"].IsChecked=false;
        Lab.Require(repairs["restore"].IsEnabled,"other saved profile can be checked");
        Set(bad with{BaselineState="missing"});await wait(75);
        chosenLines["kOne"].IsChecked=true;
        Lab.Require(Has("прежние записи")&&repairs["restore"].IsEnabled,"legacy recovery remains accessible");
        Set(bad with{BaselineState="incomplete",Original="Unknown 73.0"});await wait(70);
        Lab.Require(Has("оператор не определён"),"general record explained");
        theme("dark",false,false);resize(590,705);
        Set(bad with{BaselineState="saved",Original="Tele2_ru 73.0",
            HistoryState="pending",History="Предыдущая операция не подтверждена."});
        chosenLines["kOne"].IsChecked=true;
        repairs["restore"].BringIntoView();await wait(220);
        Lab.Require(!repairs["restore"].IsEnabled&&repairs["reset"].IsEnabled&&Has("Исход предыдущей операции неизвестен")&&
                    Has("Обновите данные по USB")&&repairScope.Text.Contains("SIM 1")&&
                    !repairScope.Text.Contains("SIM 2")&&repairScope.Text.Contains("USB"),
                    "repeating a pending transfer blocked, reset remains separate");
        await shot("record-pending",1);
        Set(bad with{BaselineState="unchecked",Identified=true,Usable=false},true);
        await wait(100);
        Lab.Require(Has("не проверялась")&&!chosenLines.ContainsKey("kOne")&&repairs.Values.All(x=>!x.IsEnabled),
                    "offline observation stays visible without actions");
        Lab.Require(fake.reads==reads&&!busy&&!sheet.Active,"no operation or background device reading");
    }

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
        Require(positions.Length==4&&positions.All(x=>x.Before==null||x.After==null),"same network requires manual association");
        var only2=ProfileSnapshot.Capture(original with{Lines=new(){["kTwo"]=sim2,["kOne"]=sim1 with{Usable=false,Identified=false}}});
        var partial=ProfileSnapshot.Compare(stamp,only2);
        Require(partial is [{Outcome:LineOutcome.Match},{Outcome:LineOutcome.NotVisible}]&&only2!.Lines[0].Slot==2,
            "second SIM alone and unreadable first");
        foreach(bool? known in new bool?[]{null,true})
        {
            var lines=ProfileSnapshot.Capture(original with{Lines=new(){
                ["kOne"]=sim1 with{Usable=false,Identified=known},["kTwo"]=sim2}});
            Require(known==true?lines?.Lines.Length==2:lines?.Lines is [{Slot:2}],
                "read-only line retained only when explicitly identified "+(known?.ToString()??"missing"));
        }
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
        var link=Path.Combine(folder,"ещё одно имя.json");
        Require(CreateHardLinkW(link,filename,IntPtr.Zero),"test alias in private fixture");
        try
        {
            Require(FailsSnapshot<AdapterFiles.RedirectedPath>(()=>SnapshotStore.Read()),
                "shared snapshot does not appear as a trusted local record");
            Require(FailsSnapshot<AdapterFiles.RedirectedPath>(()=>SnapshotStore.Change(opened,now)),
                "replacement under shared name refused");
            Require(FailsSnapshot<AdapterFiles.RedirectedPath>(()=>SnapshotStore.Change(opened,null)),
                "deletion under shared name refused");
            Require(File.ReadAllText(filename)==file&&File.ReadAllText(link)==file&&!File.Exists(filename+".lock"),
                "both names and original bytes preserved without orphan lock");
        }
        finally { File.Delete(link); }
        Require(SnapshotStore.Read()!.SameReading(opened),"ordinary name usable after alias removal");
        SnapshotStore.Change(opened,now);
        Require(SnapshotStore.Read()!.SameReading(now)&&!Directory.GetFiles(Path.GetDirectoryName(filename)!,"*.part").Any(),
            "replacement leaves no staging file");
        Require(FailsSnapshot<InvalidDataException>(()=>SnapshotStore.Change(now,now with{Lines=[now.Lines[0],now.Lines[0]]}))&&
            SnapshotStore.Read()!.SameReading(now),"repeated slot rejected without overwrite");
        SnapshotStore.Change(now,null);
        Require(!File.Exists(filename),"explicit deletion");
        var silent=0;
        var cases=0;
        foreach(var layer in new[]{"root","sim"})
        {
            var computed=layer=="root"?new[]{"Model","Tablet","SystemLabel"}:new[]{"Known","Operator","Caption"};
            var mandatory=layer=="root"?new[]{"Format","Taken","Product","Version","Build","HasReference","Lines"}:
                new[]{"Slot","Network","Profile","Version"};
            foreach(var key in computed.Concat(mandatory))
            {
                var doc=System.Text.Json.Nodes.JsonNode.Parse(file)!.AsObject();
                var obj=layer=="root"?doc:doc["Lines"]![0]!.AsObject();
                if(computed.Contains(key))obj[key]=canary;
                else Require(obj.Remove(key),"fixture removed "+key);
                var encoded=doc.ToJsonString();
                File.WriteAllText(filename,encoded);
                try {SnapshotStore.Read();silent++;Lab.Log("accepted unexpected property shape "+key);}
                catch(Exception e)when(e is InvalidDataException or JsonException){}
                cases++;
                Require(File.ReadAllText(filename)==encoded,"schema failure leaves original bytes");
            }
        }
        Require(cases==17&&silent==0,"reject ignored or omitted properties "+silent+" / "+cases);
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
        var partialRead=original with{Handle="",Ready=false,Lines=new(){
            ["kOne"]=sim1 with{Usable=false,Identified=true,Profile="Unknown"},
            ["kTwo"]=sim2 with{Usable=false,Identified=true}}};
        Set(partialRead);
        click(openSnapshot);await wait(110);
        Require(Has("только просмотр")&&Has("MegaFon_ru 73.0")&&Has("Профиль не распознан")&&
            HasButton("Сохранить снимок")&&!CanChange&&CurrentSnapshot() is {Lines.Length:2} seen&&
            !seen.Lines[0].Known&&seen.Lines[1].Known,"no catalog required for a privacy-safe observation");
        await shot("snapshot-readonly",1);
        sheet.Dismiss();await wait(90);
        Require(ProfileSnapshot.Capture(pad with{Handle="",Lines=new(){["kOne"]=sim1 with{Identified=true,Usable=false}}})
            is {Tablet:true,Lines.Length:1},"read-only iPad can keep a snapshot without a return package");
        Require(ProfileSnapshot.Capture(partialRead with{Lines=new(){["kOne"]=sim1 with{Identified=false,Usable=true}}})==null,
            "ambiguous identity wins over a stale permission");
        Set(original);
        click(openSnapshot);await wait(110);
        Require(Has("Tele2_ru 73.0")&&Has("MegaFon_ru 73.0")&&HasButton("Сохранить снимок")&&!HasButton("Удалить")&&
            !File.Exists(filename),"preview, no implicit save");
        await shot("snapshot-preview",1);
        click(Button("Сохранить снимок"));await wait(80);
        click(Button("Сохранить"));await wait(100);
        bool KeepsOriginal()=>SnapshotTimeline.Open().Book.Items.Single().Seen.SameReading(stamp);
        Require(sheet.Active&&KeepsOriginal()&&!File.Exists(filename),"first explicit save only to history");
        sheet.Dismiss();await wait(90);
        Set(changed);
        click(openSnapshot);await wait(120);
        Require(Has("Другой профиль")&&Has("Изменилась версия")&&Has("MobiCom_mn 74.0")&&Has("iOS 27.3 (24C69)"),
            "visible line changes after upgrade");
        await shot("snapshot-after",1);
        var exact=ProfileSnapshot.Examples(stamp,now,delta[1])!.Value;
        var observedPair=new ProfileComparison(exact.Left,exact.Right);
        var center=observedPair.Groups.SelectMany(g=>g.Items).Single(f=>f.Name=="Адрес центра MMS");
        Require(exact.Left.Id=="MegaFon_ru@73.0"&&exact.Right.Id=="MobiCom_mn@74.0"&&
            !center.Changed&&observedPair.VisibleChange(center)&&
            FieldReading.For(exact.Left,center.Name,center.Left).Secondary=="http://mmsc:8002 · 307\u202f200 Б"&&
            FieldReading.For(exact.Right,center.Name,center.Right).Secondary=="http://mms · 307\u202f200 Б"&&
            observedPair.Differences==18&&new ProfileComparison(exact.Left with{DeviceEvidence=null},exact.Right).Differences==16,
            "exact guide pair includes a different MMSC at the same size limit");
        var priorLeft=exact.Left with{FieldBasis=null};
        var priorRight=exact.Right with{FieldBasis=null};
        Require(new ProfileComparison(priorLeft,priorRight).Differences==17&&
            new ProfileComparison(priorLeft with{DeviceEvidence=null},priorRight).Differences==15,"legacy guide pair");
        Require(Has("Различий в гиде   18 из 34")&&Has("По данным гида различий нет"),"two guide summaries");
        foreach(var matched in Handbook.Matches)
        {
            var witness=matched.Target.Tablet?pad:original;
            var target=matched.Target;
            Require(ProfileSnapshot.Capture(witness with{Target=target})?.ReferenceSet()==matched&&
                ProfileSnapshot.Capture(witness with{Target=target with{Hardware="X00AP"}}) is {HasReference:false} mismatched&&
                mismatched.ReferenceSet()==null,"matched observation still requires an exact board "+target.Product+"/"+target.Build);
        }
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
        Require(sheet.Title=="Сравнение профилей"&&Has("Различий   18 из 34")&&Has("Примеры гида")&&
            Has("Файлы с устройства не считывались"),"reference values are labelled as examples");
        var selected=BookVisual<ComboBox>(sheet).Select(x=>x.SelectedItem?.ToString()??"").ToArray();
        Require(selected.Length==2&&selected[0]=="MegaFon_ru 73.0 · iOS 27.2.1 (24B156)"&&
            selected[1]=="MobiCom_mn 74.0 · iOS 27.3 (24C69)","package, version and build retained in comparison");
        await shot("snapshot-compare",1);
        var explain=BookVisual<TextBox>(sheet).Single(t=>t.Name=="SearchBox");
        explain.Text="ChildSAs";await wait(95);
        Require(Has("ChildSAs")&&Has("В пояснениях")&&Has("Различий   18 из 34"),"deep search preserves comparison count");
        await shot("snapshot-notes",1);
        explain.Clear();await wait(84);
        Require(!Has("В пояснениях")&&Has("Различий   18 из 34"),"search reset hides automatic detail");
        click(Button("К снимку"));await wait(120);
        click(Button("Сравнить по гиду · SIM 1"));await wait(120);
        Require(Has("Различий   0 из 33")&&HasButton("Показать все значения"),"stable settings across release versions");
        click(Button("К снимку"));await wait(90);
        click(Button("Номер в iMessage"));await wait(90);
        Require(Has("24 часов")&&Has("международные SMS")&&Has("не переключайте"),"iMessage activation guidance");
        Require(Has("детализацию каждой SIM")&&Has("отдельно FaceTime")&&Has("недоступны и по почте")&&
            Has("не останавливает проверку номера")&&Has("не подтверждает активацию")&&Has("не меняет эти настройки"),
            "repeated verification charges, two SIMs, delivery and email are different");
        Require(Has("В первые сутки после замены SIM или eSIM")&&Has("может ограничить приём и отправку SMS")&&
            Has("входящие и исходящие международные SMS")&&Has("внутри страны не проверяет международную связь"),
            "partial SMS restrictions depend on the operator and differ from the Apple waiting time");
        await shot("activation-steps",1);
        click(Button("К снимку"));await wait(120);
        click(Button("Сохранить снимок"));await wait(80);
        Require(sheet.Title=="Новый снимок","save requires choice of label");
        sheet.Dismiss();await wait(80);
        Require(KeepsOriginal(),"cancel keeps former data");
        Set(partialRead);click(openSnapshot);await wait(100);
        Require(Has("Tele2_ru 73.0")&&Has("MegaFon_ru 73.0")&&Has("Профиль не распознан"),"partial read keeps both original lines");
        click(Button("Сохранить снимок"));await wait(100);
        Require(Has("Предыдущие снимки сохранятся"),"incomplete append is annotated");
        await shot("snapshot-loss",1);
        sheet.Dismiss();await wait(80);
        Require(KeepsOriginal(),"aborted partial update keeps complete snapshot");
        Set(original with{Lines=new(){["kTwo"]=sim1,["kOne"]=sim2}});
        click(openSnapshot);await wait(90);
        Require(Has("SIM 1 → SIM 2")&&Has("SIM 2 → SIM 1"),"a simple swap does not lose either profile");
        sheet.Dismiss();await wait(90);
        Set(original with{Lines=new(){["kOne"]=sim1}});
        click(openSnapshot);await wait(90);
        Require(Has("SIM 2")&&Has("MegaFon_ru 73.0"),"a temporarily missing line is named before append");
        sheet.Dismiss();await wait(90);
        Set(changed);
        click(openSnapshot);await wait(80);click(Button("Сохранить снимок"));await wait(80);
        Set(original);sheet.ChooseForLab();await wait(110);
        Require(sheet.Title=="Данные изменились"&&KeepsOriginal(),"changed reading blocks stale acceptance");
        sheet.Dismiss();await wait(100);
        Set(twin);theme("dark",false,false);resize(510,694);await wait(160);
        click(openSnapshot);await wait(120);
        Require(Has("Сопоставьте линии вручную")&&HasButton("Сопоставить вручную"),"dual carrier hint");
        await shot("snapshot-narrow",1.3);
        sheet.Dismiss();await wait(90);
        Set(pad);click(openSnapshot);await wait(120);
        Require(Has("Другая модель")&&!HasButton("Номер в iMessage")&&Has("iPadOS"),"iPad comparison omits iPhone SMS");
        await shot("snapshot-pad",1.25);
        sheet.Dismiss();await wait(70);
        Set(null);resize(1070,715);await wait(80);click(openSnapshot);await wait(90);
        Require(Has("Нет свежего чтения")&&!HasButton("Сохранить снимок")&&HasButton("Все снимки"),"manage snapshot without USB");
        click(Button("Все снимки"));await wait(90);
        click(Button("Удалить снимок 1"));await wait(90);
        Require(sheet.Title=="Удалить из истории?","delete requires confirmation");
        sheet.ChooseForLab();await wait(100);
        Require(SnapshotTimeline.Open().Book.Items.Length==0,"offline deletion approved");
        sheet.Dismiss();await wait(100);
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
