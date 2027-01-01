#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task TrioGaps(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var sample=Handbook.Examples.Snapshots.First(s=>!s.Target.Tablet);
        var a=WishDatum("Wi-Fi","Выключено","Нет данных",null,"Internet") with{Name="Base"};
        var b=WishDatum("IMS","Включено","Нет данных",false,"Data") with{Name="Option1"};
        var c=WishDatum("Сотовая сеть","Включено","Включено",true,"Data") with{Name="Option2"};
        var trio=new ProfileTrio(a,[b,c],0,1){Manual=true};
        var selected=trio.Rows(0,1).Where(f=>f.Label is "Приоритет звонков" or "VoWiFi в роуминге").ToArray();
        Lab.Require(selected.Length==2,"mixed explicit and incomplete data");
        var none=new ProfileTrio.Field("Проверка услуг оператором",Handbook.Server,Handbook.Absent,Handbook.Absent,Handbook.Absent);
        var partial=none with{A="service.example"};
        var masked=none with{B=Handbook.Hidden};
        Lab.Require(none.HasGap&&none.Unspecified&&!none.Different&&
            partial.HasGap&&!partial.Unspecified&&partial.Different&&!partial.ExplicitDifference(partial.A)&&
            masked.HasGap&&!masked.Unspecified&&
            trio.Export("Пример",0,1,[none],false).Contains(ProfileTrio.UnknownNote)&&
            trio.Export("Пример",0,1,[partial],false).Contains(ProfileTrio.IncompleteNote),
            "trio differentiates missing, redacted and declared service addresses");
        var payload="";
        publishToClipboard=text=>payload=text;
        resize(1240,880);
        ShowTrio(trio,null,new BookSource(sample,profiles,"Пример"));await wait(150);
        ActionButton ByName(string label)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==label);
        bool Includes(string label)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text==label);
        await shot("initial",1);
        Lab.Require(trio.Export("Пример",0,1,selected,false).Contains("неполные данные"),"warning survives a mixed export");
        var missing=ByName("Фильтр · Неполные данные");
        click(ByName("Фильтр · VoWiFi"));click(missing);await wait(80);
        Lab.Require(Includes("Приоритет звонков")&&!Includes("VoWiFi в роуминге"),"preset and gaps combine");
        click(ByName("Скопировать"));
        Lab.Require(payload.Contains("Приоритет звонков")&&!payload.Contains("VoWiFi в роуминге"),"only filtered trio exported");
        resize(480,725);theme("dark",false,false);await wait(180);
        click(ByName("Поменять варианты местами"));await wait(90);
        Lab.Require(Includes("Приоритет звонков")&&!Includes("VoWiFi в роуминге"),"swap and resize retain both filters");
        await shot("compact",1);
        click(missing);await wait(80);
        Lab.Require(Includes("VoWiFi в роуминге")&&!Includes("Режим модема"),"second press restores search only");
        click(missing);BookVisual<CheckBox>(sheet).Single().IsChecked=true;await wait(100);
        Lab.Require(Includes("VoWiFi в роуминге")&&plan.Count==0,"differences never trapped by the other filter");
        sheet.Dismiss();
    }

    // Only the two embedded rosters are real. Cache states, keys and SIM are in-memory fixtures.
    static void Specific5036H()
    {
        const string name="MTN_cy",query="=MTN_cy",version="74.5.1";
        var target=new Firmware("iPhone17,1","D93AP","27.4","24D5036h");
        var next=target with{Build="24D5036l"};
        var first=Handbook.Exact(target)??throw new InvalidOperationException("Missing iPhone17,1 24D5036h example");
        var second=Handbook.Reference(next)??throw new InvalidOperationException("Missing iPhone17,1 24D5036l reference");
        var kit=new PackageData{Key="kit/MTN_cy/72.0",Name=name,Version="72.0",Source="app",State="included"};

        CatalogData Inventory(GuideSet set)
        {
            Lab.Require(set.Files.Length==680&&set.Files.All(f=>!f.Bundled)&&
                set.Files.DistinctBy(f=>f.Name,StringComparer.OrdinalIgnoreCase).Count()==680&&
                set.Selected(name+"@"+version)!=null&&set.Selected("Ncell_np@74.5")!=null,
                set.Target.Build+" has 680 distinct Apple profiles and the expected MTN and Ncell versions");
            var apple=set.Files.Select(f=>new PackageData{
                Key=set.Target.Build+"/"+f.Id,Name=f.Name,Version=f.Version,Source="apple",
                GlobalFlag=f.International,State=f.Name switch{name=>"saved","Ncell_np"=>"error",_=>"cloud"}
            });
            var data=new CatalogData{Target=set.Target,Ready=true,Rows=[..apple,kit],Summary=new(680,1,678,1)};
            CatalogModel.ValidateInventory(data);
            return data;
        }

        static CatalogData Outline(CatalogData catalog)=>new(){
            Target=catalog.Target,
            Rows=catalog.Rows.Select(d=>new PackageData{
                Key=d.Key,Name=d.Name,Version=d.Version,Source=d.Source,State="checking",Eligible=false
            }).ToArray()
        };

        // Keep the existing shell, adapter, selection, favourites and plan untouched.
        var pane=new CatalogPane([name],files:true);
        var model=pane.Model;
        void Filter(ProfileFilter filter,string text="")
        {
            pane.QueryBox.Text=text;
            pane.Filter(filter); // Stop the UI debounce and commit this exact query.
        }
        void Whole(CatalogData data)
        {
            var visible=model.View.Cast<ProfileRow>().ToArray();
            var expected=data.Rows.Where(d=>d.Source=="apple").Select(d=>d.Key).ToHashSet(StringComparer.Ordinal);
            Lab.Require(model.Target?.Same(data.Target)==true&&model.HasSameRows(data)&&
                model.Rows.Count==681&&model.Index.Count==681&&model.Row(kit.Key)?.Data.Source=="app"&&
                model.Filter==ProfileFilter.All&&model.Search==""&&pane.QueryBox.Text==""&&
                visible.Length==680&&visible.All(r=>r.Data.Source=="apple")&&
                expected.SetEquals(visible.Select(r=>r.Key))&&pane.List.Items.Count==680&&pane.LabCounter=="680",
                data.Target!.Build+(data.Ready?" final":" outline")+" shows exactly the Apple roster");
            if(data.Ready)
                Lab.Require(model.Dynamic==680&&model.Included==1&&model.Saved==1&&model.Cloud==678&&model.Errors==1&&
                    model.Saved+model.Cloud+model.Errors==model.Dynamic&&model.Dynamic+model.Included==model.Rows.Count,
                    "the three Apple states partition the firmware and the kit is counted separately");
            else
                Lab.Require(model.Rows.All(r=>r.State=="checking"&&!r.CanFetch&&!r.CanMark&&!r.CanRemove)&&
                    !pane.LabAll.IsEnabled&&model.Saved+model.Cloud+model.Errors==0,
                    "preview rows have no download, removal or cache result");
        }
        void One(string key,string why)
        {
            Lab.Require(model.View.Count==1&&model.View.GetItemAt(0) is ProfileRow row&&row.Key==key&&
                ReferenceEquals(row,model.Row(key))&&ReferenceEquals(row,pane.Selected),why);
        }

        var full=Inventory(first);
        var preview=Outline(full);
        var appleKey=full.Rows.Single(d=>d.Source=="apple"&&d.Name==name).Key;
        pane.Accept(preview);
        Whole(preview);
        Filter(ProfileFilter.All,query+" 72.0");
        Lab.Require(model.View.IsEmpty&&pane.Selected==null,"the kit never flashes in an Apple preview search");
        Filter(ProfileFilter.All,query);
        One(appleKey,"preview search selects the firmware MTN version");
        pane.Accept(full);
        One(appleKey,"verification preserves the Apple selection");
        Lab.Require(model.Search==query&&pane.Selected is {Version:version,State:"saved"},
            "24D5036h keeps the exact query and resolves MTN 74.5.1");
        Filter(ProfileFilter.All);
        Whole(full);
        var marked=model.Rows.First(r=>r.State=="cloud"&&r.CanMark);
        marked.Marked=true;
        foreach(var filter in Enum.GetValues<ProfileFilter>().Where(f=>f!=ProfileFilter.Included))
        {
            Filter(filter);
            int count=filter switch{
                ProfileFilter.All=>680,ProfileFilter.Suggested=>0,ProfileFilter.Pending=>679,
                ProfileFilter.Remote=>678,ProfileFilter.Global=>model.Rows.Count(r=>r.Data.Source=="apple"&&r.Region.International),
                ProfileFilter.Marked or ProfileFilter.Problems or ProfileFilter.Starred or ProfileFilter.Saved or ProfileFilter.Cached=>1,
                _=>throw new InvalidOperationException("Unhandled filter "+filter)
            };
            Lab.Require(model.View.Count==count&&model.View.Cast<ProfileRow>().All(r=>r.Data.Source=="apple"),
                "ordinary filter excludes app rows "+filter);
        }
        foreach(var filter in new[]{ProfileFilter.Starred,ProfileFilter.Saved,ProfileFilter.Cached})
        {
            Filter(filter);
            One(appleKey,filter+" only shows the Apple MTN file");
        }
        var saved=model.Row(appleKey)!;
        saved.RemoveMarked=true;
        Lab.Require(model.RemovalSelection.SequenceEqual(new[]{saved}),"selection for removal targets the saved file");
        Filter(ProfileFilter.All,query+" 72.0");
        Lab.Require(model.View.IsEmpty&&!saved.RemoveMarked,"an Apple search cannot resolve kit 72.0 or retain hidden removal");
        Filter(ProfileFilter.Included,query+" 72.0");
        One(kit.Key,"the kit is explicitly accessible by version");
        var portable=model.Row(kit.Key)!;
        Lab.Require(portable.Bundled&&!portable.CanRemove&&!portable.CanFetch&&!portable.CanMark&&
            model.RemovalSelection.Count==0,"the portable file cannot be downloaded or removed");
        var reloaded=full with{Target=target with{},Rows=full.Rows.Reverse().Select(d=>d with{}).ToArray()};
        CatalogModel.ValidateInventory(reloaded);
        pane.Accept(reloaded);
        One(kit.Key,"an independent same-build reload keeps the explicit kit choice");
        Lab.Require(model.Filter==ProfileFilter.Included&&model.Search==query+" 72.0"&&
            pane.QueryBox.Text==model.Search&&model.HasSameRows(reloaded),"same build preserves filter and search");
        pane.Select(saved,reveal:false);
        One(appleKey,"an explicit link to the Apple row leaves the kit");
        pane.Select(portable,reveal:false);
        One(kit.Key,"an explicit kit link selects the correct physical row");
        Lab.Require(model.Filter==ProfileFilter.Included&&model.Marked.Count==1&&
            model.Marked[0].Key==marked.Key&&model.HiddenMarks(model.Marked)==1,
            "kit link opens its own filter and the marked Apple row remains outside the view");

        // Both betas have the same displayed system version, board and Apple file names.
        // Leave Included active. An explicit test-side reset would mask a target change bug.
        var later=Inventory(second);
        var laterPreview=Outline(later);
        pane.Accept(laterPreview);
        Whole(laterPreview);
        Lab.Require(model.Row(appleKey)==null&&model.Marked.Count==0&&model.RemovalSelection.Count==0,
            "a new build retires previous Apple identities");
        pane.Accept(later);
        Whole(later);
        Filter(ProfileFilter.Included,query);
        One(kit.Key,"the next build retains explicit access to the portable file");
        pane.Accept(full); // Direct reply without an outline.
        Whole(full);

        // A failed refresh throws away the rows. A retry of this exact build may
        // keep its explicit source, a different build must start at Apple.
        Filter(ProfileFilter.Included,query+" 72.0");
        pane.ClearCatalog(retry:true);
        Lab.Require(model.Target==null&&model.Total==0&&model.Marked.Count==0&&
            model.RemovalSelection.Count==0&&pane.Selected==null,"failed refresh leaves no live actions");
        pane.Accept(preview);
        One(kit.Key,"a failed refresh can be retried on the same target");
        pane.Accept(full);
        One(kit.Key,"an explicit kit selection survives the retry");
        Lab.Require(model.Search==query+" 72.0"&&model.InKit,"retry keeps the query for this exact build");
        pane.ClearCatalog(retry:true);
        pane.Accept(laterPreview);
        Lab.Require(!model.InKit&&string.IsNullOrEmpty(model.Search),"failed refresh cannot transfer a kit choice to another build");
        Whole(laterPreview);
        pane.Accept(later);
        Whole(later);
        Filter(ProfileFilter.Included,query);
        pane.ClearCatalog(retry:true);
        pane.Accept(full);
        Whole(full);
        Filter(ProfileFilter.Starred,query);
        pane.ClearCatalog(retry:true);
        pane.Accept(full);
        One(appleKey,"an Apple favorites query survives a retry");
        Lab.Require(model.Filter==ProfileFilter.Starred&&model.Search==query,"no loss of a pre-set Apple search");
        Filter(ProfileFilter.All);


        // A missing disk index removes the rows, even though a retry can keep its source.
        Filter(ProfileFilter.Included,query+" 72.0");
        var oldKit=pane.Selected!;
        pane.ClearCatalog(retry:true);
        Lab.Require(pane.Selected==null&&model.Total==0,"a failed read leaves no actionable row");
        pane.Accept(full);
        One(kit.Key,"retrying the same target keeps the explicitly selected kit");
        Lab.Require(model.InKit&&model.Search==query+" 72.0"&&!ReferenceEquals(oldKit,pane.Selected),
            "a retry resolves the same item on a fresh object");

        // Same displayed OS, same build, same file keys, different device and board.
        var otherSet=Handbook.Examples.Snapshots.Single(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build==target.Build);
        var otherModel=Inventory(otherSet);
        var oldApple=model.Row(appleKey)!;
        pane.ClearCatalog(retry:true);
        pane.Accept(Outline(otherModel));
        Whole(Outline(otherModel));
        pane.Accept(otherModel);
        Whole(otherModel);
        var newSelection=pane.Selected;
        pane.Select(oldApple,false);
        pane.Select(oldKit,false);
        Lab.Require(newSelection?.Data.Source=="apple"&&ReferenceEquals(newSelection,pane.Selected)&&
            !ReferenceEquals(model.Row(appleKey),oldApple)&&!model.InKit&&model.Marked.Count==0,
            "neither an old Apple object nor an old kit object can steal the new selection");

        // A preloaded favorite with a kit-only version cannot choose its Apple namesake.
        pane.ClearCatalog();
        Filter(ProfileFilter.Starred,query+" 72.0");
        pane.Accept(preview);
        Lab.Require(pane.Selected==null&&model.View.IsEmpty,"no hidden favorite in the outline");
        pane.Accept(full);
        Lab.Require(pane.Selected==null&&model.View.IsEmpty&&model.Filter==ProfileFilter.Starred&&
            pane.CommandRow()==null,"an empty favorite result cannot expose or act on a kit item");
        pane.ClearCatalog();
        pane.Filter(ProfileFilter.Starred);
        pane.QueryBox.Text=query; // Final reply arrives ahead of the query timer.
        pane.Accept(full);
        One(appleKey,"an Apple favorite typed into an empty table resolves after loading");
        Lab.Require(model.Filter==ProfileFilter.Starred&&model.Search==query,"preloaded favorite retained");
        pane.Reset();
        Whole(full);

        // A new release may not expose any included files, including on a failed retry.
        var onlyApple=later with{Rows=later.Rows.Where(p=>p.Source=="apple").ToArray()};
        CatalogModel.ValidateInventory(onlyApple);
        foreach(bool retrySource in new[]{false,true})
        foreach(bool usePreview in new[]{false,true})
        {
            var emptyKit=new CatalogPane([name],files:true);
            emptyKit.Accept(full);
            emptyKit.QueryBox.Text=query+" 72.0";
            emptyKit.Filter(ProfileFilter.Included);
            var priorKit=emptyKit.Selected!;
            Lab.Require(priorKit is {Data.Source:"app",Version:"72.0"}&&emptyKit.Model.InKit,
                "transition to a kit-free build begins from a real selected kit row");
            if(retrySource)emptyKit.ClearCatalog(retry:true);
            void AssertAppleOnly(CatalogData incoming)
            {
                emptyKit.Accept(incoming);
                var visible=emptyKit.Model;
                var selectedNow=emptyKit.Selected;
                emptyKit.Select(priorKit,false);
                Lab.Require(visible.Target?.Same(next)==true&&visible.Filter==ProfileFilter.All&&
                    visible.View.Count==680&&visible.Portable==0&&visible.Included==0&&
                    visible.Search==""&&emptyKit.QueryBox.Text==""&&visible.Row(priorKit.Key)==null&&
                    selectedNow?.Data.Source=="apple"&&ReferenceEquals(selectedNow,emptyKit.Selected)&&
                    visible.View.Cast<ProfileRow>().Select(r=>r.Key).ToHashSet().SetEquals(onlyApple.Rows.Select(r=>r.Key)),
                    $"zero-kit build uses only eligible Apple keys after retry={retrySource} ready={incoming.Ready}");
            }
            if(usePreview)AssertAppleOnly(Outline(onlyApple));
            AssertAppleOnly(onlyApple);
        }

        // Equal names and versions still have two physical keys. The SIM reports no source.
        var twin=new CatalogModel([name]);
        var file=full.Rows.Single(d=>d.Key==appleKey);
        var sameVersion=kit with{Key="kit/MTN_cy/"+version,Version=version};
        var pair=new CatalogData{Target=target,Ready=true,Rows=[sameVersion,file],Summary=new(1,1,0,0)};
        CatalogModel.ValidateInventory(pair);
        twin.Update(pair);
        twin.SetLine("kOne",new SimLine{Profile=name,Version=version},null);
        Lab.Require(twin.Rows.Count==2&&twin.Dynamic==1&&twin.Included==1&&twin.Saved==1&&
            twin.Rows.All(r=>r.AmbiguousCurrent&&!r.Current)&&twin.Row(file.Key)!.CanRemove&&
            !twin.Row(sameVersion.Key)!.CanRemove,"identical versions keep separate keys and ambiguous SIM ownership");
        foreach(var filter in new[]{ProfileFilter.All,ProfileFilter.Starred,ProfileFilter.Saved,ProfileFilter.Included})
        {
            twin.Query(query+" "+version,filter);
            string expected=filter==ProfileFilter.Included?sameVersion.Key:file.Key;
            Lab.Require(twin.View.Count==1&&ReferenceEquals(twin.View.GetItemAt(0),twin.Row(expected)),
                "identical MTN versions resolve by explicit source "+filter);
        }
        Lab.Log("24D5036h and 24D5036l source isolation verified with 680 Apple files, one kit and an equal-version pair");
    }

    void OriginNote()
    {
        var sample=Handbook.Examples.Snapshots.First(s=>!s.Target.Tablet);
        bookActive=new BookSource(sample,profiles,"Загрузки");
        var a=sample.Find("Tele2_ru")!;
        int issues=0;
        const string contains="прошивки Apple без сохранения";
        string report="";
        publishToClipboard=text=>report=text;
        for(int bits=0;bits<8;bits++)
        {
            GuideFile F(int i)=>a with{Name="Option"+i,Preview=(bits&(1<<i))!=0};
            var trio=new ProfileTrio(F(0),[F(1),F(2),F(3) with{Preview=true}],0,1);
            var rows=trio.Rows(0,1);
            foreach(bool tab in new[]{true,false})
            {
                string text=trio.Export("Загрузки",0,1,rows,tab);
                if(text.Contains(contains)!=(bits!=0)||text.Contains("из примера")||text.Contains("Option3"))issues++;
                var line=text.Split(Environment.NewLine).FirstOrDefault(s=>s.Contains(contains))??"";
                if(tab&&line!="")line=line.Split('\t')[0];
                for(int i=0;i<3;i++)if(line.Contains("Option"+i)!=F(i).Preview)issues++;
            }
            BookCopy(F(0));
            if(report.Contains(contains)!=F(0).Preview)issues++;
            if(new BookRevision(F(1),bookActive).Origin.Contains("без сохранения")!=F(1).Preview)issues++;
        }
        Lab.Log($"Provenance selections 8, issues {issues}");
        Lab.Require(issues==0,"preview origin per file");
        var kit=a with{Bundled=true};
        var mobile=sample.Find("MobiCom_mn")!;
        var other=sample.Find("MTN_cy")!;
        var duplicate=mobile with{Name=mobile.Name.ToLowerInvariant(),Values=[]};
        var selection=sample with{Files=[a,kit,mobile,duplicate,other]};
        bookActive=new BookSource(selection,null,selection.Title);
        Lab.Require(ProfileTrio.Select(selection,mobile,other)==null&&
            ProfileTrio.Select(selection,a with{},other)==null&&
            ProfileTrio.Select(selection,a,mobile) is {Options.Length:2} valid&&
            valid.Options.All(f=>f!=mobile&&f!=duplicate),"three columns reject collisions and detached input");
        BookCompare(a,mobile);
        Lab.Require(!sheet.Active,"unread twin cannot resolve a two-file choice");
        BookCompare(a with{},other);
        Lab.Require(!sheet.Active,"detached row cannot open under the current header");
        var pair=new[]{new BookRevision(a),new BookRevision(kit)};
        Lab.Require(pair[0].Header!=pair[1].Header&&pair[0].Title!=pair[1].Title&&
            pair[1].Title.Contains("В комплекте")&&pair[1].Header.Contains("В комплекте"),
            "same caption identifies shipped source in display and export");
        BookCompare(a,kit);
        Lab.Require(!sheet.Active&&BookView.Selected(kit.Id)==null&&ReferenceEquals(BookView.Selected(a.Id),a)&&
            BookView.Comparable().All(f=>!f.Bundled)&&ProfileTrio.Select(BookView,a,other)==null,
            "same-name, same-version kit cannot complete an Apple pair or trio");
        BookCompare(a,other);
        Lab.Require(sheet.Active&&BookView.Comparable().Count()==2,"the two unique Apple files remain comparable");
        sheet.Dismiss();

        var otherKit=other with{Bundled=true};
        bookActive=new BookSource(selection with{Files=[..selection.Files,otherKit]},null,selection.Title);
        BookFile(kit.Id,false);
        Lab.Require(bookKits&&ReferenceEquals(BookView.Selected(bookKey),kit)&&BookView.Selected(a.Id)==null&&
            BookView.Comparable().Count()==2&&BookView.Comparable().All(f=>f.Bundled),
            "explicit kit ID isolates the two included files even when Apple versions match");
        BookCompare(kit,other);
        Lab.Require(!sheet.Active,"mixed comparison is also rejected from the included view");
        BookCompare(kit,otherKit);
        Lab.Require(sheet.Active,"two selected included files remain comparable");
    }
    void TrioModes()
    {
        var a=Handbook.Examples.Snapshots.First(s=>!s.Target.Tablet).Find("Tele2_ru")! with{
            DeviceEvidence=new("listed","board",true,false),VoiceModes=[new("nb-swb","5.9-24.4","2")]};
        var b=a with{Name="B",DeviceEvidence=new("outside","other",true,true),VoiceModes=[new("nb-wb","5.9-13.2","7")]};
        var c=a with{Name="C",DeviceEvidence=new("none","common",false,false),VoiceModes=[new("fb","48","-1"),new("swb","13.2","3")]};
        var d=a with{Name="D",VoiceModes=null,DeviceEvidence=null};
        var files=new[]{a,b,c};
        int failures=0;
        foreach(var order in new[]{(0,1,2),(0,2,1),(1,0,2),(1,2,0),(2,0,1),(2,1,0)})
        {
            var x=files[order.Item1];var y=files[order.Item2];var z=files[order.Item3];
            var trio=new ProfileTrio(x,[y,z,d],0,1);
            var fields=trio.Rows(0,1);
            if(fields.Length!=36||fields.Count(x=>x.Different)!=5||fields.Count(x=>x.Includes(new("ch-aw-recv")))!=2)failures++;
            var typed=fields.Where(f=>f.Includes(new("смещение 7"))).ToArray();
            var clip=trio.Export("Сравнение",0,1,typed,true);
            if(typed.Length!=1||!clip.Contains("48 кбит/с")||!clip.Contains("смещение 7")||clip.Split(Environment.NewLine).Length!=2)failures++;
            var swapped=trio.Rows(1,0);
            if(!fields.Zip(swapped).All(p=>p.First.Baseline==p.Second.Baseline&&p.First.A==p.Second.B&&p.First.B==p.Second.A)||
                trio.Rows(1,2).Length!=31)failures++;
        }
        Lab.Log($"Trio permutations 6, failures {failures}");
        Lab.Require(failures==0,"trio hardware and voice rows");
    }
    async Task TrioChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Require(bool good,string label)=>Lab.Require(good,"trio: "+label);
        // Confirm both messages on the rendered wizard comparison and via its actual Copy action.
        // Capture writes in memory only, even when an assertion fails.
        var savedSink=submitClipboard;
        string originalLanguage=Locale.English?"en":"ru";
        var beforePlan=plan.ToArray();
        int oldTransfers=fake.saveAttempts;
        try
        {
            Navigate(Section.Wizard);
            var comparisonSet=Handbook.Exact(new Firmware("iPhone18,1","V53AP","27.2.1","24B156"))!;
            var basis=comparisonSet.Selected("MTN_cy@72.0@kit")!;
            var one=comparisonSet.Selected("MobiCom_mn@73.0")!;
            var two=comparisonSet.Selected("Vodafone_hu@73.0")!;
            var fromSim=new ProfileTrio(basis,[one,two],0,1){FromSim=true};
            string payload="";
            publishToClipboard=text=>payload=text;
            foreach(string code in new[]{"ru","en"})
            {
                bool en=code=="en";
                Locale.SetLanguage(code);await wait(190);
                Require(pageHeading.Text==(en?"Profile wizard":"Подбор профиля"),"wizard heading "+code);
                ShowTrio(fromSim,Handbook.Manual.ById("t2"),new BookSource(comparisonSet,profiles,"SIM 1 · "+comparisonSet.Title));
                await wait(290);
                string expectedHint=en?
                    "This comparison uses settings from the files. Your device may use different settings. Test the services on your SIM.":
                    "Сравниваются параметры файлов. На устройстве они могут отличаться. Работу услуг проверьте на своей SIM.";
                string expectedCopy=en?
                    "The first file matches the SIM profile by name and version. The next two are alternatives.":
                    "Первый файл совпадает с профилем SIM по имени и версии. Далее приведены два варианта.";
                var hintLine=BookVisual<TextBlock>(sheet).FirstOrDefault(t=>t.IsVisible&&t.Text.Contains(expectedHint));
                var realCopy=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==(en?"Copy":"Скопировать"));
                payload="";
                click(realCopy);await wait(100);
                bool shown=hintLine!=null&&(!en||!hintLine.Text.Any(c=>c>='\u0400'&&c<='\u04ff'));
                bool validFromSimCopy=payload.Split(Environment.NewLine).Take(3).Contains(expectedCopy)&&
                    payload.Contains(basis.Caption)&&payload.Contains(one.Caption)&&payload.Contains(two.Caption);
                Lab.Log($"Wizard comparison {code} visible={shown} copied={validFromSimCopy}");
                Require(shown&&validFromSimCopy&&plan.SequenceEqual(beforePlan)&&fake.saveAttempts==oldTransfers,
                    "wizard comparison uses a source-neutral note on screen and in the real copy action "+code);
                string[] cells=payload.Split(Environment.NewLine);
                Require(cells[1].Contains(en?" · Included":" · В комплекте"),"kit label is explicit "+code);
                Require(payload.Contains(en?"Calling preference":"Приоритет звонков"),"keys are localized "+code);
                var asCells=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==(en?"Copy as table":"В таблицу"));
                payload="";click(asCells);await wait(65);
                var tabbed=payload.Split(Environment.NewLine);
                Require(tabbed.Length>=2&&tabbed.All(s=>s.Split('\t').Length==6)&&
                    tabbed[0].StartsWith(en?"Source\tSection\tSetting\t":"Источник\tРаздел\tПараметр\t")&&
                    tabbed[0].Contains(en?" · Included":" · В комплекте")&&
                    tabbed[0].Contains(basis.Caption)&&tabbed[0].Contains(one.Caption)&&tabbed[0].Contains(two.Caption),
                    "all six output columns survive the language switch "+code);
                // This fixture has Latin package IDs, English labels and no Cyrillic literals in the data.
                // Keep this check scoped to its fixed model, build and profiles.
                var shownNow=BookVisual<TextBlock>(sheet).Where(t=>t.IsVisible).Select(t=>t.Text).ToHashSet(StringComparer.Ordinal);
                var pairedRows=tabbed.Skip(1).Select(line=>line.Split('\t')).ToArray();
                Require(pairedRows.Length==34&&pairedRows.Select(row=>row[2]).Distinct().Count()==34&&
                    cells.Count(line=>line.StartsWith("• ",StringComparison.Ordinal))==34&&
                    pairedRows.All(row=>shownNow.Contains(row[2])&&
                        cells.Contains("• "+row[2]+" — "+string.Join("  /  ",row.Skip(3)))),
                    "all visible settings and all three values agree in both copy actions "+code);
                if(en)
                {
                    bool NoCyrillic(string text)=>!text.Any(c=>c is >= '\u0400' and <= '\u04ff');
                    Require(shownNow.All(NoCyrillic)&&cells.All(NoCyrillic)&&tabbed.All(NoCyrillic),
                        "English wizard text, message and table have fully translated values");
                    var marks=pairedRows.Single(row=>row[2]=="MMS centre address");
                    Require(marks[3].Contains("address A")&&marks[4].Contains("address B")&&
                        marks[5].Contains("address C")&&marks.Skip(3).All(value=>!value.Contains("://")),
                        "MMS markers are distinct, ordered and contain no URL");
                }
                var gapNote=en?"Some key settings are missing. Related settings help you compare files. Test the service on your SIM.":ProfileTrio.IncompleteNote;
                Require(hintLine!=null&&hintLine.Text.Contains(gapNote)&&cells.Contains(gapNote),
                    "both the wizard and its copy preserve the full missing-settings note "+code);
                Lab.Log($"Wizard comparison {code} rows={pairedRows.Length} columns=6 gap=True");
                if(en)
                {
                    var proof="Файлы всех профилей совпали с образцом из iOS 18.7.2 (22H124) · OTA. Проверено пакетов — 680. Параметры взяты из этого образца.";
                    var sourceLine=ComparisonText.Share("Архив · iPhone 16 Pro"+Environment.NewLine+proof,Locale.Display);
                    Require(sourceLine.Contains("All profile files matched the reference from iOS 18.7.2 (22H124) · OTA.")&&
                        sourceLine.Contains("Packages checked — 680.")&&!sourceLine.Any(char.IsControl),
                        "copy keeps a full multi-line source note and OTA build in one cell");
                    bool leaked=false;
                    var masked=ComparisonText.Share("Series"+Environment.NewLine+"ICCID: 8900000000000000000",value=>{
                        if(value.Contains("8900000000000000000"))leaked=true;
                        return Locale.Display(value);
                    });
                    Require(!leaked&&masked=="Hidden","multi-line headings are redacted before translation");
                }
                bool translatedAll=Handbook.Manual.Entries.All(entry=>{
                    string message="Выберите три профиля для "+entry.Caption+" из одного каталога. Первый служит основой сравнения. Данные на устройстве не меняются.";
                    string expectedName=Locale.Display(entry.Name)+(entry.Id=="other"?"":" · "+Locale.Display(entry.Country));
                    string actualHint=Locale.Display(message);
                    return en?actualHint=="Choose three profiles for "+expectedName+" from one catalog. The first is the baseline. This does not change anything on the device."
                        &&!actualHint.Any(c=>c is >= '\u0400' and <= '\u04ff'):actualHint==message;
                });
                Require(translatedAll,"carrier names and countries stay together in the three-profile help "+code);
                foreach (var packageCount in new[]{1,2,4,5,11,21,31,101,111,121,681,1001})
                {
                    var packageReview=$"Программа проверит {packageCount} {Ui.Files(packageCount)}. Подходящие файлы возьмёт из кеша, остальные запросит у Apple. Для полного каталога может потребоваться время.";
                    var enReview=$"CarrierPrism will check {packageCount} "+(packageCount==1?"package":"packages")+". It will use matching files from the cache and request the rest from Apple. A full catalog may take some time.";
                    Require(Locale.Display(packageReview)==(en?enReview:packageReview),
                        "package number agrees with the active language "+code+" "+packageCount);
                    var counted=$"{packageCount} {Ui.Files(packageCount)}";
                    var countedEn=packageCount+(packageCount==1?" package":" packages");
                    var packagePlaces=new (string Ru,string En)[]{
                        ($"В очереди · {counted}",$"Queued · {countedEn}"),
                        ($"Проверяем и загружаем · {counted}",$"Checking and downloading · {countedEn}"),
                        ($"Загружаем {counted}",$"Downloading {countedEn}"),
                        ($"{counted} на диске",$"{countedEn} on disk"),
                        ($"При продолжении программа проверит ещё {counted}. Готовые пакеты пропустит.",
                            $"When you resume, CarrierPrism will check {countedEn}. Packages already downloaded will be skipped."),
                        ($"Выбрана та же сборка. В каталоге Apple {counted}.",$"Same build selected. The Apple catalog contains {countedEn}."),
                        ($"Названий — 1. С учётом вариантов — {counted}.",$"Distinct names — 1. Total packages including variants — {packageCount}.")
                    };
                    foreach(var place in packagePlaces)
                        Require(Locale.Display(place.Ru)==(en?place.En:place.Ru),
                            "nearby package counts agree "+code+" "+place.Ru);

                }
                var sampleCopy=fromSim.Export("ICCID: 8900000000000000000",0,1,fromSim.Rows(0,1),true,Locale.Display);
                Require(!sampleCopy.Contains("8900000000000000000")&&sampleCopy.Contains(en?"Hidden":"Скрыто"),
                    "sensitive source removed before translation "+code);
                Require(ComparisonText.Share("123456789",Locale.Display)==(en?"Hidden":"Скрыто")&&
                    ComparisonText.Share("label",_=>"=1\t2\n3")=="'=1 2 3"&&
                    ComparisonText.Share("label",_=>"IMEI: 123456789")=="Скрыто",
                    "localization cannot reintroduce a formula, extra columns or device identifiers");
                sheet.Dismiss();await wait(110);
            }
        }
        finally
        {
            if(sheet.Active)sheet.Dismiss();
            submitClipboard=savedSink;
            Locale.SetLanguage(originalLanguage);
            await wait(150);
        }

        Navigate(Section.Library);await wait(130);
        int reads=fake.readAttempts;
        var old=plan.ToArray();
        var sources=bookSource.Items.OfType<BookSource>().Where(x=>x.Pane==null).ToArray();
        int opened=0,all=0,pairs=0;
        var ops=new HashSet<string>();
        foreach(var source in sources)
            foreach(var op in Handbook.Manual.Entries)
            {
                ++all;
                var set=source.Set;
                var trio=ProfileTrio.Create(set,op,null);
                var offered=op.Choices.Select(x=>set.Find(x.Key)).OfType<GuideFile>()
                    .Where(x=>x.Values.Length==31&&x.Name!=op.Native).DistinctBy(x=>x.Id).ToArray();
                var ready=!set.Target.Tablet&&set.Find(op.Native)?.Values.Length==31&&offered.Length>=2;
                if((trio!=null)!=ready)throw new Exception("inconsistent access "+op.Id);
                if(trio==null)continue;
                GuideFile[] choices=[trio.Native,..trio.Options];
                int trials=0;
                foreach(var baselinePick in choices)
                foreach(var leftPick in choices.Where(item=>item!=baselinePick))
                foreach(var rightPick in choices.Where(item=>item!=baselinePick&&item!=leftPick))
                {
                    var order=trio.InOrder([baselinePick,leftPick,rightPick])??throw new InvalidOperationException("three distinct choices");
                    Require(ReferenceEquals(order.Native,baselinePick)&&ReferenceEquals(order.Options[order.First],leftPick)&&
                        ReferenceEquals(order.Options[order.Second],rightPick)&&order.Options.Length==trio.Options.Length&&
                        order.Manual==(baselinePick!=trio.Native)&&!order.FromSim&&!order.Tablet&&
                        !order.Options.Contains(order.Native),"select the requested baseline and preserve all options");
                    trials++;
                }
                Require(trials==choices.Length*(choices.Length-1)*(choices.Length-2)&&
                    trio.InOrder(choices[..2])==null&&trio.InOrder([choices[0],choices[1],choices[1]])==null&&
                    trio.InOrder([choices[0],choices[1],choices[2] with{}])==null&&
                    (trio with{FromSim=true}).InOrder(choices[..3])==null&&
                    (trio with{Manual=true}).InOrder(choices[..3])==null&&
                    (trio with{Tablet=true}).InOrder(choices[..3])==null,"no duplicates, no foreign source, no wizard or tablet override");
                opened++;ops.Add(op.Id);
                for(int l=0;l<trio.Options.Length;l++)
                for(int r=0;r<trio.Options.Length;r++)
                {
                    if(l==r)continue;
                    var rows=trio.Rows(l,r);
                    var basic=rows.Where(row=>Handbook.Examples.Fields.Contains(row.Label)).ToArray();
                    if(basic.Length!=31||rows.Select(row=>row.Label).Distinct().Count()!=rows.Length||
                        rows.Any(row=>row.Different!=(row.A!=row.B||row.B!=row.Baseline))
                        ||!basic.All(row=>row.A==trio.Options[l].Field(row.Label)&&row.B==trio.Options[r].Field(row.Label)&&
                            row.Baseline==trio.Native.Field(row.Label)&&row.Different==(row.A!=row.B||row.B!=row.Baseline)))
                        throw new Exception("cells "+set.Title+op.Name);
                    if(rows.Count(x=>x.Includes(new ProfileSearch("VoWiFi")))!=6)throw new Exception("six fields expected");
                    if(!rows.Any(x=>x.Includes(new ProfileSearch("раздача"))&&x.Label=="Режим модема"))throw new Exception("alias");
                    ++pairs;
                }
            }
        Lab.Log($"Scope {all} entries, {opened} valid series, {pairs} ordered pairs in {ops.Count} networks");
        Require(all==574&&opened>100&&pairs>800,"all models and operator cards checked, iPad has no voice suggestions");
        var sample=sources.Single(x=>x.Set.Target.Product=="iPhone14,5"&&x.Set.Target.Build=="24C5049f");
        var mts=Handbook.Manual.ById("mts")!;
        var chosen=ProfileTrio.Create(sample.Set,mts,sample.Set.Find("Vodafone_tr"))!;
        int full=chosen.Rows(chosen.First,chosen.Second).Length;
        Require(chosen.Options[chosen.First].Name=="Vodafone_tr"&&chosen.Options[chosen.Second].Name=="Vodafone_ro"&&
            chosen.Native.Name=="MTS_ru","MTS keeps two providers of the same OS, not the bundled file");
        Require(chosen.Rows(-1,1).Length==0&&chosen.Rows(0,0).Length==0&&chosen.Rows(0,500).Length==0,"invalid or duplicate indices");
        var tied=sample.Set with{Files=[..sample.Set.Files,chosen.Native]};
        Require(ProfileTrio.Create(tied,mts,null)==null,"no ambiguous baseline");
        var absent=sample.Set with{Files=sample.Set.Files.Where(x=>x.Name!="Vodafone_ro"&&!(x.Name=="Telia_dk"&&x.Version=="68.0")).ToArray()};
        Require(ProfileTrio.Create(absent,mts,null)==null,"different version is not a substitute");
        var previewTest=chosen with { Options=chosen.Options.Select((f,j)=>f with {Preview=j==chosen.Second}).ToArray() };
        Require(previewTest.UsesPreview(chosen.First,chosen.Second)&&!chosen.UsesPreview(chosen.First,chosen.Second)&&
            previewTest.Export("Обзор",chosen.First,chosen.Second,chosen.Rows(chosen.First,chosen.Second),false).Contains("прошивки Apple без сохранения"),
            "only the selected columns contribute preview status");
        Require(!new ProfileTrio.Field("Мобильная сеть","Опция","Не задан","Выключено","Нет данных").Unspecified&&
            new ProfileTrio.Field("Мобильная сеть","Опция","Не задан","Неизвестно","Нет данных").Unspecified,
            "explicit off is not missing");
        var text=chosen.Export("=Test",chosen.First,chosen.Second,[new("Wi-Fi","@label","−","1\t2","3\n4")],true);
        Require(text.Split(Environment.NewLine).Length==2&&text.Split(Environment.NewLine)[1].Split('\t').Length==6&&
            text.Contains("'=Test")&&text.Contains("'@label"),"export cells clean line breaks and formula prefixes");

        string copied="";
        publishToClipboard=text=>copied=text;
        async Task Open(BookSource set,string network,string request)
        {
            bookSource.SelectedItem=set;BookForOperator(network,request);await wait(90);
            click(BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="Три профиля рядом"));
            await wait(180);
        }
        ActionButton ByName(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        bool Visible(string name)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(name));
        resize(1280,915);
        await Open(sample,"mts","Vodafone_tr");
        var pickers=BookVisual<ComboBox>(sheet).ToArray();
        var query=BookVisual<TextBox>(sheet).Single(x=>x.Name=="SearchBox");
        var changes=BookVisual<CheckBox>(sheet).Single();
        Require(sheet.Active&&sheet.Title=="Три профиля рядом"&&pickers.Length==2&&Visible("MTS_ru")&&Visible("24C5049f")&&
            Visible($"Показано {full} из {full}"),"native and two options show the same exact build");
        click(ByName("Фильтр · VoWiFi"));await wait(110);
        Require(query.Text=="VoWiFi"&&Visible($"Показано 6 из {full}")&&Visible("Приоритет в роуминге"),"Wi-Fi preset keeps all six rows");
        await shot("mts-wifi",1);
        click(ByName("В таблицу"));
        var exported=copied.Split(Environment.NewLine);
        Require(exported.Length==7&&exported.All(x=>x.Split('\t').Length==6)&&exported[0].Contains("Vodafone_tr 74.0\tVodafone_ro 74.0")&&
            exported[1].Contains("24C5049f")&&!copied.Contains("APN")&&!copied.Contains("MegaFon_ru"),
            "columns copy the six visible rows with their source");
        var leftIndex=pickers[0].SelectedIndex;var rightIndex=pickers[1].SelectedIndex;
        pickers[1].SelectedIndex=leftIndex;
        Require(pickers[0].SelectedIndex==rightIndex&&pickers[1].SelectedIndex==leftIndex,"duplicate selection swaps instead");
        click(ByName("Поменять варианты местами"));
        Require(pickers[0].SelectedIndex==leftIndex&&pickers[1].SelectedIndex==rightIndex&&query.Text=="VoWiFi","manual swap retains query");
        click(ByName("Фильтр · 5G"));await wait(90);
        Require(Visible("Выбор 5G в меню")&&!Visible("Приоритет в роуминге"),"5G preset excludes unrelated rows");
        changes.IsChecked=true;
        var a=chosen.Rows(chosen.First,chosen.Second).Count(f=>f.Includes(new ProfileSearch("5G"))&&f.Different);
        Require(Visible("Показано "+a+" из "+full),"visible count follows combined filters");
        await shot("mts-5g",1);
        query.Text="ниодноготакогозначения";await wait(100);
        Require(!ByName("В таблицу").IsEnabled&&!ByName("Скопировать").IsEnabled&&Visible("Параметры не найдены"),
            "empty state cannot copy prior data");
        query.Clear();changes.IsChecked=false;
        theme("dark",true,false);resize(490,650);await wait(310);
        Require(!AtStage(pickers[0]).IntersectsWith(AtStage(pickers[1]))&&AtStage(pickers[1]).Y>AtStage(pickers[0]).Y,
            "narrow screen stacks independently labelled pickers");
        click(ByName("Фильтр · Раздача"));
        await wait(150);await shot("narrow",1);
        var scroll=BookVisual<ScrollViewer>(sheet).First();
        scroll.ScrollToEnd();await wait(200);
        Require(Visible("Режим модема")&&Visible("MTS_ru 74.0")&&Visible("Vodafone_ro 74.0"),"narrow rows repeat profile names");
        await shot("narrow-values",1);
        sheet.Dismiss();await wait(90);
        theme("dark",true,false);resize(1420,980);
        var standard=sources.Single(x=>x.Set.Target.Product=="iPhone18,1"&&x.Set.Target.Build=="24C69");
        await Open(standard,"t2","MTN_cy");
        click(ByName("Фильтр · VoWiFi"));await wait(100);
        Require(Visible("Tele2_ru 74.0")&&Visible("MTN_cy 74.0")&&Visible("MobiCom_mn 74.0")&&Visible("Показано 6 из 34"),
            "t2 includes MTN and MobiCom with the native carrier");
        Require(Visible("По ним нельзя определить")&&Visible("Нет явных значений")&&
            !Visible("Сервер проверки услуг")&&Visible("В ОС · IMS")&&Visible("Правило РФ · Выключено"),
            "unknown Wi-Fi flags explain uncertainty and presets exclude incidental notes");
        await shot("t2-wifi",1);
        click(ByName("Скопировать"));
        Require(copied.Contains("Tele2_ru")&&copied.Contains("MobiCom_mn")&&copied.Contains("MTN_cy")&&
            copied.Contains("Приоритет звонков")&&!copied.Contains("APN")&&!copied.Contains("частоты"),"message contains filtered settings only");
        Require(copied.Contains(ProfileTrio.UnknownNote),"uncertainty survives copying");
        var differences=BookVisual<CheckBox>(sheet).Single();
        differences.IsChecked=true;await wait(100);
        Require(Visible("Снимите фильтр отличий")&&!ByName("Скопировать").IsEnabled,"zero visible unknown rows do not imply identical service");
        differences.IsChecked=false;await wait(120);
        var fieldSearch=BookVisual<TextBox>(sheet).Single(x=>x.Name=="SearchBox");
        click(ByName("Фильтр · VoWiFi"));await wait(110);
        Require(fieldSearch.Text==""&&Visible("Показано 34 из 34"),"second press dismisses preset");
        fieldSearch.Text="ChildSAs";await wait(105);
        Require(Visible("Показано 1 из 34")&&Visible("В пояснениях")&&Visible("Защищённое соединение по Wi-Fi"),
            "triple comparison reveals the paragraph matching a nested key");
        await shot("trio-notes",1);
        fieldSearch.Text="VoWiFi";await wait(110);
        Require(Visible("Сервер проверки услуг")&&Visible("Показано 7 из 34"),"free input includes supporting facts");
        Require(Visible("РФ · VoWiFi без проверки")&&Visible("eSIM · варианты подключения"),"search hit and new network advice displayed together");
        await shot("trio-wifi-related",1);
        click(ByName("Фильтр · VoWiFi"));await wait(110);
        Require(!Visible("Сервер проверки услуг")&&Visible("Показано 6 из 34"),"same query can switch from text to preset");
        publishToClipboard=_=>throw new System.Runtime.InteropServices.COMException();
        click(ByName("Скопировать"));await wait(60);Require(Visible("Буфер обмена занят"),"busy clipboard can retry");
        click(ByName("Фильтр · EVS"));await wait(155);
        Require(Visible("Показано 2 из 34")&&!Visible("Буфер обмена занят"),"new selection clears stale share feedback");
        sheet.Dismiss();
        publishToClipboard=text=>copied=text;
        // Feedback 48. The stock package was locked as the baseline.
        await Open(standard,"t2","MTN_cy");
        click(ByName("Фильтр · VoWiFi"));await wait(80);
        CheckBox Option(string name)=>BookVisual<CheckBox>(sheet)
            .Single(t=>AutomationProperties.GetName(t)==name+" 74.0");
        var chooser=ByName("Выбрать три");
        click(chooser);await wait(120);
        var apply=ByName("Применить");
        Require(Option("Tele2_ru").IsChecked==true&&!Option("Vodafone_hu").IsEnabled&&apply.IsEnabled,
            "three checked, a fourth cannot silently replace a selection");
        click(ByName("Снять все"));
        Require(!apply.IsEnabled&&!ByName("Снять все").IsEnabled,"empty draft cannot be used");
        Option("Vodafone_hu").IsChecked=true;Option("MTN_cy").IsChecked=true;
        Require(!apply.IsEnabled&&Option("Magticom_ge").IsEnabled,"must select a third column");
        Option("Magticom_ge").IsChecked=true;await wait(110);
        Require(apply.IsEnabled&&!Option("MobiCom_mn").IsEnabled&&!Option("Tele2_ru").IsEnabled&&
            AutomationProperties.GetItemStatus(Option("Magticom_ge"))=="3 / 3","numbered order is visible and accessible");
        await shot("t2-choose",1);
        click(apply);await wait(135);
        Require(Visible("Показано 6 из 34")&&Visible("Основа сравнения")&&Visible("Vodafone_hu 74.0"),
            "applied selection keeps the original filter and its visible count");
        await shot("t2-chosen-wifi",1);
        click(ByName("Скопировать"));
        string picked="Vodafone_hu 74.0  /  MTN_cy 74.0  /  Magticom_ge 74.0";
        Require(copied.Contains(picked)&&!copied.Contains("штатный профиль")&&!copied.Contains("Tele2_ru")&&
            copied.Contains("Основа сравнения")&&Visible("Скопировано для сообщения")&&!copied.Contains("APN"),
            "filtered copy uses requested order, no stock or hidden rows");
        click(ByName("В таблицу"));
        Require(copied.Split(Environment.NewLine)[0].EndsWith("Vodafone_hu 74.0\tMTN_cy 74.0\tMagticom_ge 74.0",StringComparison.Ordinal)
            &&copied.Split(Environment.NewLine).Length==7,"table order is exact");
        resize(480,557);await wait(125);
        click(chooser);await wait(105);
        Option("MTN_cy").IsChecked=false;
        Option("Tele2_ru").IsChecked=true;
        Require(AtStage(ByName("Применить")).Width>70&&AtStage(ByName("Отмена")).Width>50&&
            !AtStage(ByName("Применить")).IntersectsWith(AtStage(ByName("Отмена"))),
            "narrow draft actions remain separate");
        await shot("t2-choose-small",1);
        click(ByName("Отмена"));await wait(120);click(ByName("Скопировать"));
        Require(copied.Contains(picked),"cancel retains applied order");
        click(chooser);await wait(80);click(ByName("Как в начале"));click(ByName("Применить"));
        await wait(120);click(ByName("Скопировать"));
        Require(copied.Contains("Tele2_ru 74.0  /  MTN_cy 74.0  /  MobiCom_mn 74.0")&&copied.Contains("штатный профиль"),
            "restore initial comparison without changing the catalog or SIM");
        sheet.Dismiss();await wait(90);
        foreach(var manual in new[]{standard,sources.First(s=>s.Set.Target.Tablet)})
        {
            bool tablet=manual.Set.Target.Tablet;
            string stem=tablet?"manual-pad":"manual-phone";
            theme(tablet?"light":"dark",true,false);resize(1230,895);
            bookSource.SelectedItem=manual;
            var baseFile=tablet?manual.Set.Files[9]:manual.Set.Find("MobiCom_mn")!;
            BookFile(baseFile.Id,false);await wait(145);
            await shot(stem+"-start",1);
            var launch=BookVisual<ActionButton>(bookCanvas).SingleOrDefault(b=>AutomationProperties.GetName(b)=="Три профиля рядом");
            Require(launch!=null,"choose two arbitrary alternatives for "+baseFile.Id);
            click(launch!);await wait(165);
            var combos=BookVisual<ComboBox>(sheet).ToArray();
            Require(Visible("Основа сравнения")&&Visible(baseFile.Caption)&&combos.Length==2&&
                combos.All(c=>c.Items.Count==manual.Set.Files.Count(f=>!f.Bundled)-1&&!c.Items.Contains(baseFile)&&
                    c.Items.Cast<GuideFile>().All(f=>!f.Bundled)&&
                    c.Items.Cast<GuideFile>().Select(f=>f.Id).ToHashSet().SetEquals(
                        manual.Set.Files.Where(f=>!f.Bundled&&f.Id!=baseFile.Id).Select(f=>f.Id)))&&
                !Visible("Штатный профиль"),"manual origin, exact catalog "+stem);
            combos[0].SelectedIndex=combos[0].Items.Count-2;combos[1].SelectedIndex=combos[1].Items.Count-1;
            await wait(135);click(ByName("Скопировать"));
            Require(copied.Contains(manual.Set.Title)&&copied.Contains(baseFile.LongTitle)&&
                !copied.Contains("штатный профиль")&&copied.Contains("Режим модема")&&copied.Contains("Приоритет звонков")!=tablet&&
                combos.All(c=>copied.Contains(((GuideFile)c.SelectedItem).LongTitle)),"full copy "+stem);
            await shot(stem,1);
            if(tablet)
            {
                Require(!BookVisual<ActionButton>(sheet).Any(b=>AutomationProperties.GetName(b)=="Фильтр · VoWiFi"),"no phone presets");
                click(ByName("Фильтр · APN"));await wait(100);
                click(ByName("В таблицу"));
                Require(copied.Contains("APN интернета")&&!copied.Contains("MMS")&&!copied.Contains("VoWiFi")&&
                    copied.Split(Environment.NewLine).All(x=>x.Split('\t').Length==6),"data-only scoped copy");
                await shot(stem+"-apn",1);
            }
            sheet.Dismiss();await wait(100);
        }
        Require(Connected&&plan.SequenceEqual(old)&&reads==fake.readAttempts,"no changes to SIM, plan or USB");
    }
}
#endif
