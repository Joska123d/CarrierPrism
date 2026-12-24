#if QA
using System.IO;
using System.Windows.Controls;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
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
            pane.LabCounter=="1 из 681","same result after file verification");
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
        Lab.Require(AcceptDownloads(source)&&pane.Model.View.Count==0&&pane.LabCounter=="0 из 681"&&
                    pane.Model.Filter==ProfileFilter.Pending&&pane.LabEmptyText.Contains("Совпадений нет"),
                    "real zero after filtering is distinct from an unopened catalog");
        await wait(165);await shot("none",1);
        pane.Reset();await wait(140);
        Lab.Require(pane.Model.View.Count==681&&pane.Model.Search==""&&pane.LabCounter=="681"&&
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
