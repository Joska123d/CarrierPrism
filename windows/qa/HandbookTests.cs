#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    static IEnumerable<T> BookVisual<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in BookVisual<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    async Task GuideTyping(Func<int,Task> wait)
    {
        Navigate(Section.Library);await wait(180);
        var all=Handbook.Examples.Snapshots;
        var samples=new[]{"M","Mo","Mob","Mobi","MobiC","MobiCo","MobiCom","MobiCom_","MobiCom_m","MobiCom_mn",
            "es-tr.vodafone.com.tr","сотовая связь","Кипр","Международный","ьщишсщь","Telia_dk 68.0","теле2","Россия 73.0",
            "Беларусь","Европа","set-absent-search","МТС","комплект","сервер","мегафон","Tele2_ru","Мегафон 73.0"};
        var requests=samples.Select(q=>new ProfileSearch(q)).ToArray();
        int reads=0,matches=0,labelMatches=0;
        var initial=bookActive;
        foreach(var set in all)
        {
            bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(b=>ReferenceEquals(b.Set,set));
            Lab.Require(ReferenceEquals(BookSet,set)&&!bookKits&&
                BookView.Files.SequenceEqual(set.Files.Where(f=>!f.Bundled),ReferenceEqualityComparer.Instance)&&
                BookOrigin(true).Files.SequenceEqual(set.Files.Where(f=>f.Bundled),ReferenceEqualityComparer.Instance),
                "each source keeps its own original file objects and order");
            if(bookDescriptions.Keys.Except(set.Files,ReferenceEqualityComparer.Instance).Any())
                throw new Exception("old search data survived guide change");
            foreach(var f in set.Files)
            {
                var place=f.Region;
                string normal=ProfileRow.SearchName(f.Name)+ProfileRow.Normalize(" "+f.Version+" "+place.Name+" "+place.Also+
                    " "+(f.Bundled?"комплект":"")+" "+Handbook.Manual.ByNative(f.Name)?.Aliases+" "+ProfileRow.ServerIndex(f.Field(Handbook.Server)));
                string label=ProfileRow.Normalize(f.OperatorMark.Text+" "+f.KnownIdentifier);
                string expected=normal+" "+label;
                foreach(var q in requests)
                {
                    bool found=BookTextMatches(f,q);
                    if(found!=q.Match(expected))throw new Exception("text match changed for "+f.Caption);
                    if(found&&!q.Match(normal))labelMatches++;
                    reads++;
                    if(found)matches++;
                }
            }
        }
        bookSource.SelectedItem=initial;await wait(120);
        Lab.Log($"Guide scan {all.Length} sets {reads} comparisons {matches} matches, {labelMatches} through labels");
        Lab.Require(labelMatches>0,"network labels contribute matches, including queries absent from the old index");
        var files=BookSet.Files;
        long Scan()
        {
            long sum=0;
            foreach(var q in requests)
                foreach(var f in files)if(BookTextMatches(f,q))sum++;
            return sum;
        }
        bookDescriptions.Clear();
        var cold=System.Diagnostics.Stopwatch.StartNew();
        long count=Scan();cold.Stop();
        Lab.Log($"Cold 27 queries {cold.Elapsed.TotalMilliseconds:F3} ms · retained {bookDescriptions.Count} · characters {bookDescriptions.Values.Sum(s=>s.Length)}");
        var run=System.Diagnostics.Stopwatch.StartNew();
        var ticks=new double[7];var allocated=new long[7];
        for(int i=0;i<7;i++)
        {
            long mem=GC.GetAllocatedBytesForCurrentThread();
            run.Restart();var n=Scan();run.Stop();
            allocated[i]=GC.GetAllocatedBytesForCurrentThread()-mem;
            ticks[i]=run.Elapsed.TotalMilliseconds;
            if(n!=count)throw new Exception("unstable search");
        }
        Array.Sort(ticks);Array.Sort(allocated);
        Lab.Log($"Guide typing · median {ticks[3]:F3} ms · {allocated[3]} bytes · {files.Length} x {requests.Length} total {count}");
        Lab.Require(reads>240000&&matches>5000&&files.Length==681&&count>0&&
            BookView.Files.Length==679&&BookOrigin(true).Files.Length==2&&
            BookView.Files.All(f=>!f.Bundled)&&BookOrigin(true).Files.All(f=>f.Bundled),
            "full text search equivalence and separation of the two source lists");
        var sample=files.First(f=>Handbook.HasServer(f.Field(Handbook.Server)));
        var changed=(string[])sample.Values.Clone();
        changed[Array.IndexOf(Handbook.Examples.Fields,Handbook.Server)]="held.example.org";
        var second=sample with{Values=changed};
        var different=new ProfileSearch("held.example.org");
        Lab.Require(!BookTextMatches(sample,different)&&BookTextMatches(second,different)&&!BookTextMatches(sample,different),
            "different data with unchanged package name and version");
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(b=>b.Set.Target.Tablet);
        Lab.Require(!bookDescriptions.ContainsKey(sample)&&!bookDescriptions.ContainsKey(second),"old index released");
    }
    async Task GuideEvidence(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=demo.reads,updates=demo.newsCalls;var old=plan.ToArray();
        Navigate(Section.Library);await wait(180);
        int right=0,missed=0,wrong=0,total=0;
        string BodyText()=>string.Join(" ",BookVisual<TextBlock>(bookCanvas).Select(t=>t.Text));
        foreach(var (id,prior,query,part) in new[]{
            ("mts","Vodafone_tr","МТС Norlys","С Norlys 68.0 на МТС удалось объединить звонки"),
            ("mts","Vodafone_tr","МТС Vodafone_ro","Для доступа к сети нужны подходящая частота"),
            ("mts","Vodafone_tr","МТС Катар","детализац"),
            ("beeline","MobiCom_mn","билайн TMN_pt","в авиарежиме"),
            ("beeline","MobiCom_mn","билайн 27.3.1","iPhone 16 Pro"),
            ("mts","Vodafone_tr","МТС 27.3.1","Vodafone_tr 74.0"),
            ("mts","Vodafone_tr","МТС технологическая метка","Мобильный интернет"),
            ("t2","MTN_cy","т2 3g.ge","Указана точка доступа 3g.ge"),
            ("t2","MTN_cy","т2 MobiCom_mn","Точка доступа internet отличается"),
            ("t2","MTN_cy","т2 Владимир","Владимир"),
            ("t2","MTN_cy","т2 Подмосковье","примерно через месяц"),
            ("t2","MTN_cy","т2 Vodafone_hu IMS","принудительный приоритет"),
            ("mega","MTN_cy","мегафон 27.2.1","Vodafone_hu 73.0"),
            ("tm","","Тинькофф 13 Pro","13 Pro"),
            ("rt","","Ростелеком 2025","2025")})
        {
            BookForOperator(id,prior);
            total++;
            bookQuery.Text=query;await wait(75);
            bool match=bookRows.Any(x=>x.Id==id)&&bookId==id;
            if(!match)missed++;
            else if(!BodyText().Contains(part))wrong++;
            else right++;
            Lab.Log($"Search {query} · match {match} · visible {BodyText().Contains(part)}");
            if(query=="МТС Norlys")
            {
                Lab.Require(!bookPreviews.ContainsKey(id)&&BookChoice(Handbook.Manual.ById(id)!).Key==prior&&
                    !BodyText().Contains("Надпись Norlys")&&BookView.Find("Telia_dk@68.0")==null,
                    "historical carrier report remains searchable without a bundled recommendation");
                await shot("norlys",1);
            }
            if(query=="билайн TMN_pt"&&match&&BodyText().Contains("в авиарежиме"))
            {
                BookVisual<TextBlock>(bookCanvas).First(t=>t.Text.Contains("в авиарежиме")).BringIntoView();
                await wait(180);await shot("beeline-test",1);
            }
            bookQuery.Clear();
            Lab.Require(bookChoices.GetValueOrDefault(id)==prior,"typing does not rewrite manual preference");
        }
        bookQuery.Text="т2 MobiCom_mn 3g.ge";await wait(75);
        int mixed=bookRows.Count;
        Lab.Log($"Guide results · useful {right}, missing {missed}, unrelated option {wrong}, mixed {mixed}");
        Lab.Require(total>=15&&right==total&&missed+wrong+mixed==0,"find evidence under the right choice");
        BookForOperator("mts","Vodafone_tr");
        var mts=Handbook.Manual.ById("mts")!;
        var included=BookSet.Selected("Telia_dk@68.0@kit")!;
        Lab.Require(included.Bundled&&BookView.Find(included.ReleaseId)==null&&
            !mts.CatalogChoices(BookView).Any(c=>c.Key==included.ReleaseId),"kit is outside the operator catalog");
        BookFile(included.ReleaseId,false);
        Lab.Require(!bookPackages&&!bookKits&&bookId=="mts"&&bookChoices["mts"]=="Vodafone_tr",
            "an unqualified version never opens the kit implicitly");
        BookFile(included.Id,false);await wait(80);
        Lab.Require(bookPackages&&bookKits&&bookKey==included.Id&&
            ReferenceEquals(BookView.Selected(bookKey),included)&&bookRows.All(x=>BookView.Selected(x.Id) is {Bundled:true}),
            "explicit included ID resolves the exact historical file");
        BookForOperator("mts");
        bookQuery.Text="МТС Vodafone_ro";
        Lab.Require(!bookKits&&BookChoice(mts).Key=="Vodafone_ro"&&
            bookPreviews.GetValueOrDefault("mts")?.Key=="Vodafone_ro"&&bookChoices["mts"]=="Vodafone_tr",
            "preview a catalog alternative without rewriting the manual choice");
        BookFile("Vodafone_ro");await wait(80);
        Lab.Require(BookView.Selected(bookKey) is {Name:"Vodafone_ro",Bundled:false},"preview opens its exact Apple file");
        var back=BookVisual<ActionButton>(bookCanvas).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("К оператору ·"));
        back.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await wait(90);
        Lab.Require(bookQuery.Text=="МТС Vodafone_ro"&&bookId=="mts"&&
            BodyText().Contains("Для доступа к сети нужны подходящая частота")&&
            !bookKits&&BookChoice(mts).Key=="Vodafone_ro"&&bookChoices["mts"]=="Vodafone_tr",
            "query, Apple preview and manual choice survive a round trip");
        var choose=BookVisual<ActionButton>(bookCanvas).Single(b=>b.Content is TextBlock t&&t.Text=="Vodafone_ro");
        choose.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Lab.Require(bookChoices["mts"]=="Vodafone_ro"&&BookChoice(Handbook.Manual.ById("mts")!).Key=="Vodafone_ro","explicit choice takes precedence");
        bookQuery.Clear();
        Lab.Require(!BodyText().Contains("Надпись Norlys")&&bookPreviews.Count==0&&bookChoices["mts"]=="Vodafone_ro","discard preview on clear");
        theme("dark",true,false);resize(510,640);BookShowList();bookQuery.Text="Тинькофф 13 Pro";await wait(160);
        await shot("hint-small",1);
        Lab.Require(bookRows.Count==1&&bookRows.Single().Id=="tm"&&BookVisual<TextBlock>(bookIndex)
            .Any(t=>t.Text=="Что известно по отзывам"&&FitsText(t)),"matched section visible in compact list");
        Lab.Require(old.SequenceEqual(plan)&&demo.reads==reads&&demo.newsCalls==updates,"no implicit action from reading");
    }
    async Task OperatorScope(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        int reads=demo.reads,updates=demo.newsCalls;var old=plan.ToArray();
        Navigate(Section.Library);await wait(180);
        var phone=bookActive;
        var pad=bookSource.Items.OfType<BookSource>().Single(s=>s.Set.Target.Tablet&&s.Set.Target.Build=="24C69"&&s.Pane==null);
        int hidden=0,stale=0,positive=0,names=0;
        string BodyText()=>string.Join(" ",BookVisual<TextBlock>(bookCanvas).Select(t=>t.Text));
        foreach(string q in new[]{"VoWiFi","VoLTE","Vodafone_hu","MTN_cy","MobiCom_mn","EVS","Telia_dk"})
        {
            bookQuery.Text=q;
            string[] matches=bookRows.Select(r=>r.Id).ToArray();
            positive+=matches.Length;
            bookSource.SelectedItem=pad;await wait(35);
            hidden+=bookRows.Count;
            if(bookId!=""||BodyText().Contains("Мобильные данные на iPad"))stale++;
            if(q=="VoWiFi")await shot("no-voice",1);
            bookSource.SelectedItem=phone;await wait(30);
            Lab.Require(bookQuery.Text==q&&bookRows.Select(r=>r.Id).SequenceEqual(matches)&&
                (matches.Length==0?bookId=="":matches.Contains(bookId)),"consistent return to "+q);
        }
        bookQuery.Clear();
        bookSource.SelectedItem=pad;theme("dark",true,false);resize(820,622);await wait(140);
        Lab.Require(BookTight,"tablet index uses separate narrow pages");
        if(!bookIndex.IsVisible)bookBack.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await wait(100);
        Lab.Require(bookIndex.IsVisible&&bookQuery.IsVisible,"tablet search is visible");
        foreach(var op in Handbook.Manual.Entries)
        {
            bookQuery.Text=op.Name+" "+op.Country;
            if(bookRows.Any(r=>r.Id==op.Id))names++;
        }
        bookQuery.Text="мтс беларусь";await wait(90);
        Lab.Require(bookRows.Count==1&&bookId=="mtsby"&&BodyText().Contains("Мобильные данные на iPad"),"Belarus on iPad");
        bookRows.Single().Button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await wait(120);
        Lab.Require(!bookIndex.IsVisible&&bookBack.IsVisible,"explicit tablet selection hides the list");
        await shot("belarus",1);
        // A delayed change and a queued click from the hidden page must
        // not select a different item. Return to the list before searching.
        bookQuery.Text="MobiCom_mn";await wait(120);
        var find=BookVisual<ActionButton>(bookIndex).FirstOrDefault(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Искать в профилях");
        Lab.Require(find!=null&&bookRows.Count==0&&bookId=="","find a package separately");
        find!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Lab.Require(!bookPackages&&!find.IsVisible,"hidden shortcut cannot change the active tab");
        bookBack.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await wait(120);
        Lab.Require(bookIndex.IsVisible&&bookQuery.IsVisible,"returned to visible list");
        bookQuery.Clear();bookQuery.Text="MobiCom_mn";await wait(110);
        find.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Lab.Require(!bookPackages,"detached shortcut still ignored after returning");
        var currentSearch=BookVisual<ActionButton>(bookIndex).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Искать в профилях");
        Lab.Require(currentSearch.IsVisible&&currentSearch.IsEnabled,"visible shortcut enabled");
        await shot("pad-search",1);
        currentSearch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await wait(140);
        Lab.Require(bookPackages&&BookSet.Target.Tablet&&bookQuery.Text=="MobiCom_mn"&&bookRows.Count==1&&bookKey.StartsWith("MobiCom_mn"),"real iPad package still discoverable");
        Lab.Require(bookRows.Single().Button.IsVisible,"visible result after jump");
        bookRows.Single().Button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await wait(110);
        Lab.Require(bookBack.IsVisible&&BodyText().Contains("MobiCom_mn"),"visible iPad profile opens");
        await shot("pad-mobicom",1);
        bookBack.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await wait(100);
        BookTab(false);
        var target=BookSet.Find("MobiCom_mn")!;
        foreach(var criterion in new[]{tabletCriteria.First(c=>c.Accept(target)),tabletCriteria.First(c=>!c.Accept(target))})
        {
            bookSelected.Add(criterion);
            bookQuery.Text="MobiCom_mn";
            await wait(55);
            bool retain=criterion.Accept(target);
            string label=retain?"Искать в профилях":"Искать без фильтров";
            var jump=BookVisual<ActionButton>(bookIndex).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==label);
            if(!retain)
            {
                bookQuery.Text="мтс";
                jump.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Lab.Require(!bookPackages&&bookSelected.Count==1,"obsolete command does not erase filters");
                bookQuery.Text="MobiCom_mn";
                jump=BookVisual<ActionButton>(bookIndex).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==label);
            }
            jump.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await wait(55);
            Lab.Require(bookPackages&&bookRows.Count==1&&bookSelected.Count==(retain?1:0),"filters preserved or explicitly cleared");
            BookTab(false);bookSelected.Clear();
        }
        Lab.Log($"Operator index · tablet phone-only hits {hidden}, stale {stale}, phone hits {positive}, names {names}");
        Lab.Require(hidden==0&&stale==0&&positive>10&&names==14,"operator results reflect the device shown");
        Lab.Require(old.SequenceEqual(plan)&&demo.reads==reads&&demo.newsCalls==updates,"no implicit action from search");
    }
    async Task PostLabels(Func<int,Task> wait,Func<string,double,Task> shot,Action<double,double> resize)
    {
        resize(480,600);
        var m=Handbook.Manual;
        var posts=m.Sources.Where(p=>p.Value.Url.StartsWith("https://4pda.to/")).ToArray();
        Lab.Require(posts.Length>=22&&posts.All(p=>p.Value.Allowed&&!p.Value.Label.Contains('№'))&&
            posts.Select(p=>p.Value.Label).Distinct().Count()==posts.Length,"permanent forum references and meaningful titles");
        var link=m.Sources["f7226"];
        foreach(string variant in new[]{link.Url+"&src=1",link.Url+"#2",link.Url.Replace("1055886","1112223"),
               link.Url.Replace("findpost","lastpost"),link.Url.Replace("https://","http://"),
               link.Url.Replace("4pda.to","4pda.to.other"),link.Url.Replace("4pda.to","account@4pda.to"),
               link.Url.Replace("146091317","0"),link.Url.Replace("146091317","not-a-number")})
            if(new GuideLink("",variant).Allowed)throw new InvalidOperationException("changed post destination");
        Lab.Require(link.Url.EndsWith("p=146091317")&&link.Label.Contains("Владимир"),"direct post paired to city");
        BookReferences(["f7226","f7736","f7226","nonexistent","f7354"]);await wait(150);
        var buttons=BookVisual<ActionButton>(sheet).Where(b=>b.ToolTip is TextBlock href&&href.Text.StartsWith("https://4pda.to")).ToArray();
        Lab.Require(buttons.Length==3&&buttons.All(b=>AtStage(b).Right<=ActualWidth)&&
            buttons.Any(b=>(b.ToolTip as TextBlock)?.Text==link.Url),"narrow dialog, three stable links, no duplicate");
        await shot("posts",1);
        sheet.Hide();
        bool Heading(string text)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text==text);
        BookReferences(["rtMoscow","wireless","wifiSteps","rt","rtmodem","apn"]);await wait(105);
        Lab.Require(!BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("4PDA"))&&
            Heading("Операторы")&&Heading("Apple"),"no forum disclaimer on operator and Apple sources");
        await shot("official",1);
        sheet.Hide();
        BookReferences(["f7226","wifiSteps","repo","rtMoscow","f7736","f7226","nonexistent"]);await wait(105);
        Lab.Require(Heading("Отзывы на 4PDA")&&Heading("Операторы")&&Heading("Apple")&&
            Heading("Исходный проект"),"mixed source kinds");
        await shot("mixed",1);
        sheet.Hide();
        int visited=0,bad=0;
        MinWidth=430;MinHeight=425;
        foreach(var width in new[]{430,480,660,1140})
        {
            resize(width,width==430?425:650);await wait(70);
            BookReferences(m.Sources.Keys);await wait(150);
            var targets=BookVisual<ActionButton>(sheet).Where(b=>b.ToolTip is TextBlock href&&href.Text.StartsWith("https://")).ToArray();
            var labels=m.Sources.Values.Select(l=>l.Label).ToHashSet();
            Lab.Require(targets.Length==m.Sources.Count&&targets.All(b=>AtStage(b).Right<=ActualWidth+1&&AtStage(b).Left>=-1),
                "every guide source has one reachable link");
            foreach(var b in targets)
            {
                var name=BookVisual<TextBlock>(b).Single(t=>labels.Contains(t.Text));
                if(!FitsText(name))bad++;
                visited++;
            }
            if(width==430)
            {
                var view=BookVisual<ScrollViewer>(sheet).OrderByDescending(v=>v.ScrollableHeight).First();
                view.ScrollToEnd();await wait(130);
                Lab.Require(view.ScrollableHeight>0&&view.VerticalOffset>=view.ScrollableHeight-1&&
                    AtStage(targets.Last()).Bottom<=AtStage(view).Bottom+1,"last source reachable");
                await shot("last",1);
            }
            sheet.Hide();
        }
        Lab.Log($"Source labels {visited}, clipped {bad}");
        Lab.Require(visited==m.Sources.Count*4&&bad==0,"all reference titles fit");
        BookReferences(["unknown"]);await wait(75);
        Lab.Require(Heading("Для этого примера нет доступных ссылок."),"empty source set explained");
        sheet.Hide();
    }

    async Task LinePolicy(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.readAttempts;
        bool Visible(DependencyObject root)=>BookVisual<TextBlock>(root).Any(t=>
            t.Text.Contains("t2 для Москвы")&&t.Text.Contains("не поддерживает VoWiFi на iPhone"));
        var m=Handbook.Manual;
        Lab.Require(m.Sources.TryGetValue("t2wifi",out var policy)&&policy.Allowed&&
           m.ById("t2")!.Refs.Contains("t2wifi")&&
           new[]{"?redirect=x","/../../x","/","@untrusted.org"}.All(x=>!new GuideLink("",policy.Url+x).Allowed),"bounded t2 source link");
        Navigate(Section.Wizard);await wait(85);
        resize(1050,824);
        StartSetup(SetupGoal.Wifi);await wait(140);
        Lab.Require(Visible(setupPage),"operator notice before selection");
        await shot("policy",1);
        var choice=profiles.Model.Rows.First(s=>s.Name=="MTN_cy"&&!s.Bundled);
        click(setupActions[choice.Key]);await wait(120);
        Lab.Require(setupStep==2&&Visible(setupPage),"policy remains before plan");
        ResetSetup();StartSetup(SetupGoal.Both);await wait(60);
        Lab.Require(Visible(setupPage),"combined voice and data");
        ResetSetup();StartSetup(SetupGoal.Tether);await wait(60);
        Lab.Require(!Visible(setupPage),"no warning for data");
        SetupLine("kTwo");StartSetup(SetupGoal.Wifi);await wait(80);
        Lab.Require(!Visible(setupPage),"not transferred to another carrier");
        BookForOperator("t2");await wait(150);
        Lab.Require(Visible(bookCanvas)&&BookVisual<TextBlock>(bookCanvas).Any(t=>t.Text.Contains("Владимир")),"policy and reports distinguished");
        await shot("evidence",1);
        var original=connected!;
        try
        {
            connected=original with{Lines=new(original.Lines){["kTwo"]=original.Lines["kTwo"] with{
                Operator="Yota",Mcc="250",Mnc="11",Profile="MegaFon_Yota_ru"}}};
            bool YotaPolicy(DependencyObject root)=>BookVisual<TextBlock>(root).Any(t=>
                t.Text.Contains("У Yota есть VoLTE")&&t.Text.Contains("штатный профиль"));
            var y=m.ById("yota")!;
            Lab.Require(y.Refs.Contains("yota16")&&y.Refs.Contains("yotaLte")&&m.Sources["yotaLte"].Allowed&&
                !new GuideLink("","https://volte.yota.ru/other").Allowed&&m.Sources["yota16"].Allowed,
                "Yota has separate service and field links");
            resize(523,658);
            Navigate(Section.Wizard);SetupLine("kTwo");StartSetup(SetupGoal.Wifi);await wait(140);
            Lab.Require(YotaPolicy(setupPage)&&GuidedSetup.Keys("yota",SetupGoal.Wifi).Length==0&&
                GuidedSetup.Keys("yota",SetupGoal.Both).Length==0,"Yota does not inherit MegaFon voice suggestions");
            await shot("yota-line",1);
            ResetSetup();StartSetup(SetupGoal.FiveG);await wait(75);
            Lab.Require(!YotaPolicy(setupPage)&&GuidedSetup.Keys("yota",SetupGoal.FiveG).SequenceEqual(["MTN_cy"]),
                "Yota data goal independent");
            BookForOperator("yota");await wait(135);
            Lab.Require(YotaPolicy(bookCanvas)&&BookVisual<TextBlock>(bookCanvas).Any(t=>
                t.Text.Contains("iPhone 16 Pro")&&t.Text.Contains("не уточнил")&&t.Text.Contains("iPhone 17 Pro Max")),
                "Yota reports kept distinct");
            await shot("yota-report",1);
            connected=original with{Lines=new(original.Lines){["kTwo"]=original.Lines["kTwo"] with{
                Operator="Carrier",Mcc="250",Mnc="62",Profile="Tele2_ru"}}};
            RefreshSim();RenderRecovery();UpdateAccess();
            bool TmPolicy(DependencyObject root)=>BookVisual<TextBlock>(root).Any(t=>
                t.Text.Contains("Т-Мобайл")&&t.Text.Contains("нет подтверждения"));
            var tm=m.ById("tm")!;
            Navigate(Section.Wizard);SetupLine("kTwo");StartSetup(SetupGoal.Wifi);await wait(140);
            Lab.Require(TmPolicy(setupPage)&&GuidedSetup.Keys("tm",SetupGoal.Wifi).Length==0&&
                GuidedSetup.Keys("tm",SetupGoal.Both).Length==0&&!Visible(setupPage),"TM does not inherit t2");
            Lab.Require(BookVisual<TextBlock>(setupPage).Any(t=>t.Text.Contains("SIM 2")&&
                t.Text.Contains("Т-Мобайл")&&!t.Text.Contains("Carrier")),"TM heading and voice policy agree");
            await shot("tm-line",1);
            Navigate(Section.Profiles);await wait(100);RefreshSim();UpdateLayout();
            Lab.Require(System.Windows.Automation.AutomationProperties.GetName(simButtons["kTwo"]).Contains("Т-Мобайл")&&
                BookVisual<TextBlock>(simButtons["kTwo"]).Any(t=>t.Text=="Т-Мобайл"),"TM tile name");
            await shot("tm-profile",1);
            Navigate(Section.Recovery);await wait(120);
            Lab.Require(chosenLines.ContainsKey("kTwo")&&
                System.Windows.Automation.AutomationProperties.GetName(chosenLines["kTwo"]).Contains("Т-Мобайл"),
                "TM recovery label");
            chosenLines["kTwo"].BringIntoView();await wait(180);
            await shot("tm-recovery",1);
            Navigate(Section.Wizard);SetupLine("kTwo");
            ResetSetup();StartSetup(SetupGoal.Tether);await wait(70);
            Lab.Require(!TmPolicy(setupPage),"separate data and voice checks");
            BookForOperator("tm");await wait(140);
            Lab.Require(TmPolicy(bookCanvas)&&BookVisual<TextBlock>(bookCanvas).Any(t=>
                t.Text.Contains("iPhone 13 Pro")&&t.Text.Contains("iPhone 18 Pro Max"))&&
                tm.Refs.All(k=>m.Sources[k].Allowed),"TM reports and reference links");
            BookVisual<TextBlock>(bookCanvas).First(t=>t.Text.Contains("iPhone 13 Pro")).BringIntoView();
            await wait(240);
            await shot("tm-report",1);
            BookReferences(tm.Refs);await wait(130);await shot("tm-links",1);sheet.Dismiss();
            connected=original with{Lines=new(original.Lines){["kTwo"]=original.Lines["kTwo"] with{
                Operator="Ростелеком",Mcc="250",Mnc="20",Profile="Tele2_ru"}}};
            RefreshSim();RenderRecovery();UpdateAccess();
            bool RtPolicy(DependencyObject root)=>BookVisual<TextBlock>(root).Any(t=>
                t.Text.Contains("в Москве")&&t.Text.Contains("VoWiFi")&&t.Text.Contains("iPhone"));
            var rt=m.ById("rt")!;
            Navigate(Section.Wizard);SetupLine("kTwo");StartSetup(SetupGoal.Wifi);await wait(140);
            Lab.Require(RtPolicy(setupPage)&&GuidedSetup.Keys("rt",SetupGoal.Wifi).Length==0&&
                GuidedSetup.Keys("rt",SetupGoal.Both).Length==0&&!Visible(setupPage),"Host and provider must not share suggestions");
            await shot("rt-line",1);
            BookForOperator("rt");await wait(140);
            Lab.Require(RtPolicy(bookCanvas)&&BookVisual<TextBlock>(bookCanvas).Any(t=>
                t.Text.Contains("SMS")&&t.Text.Contains("2025"))&&rt.Refs.Contains("rtMoscow"),"RT region source");
            await shot("rt-report",1);
            var rtResult=BookVisual<TextBlock>(bookCanvas).First(t=>t.Text.Contains("SMS")&&t.Text.Contains("2025"));
            Lab.Require(rtResult.Text.Contains("тот же")&&rtResult.Text.Contains("Другой участник")&&
                new[]{"rtTwo440","rtWeak440","rtNone440"}.All(k=>rt.Refs.Contains(k)&&m.Sources[k].Allowed),
                "two writers, one follow-up, no inferred Wi-Fi calls");
            rtResult.BringIntoView();await wait(200);await shot("rt-reports",1);
            BookReferences(rt.Refs);await wait(130);await shot("rt-links",1);sheet.Dismiss();
            connected=original with{Lines=new(original.Lines){["kTwo"]=original.Lines["kTwo"] with{
                Operator="МегаФон",Mcc="250",Mnc="02",Profile="Vodafone_hu"}}};
            RefreshSim();RenderRecovery();UpdateAccess();
            bool MegaPolicy(DependencyObject root)=>BookVisual<TextBlock>(root).Any(t=>
                t.Text.Contains("другой сети Wi-Fi")&&t.Text.Contains("МегаФон"));
            var mega=m.ById("mega")!;
            Navigate(Section.Wizard);SetupLine("kTwo");StartSetup(SetupGoal.Wifi);await wait(130);
            Lab.Require(MegaPolicy(setupPage)&&GuidedSetup.Keys("mega",SetupGoal.Wifi).Contains("MTN_cy"),
                "Megafon checks Wi-Fi first with Vodafone_hu already installed");
            Lab.Require(BookVisual<TextBlock>(setupPage).Any(t=>
                t.Text.Contains("Указано IMS")&&t.Text.Contains("приоритета Wi-Fi")&&
                (t.Text.Contains("пример")||t.Text.Contains("пакет")||t.Text.Contains("прошивк"))),
                "voice explanation uses concrete evidence for this build");
            await shot("mega-line",1);
            BookForOperator("mega");await wait(125);
            Lab.Require(MegaPolicy(bookCanvas)&&mega.Refs.Contains("cs90mega")&&m.Sources["cs90mega"].Allowed&&
                BookVisual<TextBlock>(bookCanvas).Any(t=>t.Text.Contains("две минуты")&&t.Text.Contains("iMessage")),
                "Megafon separates indicator, SMS and data");
            BookVisual<TextBlock>(bookCanvas).First(t=>t.Text.Contains("Vodafone_hu 73.0")&&t.Text.Contains("27.2.1")).BringIntoView();
            await wait(240);
            await shot("mega-report",1);
            BookReferences(mega.Refs);await wait(120);await shot("mega-links",1);sheet.Hide();
            connected=original with{Lines=new(original.Lines){["kTwo"]=original.Lines["kTwo"] with{
                Operator="МТС",Mcc="250",Mnc="01",Profile="MTS_ru"}}};
            RefreshSim();RenderRecovery();UpdateAccess();
            static bool HasTerms(DependencyObject root)=>BookVisual<TextBlock>(root).Any(t=>
                t.Text.Contains("Мобильный интернет")&&t.Text.Contains("Технологическая метка"));
            Navigate(Section.Wizard);SetupLine("kTwo");StartSetup(SetupGoal.Wifi);await wait(125);
            Lab.Require(HasTerms(setupPage),"MTS access conditions before choosing a profile");
            await shot("mts-conditions",1);
            ResetSetup();StartSetup(SetupGoal.FiveG);await wait(75);
            Lab.Require(!HasTerms(setupPage),"MTS voice conditions are out of the 5G step");
            BookForOperator("mtsby");await wait(90);
            Lab.Require(!HasTerms(bookCanvas),"do not apply local Moscow terms to Belarus");
            BookForOperator("mts");await wait(150);
            var mts=m.ById("mts")!;
            var content=string.Join("\n",BookVisual<TextBlock>(bookCanvas).Select(t=>t.Text));
            Lab.Require(content.Contains("Norlys")&&content.Contains("оператора не указал")&&
                content.Contains("Пункте управления")&&content.Contains("роуминг")&&
                new[]{"wifiSteps","conferenceApple","rotationTr","calls68"}.All(k=>mts.Refs.Contains(k)&&m.Sources[k].Allowed),
                "MTS distinguishes voice registration, country conditions and conference results");
            Lab.Require(HasTerms(bookCanvas)&&content.Contains("iOS 27.3.1 (24C101)")&&content.Contains("Vodafone_tr 74.0")&&
                content.Contains("Катар")&&content.Contains("детализац")&&content.Contains("VoLTE")&&
                new[]{"mtsWifi","f7872","mtsTravel","wifiToLte","torQatar"}.All(k=>mts.Refs.Contains(k)&&m.Sources[k].Allowed),"operator terms and separate MTS reports");
            await shot("mts-summary",1);
            BookVisual<TextBlock>(bookCanvas).First(t=>t.Text.Contains("оператора не указал")).BringIntoView();
            await wait(240);
            await shot("mts-report",1);
            BookReferences(mts.Refs);await wait(130);await shot("mts-links",1);sheet.Dismiss();
        }
        finally{connected=original;RefreshSim();RenderRecovery();UpdateAccess();}
        Lab.Require(plan.Count==0&&demo.setupDownloads==0&&demo.readAttempts==reads,"viewing policy leaves plan, USB and files untouched");
    }

    async Task HandbookTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
                  Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var manual=Handbook.Manual;var examples=Handbook.Examples;
        var entries=manual.Entries;
        int reads=demo.reads,updates=demo.newsCalls;
        var plans=plan.ToArray();
        Lab.Require(entries.Length==14&&entries.Count(e=>e.Country=="Россия")==10&&entries.Count(e=>e.Country=="Беларусь")==3,"10 RU, 3 BY, other");
        Lab.Require(manual.Sources.Values.All(s=>s.Allowed)&&manual.Sources.Count>=44&&entries.SelectMany(e=>e.Refs)
            .Concat(manual.Notes.Values.SelectMany(n=>n.Refs)).All(key=>manual.Sources.ContainsKey(key)),"all references valid and allowlisted");
        Lab.Require(entries.Where(x=>x.Id!="other").All(x=>operators.Any(e=>e.Id==x.Id)),"APN access for all 13 operators");
        var ipad=examples.Snapshots.Single(s=>s.Target.Tablet&&s.Target.Build=="24C69");
        Lab.Require(ipad.Files.Length==315&&ipad.Target.Build=="24C69"&&ipad.Files.All(f=>!f.Bundled&&f.Values.Length==31)&&
             Handbook.Exact(ipad.Target)==ipad&&Handbook.Exact(examples.Snapshots[1].Target)!=ipad,"distinct iPad and iPhone 24C69 reference catalogs");
        var all=examples.Snapshots.Where(s=>!s.Target.Tablet).SelectMany(s=>s.Files).ToArray();
        var names=new HashSet<string>(all.Select(f=>f.Name));
        Lab.Require(examples.Fields.Length==31&&all.Length==11560&&names.Count==715&&all.All(f=>f.Values.Length==31),"11,560 complete rows, 715 names");
        Lab.Require(Handbook.Groups.SelectMany(x=>x.Index).Order().SequenceEqual(Enumerable.Range(0,31)),"31 rows in 7 groups, no duplicates");
        var a=examples.Snapshots[0];
        Lab.Require(a.Files.Length==681&&a.Find("Telia_dk@68.0") is {Version:"68.0",Bundled:true} historical&&
            examples.Snapshots[2].Find("Telia_dk@68.0")==null&&a.ByOrigin(false).Find(historical.ReleaseId)==null&&
            ReferenceEquals(a.ByOrigin(true).Selected(historical.Id),historical)&&a.ByOrigin(false).Files.Length==679,
            "exact versions and explicit-only access to the included source");
        var cy=a.Find("MTN_cy")!;
        foreach(var (name,oldTotal,raw) in new[]{("Tele2_ru",12,9),("MegaFon_ru",19,16)})
        {
            var homeCarrier=a.Find(name)!;
            var mmsPair=new ProfileComparison(homeCarrier,cy);
            var center=mmsPair.Groups.SelectMany(g=>g.Items).Single(f=>f.Name=="Адрес центра MMS");
            Lab.Require(mmsPair.Total==34&&!center.Changed&&mmsPair.VisibleChange(center)&&
                mmsPair.Differences==oldTotal+1&&BookDifferences(homeCarrier with{FieldBasis=null},cy with{FieldBasis=null})==oldTotal&&
                homeCarrier.Values.Zip(cy.Values).Count(t=>t.First!=t.Second)==raw,
                name+" MMSC differs despite matching presence, digits validated separately from legacy views");
        }
        GuideFile Legacy(string label)=>a.Find(label)! with{DeviceEvidence=null,VoiceModes=null,FieldBasis=null};
        Lab.Require(BookDifferences(Legacy("Tele2_ru"),Legacy("MTN_cy"))==9&&BookDifferences(Legacy("MegaFon_ru"),Legacy("MTN_cy"))==16,"31 original fields preserved");
        Navigate(Section.Library);await wait(180);
        Lab.Require(bookRows.Count==14&&BookSet==a,"opens with exact matching example");
        Lab.Log("Default operator "+bookId);
        BookForOperator("t2");await shot("guide",1);
        BookForOperator("beeline");await shot("beeline",1);
        BookForOperator("mts","Vodafone_tr");await shot("mts",1);
        Lab.Require(BookChoice(manual.ById("mts")!).Key=="Vodafone_tr"&&BookView.Find("Telia_dk@68.0")==null,
            "available MTS example is taken from the selected build");
        BookForOperator("mtsby");await shot("belarus",1);
        resize(1490,960);await wait(100);
        BookForOperator("t2","MTN_cy");await shot("main",1);
        resize(1390,870);await wait(120);
        BookReferences(entries[0].Refs);await shot("sources",1);sheet.Dismiss();
        foreach(var op in entries)
            foreach(var c in op.Choices)
            {
                BookForOperator(op.Id,c.Key);UpdateLayout();
                if(c.Key=="")continue;
                var rawChoice=a.Find(c.Key);
                Lab.Require(rawChoice!=null&&!bookKits&&!bookPackages,"example "+op.Id+" "+c.Key);
                if(rawChoice!.Bundled)
                    Lab.Require(BookView.Find(c.Key)==null&&ReferenceEquals(BookChoice(op),noBookChoice)&&
                        bookChoices[op.Id]==c.Key,"unavailable exact kit choice is not replaced silently");
                else Lab.Require(ReferenceEquals(BookView.Find(c.Key),rawChoice)&&BookChoice(op).Key==c.Key,
                    "operator selection resolves the original Apple row");
            }
        BookFile("MTN_cy@73.0");await wait(80);
        var mtn=a.Find("MTN_cy@73.0")!;
        var versions=BookHistory(mtn);
        Lab.Require(versions.Select(x=>x.Source!.Set.Target.Build).SequenceEqual(
            new[]{"24B156","24C69","24C101","24D5036h","24D5036l"})&&
            versions.All(x=>!x.File.Bundled&&x.Source?.Set.Target.Product=="iPhone18,1"&&x.Source.Set.Target.Hardware=="V53AP")&&
            versions[2].Source!.Set.Match?.Source.Build=="24C69"&&versions[4].Source!.Set.Match?.Source.Build=="24D5036h"&&
            versions[0].File.Field(Handbook.Server)=="Не указан"&&versions[1].File.Field(Handbook.Server)=="es.epic.com.cy",
            "history includes five builds for this board, including verified matches only once");
        Lab.Require(BookHistory(a.Find("MTN_cy@72.0")!).Length==0,"included packages are not releases");
        BookCompareVersions(mtn);await wait(120);
        var pair=BookVisual<ComboBox>(sheet).ToArray();
        Lab.Require(pair.Length==2&&pair[0].SelectedIndex==0&&pair[1].SelectedIndex==1,"adjacent releases");
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text=="es.epic.com.cy"),"new server visible");
        await shot("version-light",1);
        resize(542,635);await wait(120);
        Lab.Require(Grid.GetRow(pair[1])==1,"version pickers stack on narrow screen");
        await shot("version-narrow",1);
        pair[1].SelectedIndex=3;await wait(50);
        Lab.Require(pair[1].SelectedItem is BookRevision picked&&picked.Title.Contains("iOS 27.4 beta 1 (24D5036h)"),"beta build code visible with label");
        pair[0].SelectedIndex=3;pair[1].SelectedIndex=4;await wait(75);
        Lab.Require(pair[1].SelectedItem is BookRevision later&&later.Title.Contains("iOS 27.4 beta 1 (24D5036l)")&&
            BookVisual<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text.Contains("совпадение всех файлов с iOS 27.4 beta 1 (24D5036h)"))&&
            BookSet==a,"same beta label, distinct builds and visible provenance without changing source");
        await shot("version-betas",1);
        sheet.Dismiss();resize(1390,870);await wait(100);
        theme("dark",false,false);
        BookCompareVersions(mtn);await shot("version-dark",1);sheet.Dismiss();
        BookForOperator("mega");await shot("mega",1);
        BookCompare(a.Find("MegaFon_ru")!,a.Find("MTN_cy")!);await shot("comparison",1);
        var toggles=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(toggles.Length>=2,"compare controls available");
        toggles[0].IsChecked=false;toggles[1].IsChecked=true;await shot("tips",1);sheet.Dismiss();
        BookCompare(a.Find("MegaFon_ru")!,a.Find("MobiCom_mn")!);await wait(130);
        var parameters=BookVisual<TextBox>(sheet).Single(b=>b.Name=="SearchBox");
        parameters.Text="VoWiFi";
        BookVisual<CheckBox>(sheet).First().IsChecked=false;
        await wait(125);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Приоритет звонков")&&
            BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("По запросу   6 из 6")),"real comparison by VoWiFi");
        await shot("calls-dark",1);
        theme("light",false,false);await shot("calls-light",1);
        theme("dark",false,false);sheet.Dismiss();
        BookFile("MobiCom_mn");await shot("package",1);
        bookSource.SelectedIndex=1;await wait(60);
        Lab.Require(bookKey==""&&BookSet==examples.Snapshots[1],"no silent swap after changing iOS");
        bookSource.SelectedIndex=0;await wait(40);
        Lab.Require(bookKey=="MobiCom_mn@73.0","returning to original build preserves the explicit choice");
        bookSource.SelectedIndex=1;await wait(40);
        BookFile("MobiCom_mn",false);await wait(40);
        Lab.Require(bookKey=="MobiCom_mn@74.0","explicitly selected version");
        bookSource.SelectedIndex=0;
        bookQuery.Clear();await shot("package-index",1);
        BookFilterDialog();await wait(30);
        var filters=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(filters.Length==16,"16 file filters");
        var roaming=bookCriteria.Single(c=>c.Field=="Приоритет в роуминге");
        int checks=0,unexpected=0,permitted=0;
        foreach(var sample in Handbook.Examples.Snapshots.Where(s=>!s.Target.Tablet))
            foreach(var f in sample.Files)
            {
                checks++;
                bool both=f.Field("Приоритет в роуминге")=="Wi-Fi"&&f.Field("VoWiFi в роуминге")=="Включено";
                if(both)permitted++;
                if(roaming.Accept(f)!=both)unexpected++;
            }
        Lab.Log($"Travel checkbox · {checks} files, permitted Wi-Fi {permitted}, wrong {unexpected}");
        Lab.Require(checks>9000&&permitted>0&&unexpected==0,"roaming Wi-Fi preference also requires permission");
        filters[1].IsChecked=true;
        Lab.Require(System.Windows.Automation.AutomationProperties.GetHelpText(filters[1]).Contains("разрешены")&&
            BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("и разрешение звонков, и приоритет Wi-Fi"))&&
            BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("89 из 679")),"travel condition explained and counted");
        await shot("roaming-filter",1);
        click(BookVisual<ActionButton>(sheet).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Показать"));
        await wait(120);
        Lab.Require(bookSelected.SetEquals(new[]{roaming})&&BookSet.Files.Count(BookMatches)==89&&
            BookView.Files.Count(BookMatches)==89&&bookRows.All(x=>BookView.Selected(x.Id) is {Bundled:false})&&
            !BookMatches(BookSet.Find("Bell_ca")!)&&!BookMatches(BookSet.Find("Comcel_co")!)&&
            BookMatches(BookSet.Find("MegaFon_ru")!),"travel match excludes disabled and missing permissions");
        BookClearFilter();BookFilterDialog();await wait(60);
        filters=BookVisual<CheckBox>(sheet).ToArray();
        filters[^2].IsChecked=true;filters[^1].IsChecked=true;
        Lab.Require(filters[^2].IsChecked==false&&filters[^1].IsChecked==true,"one address criterion at a time");
        filters[^1].IsChecked=false;
        filters[0].IsChecked=true;await shot("filters",1);
        var done=BookVisual<ActionButton>(sheet).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Показать");
        click(done);await wait(70);
        Lab.Require(bookSelected.Count==1&&BookSet.Files.Count(BookMatches)==58&&BookView.Files.Count(BookMatches)==58&&
            bookRows.Count>0&&bookRows.All(x=>BookView.Selected(x.Id) is {Bundled:false} shown&&shown.Values[3]=="Wi-Fi"),
            "58 Apple entries with Wi-Fi preference");
        await shot("filtered",1);
        BookClearFilter();
        bookQuery.Text="es-tr.vodafone.com.tr";await wait(95);
        Lab.Require(bookRows.Any(x=>x.Id=="Vodafone_tr@73.0"),"search by public server");
        await shot("service-search",1);
        bookQuery.Text="ьщишсщь";await wait(70);
        Lab.Require(bookRows.Any(x=>x.Id=="MobiCom_mn@73.0"),"package search in alternate layout");
        bookQuery.Text="Кипр";await wait(60);
        Lab.Require(bookRows.Any(x=>x.Id=="MTN_cy@73.0"),"search by country");
        bookQuery.Text="no such profile zzz";await wait(40);
        Lab.Require(bookRows.Count==0,"no false search matches");
        BookTab(false);
        bookQuery.Text="vtufajy";await wait(30);
        Lab.Require(bookRows.Any(x=>x.Id=="mega"),"operator search in alternate layout");
        bookQuery.Text="Тинькофф";await wait(30);
        Lab.Require(bookRows.Count==1&&bookId=="tm","alias search");
        BookForOperator("life");
        resize(900,620);await shot("medium",1);
        resize(530,600);await shot("small",1);
        BookFocus();await shot("small-index",1);
        click(bookRows.First(x=>x.Id=="a1").Button);
        await shot("small-a1",1);
        BookHelp();await shot("small-help",1);sheet.Dismiss();
        resize(1390,870);theme("light",false,false);await wait(90);
        var local=profiles.Model.Rows.First(x=>x.Name=="MTN_cy"&&x.Version=="73.0");
        var remote=profiles.Model.Rows.First(x=>x.State=="cloud");
        BookForFile(profiles,local);await shot("local",1);
        Lab.Require(bookActive.Pane==profiles&&BookSet.Find(bookKey)?.Field("APN интернета")==local.Data.Features.GetValueOrDefault("APN интернета"),"live local selected");
        BookForFile(profiles,remote);await wait(40);
        Lab.Require(BookSet.Find(bookKey)?.Values.Length==0,"cloud entry remains empty");
        demo.setupView=connected;
        var chosenKey=bookKey;string query=bookQuery.Text;
        var get=BookVisual<ActionButton>(bookCanvas).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Скачать пакет");
        click(get);
        for(int i=0;i<100&&busy;i++)await wait(30);
        await wait(95);
        Lab.Require(!busy&&demo.setupDownloads==1&&remote.Available&&bookKey==chosenKey&&bookQuery.Text==query&&
            BookSet.Find(chosenKey)?.Values.Length==31&&bookActive.Pane==profiles&&current==Section.Library,
            "one local download, the current guide refreshes with no F5 or USB reread");
        Lab.Require(!BookVisual<ActionButton>(bookCanvas).Any(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Скачать пакет"),
            "no duplicate download after verification");
        BookForOperator("mts");
        Navigate(Section.Guide);OpenOperator("mtsby",true);await wait(40);
        BookForOperator("mtsby");await wait(40);
        Lab.Require(bookId=="mtsby"&&current==Section.Library,"APN navigation");
        Lab.Require(reads==demo.reads&&updates==demo.newsCalls&&plan.SequenceEqual(plans)&&!writing&&!busy,"no adapter reads, release queries or plan edits");
        Navigate(Section.Profiles);profiles.Select(local);await shot("sim",1);
        ViewProfile(profiles,local);await shot("integrated",1);sheet.Dismiss();
    }
}
#endif
