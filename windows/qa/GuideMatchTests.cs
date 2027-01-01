#if QA
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task SnapshotAction(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.readAttempts;
        resize(1240,882);
        var target=profiles.Model.Target!;
        var row=profiles.Model.Rows.First(r=>r.CanFetch);
        BookForFile(profiles,row);await wait(160);
        Disconnect("Отключено","Проверка отключения");
        strip.Idle("Устройство отключено. Файлы на компьютере доступны.");await wait(190);
        ActionButton? Pick()=>BookVisual<ActionButton>(bookCanvas).SingleOrDefault(b=>
            AutomationProperties.GetName(b)=="Выбрать источник");
        async Task<bool> Open(string tag)
        {
            bool advice=BookVisual<TextBlock>(bookCanvas).All(s=>!s.Text.Contains("Сначала прочитайте")&&!s.Text.Contains("После загрузки и проверки здесь"));
            await shot(tag,1);
            if(Pick() is {} pick)click(pick);
            await wait(115);
            bool open=bookSource.IsDropDownOpen;
            bookSource.IsDropDownOpen=false;await wait(120);
            Lab.Log($"Source {tag}, current instructions {advice}, open {open}, target {BookSet.Target.Same(target)}");
            return advice&&open&&bookActive.Snapshot&&BookSet.Target.Same(target);
        }
        bool file=await Open("file");
        resize(452,611);BookForOperator("mega");await wait(200);
        bool op=await Open("operator");
        Lab.Require(file&&op&&reads==demo.readAttempts&&plan.Count==0,"read-only snapshot offers a working source selector");
    }

    async Task DetachedCatalog(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.readAttempts;
        resize(1240,882);
        var target=profiles.Model.Target!;
        var row=profiles.Model.Rows.First(r=>r.CanFetch);
        BookForFile(profiles,row);await wait(160);
        var chosen=BookSet;var key=bookKey;
        ActionButton? Go(string caption)=>BookVisual<ActionButton>(bookCanvas)
            .FirstOrDefault(b=>AutomationProperties.GetName(b)==caption);
        var jump=Go("К пакету")!;
        Lab.Require(jump!=null&&bookActive.Pane==profiles,"opened from connected SIM");
        Disconnect("Отключено","Проверка отключения");await wait(195);
        bool same=bookKey==key&&ReferenceEquals(BookSet,chosen);
        bool shown=bookActive.Label.Contains("Снимок")&&BookVisual<TextBlock>(bookCanvas)
            .Any(s=>s.Text.Contains("Снимок"));
        bool links=Go("Скачать пакет")==null&&Go("К пакету")==null;
        bool removed=bookSource.Items.OfType<BookSource>().All(x=>x.Pane!=profiles);
        await shot("offline",1);
        click(jump!);await wait(70);
        bool retired=!sheet.Active;
        if(sheet.Active)sheet.Dismiss();
        downloads.Model.Update(new(){Target=target,Rows=[new(){Name=row.Name,Version=row.Version,State="cloud",Key="new"}]});
        BookRefresh(target);await wait(85);
        bool stable=ReferenceEquals(BookSet,chosen)&&bookActive.Label.Contains("Снимок")&&
            bookSource.Items.OfType<BookSource>().Any(x=>x.Pane==downloads);
        Lab.Log($"Disconnect same {same}, label {shown}, links {links}, removed {removed}, retired {retired}, stable {stable}");
        Lab.Require(same&&shown&&links&&removed&&retired&&stable&&reads==demo.readAttempts,"disconnected catalog is an explicit read-only snapshot");
        BookForFile(downloads,downloads.Model.Row("new")!);await wait(100);
        Lab.Require(bookActive.Pane==downloads&&Go("К пакету")!=null,"user may choose the active catalog");
    }

    async Task NeighborRefresh(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.readAttempts;
        resize(1240,880);
        var set=Handbook.Matches.First(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24C101");
        var package=set.Find("MTN_cy")!;
        PackageData row=new(){Name=package.Name,Version=package.Version,Key="one",State="cloud"};
        downloads.Model.Update(new(){Target=set.Target,Rows=[row]});
        BookForFile(downloads,downloads.Model.Row("one")!);await wait(150);
        var loaded=BookSet;
        var link=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="Открыть сверенный пример");
        var alt=Handbook.Examples.Snapshots.First(s=>s.Target.Tablet).Target;
        profiles.Model.Update(new(){Target=alt,Rows=[row]});
        BookRefresh(alt);await wait(160);
        bool stable=ReferenceEquals(loaded,BookSet)&&bookActive.Pane==downloads&&link.IsVisible;
        bool added=bookSource.Items.OfType<BookSource>().Any(s=>s.Pane==profiles&&s.Set.Target.Same(alt));
        click(link);await wait(180);
        await shot("reference",1);
        Lab.Log($"Neighbor added {added}, stable {stable}, open {BookSet==set}, evidence {bookActive.Evidence.Length}");
        Lab.Require(added&&stable&&BookSet==set&&bookKey==package.Id&&bookActive.Evidence.Length>0&&
            reads==demo.readAttempts&&plan.Count==0,"live guide commands survive a refresh for a different build");
    }

    async Task GuideMatched(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int reads=demo.reads,news=demo.newsCalls;var old=plan.ToArray();
        Navigate(Section.Library);await wait(150);
        foreach(var set in Handbook.Matches.Where(s=>s.Target.Product=="iPad13,2"||
                s.Target.Product=="iPhone18,1"&&s.Target.Build=="24C101"))
        {
            bool pad=set.Target.Tablet;
            theme(pad?"dark":"light",true,false);resize(pad?510:1100,pad?640:760);
            var f=set.Find("MTN_cy")??set.Files[0];
            PackageData row=new(){Name=f.Name,Version=f.Version,Key="one",State="cloud"};
            void Load(Firmware t,PackageData r)=>downloads.Model.Update(new(){Target=t,Rows=[r]});
            void Open()=>BookForFile(downloads,downloads.Model.Row("one")!);
            ActionButton? Go()=>BookVisual<ActionButton>(bookCanvas).SingleOrDefault(x=>
                AutomationProperties.GetName(x)=="Открыть сверенный пример");
            Load(set.Target,row);Open();await wait(90);
            Lab.Require(bookActive.Pane==downloads&&BookSet.Find(f.Id)?.Values.Length==0&&Go()!=null,
                "cloud source and reference are distinct");
            click(Go()!);await wait(140);
            Lab.Require(BookSet==set&&bookKey==f.Id&&bookActive.Evidence.Contains(set.Match!.SourceLabel)&&
                BookVisual<TextBlock>(bookCanvas).Any(s=>s.Text==bookActive.Evidence)&&
                BookVisual<ActionButton>(bookCanvas).All(x=>AutomationProperties.GetName(x)!="Скачать пакет"),
                "source visible, correct release, no implicit download");
            Lab.Require(BookHistory(f).Any(r=>r.Source?.Set.Target.Same(set.Match!.Source)==true),"previous source");
            await shot(pad?"matched-ipad":"matched-phone",1);
            Load(set.Target with{Build="99A999"},row);
            BookRefresh(set.Target);
            Lab.Require(BookSet==set,"refresh keeps selected example");
            Open();await wait(50);
            Lab.Require(Go()==null&&bookActive.Evidence=="","unverified firmware has no reference hint");
            Load(set.Target,row with{Version="98.123"});Open();await wait(50);
            Lab.Require(Go()==null,"unrelated version has no reference hint");
        }
        Lab.Require(reads==demo.reads&&news==demo.newsCalls&&plan.SequenceEqual(old),"guide read only");
    }
    async Task VoiceRules(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Navigate(Section.Library);await wait(140);
        var source=Handbook.Examples.Snapshots.First(s=>s.Target.Product=="iPhone18,1");
        var eg=source.Find("Etisalat_eg")!;
        var cy=source.Find("MTN_cy")!;
        var alt=source.Find("Zain_bh")! with{AirplaneCalls=true};
        bookActive=new BookSource(source,null,source.Title);
        var old=plan.ToArray();
        string text="";
        publishToClipboard=content=>text=content;
        var rule=GuideFile.AirplaneNote(false,false)!;
        foreach(bool narrow in new[]{false,true})
        {
            theme(narrow?"dark":"light",true,false);resize(narrow?520:1140,narrow?680:800);
            BookFile(eg.Id,false);await wait(140);
            bool Notice()=>BookVisual<TextBlock>(bookCanvas).Any(s=>s.Text==rule);
            Lab.Require(Notice()&&BookSet==source,"file rule");
            BookCopy(eg);
            Lab.Require(text.Contains(rule)&&!text.Contains("разрешает звонки"),"denial copied");
            await shot(narrow?"air-dark":"air-light",1);
            BookFile(cy.Id,false);await wait(120);
            BookCopy(cy);
            Lab.Require(!Notice()&&!text.Contains(rule),"absent rule is not a permission");
        }
        var pair=new ProfileComparison(eg,cy);
        foreach(string value in new[]{"полёт","авиарежим","airplane","AllowWiFiCallingInAirplaneMode"})
        {
            var item=pair.Filter(true,new(value)).SelectMany(g=>g.Items).Single(i=>i.Name==ProfileAttribute.Airplane);
            Lab.Require(item.Left=="Запрещены профилем"&&item.Right=="Не указано","search and comparison");
        }
        Lab.Require(!new ProfileComparison(eg,cy,tablet:true).Groups.SelectMany(g=>g.Items)
            .Any(i=>i.Name==ProfileAttribute.Airplane),"no phone claims on tablets");
        var trio=new ProfileTrio(eg,[cy,alt],0,1);
        var rows=trio.Rows(0,1).Where(r=>r.Label==ProfileAttribute.Airplane).ToArray();
        Lab.Require(rows is [{Baseline:"Запрещены профилем",A:"Не указано",B:"Разрешены профилем"}],"trio");
        foreach(bool table in new[]{false,true})
            Lab.Require(trio.Export(source.Title,0,1,rows,table).Contains(rows[0].Label),"trio copy");
        var pad=Handbook.Examples.Snapshots.First(s=>s.Target.Tablet);
        bookActive=new BookSource(pad,null,pad.Title);BookCopy(eg);
        Lab.Require(!text.Contains(rule)&&plan.SequenceEqual(old),"iPad and install plan unaffected");
        var local=pad.Files[0];
        var otherPad=pad.Files[1];
        resize(1240,892);theme("light",true,false);BookFile(local.Id,false);await wait(120);
        BookCopy(local);BookCompare(local,otherPad);await wait(195);
        await shot("pad-fields",1);
        string[] fields=["Сервер проверки услуг","5G по умолчанию","5G Авто по умолчанию","Выбор 5G в меню",
            "Выбор 4G при 5G","Выбор 3G при 4G","Подпись сети LTE","APN интернета","Режим модема"];
        int examined=0;
        foreach(var catalog in Handbook.Examples.Snapshots.Where(s=>s.Target.Tablet))
        {
            foreach(var row in catalog.Files)
            {
                var comparison=new ProfileComparison(row,catalog.Files[0],tablet:true);
                var names=comparison.Groups.SelectMany(g=>g.Items).Select(x=>x.Name);
                if(!names.Where(Handbook.Examples.Fields.Contains).SequenceEqual(fields)||
                    comparison.Filter(false,new("VoWiFi")).Length!=0)
                    throw new Exception("iPad includes phone fields · "+catalog.Title+" · "+row.LongTitle);
                examined++;
            }
        }
        Lab.Require(examined>=623&&fields.All(k=>text.Contains(k+" — "))&&
            !text.Contains("VoWiFi")&&!text.Contains("через IMS")&&!text.Contains("Голосовая почта")&&
            !BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Звонки по Wi-Fi")&&plan.SequenceEqual(old),
            "tablet compare and copied guide limit service fields to data · "+examined);
        sheet.Dismiss();
    }
    static void VoiceExamplesCheck()
    {
        static void Check(bool success,string error){if(!success)throw new Exception(error);}
        var direct=Handbook.Examples.Snapshots;
        var all=direct.Concat(Handbook.Matches).ToArray();
        Check(direct.SelectMany(s=>s.Files).Count(f=>f.AirplaneCalls==false)==253,"denials");
        Check(all.Count(s=>!s.Target.Tablet)==37&&all.Count(s=>s.Target.Tablet)==4,"models");
        foreach(var set in all)
        {
            Check(set.Files.All(f=>f.AirplaneCalls!=true&&(!f.Bundled||f.AirplaneCalls==null)),"no assumed permissions");
            if(set.Target.Tablet)Check(set.Files.All(f=>f.AirplaneCalls==null),"tablet");
            else Check(set.Files.Count(f=>f.AirplaneCalls==false) is 13 or 15&&set.Find("MTN_cy")?.AirplaneCalls==null,"phone");
        }
        var source=direct.First(s=>!s.Target.Tablet);
        GuideFile F(string name,bool bundled=false)=>new(name,"74.0",bundled,null,[]);
        var test=new GuideSet(source.Target,"test",[F("A"),F("B"),F("C",true)]);
        var good=new VoiceExamples.Map(source.Target,GuideDetails.Roster(test.Files),[0],[1]);
        foreach(var bad in new VoiceExamples.Map[]{good with{Target=null!},good with{Roster="bad"},
          good with{Target=source.Target with{Hardware="other"}},good with{Blocked=null!},
          good with{Blocked=[0,0]},good with{Permitted=[0]},good with{Permitted=[2]},
          good with{Blocked=[-1]},good with{Blocked=[3]},good with{Permitted=null!}})
            Check(!new VoiceExamples(1,[bad]).Attach(test),"inconsistent voice source");
        Check(!new VoiceExamples(2,[good]).Attach(test)&&!new VoiceExamples(1,[good,good]).Attach(test)&&
              test.Files.All(f=>f.AirplaneCalls==null),"reject atomically");
        Check(new VoiceExamples(1,[good]).Attach(test)&&test.Files[0].AirplaneCalls==false&&
              test.Files[1].AirplaneCalls==true,"explicit flags");
        var package=new PackageData{Name="A",Version="74.0",State="cloud",Key="a",AirplaneCalls=true};
        var row=new ProfileRow(package);
        Check(GuideFile.From(row).AirplaneCalls==null,"no unverified facts");
        var preview=package with{Features=new(){{"IMS","Да"}},PreviewFacts=true};
        Check(row.Replace(preview,true)&&GuideFile.From(row).AirplaneCalls==true,"preview");
        Check(row.Replace(preview with{AirplaneCalls=false},true)&&GuideFile.From(row).AirplaneCalls==false,"merge");
        Check(row.Replace(preview with{AirplaneCalls=null},true)&&GuideFile.From(row).AirplaneCalls==null,"forget");
        Check(package.Rejected().AirplaneCalls==null,"rejected");
    }
    async Task DualSource(Demo demo,Func<int,Task> wait)
    {
        var target=Handbook.Examples.Snapshots.First(s=>!s.Target.Tablet).Target;
        var cdn=new PackageData{Name="MTN_cy",Version="73.0",State="cloud",Key="cdn"};
        var kit=cdn with{Key="kit",Source="app",State="included",
            Features=new(){{"EVS","From kit"}}};
        var before=plan.ToArray();
        int reads=demo.reads;
        Navigate(Section.Library);await wait(100);
        foreach(var rows in new[]{new[]{cdn,kit},new[]{kit,cdn}})
        {
            downloads.Model.Update(new(){Target=target,Rows=rows});
            foreach(var d in rows)
            {
                var row=downloads.Model.Row(d.Key)!;
                BookForFile(downloads,row);await wait(70);
                var picked=BookSet.Find(bookKey);
                Lab.Require(picked?.Bundled==row.Bundled&&
                    (row.Bundled?picked.Field("EVS")=="From kit":picked.Values.Length==0),
                    "same name and version retain source");
                Lab.Require(bookRows.Count==1&&bookRows.Single().Id==bookKey&&BookSet.Files.Select(f=>f.Id).Distinct().Count()==2,"one visible source and two retained identities");
                Lab.Require(BookSet.Find("MTN_cy@73.0")?.Bundled==false,"manual prefers Apple");
            }
        }
        var single=BookSet with{Files=BookSet.Files.Where(f=>f.Bundled).ToArray()};
        var saved=single.Find("MTN_cy@73.0")!;
        Lab.Require(saved.Bundled&&single.Selected("MTN_cy@73.0")==null&&
            !GuideFile.DescribeId(saved.Id).Contains('@'),"manual fallback never replaces an explicit choice");
        var ambiguous=single with{Files=[saved,saved]};
        Lab.Require(ambiguous.Selected(saved.Id)==null&&ambiguous.Find("MTN_cy")==null&&
            ambiguous.Find("MTN_cy@73.0")==null,"ambiguous rows refused");
        var checking=new ProfileRow(kit with{State="checking"});
        Lab.Require(GuideFile.From(checking).Id==saved.Id&&!checking.CanCompare,"checking state retains source");
        Lab.Require(plan.SequenceEqual(before)&&demo.reads==reads,"guide lookup only");
    }
    static void GuideSources()
    {
        void Check(bool success,string error){if(!success)throw new Exception(error);}
        var book=Handbook.Manual;
        var t2=book.ById("t2")!;
        foreach(var id in new[]{"t2Port","t2Pause","dualApple","removeApple","roamingApple"})
        {
            Check(book.Sources.TryGetValue(id,out var item)&&item.Allowed&&
                item.Category==(id.StartsWith("t2")?"Операторы":"Apple"),"missing official source "+id);
            if(id.StartsWith("t2"))
            {
                Check(t2.Refs.Contains(id)&&!book.ById("mtsby")!.Refs.Contains(id),"no foreign rules "+id);
                Check(!(item! with{Url=item.Url+"?next=test"}).Allowed&&
                    !(item with{Url=item.Url.Replace("msk.","")}).Allowed&&
                    !(item with{Url=item.Url.Replace("https://","http://")}).Allowed,"pin exact article "+id);
            }
        }
        var bases=Handbook.Examples.Snapshots;
        var extra=Handbook.Matches;
        Check(bases.Length==19&&extra.Count==22&&bases.All(s=>s.Match==null&&Handbook.Reference(s.Target)==s),"sources");
        Check(extra.Sum(s=>s.Files.Length)==14235&&bases.Sum(s=>s.Files.Count(f=>!f.Bundled))==12177&&
              bases.Sum(s=>s.Files.Count(f=>f.Bundled))==6,"row counts");
        foreach(var set in extra)
        {
            var m=set.Match!;
            var t=m.Target;
            Check(Handbook.Exact(t)==null&&Handbook.Reference(t with{Hardware=t.Hardware.ToLowerInvariant()})==set&&
                Handbook.Reference(t with{Version="0"})==null&&Handbook.Reference(t with{Hardware="ZZ"})==null,"scope");
            Check(set.Title.EndsWith(m.TargetLabel,StringComparison.Ordinal)&&set.Files.All(f=>!f.Bundled&&
                ReferenceEquals(f,Handbook.Exact(m.Source)!.Find(f.Id))),"file mapping");
            foreach(var bad in new GuideMatch[]{m with{Target=null!},m with{Source=null!},m with{Count=m.Count-1},
                m with{Roster=""},m with{Fingerprint="bad"},m with{Source=t},m with{Target=m.Source},
                m with{Target=t with{Version="27.9"}},m with{Source=m.Source with{Hardware="J000AP"}},
                m with{Target=extra.First(s=>s.Target.Tablet!=t.Tablet).Target}})
                Check(Handbook.LinkGuides([bad]).Length==0,"invalid link");
            Check(Handbook.LinkGuides([m,m]).Length==0&&Handbook.LinkGuides([m,null!]).Length==0,"ambiguous link");
        }
        Check(extra.Single(s=>s.Target.Product=="iPad13,2").Match?.SourceLabel=="iPadOS 27.4 beta 1 (24D5036h)"&&
              extra.Single(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24C101").Files.Length==681,"labels");
    }
}
#endif
