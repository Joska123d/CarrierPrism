#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task DownloadActionsAtScale(int percent,double scale,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        downloads.Reset();
        await wait(120);
        var rows=downloads.Model.Rows;
        var local=rows.First(x=>x.CanRemove);
        var cloud=rows.First(x=>x.CanFetch);
        double? baseline=null;
        foreach(var (row,kind) in new[]{(local,"local"),(cloud,"remote"),(local,"back")})
        {
            downloads.Select(row);
            await wait(120);
            if(kind!="back")await shot($"get-{kind}-{percent}",scale);
            bool cached=row==local;
            var button=cached?eraseDownloaded:getMarked;
            var alternate=cached?getMarked:eraseDownloaded;
            Lab.Require(downloads.Selected==row&&downloads.Viewport!.ViewportHeight>85&&
                button.IsVisible&&button.IsEnabled&&!alternate.IsVisible&&!alternate.IsEnabled&&getAll.IsVisible&&!showCatalog.IsEnabled&&
                !downloads.SelectingCached&&downloads.Model.RemovalSelection.Count==0,
                $"download action follows the selected {kind} row at {percent}");
            var rect=AtStage(button);
            var all=AtStage(getAll);
            var catalog=AtStage(downloads);
            var separation=Math.Max(Math.Max(rect.Top-all.Bottom,all.Top-rect.Bottom),Math.Max(rect.Left-all.Right,all.Left-rect.Right));
            Lab.Require(rect.Width>0&&rect.Height>0&&rect.Left>=0&&rect.Right<=stage.ActualWidth+.01&&
                rect.Bottom<=stage.ActualHeight+.01&&Math.Min(rect.Top,all.Top)-catalog.Bottom>=5&&separation>=4,
                $"separate usable action bounds for {kind} row at {percent}");
            baseline??=catalog.Bottom;
            Lab.Require(Math.Abs(baseline.Value-catalog.Bottom)<.51,$"stable viewport after {kind} selection at {percent}");
        }
    }

    async Task DownloadBarChecks(Func<int,Task> wait,Func<string,double,Task> shot,
                                Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        theme("light",false,false);Navigate(Section.Downloads);await wait(250);
        double shift=0;
        foreach(var (w,h) in new[]{(1260,768),(860,710),(570,650),(482,570)})
        {
            resize(w,h);downloads.Reset();await wait(120);
            var start=AtStage(downloads);
            var baseTop=AtStage(actionRow).Top;
            foreach(var filter in new[]{ProfileFilter.Pending,ProfileFilter.Cached,ProfileFilter.All,ProfileFilter.Cached})
            {
                downloads.Filter(filter);await wait(75);
                bool cache=filter==ProfileFilter.Cached;
                Lab.Require(HasIndex&&(!cache||downloads.Model.View.Count>0&&eraseDownloaded.IsVisible&&
                    showCatalog.IsVisible&&showCatalog.IsEnabled&&!getAll.IsEnabled),"removal availability");
                var button=cache?eraseDownloaded:getMarked;
                double gap=AtStage(button).Top-AtStage(downloads).Bottom;
                shift=Math.Max(shift,Math.Max(Math.Abs(AtStage(actionRow).Top-baseTop),Math.Abs(AtStage(downloads).Bottom-start.Bottom)));
                Lab.Log($"DownloadActions {w} {filter} footer={actionRow.ActualHeight:F2} catalog={AtStage(downloads).Bottom:F2} gap={gap:F2}");
                Lab.Require(gap>=5&&AtStage(button).Right<=stage.ActualWidth+.01,"button gap");
            }
            if(w==570||w==1260)await shot($"bar-{w}",1);
            downloads.QueryBox.Text="empty-scope-63";await wait(360);
            Lab.Require(downloads.Model.View.Count==0&&!eraseDownloaded.IsVisible&&!actionRow.IsVisible,"empty cache disables local action");
            shift=Math.Max(shift,Math.Abs(AtStage(downloads).Bottom-start.Bottom));
            downloads.Reset();await wait(310);
        }
        Lab.Log($"MaxActionShift {shift:F2}");
        Lab.Require(shift<.51,"footer moved while changing profile");
    }

    void ShowCacheNoticeForLab(Firmware t)
    {
        var choice=new IosChoice(t.Version,t.Version,t.Build);
        feed=new(t.Product,t.Hardware,choice,[choice],true,false,"","","","",true,null);
        releaseSaved.Text="Автозагрузка · сохранено и проверено 4 из 4.";
        releaseSaved.Visibility=Visibility.Visible;
    }
    async Task CacheRemovalChecks(string folder,Func<int,Task> wait,Func<string,double,Task> shot)
    {
        async Task Until(Func<bool> done,string name)
        {
            for(int i=0;i<320&&!done();i++)await wait(45);
            Lab.Require(done(),name+" · "+strip.Message);
        }
        bool Has(string value)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(value));
        var m=downloads.Model;
        var firmware=m.Target;
        Lab.Require(m.Saved==4&&m.Included==2,"four test files");
        Navigate(Section.Storage);
        await Until(()=>!busy&&sets.Length==1,"storage inventory");
        ShowCacheNoticeForLab(firmware!);
        var decline=RemoveSet(null);
        await Until(()=>sheet.Critical,"full cache confirmation");
        Lab.Require(Has("всех сборок")&&Has("Папок пакетов — 4"),"all builds and count announced");
        Lab.Require(Has("доступности")&&!Has("можно будет скачать"),"full cache recovery availability not assumed");
        await shot("full-decline",1);
        sheet.Dismiss();await decline;
        Lab.Require(releaseSaved.Text.Length>0,"decline keeps notice");
        Lab.Require(!busy&&storageConfirmation==null&&m.Saved==4&&sets.Length==1,"nothing erased after dismissal");
        var root=System.IO.Path.Combine(folder,"home","Data","cdn","iPhone18,1","24B156","v53","73.0");
        var locked=System.IO.Path.Combine(root,"Tele2_ru.bundle.entry","metadata.json");
        using(var file=System.IO.File.OpenRead(locked))
        {
            var pending=RemoveSet(sets[0]);
            await Until(()=>sheet.Critical,"single set confirmation");
            Lab.Require(Has("пакеты сборки")&&Has("24B156"),"exact build visible");
            Lab.Require(Has("доступности")&&!Has("можно будет скачать"),"single release recovery availability not assumed");
            await shot("set-confirm",1);
            sheet.ChooseForLab();
            await pending;
            Lab.Require(!busy&&!sheet.Active&&m.Saved==4&&sets.Length==1&&sets[0].Count==4&&
                strip.Message.Contains("файл"),"locked file leaves inventory and download count synchronized");
        }
        Lab.Require(releaseSaved.Text.Length==0,"uncertain deletion revokes stale verification notice");
        ShowCacheNoticeForLab(firmware!);
        var success=RemoveSet(null);
        await Until(()=>sheet.Critical,"retry after file unlock");
        sheet.ChooseForLab();
        await success;
        Lab.Require(releaseSaved.Text.Length==0&&releaseSaved.Visibility==Visibility.Collapsed,"full clear invalidates cache notice");
        Lab.Require(!busy&&sets.Length==0&&!clearSets.IsEnabled&&m.Saved==0&&m.Included==2&&
            m.Cloud==679&&HasIndex&&m.Target!.Same(firmware),"inventory empty, active index and built-ins retained");
        Navigate(Section.Downloads);await wait(120);
        Lab.Require(HasIndex&&downloads.Model.Total==681&&!busy,"return to existing catalog");
        await shot("refreshed",1);
    }

    async Task FilterToggleChecks(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        foreach(var pane in new[]{profiles,downloads})
        {
            string tab=pane==downloads?"downloads":"profiles";
            Navigate(pane==downloads?Section.Downloads:Section.Profiles);
            foreach(var width in new[]{1360,515})
            {
                resize(width,width==515?645:840);
                theme(width==515?"dark":"light",width!=515,false);await wait(160);
                var button=pane.LabFilter;
                var before=pane.Model.Filter;
                Lab.Require(button.IsVisible&&!pane.FilterMenuOpen,tab+" closed at start "+width);
                click(button);await wait(90);
                Lab.Require(pane.FilterMenuOpen&&pane.LabMenu!.Child.IsVisible,tab+" first click opens");
                var first=pane.LabMenu!;
                button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                                  {RoutedEvent=Mouse.PreviewMouseDownEvent});
                button.Focus();
                Lab.Require(pane.FilterMenuOpen,tab+" anchor press does not dismiss before Click");
                click(button);
                Lab.Require(!pane.FilterMenuOpen&&!first.IsOpen&&pane.Model.Filter==before,tab+" second click closes and preserves choice");
                click(button);await wait(210);
                Lab.Require(pane.FilterMenuOpen,tab+" rapid reopen unaffected by prior fade");
                var match=BookVisual<ActionButton>(pane.LabMenu!.Child).Single(b=>AutomationProperties.GetName(b)=="Скачанные");
                click(match);await wait(110);
                Lab.Require(!pane.FilterMenuOpen&&pane.Model.Filter==ProfileFilter.Cached,tab+" choose saved filter");
                click(button);await wait(90);
                var current=pane.LabMenu!.Child;
                var source=PresentationSource.FromVisual(current)!;
                current.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,Key.Escape)
                                   {RoutedEvent=Keyboard.PreviewKeyDownEvent});
                await wait(95);
                Lab.Require(!pane.FilterMenuOpen&&pane.Model.Filter==ProfileFilter.Cached,tab+" Esc closes without reset");
                click(button);await wait(90);
                pane.QueryBox.Focus();await wait(100);
                Lab.Require(!pane.FilterMenuOpen,tab+" focus outside dismisses");
                click(button);await wait(90);
                pane.List.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                                    {RoutedEvent=Mouse.PreviewMouseDownEvent});
                Lab.Require(!pane.FilterMenuOpen,tab+" pointer outside dismisses");
                pane.Reset();await wait(90);
            }
            click(pane.LabFilter);await wait(95);
            Navigate(Section.Storage);await wait(150);
            Lab.Require(!pane.FilterMenuOpen,tab+" hidden page dismissed flyout");
        }
    }

    async Task ProfileRemovalChecks(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        async Task Until(Func<bool> done,string name)
        {
            for(int i=0;i<330&&!done();i++)await wait(45);
            Lab.Require(done(),name+" · "+strip.Message);
        }
        bool Has(string value)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(value));
        ProfileRow Entry(string name)=>downloads.Model.Rows.Single(r=>r.Name==name&&r.Version=="73.0");
        var m=downloads.Model;
        var first=Entry("MobiCom_mn");var second=Entry("MTN_cy");var third=Entry("Tele2_ru");
        var fourth=Entry("MegaFon_ru");
        var other=m.Rows.First(r=>r.CanMark);
        var bundled=m.Rows.First(r=>r.Bundled);
        Lab.Require(m.Saved==4&&m.Included==2&&!bundled.CanRemove&&!other.CanRemove,"four files plus two protected built-ins");
        var target=m.Target!;
        ShowCacheNoticeForLab(target);
        var release=new ProfileRemovalResult(target,"verified","Удалено",[first.Data with{State="cloud",Original=false,FileNotes=null}]);
        Lab.Require(MatchesRemoval(target,[first.Data],release)&&!MatchesRemoval(target,[second.Data],release)&&
            !MatchesRemoval(target,[first.Data,second.Data],release)&&!MatchesRemoval(target,[first.Data],release with{Items=[..release.Items,..release.Items]})&&
            !MatchesRemoval(target,[first.Data],release with{Target=target with{Build="12A999"}})&&
            !MatchesRemoval(target,[first.Data],release with{Items=[first.Data]}),"receipt matches selection, identity, status and build");
        var removed=release.Items.Single();
        var invalid=new PackageData[]{removed with{Notes=null!},removed with{Features=null!},
            removed with{FileNotes=new(){{"kOne","stale"}}},removed with{Recommended=[null!]},
            removed with{Key=null!},null!};
        foreach(var entry in invalid)
        {
            var message=release with{Items=[entry]};
            Lab.Require(!MatchesRemoval(target,[first.Data],message)&&
                !MatchesRemoval(target,[first.Data],message with{Status="changed"}),
                "broken removal row must be rejected before the first view");
        }
        var cancelled=release with{Status="cancelled",Items=[],Message="Отменено"};
        Lab.Require(MatchesRemoval(target,[first.Data],cancelled)&&
            !MatchesRemoval(target,[first.Data],cancelled with{Items=[removed]})&&
            !MatchesRemoval(target,[first.Data],cancelled with{Target=null!})&&
            !MatchesRemoval(target,[first.Data],release with{Message=null!}),
            "cancellation cannot contain edits or refer to another selection");
        Lab.Require(MatchesRemoval(target,[first.Data,second.Data],release with{Status="changed"})&&
            !MatchesRemoval(target,[first.Data,second.Data],release with{Status="changed",Items=[removed,
                second.Data with{State="error",Original=false,FileNotes=null,PreviewFacts=true}]}),
            "partial removal still requires a complete valid row for every reported key");
        downloads.Select(bundled);await wait(65);
        Lab.Require(!eraseDownloaded.IsVisible,"no button for built-in");
        downloads.Select(first);await wait(85);
        Lab.Require(eraseDownloaded.IsVisible&&eraseDownloaded.IsEnabled&&!getMarked.IsVisible,"single downloaded profile action");
        await shot("one-copy",1);
        click(eraseDownloaded);
        await Until(()=>sheet.Critical,"delete confirmation");
        Lab.Require(Has(first.Name)&&Has("27.2.1")&&Has("1 профиль ·")&&!Has(second.Name),"one precise label and release");
        Lab.Require(Has("доступности")&&!Has("можно будет скачать"),"no unconditional download promise");
        await shot("cancel-review",1);
        sheet.Dismiss();await Until(()=>!busy&&removal==null,"cancel completed");
        Lab.Require(m.Saved==4&&first.CanRemove&&first==downloads.Selected,"cancel preserved profile, total and selection");
        other.Marked=true;downloads.Touch();SelectedCount();
        Lab.Require(!eraseDownloaded.IsVisible&&!eraseDownloaded.IsEnabled&&getMarked.IsEnabled,"download selection remains separate");
        click((ActionButton)bins.Children[1]);await wait(130);
        Lab.Require(downloads.SelectingCached&&m.View.Count==4&&showCatalog.IsVisible,"counter opens deletion selection");
        var check=BookVisual<CheckBox>(downloads.List).Single(c=>c.Name=="removeMark"&&c.DataContext==first&&c.IsVisible);
        check.IsChecked=true;click(check);await wait(70);
        Lab.Require(first.RemoveMarked&&m.RemovalSelection.Count==1&&!first.Marked,"separate row check box");
        downloads.LabAll.IsChecked=true;click(downloads.LabAll);await wait(70);
        Lab.Require(m.RemovalSelection.Count==4&&m.Marked.Single()==other,"header selects only saved entries");
        downloads.QueryBox.Text=first.Name;await wait(150);
        Lab.Require(m.RemovalSelection.SequenceEqual([first])&&!third.RemoveMarked,"search excludes hidden destructive picks");
        downloads.QueryBox.Clear();await wait(150);
        Lab.Require(m.RemovalSelection.Count==1,"hidden picks are not revived");
        downloads.Filter(ProfileFilter.All);
        Lab.Require(!first.RemoveMarked&&m.Marked.Single()==other,"scope change cannot reuse deletion marks");
        Navigate(Section.Storage);await Until(()=>!busy&&sets.Length==1,"storage summary");
        await wait(80);
        click(statefulStorage.Single(b=>AutomationProperties.GetName(b).StartsWith("Профили · ")&&
            AutomationProperties.GetName(b).Contains(sets[0].Build)));
        await Until(()=>!busy&&downloads.SelectingCached&&current==Section.Downloads,"browse downloaded profiles from storage");
        var pair=new[]{first,second};
        foreach(var item in pair)item.RemoveMarked=true;
        downloads.Touch();SelectedCount();
        foreach(var width in new[]{480,810,1390})
        {
            resize(width,width==480?635:812);theme(width==480?"dark":"light",false,false);await wait(180);
            Lab.Require(eraseDownloaded.IsVisible&&eraseDownloaded.IsEnabled&&
                eraseDownloaded.TranslatePoint(new Point(eraseDownloaded.ActualWidth,0),actionRow).X<=actionRow.ActualWidth+1&&
                showCatalog.ActualWidth>22&&getDetails.ActualWidth>22&&uncheck.ActualWidth>22,"delete layout fits "+width);
            await shot("batch-"+width,1);
        }
        click(eraseDownloaded);await Until(()=>sheet.Critical,"two-profile confirmation");
        Lab.Require(Has(first.Name)&&Has(second.Name)&&Has("2 профиля ·")&&!Has(third.Name),"only the two requested profiles");
        await shot("batch-review",1);
        sheet.ChooseForLab();await Until(()=>!busy&&removal==null,"batch deletion finished");
        Lab.Require(releaseSaved.Text.Length==0,"selected deletion invalidates cache notice");
        Lab.Require(m.Saved==2&&m.View.Count==2&&first.CanFetch&&second.CanFetch&&third.CanRemove&&fourth.CanRemove&&
            !first.RemoveMarked&&m.Marked.Single()==other&&totals[1].Text=="2"&&totals[3].Text=="677","two removed, two still present and counters updated");
        await OpenCatalog(true);await wait(90);
        Lab.Require(m.Saved==2&&m.Included==2&&m.Errors==0&&m.View.Count==2,"disk readback survives refresh");
        ViewProfile(downloads,third);await wait(110);
        click(BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Удалить с ПК"));
        await Until(()=>sheet.Critical,"delete from profile details");sheet.ChooseForLab();
        await Until(()=>!busy&&removal==null,"detail removal completed");
        Lab.Require(m.Saved==1&&third.CanFetch&&fourth.CanRemove,"single remaining copy");
        ShowCacheNoticeForLab(target);
        archivedReleases.Add(target);
        releaseSaved.Text="ZIP";
        downloads.Select(fourth);downloads.List.Focus();await wait(50);
        downloads.List.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(downloads.List)!,Environment.TickCount,Key.Delete)
                                {RoutedEvent=Keyboard.PreviewKeyDownEvent});
        await Until(()=>sheet.Critical,"Delete opens confirmation");sheet.ChooseForLab();
        await Until(()=>!busy&&removal==null,"last copy removed");await wait(100);
        Lab.Require(releaseSaved.Text=="ZIP","deleting a package leaves separate archive notice");
        Lab.Require(m.Saved==0&&m.View.Count==0&&m.Included==2&&m.Cloud==679&&!eraseDownloaded.IsEnabled&&
            totals[1].Text=="0"&&totals[3].Text=="679"&&other.Marked,"last copy, zero-state, retained download selection");
        await shot("empty-cached",1);
        Lab.Require(!actionRow.IsVisible,"no duplicate actions on empty saved list");
        click(BookVisual<ActionButton>(downloads).Single(b=>b.IsVisible&&AutomationProperties.GetName(b)=="Все профили"));
        await wait(100);
        Lab.Require(m.View.Count==681&&getMarked.IsVisible&&other.Marked&&first.CanFetch,"can download again");
        Navigate(Section.Storage);await Until(()=>!busy&&sets.Length==0,"storage refreshed after last deletion");
    }
}
#endif
