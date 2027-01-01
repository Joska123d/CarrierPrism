#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task GuideUserH(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts,news=fake.newsCalls;
        var prior=plan.ToArray();
        void Check(bool ok,string detail)=>Lab.Require(ok,"guide sources: "+detail);
        BookSource Example(string build)=>bookSource.Items.OfType<BookSource>().Single(s=>
            !s.Snapshot&&!s.Archive&&s.Pane==null&&s.Set.Target.Product=="iPhone18,1"&&
            s.Set.Target.Build==build&&Handbook.Examples.Snapshots.Any(x=>ReferenceEquals(x,s.Set)));
        async Task Build(string build,int count,int bundled)
        {
            bookSource.SelectedItem=Example(build);
            await wait(125);
            Check(bookPackages&&!bookKits&&BookSet.Target.Build==build&&
                BookView.Files.Length==count&&BookView.Files.All(f=>!f.Bundled)&&
                BookSet.Files.Count(f=>f.Bundled)==bundled&&bookRows.All(r=>BookView.Selected(r.Id)!=null),
                build+" only Apple rows");
            Check((bookOrigins.Visibility==Visibility.Visible)==(bundled>0)&&bookKitTab.IsEnabled==(bundled>0),
                build+" source control availability");
        }
        async Task<ActionButton> Search(string version,bool included)
        {
            bookQuery.Text="MTN_cy";await wait(95);
            string id="MTN_cy@"+version+(included?GuideFile.KitSuffix:"");
            Check(bookRows.Count==1&&bookRows[0].Id==id&&bookKey==id&&bookKits==included&&
                BookView.Selected(id) is {} selected&&selected.Bundled==included&&
                ReferenceEquals(selected,BookSet.Selected(id)),id+" exact identity");
            return bookRows[0].Button;
        }

        theme("light",false,false);resize(1260,842);
        Navigate(Section.Library);await wait(150);
        BookShowList();
        if(bookPackages)click(bookNetworks);
        click(bookFiles);await wait(100);
        await Build("24B156",679,2);
        var apple=await Search("73.0",false);
        Check(bookKitTab.IsVisible&&bookAppleTab.IsVisible&&BookView.Find("Telia_dk@68.0")==null,
            "no implicit exact-version fallback");
        await shot("guide-h-apple",1);
        click(bookKitTab);await wait(120);
        Check(bookKits&&BookView.Files.Length==2&&BookView.Files.All(f=>f.Bundled)&&
            bookRows.Count==1&&bookQuery.Text=="MTN_cy"&&bookKey=="MTN_cy@72.0@kit"&&bookSelected.Count==0,"separate included list with the same search");
        var kit=await Search("72.0",true);
        click(apple);
        Check(bookKits&&bookKey=="MTN_cy@72.0@kit","detached Apple row is inert");
        await shot("guide-h-included",1);
        click(bookAppleTab);await wait(110);
        click(kit);
        Check(!bookKits&&BookView.Files.Length==679&&bookQuery.Text=="MTN_cy"&&bookRows.Count==1&&bookKey=="MTN_cy@73.0"&&
            bookRows.All(x=>BookView.Selected(x.Id) is {Bundled:false}),"return to Apple and ignore detached kit row");

        BookFile("MTN_cy@72.0@kit",false);await wait(95);
        Check(bookKits&&bookKey=="MTN_cy@72.0@kit","exact included link");
        click(bookNetworks);await wait(95);
        Check(!bookPackages&&!bookKits&&BookView.Files.Length==679,"operators use Apple");
        click(bookRows.Single(x=>x.Id=="mts").Button);await wait(75);
        Check(BookChoice(Handbook.Manual.ById("mts")!).Key!="Telia_dk@68.0"&&
            BookView.Find("Telia_dk@68.0")==null,"carrier cannot pick included Telia silently");
        click(bookFiles);await wait(75);
        click(bookKitTab);await wait(70);
        await Build("24C69",681,3);
        Check(bookQuery.Text==""&&bookSelected.Count==0&&bookReturn==""&&
            !bookKey.EndsWith(GuideFile.KitSuffix,StringComparison.OrdinalIgnoreCase),
            "switching builds clears the included selection");
        click(bookFilter);await wait(100);
        var checks=BookVisual<CheckBox>(sheet).ToArray();
        Check(checks.Length==bookCriteria.Length,"unfiltered Apple criteria");
        checks[Array.FindIndex(bookCriteria,c=>c.Field=="Приоритет звонков")].IsChecked=true;
        await wait(70);
        Check(BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("58 из 681")||t.Text.Contains("58 of 681")),
            "Apple home Wi-Fi count excludes the included MTS file");
        sheet.Dismiss();await wait(90);
        await Search("74.0",false);
        click(bookKitTab);await wait(75);
        Check(BookView.Files.Length==3&&BookView.Comparable().All(f=>f.Bundled),
            "included comparisons use included profiles only");
        theme("dark",false,false);resize(540,665);BookShowList();await wait(180);
        Check(bookKitTab.IsVisible&&bookAppleTab.IsVisible,"source controls on narrow window");
        await shot("guide-h-compact",1);
        click(bookAppleTab);await wait(110);
        Check(!bookKits&&BookView.Files.Length==681,"narrow switch returns to Apple");

        resize(1260,842);await wait(120);
        click(bookKitTab);await wait(70);
        await Build("24D5036h",680,0);
        await Search("74.5.1",false);
        var beta=BookView;
        BookFile("MTN_cy@72.0@kit",false);await wait(80);
        Check(ReferenceEquals(beta,BookView)&&bookKey=="MTN_cy@74.5.1"&&!bookKits,
            "absent kit ID never resolves to another build");
        await shot("guide-h-beta",1);
        Check(reads==fake.readAttempts&&news==fake.newsCalls&&plan.SequenceEqual(prior)&&!sheet.Active,
            "browsing is local and leaves the plan intact");
    }
    async Task RetiredDetails(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var sent=new List<string>();publishToClipboard=sent.Add;
        resize(1240,812);Navigate(Section.Library);await wait(150);
        bookSource.SelectedIndex=0;
        ActionButton ByName(string label)=>BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)==label);
        int failures=0;
        void Check(string test,bool ok)
        {
            Lab.Log($"Retired card {test} {ok}, copies {sent.Count}, operator {bookId}, target {bookKey}, dialog {sheet.Active}");
            if(!ok)failures++;
        }
        BookForOperator("mega","MobiCom_mn");await wait(110);
        var oldChoice=ByName("Ncell_np");
        var oldPackage=ByName("MobiCom_mn 73.0");
        var oldSource=ByName("Источники");
        BookForOperator("t2","MTN_cy");await wait(110);
        click(oldChoice);Check("suggestion",bookChoices["mega"]=="MobiCom_mn");
        click(oldSource);Check("reference",!sheet.Active);
        if(sheet.Active)sheet.Dismiss();await wait(120);
        click(oldPackage);Check("package",!bookPackages&&bookId=="t2");
        BookForOperator("mega","MobiCom_mn");BookFile("MobiCom_mn");await wait(120);
        var copy=ByName("Скопировать название и версию");
        var full=ByName("Скопировать");
        var back=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b).StartsWith("К оператору"));
        var compare=ByName("Сравнить");
        BookDraw();await wait(125);
        click(copy);click(full);Check("same title, replaced content",sent.Count==0);
        click(compare);Check("same key, retired compare",!sheet.Active);
        if(sheet.Active)sheet.Dismiss();await wait(150);
        BookForOperator("t2","MTN_cy");BookFile("MTN_cy");await wait(100);
        click(back);await wait(135);Check("previous back link",bookPackages&&bookKey=="MTN_cy@73.0");
        if(!bookPackages){BookForOperator("t2","MTN_cy");BookFile("MTN_cy");await wait(120);}
        sent.Clear();var active=ByName("Скопировать название и версию");
        click(active);Check("active",sent.SequenceEqual(new[]{"MTN_cy 73.0"}));
        Navigate(Section.Journal);click(active);Check("off page",sent.Count==1);
        await shot("journal",1);
        Lab.Require(failures==0&&fake.readAttempts==reads&&plan.Count==0,"a command belongs to one guide card");
    }

    async Task ComparisonContext(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        resize(1240,812);Navigate(Section.Library);await wait(150);
        bookSource.SelectedIndex=0;
        int failures=0;
        foreach(var (id,option,native) in new[]{("mega","MobiCom_mn","MegaFon_ru"),("mtsby","Vodafone_hu","MTS_by"),
            ("t2","MTN_cy","Tele2_ru"),("mts","Vodafone_tr","MTS_ru")})
        {
            var origin=BookSet.Find(native)!;var variant=BookSet.Find(option)!;
            Lab.Require(origin!=null&&variant!=null,"comparable pair "+id);
            foreach(bool reversed in new[]{false,true})
            {
                var file=reversed?origin!:variant!;
                var other=reversed?variant!:origin!;
                BookForOperator(id,option);await wait(80);
                BookFile(file.Id);await wait(100);
                var compare=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="Сравнить");
                click(compare);await wait(165);
                var pair=BookVisual<ComboBox>(sheet).Select(c=>c.SelectedItem).OfType<BookRevision>().Select(r=>r.File.Id).ToArray();
                bool ok=pair.SequenceEqual(new[]{other.Id,file.Id});
                Lab.Log($"Pair {id} ({reversed}) {string.Join(" + ",pair)}, expected {other.Id} + {file.Id}, exact {ok}");
                if(!ok)failures++;
                if(!reversed&&id is "mega" or "mts")await shot("pair-"+id,1);
                sheet.Dismiss();await wait(90);
            }
        }
        BookForOperator("mts","Telia_dk@68.0");await wait(80);
        var nativeMts=BookView.Find("MTS_ru")!;
        var includedMts=BookSet.Find("Telia_dk@68.0")!;
        Lab.Require(!nativeMts.Bundled&&includedMts.Bundled&&BookView.Selected(includedMts.Id)==null,
            "historical kit edition cannot stand in for the firmware recommendation");
        BookFile(nativeMts.Id);await wait(100);
        var available=BookVisual<ActionButton>(bookCanvas).Where(b=>b.IsVisible).ToArray();
        Lab.Require(available.All(b=>AutomationProperties.GetName(b)!="Сравнить")&&
            available.Any(b=>AutomationProperties.GetName(b)=="Выбрать пару"),
            "an unavailable explicit edition asks for a pair instead of silently using the active SIM");
        click(available.Single(b=>AutomationProperties.GetName(b)=="Выбрать пару"));await wait(120);
        var picker=BookVisual<ComboBox>(sheet).Where(c=>c.SelectedItem is BookRevision).ToArray();
        Lab.Require(picker.Length==2&&picker.All(c=>c.Items.OfType<BookRevision>().All(r=>!r.File.Bundled))&&
            ((BookRevision)picker[1].SelectedItem).File.Id==nativeMts.Id,
            "firmware comparator never includes a bundled edition");
        sheet.Dismiss();await wait(80);
        BookFile(includedMts.Id,false);await wait(100);
        var kitCompare=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="Сравнить");
        click(kitCompare);await wait(95);
        picker=BookVisual<ComboBox>(sheet).Where(c=>c.SelectedItem is BookRevision).ToArray();
        Lab.Require(bookKits&&picker.Length==2&&picker.All(c=>c.Items.Count>1&&c.Items.OfType<BookRevision>().All(r=>r.File.Bundled))&&
            ((BookRevision)picker[1].SelectedItem).File.Id==includedMts.Id,
            "the explicitly opened kit cannot pull a comparison peer from a SIM or a firmware catalog");
        sheet.Dismiss();await wait(85);
        Lab.Require(failures==0&&reads==fake.readAttempts&&slot=="kOne"&&plan.Count==0,
            "operator and explicit edition retained independently of active SIM");
    }

    async Task GuideLines(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        var saved=connected!;
        resize(1240,798);Navigate(Section.Library);await wait(150);
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(x=>x.Pane==profiles);
        BookTab(false);await wait(130);
        ActionButton ById(string id)=>bookRows.Single(x=>x.Id==id).Button;
        string Name(string id)=>AutomationProperties.GetName(ById(id));
        bool Heading(string text)=>BookVisual<TextBlock>(bookCanvas).Any(t=>t.Text==text&&t.IsVisible);
        int failed=0;
        void Check(bool success,string item)
        {
            Lab.Log($"Labels {item}, t2 {Name("t2")}, mega {Name("mega")}, ok {success}");
            if(!success)failed++;
        }
        click(ById("mega"));await wait(120);
        Check(Name("t2").Contains("SIM 1")&&Name("mega").Contains("SIM 2")&&Heading("SIM 2"),"different operators");
        await shot("two",1);
        connected=saved with{Lines=new(){["kOne"]=saved.Lines["kTwo"],["kTwo"]=saved.Lines["kTwo"]}};
        PaintConnection();await wait(160);
        Check(!Name("t2").Contains("SIM")&&Name("mega").Contains("SIM 1 и SIM 2")&&Heading("SIM 1 и 2"),"same operator");
        theme("dark",false,false);resize(982,731);await wait(155);await shot("same",1);
        connected=saved with{Lines=new(){["kTwo"]=saved.Lines["kTwo"] with{Usable=false,Identified=false}}};
        PaintConnection();await wait(90);
        Check(!Name("mega").Contains("SIM")&&!Heading("SIM 1 и 2")&&!Heading("SIM 2"),"incomplete read");
        connected=saved;PaintConnection();
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(x=>x.Pane==null&&!x.Set.Target.Same(saved.Target));
        await wait(140);
        Check(!Name("t2").Contains("SIM")&&!Name("mega").Contains("SIM"),"other firmware");
        bookSource.SelectedItem=bookSource.Items.OfType<BookSource>().First(x=>x.Pane==profiles);
        await wait(110);Check(Name("mega").Contains("SIM 2"),"reopened phone");
        connected=null;PaintConnection();await wait(135);
        Check(!Name("t2").Contains("SIM")&&!Name("mega").Contains("SIM"),"unplugged");
        Lab.Require(failed==0&&fake.readAttempts==reads&&plan.Count==0,"accurate, passive labels for all matching lines");
    }

    async Task RetiredRows(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=fake.readAttempts;
        resize(1240,812);Navigate(Section.Library);await wait(180);
        ActionButton Find(string name)=>bookIndex.Children.OfType<ActionButton>().Single(b=>AutomationProperties.GetName(b)==name);
        bookSource.SelectedIndex=0;
        BookTab(true);bookQuery.Clear();await wait(110);
        var oldMore=Find("Показать ещё");click(oldMore);
        var firstPageCount=bookRows.Count;
        click(oldMore);int duplicates=bookRows.Count-firstPageCount;
        Lab.Log($"Initial page plus one {firstPageCount}, leaked by second activation {duplicates}");
        bookQuery.Text="zz-no-such-operator-9700";await wait(85);
        var reset=Find("Сбросить поиск");
        bookQuery.Text="MobiCom_mn";await wait(85);
        click(reset);bool lost=bookQuery.Text!="MobiCom_mn";
        Lab.Log("Lost later search "+lost);
        BookTab(false);bookQuery.Clear();await wait(110);
        var old=bookRows.Single(x=>x.Id=="mtsby").Button;
        BookTab(true);bookQuery.Text="MobiCom_mn";await wait(115);
        string id=bookKey;
        click(old);
        bool changed=bookKey!=id;Lab.Log($"New selection {id}, after detached operator {bookKey}");
        bookQuery.Clear();await wait(100);
        var more=Find("Показать ещё");var retired=bookRows[1].Button;
        bookQuery.Text="MobiCom_mn";await wait(130);
        var expected=bookRows.ToArray();var selected=bookKey;
        click(more);click(retired);await wait(140);
        await shot("stale",1);
        Lab.Log($"Search results {expected.Length} became {bookRows.Count}, limit {bookLimit}, target {bookKey}");
        Lab.Require(firstPageCount>=64&&duplicates==0&&!lost&&!changed&&bookKey==selected&&
            expected.SequenceEqual(bookRows)&&bookLimit==1&&fake.readAttempts==reads,"retired actions cannot replace or extend current results");
        bookQuery.Clear();await wait(115);
        click(Find("Показать ещё"));await wait(100);
        Lab.Require(bookLimit==64&&bookRows.Select(r=>r.Id).Distinct().Count()==bookRows.Count,"current paging works");
    }

    async Task FilterChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        void Require(bool ok,string text)=>Lab.Require(ok,"scope: "+text);
        bool Has(string part)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(part));
        CheckBox Box(string name)=>BookVisual<CheckBox>(sheet).Single(c=>AutomationProperties.GetName(c)==name);
        void Apply()=>click(BookVisual<ActionButton>(sheet).Single(c=>AutomationProperties.GetName(c)=="Показать"));
        int reads=fake.reads;
        Navigate(Section.Library);await wait(140);
        var sources=bookSource.Items.OfType<BookSource>().Where(x=>x.Pane==null).ToArray();
        void Set(string product)=>bookSource.SelectedItem=sources.First(s=>s.Set.Target.Product==product);
        theme("light",true,false);resize(1220,815);
        bookSource.SelectedIndex=0;
        BookTab(true);BookFile("MobiCom_mn",false);
        bookQuery.Text="ьщишсщь";await wait(130);
        Require(bookRows.Count==1&&bookRows[0].Id=="MobiCom_mn@73.0","alternate query resolves the packaged sample");
        BookFilterDialog();await wait(120);
        Require(Has("С учётом поиска   1 из 1"),"count includes text and layout spelling");
        const string reset="Применить фильтры ко всему каталогу",home="Приоритет Wi-Fi дома";
        Require(IsRowToggle(BookVisual<TextBlock>(Box(home)).Single(t=>t.Text==home),Box(home)),
                "one accessible filter target including its label");
        Box(home).IsChecked=true;
        Require(Has("С учётом поиска   0 из 1"),"incompatible criterion result count");
        await shot("count-query",1);
        Box(reset).IsChecked=true;
        Require(Has("58 из 679"),"show catalog count while retaining criterion");
        sheet.Dismiss();await wait(110);
        Require(bookQuery.Text=="ьщишсщь"&&bookSelected.Count==0&&bookRows.Count==1,"cancel leaves text and filter intact");
        BookFilterDialog();await wait(110);
        Box(home).IsChecked=true;Box(reset).IsChecked=true;
        Apply();await wait(115);
        Require(bookQuery.Text==""&&bookSelected.Count==1&&bookTotal.Text.Contains("58 из 679")&&
            bookRows.All(x=>BookSet.Find(x.Id)!.Field("Приоритет звонков")=="Wi-Fi"),"clear on confirm only");
        BookClearFilter();
        Set("iPad17,2");BookFile("MTS_ru",false);bookQuery.Clear();await wait(140);
        BookFilterDialog();await wait(120);
        Require(BookVisual<CheckBox>(sheet).Count()==8,"all eight controls on 5G iPad");
        var locked=Box("Фиксированный APN раздачи");
        var editable=Box("Правка APN раздачи");
        locked.IsChecked=true;editable.IsChecked=true;
        Require(locked.IsChecked==false&&editable.IsChecked==true,"editable excludes fixed APN");
        locked.IsChecked=true;Box("Автовыбор 5G").IsChecked=true;
        Require(locked.IsChecked==true&&editable.IsChecked==false,"fixed excludes editable APN");
        Apply();await wait(120);
        Require(bookSelected.Count==2,"both independent filters applied");
        Set("iPad13,2");await wait(110);
        Require(bookSelected.Count==1&&bookSelected.Single().Label=="Фиксированный APN раздачи","retain applicable conditions only");
        theme("dark",true,false);resize(540,665);await wait(145);
        BookFilterDialog();await wait(110);
        Require(BookVisual<CheckBox>(sheet).Count()==5&&Has("до LTE")&&
            BookVisual<CheckBox>(sheet).All(c=>!AutomationProperties.GetName(c).Contains("5G")),"LTE five data controls");
        await shot("lte-filters",1.25);
        sheet.Dismiss();await wait(120);
        BookClearFilter();
        // Exercise an explicit 5G setting on an LTE-only model without
        // presenting it as an actual carrier file in the release evidence.
        var plain=BookSet.Files.First() with{Name="Тест А"};
        var filed=plain with{Name="Тест Б",Values=[..plain.Values]};
        filed.Values[Array.IndexOf(Handbook.Examples.Fields,"Выбор 5G в меню")]="Включено";
        ShowComparison([new(plain),new(filed)],0,1,false,"Проверка интерфейса · условные данные",product:BookSet.Target.Product);await wait(130);
        Require(Has("поддерживает связь до LTE")&&!Has("Включён показ 5G")&&Has("Выбор 5G в меню"),"LTE retains raw fields without 5G advice");
        await shot("lte-comparison",1);
        sheet.Dismiss();await wait(100);
        BookFilterDialog();await wait(135);Box("Правка APN раздачи").IsChecked=true;
        Set("iPad17,2");
        Apply();await wait(100);
        Require(bookSelected.Count==0&&strip.Message.Contains("Источник изменился"),"stale filter dialog ignored");
        bookSource.SelectedIndex=0;resize(1220,820);await wait(80);
        // Keep the selected package at the top even as the last page becomes visible.
        BookFile("Zong_pk",false);bookQuery.Clear();await wait(120);
        Require(bookRows.Count==33&&bookRows[0].Id=="Zong_pk@73.0"&&
            ReferenceEquals(bookIndex.Children[0],bookRows[0].Button)&&bookRows.Skip(1).All(x=>x.Id!="Zong_pk@73.0"),
            "a result from the last page is pinned");
        int pages=1;
        while(bookLimit<BookSet.Files.Count(f=>!f.Bundled)&&pages<29)
        {
            click(bookIndex.Children.OfType<ActionButton>().Single(b=>AutomationProperties.GetName(b)=="Показать ещё"));
            pages++;
        }
        await wait(190);
        Require(bookRows.Count==679&&bookRows.Select(x=>x.Id).ToHashSet().SetEquals(
                    BookSet.Files.Where(f=>!f.Bundled).Select(f=>f.Id))&&pages==22&&bookKey.StartsWith("Zong_pk@")&&
                bookRows.Select(x=>x.Button).SequenceEqual(bookIndex.Children.OfType<ActionButton>()),
            "pinned appears exactly once over 22 pages");
        Require(fake.reads==reads&&plan.Count==0&&!busy,"no USB or plan change");
    }
}
#endif
