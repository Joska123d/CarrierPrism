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
        Lab.Require(sheet.Active,"two explicit origins remain comparable");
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
                combos.All(c=>c.Items.Count==manual.Set.Files.Length-1&&!c.Items.Contains(baseFile))&&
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
