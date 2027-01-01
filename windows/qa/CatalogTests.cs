#if QA
using System.IO;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task MarkSummary(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        var m=downloads.Model;
        Navigate(Section.Downloads);downloads.Reset();await wait(128);
        m.MarkAll(true);
        var marked=m.Marked;
        downloads.QueryBox.Text=marked.First().Name;
        downloads.Filter(ProfileFilter.Pending);
        int hidden=m.HiddenMarks(marked),failures=0;
        Lab.Require(hidden>500&&hidden<marked.Count,"real subset with hundreds of hidden choices");
        foreach(int width in new[]{430,480,555,795,1200})
        {
            resize(width,width<650?552:765);theme(width is 430 or 795?"dark":"light",false,false);await wait(120);
            foreach(bool resume in new[]{false,true})
            {
                remainingSelection.Clear();
                if(resume)foreach(var row in marked)remainingSelection.Add(row.Key);
                SelectedCount();await wait(86);
                var button=AtStage(seeMarks);
                string text=System.Windows.Automation.AutomationProperties.GetName(seeMarks);
                bool present=text.Contains(hidden.ToString())&&text.Contains("скры",StringComparison.OrdinalIgnoreCase);
                present&=BookVisual<TextBlock>(seeMarks).Any(t=>t.IsVisible&&t.Text.Contains(hidden.ToString())&&
                    AtStage(t).Width>=t.ActualWidth-1&&AtStage(t).Right<=button.Right+1);
                bool fits=button.Width>=seeMarks.DesiredSize.Width-seeMarks.Margin.Right-1&&
                    button.Width>=60&&!button.IntersectsWith(AtStage(uncheck))&&
                    AtStage(getMarked).Right<=stage.ActualWidth+1&&AtStage(getAll).Right<AtStage(getMarked).Left;
                if(!present||!fits)failures++;
                Lab.Log($"selection {width} {resume} {text} button={button.Width:F1} need={seeMarks.DesiredSize.Width:F1} fits={fits}");
                if(resume&&width is 430 or 795)await shot($"hidden-{width}",1);
            }
        }
        click(seeMarks);await wait(120);
        Lab.Require(m.View.Count==marked.Count&&m.Filter==ProfileFilter.Marked,"show all picks");
        click(seeMarks);await wait(120);
        Lab.Require(m.HiddenMarks(m.Marked)==hidden&&m.Filter==ProfileFilter.Pending&&
            m.Search==marked.First().Name&&failures==0,"hidden choices visible at rest while retaining query");
    }

    async Task FilterLabel(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        int failures=0;
        foreach(var pane in new[]{profiles,downloads})
        {
            bool device=pane==profiles;
            Navigate(device?Section.Profiles:Section.Downloads);
            foreach(int width in new[]{430,480,539})
            {
                resize(width,552);theme(width==480?"dark":"light",false,false);
                pane.Reset();await wait(140);
                double x=AtStage(pane.QueryBox).Left,top=AtStage(pane.List).Top;
                foreach(var (filter,title) in new[]{(ProfileFilter.Global,"Международные"),
                    (ProfileFilter.Cached,"Скачанные"),(ProfileFilter.Included,"Комплект")})
                {
                    if(filter==ProfileFilter.Included)pane.QueryBox.Text="MTN_cy";
                    pane.Filter(filter);await wait(82);
                    var texts=BookVisual<TextBlock>(pane).Where(b=>b.IsVisible&&AtStage(b).Top<top).ToArray();
                    var count=texts.FirstOrDefault(b=>b.Text==pane.LabCounter);
                    bool label=texts.Any(b=>b.Text==title&&AtStage(b).Right<=x&&AtStage(b).Width>=b.ActualWidth-1);
                    bool still=Math.Abs(x-AtStage(pane.QueryBox).Left)<=1&&Math.Abs(top-AtStage(pane.List).Top)<=1;
                    if(!label||count==null||!still||pane.QueryBox.ActualWidth<121)failures++;
                    Lab.Log($"Filter {width} {title} shown {label}, count {count!=null}, still {still}, search {pane.QueryBox.ActualWidth:F1}");
                    if(width==(device?480:430)&&filter!=ProfileFilter.Cached)await shot($"label-{width}-{filter}",1);
                }
            }
        }
        Lab.Require(failures==0,"compact filter context and count readable without search or viewport shift");
    }

    async Task DownloadStats(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        var m=downloads.Model;
        Navigate(Section.Downloads);downloads.Reset();await wait(120);
        var saved=m.Rows.First(r=>r.CanRemove);
        var chosen=m.Rows.First(r=>r.CanFetch);
        chosen.Marked=true;downloads.Touch();SelectedCount();
        int failures=0;
        ActionButton[] buttons=bins.Children.Cast<ActionButton>().ToArray();
        var count=new[]{m.Rows.Count(r=>r.Data.Source=="apple"),m.Saved,m.Rows.Count(r=>r.Data.Source=="app"),m.Cloud,m.Errors};
        bool Active(int index)=>buttons.Select((b,i)=>b.ChoiceIndicator==(i==index)&&
            (System.Windows.Automation.AutomationProperties.GetItemStatus(b)=="Выбрано")==b.ChoiceIndicator).All(a=>a);
        for(int i=1;i<5;i++)
        {
            bool tiny=i%2==0;
            resize(tiny?430:1210,tiny?552:795);theme(tiny?"dark":"light",false,false);await wait(110);
            click(buttons[i]);await wait(110);
            bool filtered=m.View.Count==count[i]&&Active(i);
            if(i==1){saved.RemoveMarked=true;downloads.Touch();SelectedCount();}
            if(i==2)downloads.QueryBox.Text="MTN_cy";
            if(i<=2)await shot($"stat-{i}",1);
            click(buttons[i]);await wait(130);
            bool reset=m.Filter==ProfileFilter.All&&m.View.Count==m.Rows.Count(r=>r.Data.Source=="apple"&&(i!=2||r.Name=="MTN_cy"))&&
                Active(0)&&chosen.Marked&&!saved.RemoveMarked&&!downloads.SelectingCached;
            if(!filtered||!reset)failures++;
            Lab.Log($"counter {i} selected {filtered}, toggle {reset}");
            click(buttons[0]);
        }
        downloads.Filter(ProfileFilter.Starred);await wait(90);
        bool noFalseIndicator=Active(-1);
        downloads.Filter(ProfileFilter.Remote);await wait(90);
        Lab.Require(failures==0&&noFalseIndicator&&Active(3)&&m.Marked.Single()==chosen&&plan.Count==0,
            "counter toggle, search, separate selection and filters");
    }

    async Task DownloadStable(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        MinWidth=430;MinHeight=425;
        var m=downloads.Model;
        Navigate(Section.Downloads);downloads.Reset();await wait(140);
        var local=m.Rows.First(r=>r.CanRemove);
        var cloud=m.Rows.First(r=>r.CanFetch);
        var kit=m.Rows.First(r=>r.Bundled);
        int failures=0;
        foreach(var w in new[]{430,480,600,786,978,1230})
        {
            resize(w,w<700?552:795);theme(w is 430 or 600 or 978?"light":"dark",false,false);await wait(135);
            List<double> positions=[];
            bool fits=true;
            foreach(var r in new[]{local,cloud,kit})
            {
                downloads.Filter(r.Data.Source=="app"?ProfileFilter.Included:ProfileFilter.All);
                downloads.Select(r);await wait(85);
                Lab.Require(downloads.Selected==r&&m.View.Contains(r),"selected row belongs to the shown source");
                var button=r==local?eraseDownloaded:r==kit?kitDetails:getMarked;
                var first=AtStage(r==kit?showCatalog:getAll);var last=AtStage(button);
                if(r!=kit)
                {
                    positions.Add(first.Left);
                    Lab.Require(downloads.LabAll.IsVisible&&getDetails.IsVisible&&!kitDetails.IsVisible&&
                        !kitDetails.IsEnabled&&AtStage(getDetails).Width>=26,"restore selection and details action on Apple rows");
                }
                else Lab.Require(showCatalog.IsVisible&&!getAll.IsVisible&&!getMarked.IsEnabled&&!getMarked.IsVisible&&
                    !downloads.LabAll.IsVisible&&!getDetails.IsVisible&&kitDetails.IsVisible&&m.InKit&&
                    BookVisual<CheckBox>(downloads.List).All(x=>!x.IsVisible),"kit offers details but no disabled selection or concealed download");
                fits&=first.Width>=(r==kit?showCatalog:getAll).ActualWidth-1&&last.Width>=button.ActualWidth-1&&
                    !first.IntersectsWith(last)&&button.IsEnabled;
                if(w is 430 or 1230)await shot($"action-{w}-{r.State}",1);
            }
            double drift=positions.Max()-positions.Min();
            if(!fits||drift>1)failures++;
            Lab.Log($"Download footer width {w}, drift {drift:F2}, fit {fits}");
        }
        Lab.Require(failures==0&&m.Marked.Count==0&&m.RemovalSelection.Count==0,"stable target while changing rows");
        var paired=m.Rows.Single(r=>r.Data.Source=="app"&&r.Name=="MTN_cy");
        resize(1180,737);downloads.QueryBox.Text=paired.Name;downloads.Filter(ProfileFilter.All);
        var appleRow=m.View.Cast<ProfileRow>().Single();
        Lab.Require(appleRow.Data.Source=="apple"&&appleRow.Name==paired.Name,"one Apple release in default search");
        downloads.Select(appleRow);await wait(175);await shot("versions-side-by-side",1);
        downloads.Filter(ProfileFilter.Included);await wait(120);
        Lab.Require(m.View.Cast<ProfileRow>().Single()==paired,"separate included release");
        downloads.Select(paired);await wait(175);await shot("versions-included",1);
        kitDetails.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,kitDetails));await wait(130);
        Lab.Require(sheet.Active&&BookVisual<TextBlock>(sheet).Any(t=>t.Text==paired.OriginNote)&&
            BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("хранятся отдельно")),
            "properties explain companion copies without a transfer or device operation");
        await shot("versions-explained",1);
        sheet.Dismiss();await wait(120);

        // Render the exact embedded release through the normal Downloads UI.
        // The keys and cache state belong to this isolated QA session. No fetch, USB or write.
        var target=new Firmware("iPhone17,1","D93AP","27.4","24D5036h");
        var roster=Handbook.Exact(target)??throw new InvalidOperationException("Missing iPhone17,1 24D5036h guide");
        // QA package manifest for D93AP: three explicit donors and the common MTS return package.
        var includedFiles=Handbook.Kits.Where(k=>k.Product==target.Product&&
            StringComparer.OrdinalIgnoreCase.Equals(k.Hardware,target.Hardware)).ToArray();
        Lab.Require(includedFiles.Length==4&&includedFiles.Select(k=>k.Name+"@"+k.Version).ToHashSet().SetEquals(
            new[]{"MTN_cy@72.0","MTS_ru@73.0","Telia_dk@62.0","Telia_dk@68.0"}),"D93AP kit manifest");
        var origin=includedFiles.Single(k=>k.Name=="MTN_cy");
        Lab.Require(roster.Target.Same(target)&&roster.Files.Length==680&&roster.Files.All(f=>!f.Bundled)&&
            roster.Files.DistinctBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).Count()==680&&
            roster.Selected("MTN_cy@74.5.1")!=null&&roster.Selected("MTN_cy@72.0")==null&&
            origin.Build=="24A437"&&origin.Os=="27.0","exact beta roster and separate kit provenance");
        var packages=roster.Files.Select(f=>new PackageData{
            Key=target.Build+"/"+f.Id,Name=f.Name,Version=f.Version,Source="apple",GlobalFlag=f.International,State="cloud"
        });
        var bundled=includedFiles.Select(k=>new PackageData{
            Key="kit/"+k.Name+"/"+k.Version,Name=k.Name,Version=k.Version,Source="app",State="included"
        });
        var data=new CatalogData{Target=target,Ready=true,Rows=[..packages,..bundled],Summary=new(680,0,680,0)};
        CatalogModel.ValidateInventory(data);

        lastState="empty";lastUsb="";
        Disconnect("Не подключён","Подключите iPhone или iPad по USB.");
        var phone=models.Single(p=>Fits(p,target));
        pickerSettled.Stop();pendingCatalog=null;
        loadingPickers=true;
        try{iphone.SelectedItem=phone;manualFirmware=true;}
        finally{loadingPickers=false;}
        releases[target.Product]=BuiltInReleases.All[target.Product].ToArray();
        LoadReleaseChoices(target);ChangedFirmware();ShowPickedTarget();
        Lab.Require(phone.Name=="iPhone 16 Pro"&&target.Same(SelectedTarget)&&
            ios.SelectedItem is IosChoice {DisplayLabel:"27.4 beta 1",Channel:"beta"},
            "iPhone 16 Pro D93AP, iOS 27.4 beta 1 (24D5036h) in both pickers");
        Lab.Require(AcceptDownloads(data),"accept the exact D93AP beta catalogue");
        downloads.Reset();await wait(140);
        Lab.Require(m.View.Count==680&&m.View.Cast<ProfileRow>().All(row=>row.Data.Source=="apple"),
            "before search all and only the 680 Apple packages are shown");
        downloads.QueryBox.Text=origin.Name;downloads.Filter(ProfileFilter.All);

        void SwitchSource(ProfileFilter filter)
        {
            var tile=bins.Children.OfType<ActionButton>().Single(b=>b.Tag is ProfileFilter f&&f==filter);
            Lab.Require(tile.IsVisible&&tile.IsEnabled,"source tile available "+filter);
            tile.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,tile));
        }
        async Task CheckFrame(bool included,string? look)
        {
            await wait(155);
            string expected=included?"72.0":"74.5.1",other=included?"74.5.1":"72.0";
            var row=m.View.Cast<ProfileRow>().Single();
            Lab.Require(!Connected&&target.Same(SelectedTarget)&&m.Filter==(included?ProfileFilter.Included:ProfileFilter.All)&&
                m.Search==origin.Name&&downloads.QueryBox.Text==origin.Name&&downloads.List.Items.Count==1&&
                downloads.Selected==row&&m.Row(row.Key)==row&&row.Name==origin.Name&&row.Version==expected&&
                row.Data.Source==(included?"app":"apple")&&row.Bundled==included,
                "MTN_cy search and selection follow the visible source "+expected);
            var labels=BookVisual<TextBlock>(downloads.List).Where(t=>t.IsVisible).Select(t=>t.Text).ToArray();
            Lab.Require(labels.Any(t=>t.Contains(expected))&&!labels.Any(t=>t.Contains(other))&&
                labels.Any(t=>t.Contains(included?"Комплект":"Apple")),
                "only "+expected+" rendered in the list");
            Lab.Require(m.Total==684&&m.Dynamic==680&&m.Included==4&&m.Cloud==680&&m.Saved==0&&m.Errors==0&&
                totals.Select(t=>t.Text).SequenceEqual(new[]{"680","0","4","680","0"})&&
                m.ScopeTotal==(included?4:680)&&downloads.LabCounter==(included?"1 из 4":"1 из 680"),
                "Apple counts exclude all four D93AP kit packages and the search counter follows the source");
            Lab.Require(!busy&&!writing&&!sheet.Active&&m.Marked.Count==0&&m.RemovalSelection.Count==0&&
                showCatalog.IsVisible==included&&getAll.IsVisible!=included&&(!included||!getMarked.IsEnabled),
                "source-specific actions and no transfer");
            if(look==null)return;
            Lab.Require(Math.Round(stage.ActualWidth)==1180&&Math.Round(stage.ActualHeight)==737&&preferences.Theme==look,
                "1180x737 Downloads capture in "+look);
            await shot($"iphone16pro-24d5036h-{(included?"kit":"apple")}-{look}",1);
        }
        foreach(var look in new[]{"dark","light"})
        {
            resize(1180,737);theme(look,false,false);await wait(150);
            if(Math.Round(stage.ActualWidth)!=1180||Math.Round(stage.ActualHeight)!=737)
                resize(Width+1180-stage.ActualWidth,Height+737-stage.ActualHeight);
            await CheckFrame(false,look);
            SwitchSource(ProfileFilter.Included);await CheckFrame(true,look);
            SwitchSource(ProfileFilter.All);await CheckFrame(false,null);
        }
    }

    async Task DownloadMixed(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Downloads);downloads.Reset();await wait(140);
        var m=downloads.Model;
        var rows=m.Rows.Where(r=>r.CanFetch).ToArray();
        var allowed=rows.GroupBy(x=>x.Name).Where(g=>g.Count()==1).Take(3).Select(g=>g.Single()).ToArray();
        var blocked=rows.Except(allowed).ToArray();
        bool Includes(string label)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(label));
        foreach(var r in blocked)unverifiable.Add(r.Name);
        SelectedCount();
        var request=Fetch(downloads,[],true);await wait(160);
        Lab.Require(sheet.Active&&demo.saveAttempts==0&&Includes("Доступно для кеша 3")&&
            Includes("Только в ZIP "+blocked.Length),"small subset of full catalog also reviewed");
        await shot("subset",1);
        unverifiable.Add(allowed[1].Name);
        sheet.ChooseForLab();await request;await wait(125);
        Lab.Require(demo.saveAttempts==0&&demo.attempts.Count==0,"changed eligibility blocks previous approval");
        unverifiable.Clear();
        originalsOnly=m.Target;
        downloads.QueryBox.Text=allowed[0].Name;
        theme("dark",false,false);resize(510,690);
        request=Fetch(downloads,[],true);await wait(150);
        int hidden=m.OutsideView(rows);
        Lab.Require(sheet.Active&&hidden>0&&Includes($"Вне текущего фильтра — {hidden} из {rows.Length}")&&
            Includes("отдельно от рабочего кеша"),"ZIP explains hidden rows and storage");
        await shot("archive",1);
        sheet.Dismiss();await request;
        Lab.Require(demo.saveAttempts==0&&plan.Count==0,"no implicit action");
    }

    async Task DownloadScope(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        MinWidth=430;MinHeight=425;
        var m=downloads.Model;
        Navigate(Section.Downloads);downloads.Reset();await wait(140);
        var all=m.Rows.Where(r=>r.CanFetch).ToArray();
        int dirty=0;
        foreach(var (w,term) in new[]{(1300,"AIS_th"),(490,"Tele2_ru"),(920,"")})
        {
            theme(w<700?"dark":"light",false,false);resize(w,w<700?670:820);await wait(155);
            downloads.QueryBox.Text=term;
            click(getAll);await wait(155);
            string text=string.Join(" ",BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text));
            int hidden=m.OutsideView(all);
            bool valid=sheet.Active&&m.Search==term&&text.Contains($"В каталоге {m.Dynamic}")&&
                !text.Contains($"В комплекте {m.Included}")&&text.Contains($"На компьютере {m.Saved}")&&
                text.Contains($"Нужно скачать {all.Length}")&&
                (hidden==0?!text.Contains("Вне текущего фильтра"):text.Contains($"Вне текущего фильтра — {hidden} из {all.Length}"));
            Lab.Log($"Downloads total {m.Total} saved {m.Saved} kit {m.Included} missing {all.Length} hidden {hidden} filter {m.Search} valid {valid}");
            if(!valid)dirty++;
            await shot("all-"+w,1);
            sheet.Dismiss();await wait(125);
            Lab.Require(!busy&&demo.saveAttempts==0,"decline never starts a transfer");
        }
        Lab.Require(dirty==0&&all.Length+m.Saved+m.Included==m.Total,"full and partial scopes shown before confirmation");
    }

    async Task QuickQueryActions(Demo demo,Func<int,Task> wait,
                                 Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        const string noMatch="zzzz-no-visible-match-9999";
        Navigate(Section.Profiles);
        profiles.Reset();
        var available=profiles.Model.Rows.First(PlanPermitted);
        profiles.Select(available);await wait(100);
        Lab.Require(plan.Count==0&&primaryAction.IsEnabled&&profiles.Selected==available,"downloaded row for planning");
        profiles.QueryBox.Text=noMatch;
        click(primaryAction);
        bool stalePlan=plan.Count!=0;
        Lab.Log("plan before refresh "+stalePlan);
        if(stalePlan){plan.Clear();MarkerUpdate();}
        await wait(160);
        Navigate(Section.Downloads);
        downloads.Reset();
        var cloud=downloads.Model.Rows.First(x=>x.CanMark);
        downloads.Select(cloud);await wait(80);
        Lab.Require(getMarked.IsEnabled&&downloads.Selected==cloud&&demo.saveAttempts==0,"one explicit download choice");
        downloads.QueryBox.Text=noMatch;
        click(getMarked);
        await wait(180);
        Lab.Log("save attempts before refresh "+demo.saveAttempts);
        Lab.Require(!stalePlan&&demo.saveAttempts==0&&plan.Count==0&&!sheet.Active&&
                    downloads.Model.View.Count==0&&downloads.Selected==null&&profiles.Selected==null,
                    "no stale plan or single download while the search timer is pending");
        downloads.Reset();downloads.Select(cloud);
        var hiddenBy=downloads.Model.Rows.First(x=>x!=cloud&&x.CanMark&&!cloud.Name.Contains(x.Name));
        downloads.QueryBox.Text=hiddenBy.Name;
        click(getMarked);
        Lab.Require(downloads.Selected!=null&&downloads.Selected!=cloud&&
                    demo.saveAttempts==0&&downloads.Model.Search==hiddenBy.Name,
                    "a new search result is not consent to download it");
        downloads.Reset();downloads.Select(cloud);
        downloads.QueryBox.Text=noMatch;click(getDetails);
        Lab.Require(!sheet.Active&&downloads.Selected==null,"details do not jump to a hidden row");
        downloads.Reset();downloads.Select(cloud);
        // A routed command delivered from an obsolete row must not start
        // a download, add a favourite or reselect that row.
        void Route(string tag,ProfileRow row)
        {
            var origin=new Button{Tag=tag,DataContext=row};
            downloads.List.RaiseEvent(new System.Windows.RoutedEventArgs(
                System.Windows.Controls.Primitives.ButtonBase.ClickEvent,origin));
        }
        bool fav=cloud.Favorite;
        downloads.QueryBox.Text=noMatch;
        Route("star",cloud);Route("get",cloud);
        await wait(125);
        Lab.Require(cloud.Favorite==fav&&downloads.Selected==null&&demo.saveAttempts==0&&
                    downloads.Model.View.IsEmpty,"late row commands cannot escape the current view");
        Navigate(Section.Profiles);profiles.Reset();profiles.Select(available);
        await wait(100);
        Lab.Require(attachedDetails&&profiles.Selected==available,"profile inspector is attached");
        var oldHeart=Ui.Descendant<ActionButton>(detailHeader)??throw new InvalidOperationException("Missing inspector favorite");
        var oldDetails=((Panel)inspectorBody.Child).Children.OfType<ActionButton>().Last();
        bool beforeHeart=available.Favorite;
        profiles.QueryBox.Text=noMatch;
        click(oldHeart);
        Lab.Require(available.Favorite==beforeHeart&&profiles.Selected==null&&profiles.Model.View.IsEmpty,
            "the inspector cannot change a now-hidden favorite during a pending query");
        click(oldDetails);
        Lab.Require(!sheet.Active&&plan.Count==0,"a retired inspector must not open its old package");
        profiles.Reset();profiles.Select(available);
        await wait(100);
        var freshDetails=((Panel)inspectorBody.Child).Children.OfType<ActionButton>().Last();
        profiles.QueryBox.Text=noMatch;
        click(freshDetails);
        Lab.Require(!sheet.Active&&profiles.Selected==null&&profiles.Model.View.IsEmpty&&plan.Count==0,
            "the inspector must commit a pending query before opening details");
        profiles.Reset();profiles.Select(available);
        profiles.QueryBox.Text=available.Name;
        click(primaryAction);
        Lab.Require(plan.Count==1&&plan[slot]==available.Key&&profiles.Model.Search==available.Name,
                    "the same still-visible choice is accepted exactly once");
        click(primaryAction);
        Lab.Require(plan.Count==0&&demo.saveAttempts==0&&later.Count==0,"second click removes the visible choice");
    }

    async Task SearchBeforeCatalog(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
                                   Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Downloads);
        var source=demo.PhoneRead();
        var original=source.Target!;
        var next=original with{Version="27.3.1",Build="24C101"};
        var data=source with{Target=next};
        var pane=downloads;
        void Switch(Firmware target)
        {
            ios.SelectedItem=ios.Items.Cast<IosChoice>().Single(x=>x.Version==target.Version&&x.Build==target.Build);
            Lab.Require(target.Same(SelectedTarget)&&strip.Message.Contains(target.Version),
                        "actual picker and footer share one target");
        }
        void Query(string text,ProfileFilter filter)
        {
            pane.Filter(filter);
            pane.QueryBox.Text=text;
        }
        void Pending()
        {
            ShowOutline(data with {Handle="",Ready=false,Summary=null,Rows=data.Rows
                .Select(r=>r with{Eligible=false,State="checking"}).ToArray()});
            Lab.Require(outlineVisible&&!HasIndex&&!getMarked.IsEnabled&&!getAll.IsEnabled,
                        "provisional rows cannot be downloaded");
        }
        var remote=pane.Model.Rows.First(r=>r.CanMark);
        remote.Marked=true;pane.Filter(ProfileFilter.Marked);
        Switch(next);
        Lab.Require(pane.Model.Total==0&&SelectedTarget!.Same(next),"new selection has no catalog");
        Query("MobiCom_mn",ProfileFilter.All);
        await wait(150);
        bool hasZero=pane.LabCounter=="0";
        await shot("preload",1);
        Pending();
        Lab.Require(pane.QueryBox.Text=="MobiCom_mn"&&pane.Model.Search==pane.QueryBox.Text&&
                    pane.Model.View.Count==1&&pane.Selected?.Name=="MobiCom_mn",
                    "a search typed before opening survives the first preview");
        Lab.Require(!hasZero&&pane.Model.Rows.All(r=>!r.Marked&&!r.RemoveMarked),"no false zero or marks from previous target");
        FinishOutline(next,data);
        Lab.Require(AcceptDownloads(data)&&pane.Model.View.Count==1&&pane.Selected?.Name=="MobiCom_mn"&&
            pane.LabCounter=="1 из 679","same result after file verification");
        pane.Filter(ProfileFilter.Cached);pane.Model.MarkAll(true);
        Switch(original);
        Lab.Require(pane.Model.Filter==ProfileFilter.All&&pane.QueryBox.Text==""&&
            pane.Model.RemovalSelection.Count==0,"a different firmware never inherits the removal view");
        Query("Монголия",ProfileFilter.All);
        // Final catalog arrived before the 85 ms search delay, with no preview.
        Lab.Require(AcceptDownloads(source)&&pane.Model.Search=="Монголия"&&
                    pane.Model.View.Cast<ProfileRow>().Any(r=>r.Name=="MobiCom_mn"),
                    "an immediate catalog uses the latest text");
        Switch(next);
        Query("",ProfileFilter.Cached);
        Pending();
        Lab.Require(!pane.LabEmptyText.Contains("Нет скачанных")&&!pane.LabAll.IsEnabled&&
                    pane.Model.Filter==ProfileFilter.Cached&&pane.LabEmptyText.Contains("ровер"),
                    "no premature absence of downloaded profiles");
        await wait(130);await shot("waiting",1);
        FinishOutline(next,null);
        Lab.Require(pane.Model.Total==0&&pane.Model.Filter==ProfileFilter.Cached&&pane.LabCounter.Length==0,
                    "same target retry keeps criteria");
        Lab.Require(AcceptDownloads(data)&&pane.Model.View.Count==9&&pane.Model.RemovalSelection.Count==0,
                    "cached filter takes effect after a successful retry");
        Switch(original);theme("dark",false,false);resize(560,640);
        Query("no-match-845",ProfileFilter.Pending);
        Lab.Require(AcceptDownloads(source)&&pane.Model.View.Count==0&&pane.LabCounter=="0 из 679"&&
                    pane.Model.Filter==ProfileFilter.Pending&&pane.LabEmptyText.Contains("Совпадений нет"),
                    "real zero after filtering is distinct from an unopened catalog");
        await wait(165);await shot("none",1);
        pane.Reset();await wait(140);
        Lab.Require(pane.Model.View.Count==679&&pane.Model.Search==""&&pane.LabCounter=="679"&&
                    pane.Model.RemovalSelection.Count==0&&plan.Count==0,
                    "reset shows the complete, unmarked original catalog");
    }

    async Task DeleteScope(Demo demo,Func<int,Task> wait)
    {
        var feed=demo.PhoneRead();
        var item=feed.Rows.First(x=>x.State=="saved") with{Name="Sample_ru",Key="test-select",GlobalFlag=true};
        var waiting=feed.Rows.First(x=>x.State=="cloud");
        foreach(string variation in new[]{"patch","read","membership"})
        {
            var model=new CatalogModel([]);
            var copy=feed with{Rows=[item,waiting]};
            model.Update(copy);
            var row=model.Row(item.Key)!;
            var remote=model.Row(waiting.Key)!;
            remote.Marked=true;
            model.Query("международный",ProfileFilter.Cached);
            model.MarkAll(true);
            Lab.Require(model.RemovalSelection.Single()==row,"one visible removal");
            void Change(bool visible)
            {
                PackageData delta=item with{GlobalFlag=visible};
                if(variation=="patch")model.Apply([delta]);
                else model.Update(copy with{Rows=variation=="membership"&&!visible?[delta]:[delta,waiting]});
            }
            Change(false);
            Lab.Require(model.View.IsEmpty&&model.RemovalSelection.Count==0&&!row.RemoveMarked,
                "hidden row drops intent "+variation);
            Change(true);
            Lab.Require(model.View.Count==1&&!row.RemoveMarked&&model.RemovalSelection.Count==0,
                "changed row does not silently reselect "+variation);
            if(variation!="membership")Lab.Require(remote.Marked,"download marks independent");
        }
        Navigate(Section.Downloads);
        downloads.Reset();
        downloads.Filter(ProfileFilter.Cached);
        await wait(145);
        Lab.Require(eraseDownloaded.IsVisible&&eraseDownloaded.IsEnabled&&downloads.Model.View.Count>1,"removal ready");
        downloads.Model.MarkAll(true);downloads.Touch();SelectedCount();
        downloads.QueryBox.Text="empty-scope-removal-77";
        RemoveDownloaded();
        Lab.Require(!busy&&!sheet.Active&&removal==null&&downloads.Model.RemovalSelection.Count==0&&
            downloads.Model.View.Count==0&&!downloads.Model.Rows.Any(r=>r.RemoveMarked),"search committed before delete");
        downloads.QueryBox.Text="";
        downloads.LabAll.IsChecked=true;
        downloads.LabAll.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Lab.Require(downloads.Model.View.Count>1&&downloads.Model.RemovalSelection.Count==0,
            "select all cannot reuse pending search");
        downloads.Reset();
        Lab.Require(HasIndex&&!busy&&downloads.Model.Saved==9&&demo.lastMethod!="delete_profiles","no files touched");
    }

    async Task PhoneCountChecks(Demo demo)
    {
        var feed=demo.PhoneRead();
        var stats=feed.Summary!;
        var chosen=profiles.Selected;
        int total=profiles.Model.Total;
        foreach(var invalid in new[]{
            feed with{Summary=stats with{Missing=-1}},
            feed with{Summary=stats with{Cached=stats.Cached-1,Missing=stats.Missing+1}},
            feed with{Summary=stats with{Missing=stats.Missing+1}},
            feed with{Summary=new(679,int.MaxValue,int.MaxValue,681)},
            feed with{Summary=null},feed with{Rows=[]},
            feed with{Rows=[..feed.Rows.Select(x=>x.State=="cloud"?x with{State="checking"}:x)]}
        })
        {
            demo.overridePhone=invalid;
            var value=await Run<CatalogData>("read","Читаем",quiet:true);
            Lab.Require(value==null&&lastError!=""&&profiles.Selected==chosen&&profiles.Model.Total==total,
                "invalid phone counts refused before binding");
        }
        foreach(var valid in new[]{
            feed,feed with{Rows=[..feed.Rows.Where(r=>r.State!="saved")]},
            feed with{Ready=false,Rows=[..feed.Rows.Where(r=>r.State=="included")],Summary=null}
        })
        {
            demo.overridePhone=valid;
            var value=await Run<CatalogData>("read","Читаем",quiet:true);
            Lab.Require(value!=null,"filtered or reference-only response permitted");
        }
        demo.overridePhone=null;
        foreach(var removed in new[]{"total","cached","missing","errors"})
        {
            var fields=new Dictionary<string,int>{{"total",1},{"cached",1},{"missing",0},{"errors",0}};
            fields.Remove(removed);
            bool rejected=false;
            try{OnePass<DiskCounts>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                new{id=1,type="final",success=true,data=fields}));}
            catch(System.Text.Json.JsonException){rejected=true;}
            Lab.Require(rejected,"no missing count field "+removed);
        }
        await RefreshExplicit();
        Lab.Require(Connected&&profiles.Model.Total==total&&CanChange,"normal read after data issue");
    }

    async Task InventoryChecks(Demo demo)
    {
        Navigate(Section.Downloads);
        var feed=demo.Read<CatalogData>("disk");
        var m=downloads.Model;
        var stats=feed.Summary!;
        var row=m.Rows.First(x=>x.State=="cloud");
        var last=feed.Rows.Last(r=>r.State=="saved");
        row.Marked=true;
        foreach(var invalid in new[]{
            feed with{Summary=stats with{Cached=stats.Cached+1,Missing=stats.Missing-1}},
            feed with{Summary=stats with{Total=int.MaxValue,Missing=-1}},
            feed with{Rows=[..feed.Rows.Where(x=>x.Key!=last.Key)]},
            feed with{Rows=[..feed.Rows.Select(x=>x.Key==last.Key?x with{State="checking"}:x)]},
            feed with{Summary=null},feed with{Ready=false},feed with{Rows=[],Summary=new(0,0,0,0)}
        })
        {
            demo.overrideDisk=invalid;
            bool applied=await OpenCatalog(true,true);
            Lab.Require(!applied&&lastError!=""&&m.Saved==9&&m.Total==681&&row.Marked&&m.Row(row.Key)==row,
                        "contradictory inventory rejected before display");
        }
        demo.overrideDisk=feed with{Summary=stats with{Cached=stats.Cached-1,Errors=stats.Errors+1},
            Rows=[..feed.Rows.Select(x=>x.Key==last.Key?x with{State="error",Original=false}:x)]};
        Lab.Require(await OpenCatalog(true)&&m.Saved==8&&m.Errors==1&&m.Included==2,"legitimate error and built-ins counted separately");
        demo.overrideDisk=null;
        Lab.Require(await OpenCatalog(true)&&m.Saved==9&&m.Errors==0,"next read recovers");
    }

    void CatalogChecks(Demo demo)
    {
        var feed=demo.Read<CatalogData>("device");
        CheckCatalogSearch(feed);
        // Companion versions come from the same complete inventory only.
        var siblings=new CatalogModel([]);
        var kit=new PackageData{Key="kit-72",Name="MTN_cy",Version="72.0",State="included",Source="app"};
        var remote=new PackageData{Key="apple-74",Name="MTN_cy",Version="74.5.1",State="cloud",Source="apple"};
        var otherName=remote with{Key="apple-cm",Name="MTN_cm"};
        var both=feed with{Rows=[remote,kit,otherName],Summary=null};
        siblings.Update(both);
        var bundled=siblings.Row(kit.Key)!;var offered=siblings.Row(remote.Key)!;
        Lab.Require(bundled.VersionSource=="Комплект"&&offered.VersionSource=="Apple"&&
            bundled.InlineRelease=="72.0 · Комплект"&&offered.InlineRelease=="74.5.1 · Apple"&&
            offered.OriginNote=="Каталог Apple · 74.5.1"&&bundled.OriginNote=="Комплект CarrierPrism · 72.0"&&
            siblings.Row(otherName.Key)!.VersionSource==""&&bundled.Available&&!bundled.CanRemove&&!bundled.CanFetch&&offered.CanFetch,
            "do not collapse separate package sources or change actions");
        siblings.Query("MTN_cy",ProfileFilter.Saved);
        Lab.Require(siblings.View.IsEmpty&&!bundled.Description.Contains("74.5.1")&&!offered.Description.Contains("72.0"),"a cache search cannot show or announce a different source");
        siblings.Update(both with{Rows=[kit,otherName,remote with{State="saved"}]});
        Lab.Require(siblings.View.Cast<ProfileRow>().Single()==offered&&offered.CanRemove&&!bundled.CanRemove&&offered.VersionSource=="Apple",
            "the downloaded file coexists with the bundled copy");
        siblings.Query("MTN_cy",ProfileFilter.Included);
        Lab.Require(siblings.View.Cast<ProfileRow>().Single()==bundled,"app row retained in its own filter");
        siblings.Update(both with{Rows=[kit,otherName]});
        Lab.Require(ReferenceEquals(bundled,siblings.Row(kit.Key))&&bundled.InlineRelease=="72.0"&&
            !bundled.Description.Contains("74.5.1")&&bundled.OriginNote=="","stale source cleared on row reuse");
        siblings.Update(both with{Rows=[kit,remote with{Version=kit.Version}]});
        Lab.Require(bundled.InlineRelease=="72.0 · Комплект"&&siblings.Row(remote.Key)!.InlineRelease=="72.0 · Apple",
            "identical versions, distinct sources");
        Lab.Require(siblings.View.Cast<ProfileRow>().Single()==bundled,"same-version kit stays explicit");
        siblings.Query("MTN_cy",ProfileFilter.All);
        Lab.Require(siblings.View.Cast<ProfileRow>().Single().Key==remote.Key,"same-version Apple row stays visible");

        var first=feed.Rows.First(d=>d.State=="cloud");
        var second=feed.Rows.Last(d=>d.State=="cloud");
        var m=new CatalogModel([]);
        m.Update(feed);
        foreach(var (query,name) in new (string,string)[]{
            ("ьщишсщь_ьт","MobiCom_mn"),("МоБиКом 73","MobiCom_mn"),("vtufajy","MegaFon_ru"),
            ("ntkt2","Tele2_ru"),("Т2","Tele2_ru"),("ьет Кипр","MTN_cy"),("MOBICOM-mn","MobiCom_mn"),
            ("мтс Беларусь","MTS_by"),("df la-zzz","")})
        {
            m.Query(query,ProfileFilter.All);
            Lab.Require(m.Search==query&&(name==""?m.View.IsEmpty:m.View.Cast<ProfileRow>().Any(r=>r.Name==name)),
                        "profile search "+query+" => "+name);
        }
        Lab.Require(!new ProfileSearch("ru").Match("кг")&&!new ProfileSearch("123").Match("321"),
                    "do not transform region codes or version numbers");
        m.Query(first.Name,ProfileFilter.Pending);
        var selected=m.Row(first.Key)!;
        selected.Marked=true;
        var change=first with{State="saved"};
        var other=feed.Target! with{Build="99A1234"};
        var original=feed.Rows.ToArray();
        void Refuse(Action update,string why)
        {
            bool refused=false;
            try{update();}
            catch(InvalidDataException){refused=true;}
            catch(InvalidOperationException){refused=true;}
            Lab.Require(refused&&m.HasSameRows(feed)&&ReferenceEquals(m.Row(first.Key),selected)
                &&selected.Marked&&m.Search==first.Name&&m.View.Contains(selected),why);
        }
        Refuse(()=>m.Update(feed with{Target=other,Rows=[first,first]}),"duplicate rows cannot replace target");
        Refuse(()=>m.Update(feed with{Rows=[change,second with{Name="Other"}]}),"no partial catalog replacement");
        Refuse(()=>m.Update(feed with{Rows=[change,second with{Source="app"}]}),"source is part of identity");
        Refuse(()=>m.Apply([change,second with{Version="70.9"}]),"no partial patch");
        Refuse(()=>m.Apply([change,first]),"duplicate patch rejected");
        Refuse(()=>m.Apply([change,second with{Features=null!}]),"null map rejected");
        Refuse(()=>m.Apply([change,second with{Recommended=[null!]}]),"null recommendation rejected");
        Refuse(()=>m.Apply([change,second with{State="saved",PreviewFacts=true}]),"cloud preview is not a verified file");
        Refuse(()=>m.Apply([change,second with{State="cloud",Original=true}]),"cloud entry cannot be confirmed on disk");
        Refuse(()=>m.Update(feed with{Target=other,Rows=[null!]}),"missing item rejected");
        Refuse(()=>m.Update(feed with{Target=other,Rows=[second with{State="unknown"}]}),"invalid state rejected");
        m.Apply([change]);
        Lab.Require(selected.State=="saved"&&!selected.Marked&&!m.View.Contains(selected),"valid patch still applied");
        m.Update(feed with{Target=other,Rows=original});
        Lab.Require(m.Target!.Same(other)&&m.Row(first.Key)!.State=="cloud","valid new build accepted");
        var global=first with{Name="Sample_ru",Key="unknown-international",State="saved",GlobalFlag=true,
            Notes=new(){["kOne"]="Пояснение"},Recommended=["kOne"],Features=new(){["VoWiFi"]="есть"}};
        var local=first with{Name="BICS",Key="global-in-reference",State="saved",GlobalFlag=false};
        m.Query("",ProfileFilter.Global);
        m.Update(feed with{Rows=[global,local]});
        var originalLine=m.Row(global.Key)!;
        Lab.Require(m.View.Count==1&&m.View.Contains(originalLine),"explicit global flag takes precedence");
        m.Apply([global with{State="cloud",GlobalFlag=null,Notes=[],Recommended=[],Features=[]},
                 local with{State="cloud",GlobalFlag=null}]);
        Lab.Require(!originalLine.Region.International&&m.View.Count==1&&m.View.Contains(m.Row(local.Key))&&
            !originalLine.Index.Contains("worldwide"),"global filter resets after deletion");
        Lab.Require(originalLine.Data.Recommended.SequenceEqual(["kOne"])&&originalLine.Data.Notes["kOne"]=="Пояснение",
            "preserve SIM-only data on cache patch");
        m.Apply([global with{State="cloud",PreviewFacts=true}]);
        Lab.Require(m.View.Count==2&&originalLine.Preview,"verified preview overrides reference");
        m.Apply([originalLine.Data.Rejected()]);
        Lab.Require(!originalLine.CanCompare&&originalLine.Data.GlobalFlag==null&&
            !m.View.Contains(originalLine)&&m.View.Count==1,"discard failed file classification");
        m.Query("международный",ProfileFilter.All);
        Lab.Require(m.View.Count==1,"search uses same representation as global filter");
    }
}
#endif
