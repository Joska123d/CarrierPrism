#if QA
using System.Windows;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task StorageIntent(Func<int,Task> wait)
    {
        Navigate(Section.Storage);await wait(180);while(busy)await wait(60);
        var source=sets.Single();
        Notification Draft(Firmware? f=null,string kind="DELETE_CACHE")=>new(){Type="confirm",
            KindName=kind,Id=2,Nonce=new string('a',36),CacheTarget=f};
        storageConfirmation="DELETE_CACHE";pendingDiskSet=source;
        try
        {
            var target=source.Target;
            Lab.Require(MatchesDiskDecision(Draft(target)),"exact disk scope");
            foreach(var next in new[]{target with{Product="iPad13,1"},target with{Hardware="V56AP"},
                target with{Version="27.3"},target with{Build="24C69"}})
                Lab.Require(!MatchesDiskDecision(Draft(next)),"reject another model, board, version or release");
            Lab.Require(!MatchesDiskDecision(Draft())&&!MatchesDiskDecision(Draft(null,"CLEAR")),"never widen scope");
            storageInput.Text="no-match-56";
            Lab.Require(!MatchesDiskDecision(Draft(target)),"item hidden after request");
            storageInput.Clear();
            sets=[source with{}];
            Lab.Require(!MatchesDiskDecision(Draft(target)),"replaced item after prompt");
            storageConfirmation="CLEAR";pendingDiskSet=null;
            Lab.Require(MatchesDiskDecision(Draft(null,"CLEAR"))&&!MatchesDiskDecision(Draft(target,"CLEAR")),"exact all-cache scope");
            storageInput.Text="27";
            Lab.Require(!MatchesDiskDecision(Draft(null,"CLEAR")),"revoke after filtering");
        }
        finally{pendingDiskSet=null;storageConfirmation=null;storageInput.Clear();}
    }

    async Task StorageAccess(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Storage);await wait(180);while(busy)await wait(60);
        var source=sets.Single() with{Bytes=82013,Preserved=2};
        demo.testInventory=Enumerable.Range(1,12).Select(i=>source with{Build=$"24C{i+30}",Ios="27.3"}).ToArray();
        await LoadStorage();resize(480,622);theme("dark",false,false);await wait(180);
        string Label(ActionButton b)=>System.Windows.Automation.AutomationProperties.GetName(b);
        bool names=storageRows.All(x=>BookVisual<ActionButton>(x.Card).All(b=>
            Label(b).Contains(x.Set.Build)&&Label(b).Contains("iPhone 17 Pro")&&Label(b).Contains("27.3")));
        int unique=statefulStorage.Select(Label).Distinct().Count();
        var scroll=Ui.Parent<ScrollViewer>(setsPanel)!;
        scroll.ScrollToEnd();await wait(160);
        FindStorage();await wait(130);
        bool focus=storageInput.IsKeyboardFocused&&AtStage(storageInput).Height>=storageInput.ActualHeight-1;
        Lab.Log($"Search focus {storageInput.IsKeyboardFocused}, visible {AtStage(storageInput)}, height {storageInput.ActualHeight:F2}, offset {scroll.VerticalOffset:F2}");
        await shot("keyboard-from-bottom",1);
        storageInput.Text="24C41";await wait(95);
        var visible=statefulStorage.Where(b=>b.IsVisible).ToArray();
        bool safe=visible.Length==3&&statefulStorage.Where(b=>!b.IsVisible).All(b=>!b.IsEnabled);
        await shot("one-visible",1);
        await LoadStorage(true);await wait(150);
        Lab.Log($"Storage commands distinct {unique} labels {names} focus {focus} hidden disabled {safe} after {storageInput.IsKeyboardFocused}");
        Lab.Require(names&&unique==36&&focus&&safe&&storageInput.IsKeyboardFocused&&
            storageInput.Text=="24C41"&&demo.storageWrites==0,"keyboard-safe refresh and unambiguous disk commands");
    }

    async Task StorageFind(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Storage);await wait(150);while(busy)await wait(60);
        var source=sets.Single() with{Bytes=1280};
        var wanted=source with{Build="24C69",Ios="27.3",Incomplete=1};
        var other=source with{Build="24C71",Ios="27.30",Preserved=2};
        demo.testInventory=[source,wanted,other];demo.storageReply=new("cancelled","Отменено.");
        await LoadStorage();resize(1140,790);await wait(125);
        var search=BookVisual<TextBox>(stage).SingleOrDefault(b=>b.IsVisible&&b.Name=="SearchBox");
        await shot("inventory-first",1);
        Lab.Require(search!=null&&clearSets.IsEnabled,"storage offers discovery within multiple builds");
        var excluded=storageRows.Single(r=>r.Set.Build==other.Build);
        var hiddenDelete=BookVisual<ActionButton>(excluded.Card).Single(b=>
            System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Удалить"));
        search!.Text="iPhone 17 Pro 27.3";await wait(115);
        var shown=BookVisual<TextBlock>(setsPanel).Where(t=>t.IsVisible&&t.Text.Contains("27.")).ToArray();
        Lab.Require(shown.Length==1&&shown[0].Text.Contains(wanted.Build)&&!clearSets.IsEnabled&&
            !hiddenDelete.IsVisible&&sets.Length==3,"exact dotted version without losing totals");
        await RemoveSet(null);await RemoveSet(excluded.Set);
        hiddenDelete.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));await wait(80);
        Lab.Require(demo.storageWrites==0,"block bulk and hidden shortcuts");
        await LoadStorage(true);await wait(100);
        Lab.Require(search.Text.EndsWith("27.3")&&!clearSets.IsEnabled,"query survives refresh");
        await shot("inventory-one",1);
        search.Text="НЕПОЛН";await wait(80);
        Lab.Require(statefulStorage.Count(b=>b.IsVisible)==2,"find incomplete copies");
        resize(430,550);theme("dark",false,false);search.Text="нет123xxx";await wait(145);
        Lab.Require(!statefulStorage.Any(b=>b.IsVisible)&&BookVisual<TextBlock>(stage).Any(b=>b.IsVisible&&
            b.Text.Contains("совпадений",StringComparison.OrdinalIgnoreCase))&&!clearSets.IsEnabled,
            "zero matches separate from zero packages");
        await shot("inventory-empty",1);
        search.Text="24C71";await wait(100);
        Lab.Require(statefulStorage.Count(b=>b.IsVisible)==3,"build with preserved folder");
        search.Clear();await wait(110);
        Lab.Require(clearSets.IsEnabled&&statefulStorage.Count(b=>b.IsVisible)==7&&demo.storageWrites==0,
            "restore inventory without writes");
    }

    async Task StorageFirst(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        Navigate(Section.Storage);await wait(180);while(busy)await wait(60);
        Lab.Require(sets.Length==1&&statefulStorage.Count==2,"regular catalog from disk");
        int failures=0;
        foreach(var (w,h) in new[]{(430,425),(480,550),(825,632),(1360,820)})
        {
            resize(w,h);theme(w is 430 or 1360?"light":"dark",false,false);await wait(150);
            var name=BookVisual<TextBlock>(setsPanel).First(t=>t.Text.Contains("27.2.1"));
            var track=BookVisual<Border>(setsPanel).Single(x=>x.Height==5&&x.ClipToBounds);
            var bar=AtStage(track);
            double shift=Math.Abs(bar.Left-AtStage(name).Left);
            bool visible=statefulStorage.All(b=>AtStage(b).Height>=b.ActualHeight-1&&AtStage(b).Bottom<=stage.ActualHeight+1);
            var inner=(Border)track.Child;
            double ratio=((System.Windows.Media.ScaleTransform)inner.RenderTransform).ScaleX;
            if(!visible||shift>1||bar.Width<110||bar.Width>351||Math.Abs(ratio-9d/679)>.0001)failures++;
            Lab.Log($"Storage {w} first actions {visible}, left shift {shift:F2} width {bar.Width:F2} coverage {ratio:F5}");
            if(w is 430 or 1360)await shot($"disk-{w}",1);
        }
        Lab.Require(failures==0,"first storage actions in view and track aligned under the package count");
    }

    async Task StorageMessages(Demo demo,Func<int,Task> wait,Func<Func<bool>,int,Task> until,
        Func<string,double,Task> shot,Action<string,bool,bool> theme)
    {
        SetReleaseOptions(false,false);
        Navigate(Section.Wizard);
        foreach(var mode in new[]{"light","dark"})
        {
            theme(mode,true,false);
            await wait(190);
            const string earlier="Проверьте обе линии перед установкой.";
            const string complete=earlier+"\nСначала сверяйте выбранные SIM.";
            strip.Idle(complete,"Warning");
            Navigate(Section.Storage);
            await until(()=>!busy&&sets.Length!=0,6000);
            Lab.Require(strip.Tone=="Good"&&strip.Message.Contains("обновлён"),"successful inventory is visible in storage");
            await LoadStorage();
            Navigate(Section.Wizard);await wait(100);
            await shot("storage-return-"+mode,1);
            Lab.Require(strip.Message==earlier&&strip.Tone=="Warning","inventory receipt belongs to storage");
            Lab.Require(strip.FullMessage==complete,"full multi-line status restored");

            var gate=demo.holdInventory=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Navigate(Section.Storage);
            Lab.Require(busy,"reading storage");
            Navigate(Section.Profiles);
            gate.SetResult();demo.holdInventory=null;
            await until(()=>!busy,6000);
            Lab.Require(strip.Message==earlier&&strip.Tone=="Warning","late result stays on storage");
            Navigate(Section.Storage);
            await until(()=>!busy,6000);
            strip.Idle("Более свежий результат проверки","Muted");
            Navigate(Section.Wizard);
            Lab.Require(strip.Message=="Более свежий результат проверки","keep newer status");

            demo.unavailableInventory=true;
            Navigate(Section.Storage);
            await until(()=>!busy&&sheet.Active,6000);
            sheet.Dismiss();await wait(265);
            Navigate(Section.Wizard);
            Lab.Require(strip.Tone=="Danger"&&strip.Message.Contains("список файлов"),"failed inventory remains actionable");
            demo.unavailableInventory=false;
            Navigate(Section.Storage);
            await until(()=>!busy,6000);
            Navigate(Section.Wizard);
            Lab.Require(strip.Tone=="Muted"&&strip.Message=="Более свежий результат проверки","clear resolved inventory failure");
        }
    }

    async Task StorageReadback(Demo demo,Func<int,Task> wait,Func<Func<bool>,int,Task> until,
        Func<string,double,Task> shot)
    {
        SetReleaseOptions(false,false);
        Navigate(Section.Storage);await until(()=>!busy&&sets.Length!=0,6000);
        var saved=sets[0];
        demo.storageReply=new("verified","Тестовая копия удалена.");
        demo.unavailableInventory=true;
        await RemoveSet(saved);
        Lab.Require(strip.Tone!="Good"&&strip.FullMessage.Contains("удалена")&&
            strip.FullMessage.Contains("список файлов")&&!clearSets.IsEnabled,"success must not cover an inventory error");
        await shot("readback-error",1);
        demo.unavailableInventory=false;demo.testInventory=[];
        await LoadStorage();Navigate(Section.Wizard);await wait(80);
        Lab.Require(!strip.FullMessage.Contains("список файлов"),"readback error clears on success");
        await FinishRemoval("verified","Одна копия удалена.",true,"Каталог недоступен.");
        Lab.Require(strip.Tone=="Warning"&&strip.FullMessage.Contains("Каталог недоступен.")&&
            strip.FullMessage.Contains("Одна копия удалена."),"catalog error survives successful inventory");
        demo.testInventory=[saved];Navigate(Section.Storage);await until(()=>!busy&&sets.Length!=0,6000);
        var other=saved with{Build="24C77",Ios="27.3"};
        demo.testInventory=[saved with{Ios="27.2",Hardware=saved.Hardware.ToLowerInvariant()},other];
        await RemoveSet(sets[0]);await wait(105);
        await shot("returned-on-disk",1);
        Lab.Require(strip.Tone=="Warning"&&strip.Message.Contains("по-прежнему")&&sets.Length==2&&clearSets.IsEnabled,
            "a live inventory contradicts deletion even when OS labels have changed");
        demo.testInventory=[other];
        await RemoveSet(sets.Single(s=>s.Build==saved.Build));
        Lab.Require(strip.Tone=="Good"&&strip.Message.Contains("удалена")&&sets.Length==1,
            "a different release need not disappear after selected deletion");
        var preserved=other with{Count=0,Matched=0,Incomplete=0,Outside=0,Preserved=1};
        demo.testInventory=[preserved with{Incomplete=1}];
        await RemoveSet(null);
        Lab.Require(strip.Tone=="Warning"&&strip.Message.Contains("по-прежнему")&&
            sets.Single().Incomplete==1,"full removal did not clear partial downloads");
        demo.testInventory=[preserved];
        await RemoveSet(null);
        Lab.Require(strip.Tone=="Good"&&!clearSets.IsEnabled&&sets.Single().Preserved==1,
            "protected recovery folder alone is not a remaining package");
        demo.testInventory=[saved];await LoadStorage();
        demo.storageReply=new("cancelled","Отменено.");await RemoveSet(sets[0]);
        Lab.Require(strip.Tone=="Muted"&&sets.Length==1&&clearSets.IsEnabled,"decline keeps previous snapshot");
        demo.storageReply=new("changed","Часть файлов осталась.");demo.unavailableInventory=true;
        await RemoveSet(sets[0]);
        Lab.Require(strip.Tone!="Good"&&strip.FullMessage.Contains("Часть файлов")&&
            strip.FullMessage.Contains("список файлов")&&!clearSets.IsEnabled,"partial operation preserves both explanations");
        demo.storageReply=null;demo.unavailableInventory=false;demo.testInventory=null;
    }
    async Task StorageInvalid(Demo demo,Func<int,Task> wait,Func<Func<bool>,int,Task> until,
        Func<string,double,Task> shot)
    {
        Navigate(Section.Storage);await until(()=>!busy&&sets.Length!=0,6000);
        var good=sets.Single() with{Bytes=128};
        demo.unavailableInventory=true;
        await LoadStorage(true);
        Lab.Require(strip.Tone=="Danger"&&sets.Length==0&&!clearSets.IsEnabled&&
            statefulStorage.Count==0&&reloadSets.IsEnabled&&storageTitle.Text.Contains("обновить"),
            "failed read disables commands while allowing refresh");
        await wait(60);await shot("inventory-error",1);
        demo.unavailableInventory=false;
        var other=good with{Build="24C69",Ios="27.3"};
        DiskSet[][] invalid=[
            [null!],[good,good],[good,good with{Hardware=good.Hardware.ToLowerInvariant()}],
            [good,other with{Matched=other.Count+1}],[good with{Hardware="V0AP"}],
            [good with{Build="../x"}],[good with{Ios=""}],[good with{Count=-1}],
            [good with{Matched=5,Total=4}],[good with{Total=null}],[good with{Matched=null}],
            [good with{Outside=1}],[good with{Bytes=-1}],[good with{Incomplete=-1}],
            [good with{Note=null!}],[good with{Preserved=-1}],[good,other with{Bytes=long.MaxValue}],
            [good,other with{Count=int.MaxValue,Outside=int.MaxValue-9}]];
        foreach(var rows in invalid)
        {
            demo.testInventory=rows;await LoadStorage(true);
            if(strip.Tone!="Danger"||sets.Length!=0||clearSets.IsEnabled||!reloadSets.IsEnabled)
                throw new Exception("inconsistent inventory accepted "+Array.IndexOf(invalid,rows));
        }
        Lab.Log("Rejected inventories "+invalid.Length);
        demo.testInventory=[good,other with{Bytes=null,Total=null,Matched=null,Ios="—",Incomplete=3}];
        await LoadStorage();
        Lab.Require(clearSets.IsEnabled&&sets.Length==2&&strip.Tone=="Good","recover partial controls");
        demo.testInventory=[];await LoadStorage();
        Lab.Require(!clearSets.IsEnabled&&sets.Length==0&&strip.Tone=="Good"&&storageTitle.Text.Contains("пока нет"),"real empty storage");
        demo.testInventory=null;
    }
    async Task StorageChecks(Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Storage);await wait(140);
        while(busy)await wait(60);
        var original=sets.Single() with{Bytes=820013};
        var fresh=original with{Build="24C69",Ios="27.3",Total=681,Matched=2,Count=2,Bytes=24115,Incomplete=1,Note="Неполных копий 1"};
        var older=original with{Build="25F9",Ios="26.9",Total=null,Matched=null,Note="Каталог недоступен",Bytes=20801};
        sets=StorageOrder([older,original,fresh]);
        Lab.Require(sets.SequenceEqual([original,fresh,older]),"device pinned then version order, not build text");
        RenderStorage();SetStorageAccess();await wait(100);
        Lab.Require(storageTitle.Text.Contains(Ui.SizeString(864929))&&storageTitle.Text.Contains("20 пакетов")
              &&storageNote.Text.Contains("(1)")&&statefulStorage.Count==5,"bytes, incomplete and checks");
        foreach(var w in new[]{1260,480,810,1080})
        {
            resize(w,w<700?670:820);theme(w==480||w==1080?"dark":"light",false,false);
            await wait(140);
            Lab.Require(statefulStorage.All(b=>b.ActualWidth>22&&b.ActualHeight>=25&&
                b.TranslatePoint(new Point(b.ActualWidth,0),setsPanel).X<=setsPanel.ActualWidth+1),"storage actions fit "+w);
            await shot("storage-"+w,1);
        }
        sets=[fresh with{Bytes=null}];RenderStorage();await wait(100);
        Lab.Require(storageTitle.Text=="2 пакета на диске"&&BookVisual<TextBlock>(setsPanel)
            .Any(t=>t.Text.Contains("Размер недоступен")),"no invented value for unreadable files");
        var saved=fresh with{Bytes=0,Count=0,Incomplete=0,Matched=0,Preserved=2};
        sets=[saved];RenderStorage();SetStorageAccess();resize(480,622);await wait(180);
        Lab.Require(statefulStorage.Count==1&&!clearSets.IsEnabled&&
            BookVisual<TextBlock>(setsPanel).Any(t=>t.Text.Contains(".previous-")),"old folders visible without delete");
        Lab.Require(StoragePath(saved) is not null&&StoragePath(saved with{Hardware="../folder"})==null&&
            StoragePath(saved with{Product="iPad12,2/"})==null&&StoragePath(saved with{Build="12A3\n"})==null,
            "only a local board folder may be opened");
        await shot("saved-separately",1);
        sets=[fresh with{Preserved=1}];RenderStorage();SetStorageAccess();await wait(100);
        Lab.Require(statefulStorage.Count==3&&clearSets.IsEnabled,"mixed retained and ordinary entries");
        await shot("mixed",1);
        sets=[older];RenderStorage();SetStorageAccess();await wait(100);
        Lab.Require(statefulStorage.Count==1&&!storageNote.Text.Contains("«Профили»")&&
            storageNote.Text.Contains("«Загрузки»")&&storageNote.Text.Contains("ZIP"),
            "no index does not suggest a hidden button");
        var damaged=older with{Count=0,Incomplete=3,Preserved=2};
        sets=[damaged];RenderStorage();SetStorageAccess();await wait(100);
        Lab.Require(storageTitle.Text.Contains("Неполные копии (3)")&&!storageTitle.Text.Contains("0 пакет")&&
            storageNote.Text.Contains("Полностью")&&statefulStorage.Count==2&&clearSets.IsEnabled,
            "partial only and retained copies accounted separately");
        await shot("no-index-narrow",1);
        resize(1080,820);await wait(140);
        var stray=fresh with{Matched=1,Outside=1,Bytes=null};
        sets=[damaged,stray];RenderStorage();SetStorageAccess();await wait(130);
        Lab.Require(storageTitle.Text=="2 пакета на диске"&&storageNote.Text.Contains("(4)")&&
            storageNote.Text.Contains("вне каталога — 1")&&storageNote.Text.Contains("«Профили»")&&
            storageNote.Text.Contains("«Загрузки»")&&!storageNote.Text.Contains("объёме")&&
            statefulStorage.Count==4,"mixed index, unreadable size, retained, incomplete and outside");
        await shot("mixed-index",1);
    }
}
#endif
