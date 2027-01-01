#if QA
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task VerifyWatchCoverage(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ActionButton> click)
    {
        SetReleaseOptions(false,false);
        Navigate(Section.Releases);resize(920,770);await wait(300);
        var original=connected!;
        int reads=demo.readAttempts;
        var keep=plan.ToArray();
        var before=new Firmware("iPhone18,1","V53AP","27.2.1","24B156");
        var target=new Firmware(before.Product,before.Hardware,"27.3","24C69");
        var candidates=JsonSerializer.Deserialize<ReleaseFocus[]>(EvidenceSample,JsonFormat.Options)!;
        var baseFile=candidates.Single(r=>r.Name=="MTN_cy");
        var t2=candidates.Single(r=>r.Name=="Tele2_ru");
        var same=baseFile with{New=baseFile.Old,Sections=[]};
        var fresh=baseFile with{Name="MobiCom_mn",Old=new("absent"),Sections=null};
        var removed=baseFile with{Name="VimpelCom_ru",New=new("absent"),Sections=null};
        var uncertain=removed with{New=new("incomplete")};
        var stats=baseFile.Old.Evidence!.Facts.ToArray();stats[0]=stats[0]==1?2:1;
        var inconsistent=same with{New=same.New with{Evidence=same.New.Evidence! with{Facts=stats}}};
        Lab.Require(!ReleaseFocus.Valid([inconsistent],true)&&ReleaseFocus.Valid([same],true)&&
                !ReleaseFocus.Valid([fresh with{New=new("absent")}],true),"WATCH invariant rejects impossible content and phantom item");
        foreach(string value in new[]{"73","073.0","73.000000000.0.0.0.0"})
        {
            var number=same with{Old=same.Old with{Version="73.0"},New=same.New with{Version=value}};
            var filesChanged=baseFile with{Old=baseFile.Old with{Version="73.0"},New=baseFile.New with{Version=value}};
            Lab.Require(ReleaseFocus.Valid([number],true)&&!number.Differs&&!number.NeedsReview&&
                ReleaseFocus.Valid([filesChanged],true)&&!filesChanged.NumberChanged&&filesChanged.Differs&&
                filesChanged.NeedsReview&&filesChanged.Parts.Length>0,"WATCH: normalized version preserves file differences");
        }
        var withGaps=baseFile with{
            Old=baseFile.Old with{Evidence=baseFile.Old.Evidence! with{Facts=[0,2,0,1,3,0,0,2,0,6,0]}},
            New=baseFile.New with{Evidence=baseFile.New.Evidence! with{Facts=[1,0,0,2,3,4,0,1,0,0,0]}}};
        Lab.Require(ReleaseFocus.Valid([withGaps],true)&&
            withGaps.ComparedFields(false,false).SequenceEqual(new[]{3,7})&&
            withGaps.ComparedFields(false,true).SequenceEqual(new[]{0,1,5,9})&&
            withGaps.ComparedFields(true,false).SequenceEqual(new[]{7})&&
            withGaps.ComparedFields(true,true).SequenceEqual(new[]{5}),
            "WATCH: one-sided values never count as switches, iPad only compares data fields");
        var high=same with{Old=same.Old with{Version="999999999.0"},New=same.New with{Version="999999999.0.0.0.0.1"}};
        Lab.Require(ReleaseFocus.Valid([high],true)&&high.NumberChanged&&high.NeedsReview&&
            !ReleaseFocus.Valid([high with{New=high.New with{Version="9999999999.0"}}],true)&&
            ConfirmationCheck.CompareVersions("999999999.0","999999999.0.0")==null,
            "WATCH: full read-only range, validation and separate write boundary");
        Lab.Require(fresh.ListedChange&&removed.ListedChange&&fresh.Differs&&removed.Differs&&
            !uncertain.ListedChange&&uncertain.NeedsReview&&!uncertain.Differs&&
            ShortVerdict(fresh).Contains("Появился")&&ShortVerdict(removed).Contains("Больше нет"),
            "WATCH coverage counts entry and exit, never an omitted index");
        Lab.Require(t2.OnlyMetadata&&t2.NumberChanged&&!baseFile.OnlyMetadata&&
            ShortVerdict(t2).Contains("подписи")&&ShortVerdict(baseFile).Contains("carrier.plist"),
            "WATCH actual version labels tell metadata from settings");
        var one=original.Lines["kOne"] with{Profile="MobiCom_mn",Native="Tele2_ru",Usable=false,Identified=true};
        var two=original.Lines["kTwo"] with{Profile="MTN_cy",Native="MegaFon_ru",Identified=true};
        connected=original with{Lines=new(){{"kTwo",two},{"kOne",one}}};
        favorites.Clear();favorites.Add("Tele2_RU");
        Lab.Require(FocusNames(target).SequenceEqual(new[]{"MobiCom_mn","MTN_cy","Tele2_ru","MegaFon_ru"})&&
            FocusNames(target with{Hardware="V55AP"}).SequenceEqual(new[]{"Tele2_RU"}),"WATCH identity orders read-only SIM before native and favorite");
        connected.Lines["kOne"]=one with{Identified=null,Usable=true};
        Lab.Require(!FocusNames(target).Contains(one.Profile)&&FocusNames(target).Contains(two.Profile),
            "WATCH permission without identity does not nominate profile");
        connected.Lines["kOne"]=one;
        bool was=adapterUncertain;
        adapterUncertain=true;
        var safe=FocusNames(target);adapterUncertain=was;
        Lab.Require(safe.SequenceEqual(new[]{"Tele2_RU"})&&!safe.Contains(two.Profile),"WATCH unsettled session only personal favorites");
        foreach(int n in Enumerable.Range(1,12))favorites.Add("Other"+n);
        ReleaseFocus[] rows=[same,fresh,t2,uncertain];
        ReleaseDiff Compose(ReleaseFocus[] list)=>new(target,before,681,681,true,[],[]){Watch=list};
        var pair=Compose(rows);chosenPair=pair;RenderReleases();ShowChanges();await wait(160);
        StackPanel Pane()=>(StackPanel)((Border)watchPane.Children[0]).Child;
        string Read(DependencyObject o)=>string.Join(" ",BookVisual<TextBlock>(o).Select(t=>t.Text));
        void Paint(ReleaseDiff d){chosenPair=d;RenderFocus(d,true);watchPane.BringIntoView();}
        Paint(pair);await wait(140);
        Lab.Require(FocusNames(target).Length==12&&FocusPool(target).Length==16&&Read(watchPane).Contains("Вне первых 12 — 4"),
            "WATCH cap shows exact skipped count while retaining foreground lines");
        favorites.Clear();favorites.Add("VimpelCom_ru");
        Paint(pair);await wait(165);
        Lab.Require(Read(watchPane).Contains("Без результата — 1")&&Read(watchPane).Contains("Различия — 2")&&
            Read(watchPane).Contains("Совпадения — 1")&&!Read(watchPane).Contains("Вне первых"),
            "WATCH nonexhaustive summary accounts for missing interests after favorite changes");
        click((ActionButton)Pane().Children[0]);await wait(180);
        watchPane.BringIntoView();await wait(135);
        ActionButton[] Choices()=>Pane().Children.OfType<ActionButton>().Where(x=>x.Content is Grid g&&
            g.Children.Count>0&&g.Children[0] is StackPanel).ToArray();
        int initial=Choices().Length;
        var oldFilter=watchFilter!;
        click(oldFilter);await wait(175);watchPane.BringIntoView();await wait(180);
        Lab.Require(initial==4&&Choices().Length==3&&Read(watchPane).Contains("VimpelCom_ru")&&
            !Read(watchPane).Contains("MTN_cy")&&watchAttention,"WATCH filter keeps unresolved and hides proven matches");
        click(oldFilter);await wait(115);
        Lab.Require(watchAttention&&Choices().Length==3&&watchFilter!=oldFilter,"WATCH detached chip cannot silently reverse selection");
        await shot("attention",1);
        var both=Compose([same,same with{Name="MegaFon_ru"}]);Paint(both);await wait(130);
        Lab.Require(!watchOpen&&!watchAttention&&watchFilter==null,"WATCH changing source starts a fresh comparison");
        click((ActionButton)Pane().Children[0]);await wait(150);click(watchFilter!);await wait(150);
        Lab.Require(Read(watchPane).Contains("проверенные файлы совпали")&&Choices().Length==0&&watchFilter!=null,
            "WATCH zero filtered result has explanation and exit");
        click(watchFilter!);await wait(100);
        Lab.Require(Choices().Length==2&&!watchAttention,"WATCH user can recover all matches");
        var prior=Compose([]);Paint(prior);await wait(145);
        Lab.Require(Read(watchPane).Contains("ещё нет результата"),"WATCH missing prior payload offers current recheck");
        var needs=baseFile with{New=new("missing",baseFile.New.Version),Sections=null};
        var pending=Compose([needs]);Paint(pending);await wait(140);
        ShowFocusDetails(pending,needs);await wait(165);
        var locate=BookVisual<ActionButton>(sheet).Single(b=>Read(b).Contains("Найти в загрузках"));
        sheet.Dismiss();await wait(165);
        sheet.Explain("Другой отчёт","Его нельзя закрывать старым действием");await wait(130);
        click(locate);await wait(145);
        Lab.Require(sheet.Active&&sheet.Title=="Другой отчёт"&&current==Section.Releases,"WATCH stale file link cannot close another sheet");
        sheet.Dismiss();await wait(130);
        forceOffline.IsChecked=true;await FlushSettings();await wait(150);
        ShowFocusDetails(pending,needs);await wait(150);
        Lab.Require(LocalOnly&&!Read(sheet).Contains("Найти в загрузках")&&Read(sheet).Contains("автономного режима")&&
            Read(sheet).Contains("24C69")&&Read(sheet).Contains("24B156"),
            "WATCH offline guidance retains exact pair but no network action");
        sheet.Dismiss();await wait(150);
        var h=target with{Build="24D5036h",Version="27.4 beta 1"};
        var l=target with{Build="24D5036l",Version="27.4 beta 1"};
        var beta=pending with{Target=l,Baseline=h};
        Paint(beta);await wait(150);
        ShowFocusDetails(beta,needs);await wait(145);
        var betaLabels=Read(sheet);
        Lab.Require(betaLabels.Contains("24D5036h")&&betaLabels.Contains("24D5036l")&&
            betaLabels.Split("27.4 beta 1").Length==3&&!betaLabels.Contains("24C69")&&!betaLabels.Contains("24B156"),
            "WATCH same OS label points to two exact builds without remnants");
        Lab.Require(demo.readAttempts==reads&&keep.SequenceEqual(plan)&&!writing,"WATCH comparisons did not trigger a device command");
        sheet.Dismiss();
    }
}
#endif
