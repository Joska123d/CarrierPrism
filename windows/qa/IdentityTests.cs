#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json;
using System.Text.Json.Nodes;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task BoardView(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,Action<double,double> resize)
    {
        resize(1490,888);await wait(190);
        var row=profiles.Model.Row(fake.PhoneRead().Rows.Single(x=>x.Name=="Tele2_ru").Key)!;
        var flags=(row.Data.Eligible,row.Recommended,row.CanCompare);
        profiles.Reset();profiles.Select(row);
        var snapshot=GuideFile.From(row);
        string All(DependencyObject node)=>string.Join(" ",BookVisual<TextBlock>(node).Select(x=>x.Text));
        int bad=0;
        foreach(var (list,label) in new[]{("listed","Модель указана"),("outside","Модели нет в списке"),
                   ("none","Списка моделей нет"),("unknown","Список не распознан")})
        foreach(var (scope,detail) in new[]{("board","для этой платы"),("other","для других плат"),("common","только общие")})
        foreach(bool exact in new[]{false,true})
        foreach(bool conditional in new[]{false,true})
        {
            var panel=Stack();
            BookFacts(panel,snapshot with{DeviceEvidence=new(list,scope,exact,conditional)});
            string body=All(panel);
            if(!body.Contains(label)||!body.Contains(detail)||!body.Contains("нельзя определить")||
               body.Contains("условия для SIM")!=conditional||
               (list is "listed" or "outside")&&!body.Contains(exact?"точном":"общем"))bad++;
        }
        bool refreshed=true;
        foreach(var (list,name) in new[]{("listed","Модель указана"),("outside","Модели нет в списке")})
        {
            profiles.Model.Apply([row.Data with{DeviceEvidence=new(list,"other",true,true)}]);RenderDetail();
            refreshed&=All(inspectorBody).Contains(name);
        }
        object cached=inspectorBody.Child;
        RenderDetail();
        Lab.Require(ReferenceEquals(cached,inspectorBody.Child)&&flags==(row.Data.Eligible,row.Recommended,row.CanCompare),"stable, no eligibility changes");
        Lab.Log($"Board cases 48, errors {bad}, refreshed {refreshed}");
        Lab.Require(bad==0&&refreshed,"board presentation");
        await shot("board",1);
        resize(510,640);ViewProfile(profiles,row);await wait(200);
        Lab.Require(All(sheet).Contains("Модели нет в списке"),"sheet contains board");
        await shot("narrow",1);sheet.Dismiss();
    }
    void SpeechView(Demo fake)
    {
        string All(DependencyObject node)=>string.Join(" ",BookVisual<TextBlock>(node).Select(x=>x.Text));
        var target=GuideFile.From(profiles.Model.Row(fake.PhoneRead().Rows.Single(x=>x.Name=="Tele2_ru").Key)!);
        int failed=0;
        foreach(var (param,label) in new[]{("-1","выключено"),("0","выключено в начале"),("2","смещение 2"),
            ("3","смещение 3"),("5","смещение 5"),("7","смещение 7"),("6","не распознано"),(null,"не задано")})
        {
            var panel=Stack();
            var file=target with{VoiceModes=[new("nb-swb","5.9-24.4",param),new("wb","13.2",param),
                new("bad-field","unsafe-text\n","unsafe-text")]};
            BookFacts(panel,file);
            string text=All(panel);
            if(!text.Contains("NB–SWB")||!text.Contains("5,9–24,4 кбит/с")||!text.Contains("13,2 кбит/с")||
               !text.Contains("при приёме — "+label)||!text.Contains("зависят от обоих")||
               text.Contains("bad-field")||text.Contains("unsafe-text"))failed++;
            var option=BookVisual<CheckBox>(panel).First();
            option.IsChecked=true;
            if(!BookVisual<TextBlock>(panel).Any(t=>t.Text.Contains("Смещение задаёт")&&
                VisualTreeHelper.GetParent(t) is UIElement {Visibility:Visibility.Visible}))failed++;
        }
        Lab.Log($"Speech failed {failed}");
        Lab.Require(failed==0,"voice settings, bounded labels");
        var tablet=Stack();
        typeof(ShellWindow).GetMethod("BookFacts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!
            .Invoke(null,[tablet,target with{VoiceModes=[new("wb","13.2","7")]},false,true]);
        Lab.Require(!All(tablet).Contains("Режимы речи EVS"),"data only on iPad");
    }
    void BookShare()
    {
        string text="";
        publishToClipboard=content=>text=content;
        var samples=Handbook.Examples.Snapshots;
        var main=samples.First(s=>!s.Target.Tablet);
        bookActive=new BookSource(main,null,main.Title);
        var sample=main.Find("Tele2_ru")!;
        var values=sample.Values.ToArray();
        values[0]="\u202e\t=@bad\nplus";
        sample=sample with{Values=values,DeviceEvidence=new("outside","board",true,false),
                       VoiceModes=[new("nb-wb","13.2","7"),new("nb-wb","13.2","7")]};
        BookCopy(sample);
        bool clean=text.Contains("'=@bad plus")&&!text.Contains('\u202e')&&!text.Contains('\t');
        bool model=text.Contains("нет в точном списке")&&text.Contains("для этой платы");
        bool voice=text.Split("13,2 кбит/с").Length==2&&text.Contains("зависят от обоих");
        Lab.Log($"Copy fields sanitized {clean}, model {model}, voice {voice}");
        Lab.Require(clean&&model&&voice,"book copy reflects file");
        var pad=samples.First(s=>s.Target.Tablet);
        bookActive=new BookSource(pad,null,pad.Title);
        BookCopy(sample with{Values=["synthetic"]});
        Lab.Require(text.Contains("synthetic")&&text.Contains("Нет данных")&&text.Contains(pad.Title)&&
            !text.Contains("Режимы речи EVS"),"short array safe, iPad no phone advice");
        BookCopy(pad.Files[0] with{DeviceEvidence=null,VoiceModes=null});
        Lab.Require(!text.Contains("Список моделей")&&!text.Contains("synthetic"),"no old details");
    }
    void BoardPair()
    {
        var plain=Handbook.Examples.Snapshots.First(s=>!s.Target.Tablet).Find("Tele2_ru")! with{DeviceEvidence=null,VoiceModes=null};
        var a=plain with{DeviceEvidence=new("listed","board",true,false)};
        var b=plain with{DeviceEvidence=new("outside","other",true,true)};
        var c=plain with{DeviceEvidence=new("none","common",false,false)};
        var p=new ProfileComparison(a,b);
        Lab.Log($"Pair {p.Differences}/{p.Total}");
        Lab.Require(p.Differences==3&&p.Total==34,"model fields in comparison");
        Lab.Require(new ProfileComparison(b,a).Differences==3&&new ProfileComparison(a,a).Differences==0,"symmetry");
        Lab.Require(new ProfileComparison(a,plain).Total==31&&new ProfileComparison(plain,c).Differences==0,"no invented differences in legacy data");
        var scoped=new ProfileComparison(a,c);
        Lab.Require(scoped.Total==33&&scoped.Differences==2,"no SIM row when neither file has conditions");
        foreach(var word in new[]{"SupportedDevices","плата","сим","overrides"})
        {
            var matches=p.Filter(true,new(word)).SelectMany(g=>g.Items).ToArray();
            Lab.Require(matches.Length>0&&matches.All(m=>Handbook.Tip(m.Name).Length>40),"help and search "+word);
        }
        var output=ComparisonText.Format("Demo","A","B","3/34","file",p.Filter(true,new("")),true);
        Lab.Require(output.Contains("Есть в точном")&&output.Contains("Нет в точном")&&output.Contains("Для других плат"),"table from same data");
    }
    async Task VoicePair(Func<int,Task> wait,Func<string,double,Task> shot,Action<double,double> resize)
    {
        var main=Handbook.Examples.Snapshots.First(s=>!s.Target.Tablet);
        var a=main.Find("Tele2_ru")! with{DeviceEvidence=new("listed","board",true,false),
                      VoiceModes=[new("nb-swb","5.9-24.4","2"),new("fb","48","-1")]};
        var b=a with{Name="Sample",VoiceModes=[new("nb-swb","5.9-13.2","7")]};
        var pair=new ProfileComparison(a,b);
        var rows=pair.Filter(true,new("ch-aw-recv")).SelectMany(g=>g.Items).ToArray();
        Lab.Log($"Speech rows {rows.Length}, changes {pair.Differences}/{pair.Total}");
        Lab.Require(rows.Length==2&&pair.Differences==2,"comparing EVS modes");
        Lab.Require(rows[0].Left.Contains("24,4")&&rows[0].Right.Contains("13,2")&&rows[0].Right.Contains("смещение 7")&&
           !rows[0].Right.Contains("48 кбит")&&rows[1].Left.Contains("48 кбит")&&rows[1].Right=="Нет данных","no cross-join across modes");
        Lab.Require(Handbook.Tip(rows[1].Name).Contains("порядок")&&pair.Filter(true,new("битрейт")).Length==1,"search and help");
        Lab.Require(new ProfileComparison(a,b with{DeviceEvidence=null}).Differences==0&&
            new ProfileComparison(a,b with{VoiceModes=Enumerable.Repeat(new VoiceMode("wb","13.2","2"),9).ToArray()}).Differences==0,"legacy and over-limit");
        resize(560,735);
        foreach(var product in new[]{"iPhone18,1","iPad17,2"})
        {
            ShowComparison([new(a),new(b)],0,1,false,"Проверка двух пакетов",product:product);
            await wait(160);
            var visible=BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Режим EVS 1");
            Lab.Require(visible==product.StartsWith("iPhone"),"speech scope "+product);
            if(visible)await shot("voice",1);
            sheet.Dismiss();await wait(100);
        }
    }
    void BuiltInFacts()
    {
        var catalog=Handbook.Examples.Snapshots;
        var files=catalog.SelectMany(s=>s.Files).ToArray();
        int present=files.Count(f=>f.DeviceEvidence!=null);
        Lab.Log($"Structured records {present} of {files.Length}");
        Lab.Require(present==10142&&files.Sum(f=>f.VoiceModes?.Length??0)==4186,"all example records");
        Lab.Require(files.Count(f=>f.DeviceEvidence?.List=="listed")==495&&
            files.Count(f=>f.DeviceEvidence?.List=="outside")==413&&
            files.Count(f=>f.DeviceEvidence?.Scope=="board")==9357,"model evidence coverage");
        Lab.Require(!files.Any(f=>f.Preview)&&!catalog.Where(c=>c.Target.Tablet).SelectMany(c=>c.Files).Any(f=>f.VoiceModes!=null),
            "examples have no session or iPad voice signal");
        var set=catalog.Single(s=>s.Target.Product=="iPhone18,1"&&s.Target.Build=="24C69");
        Lab.Require(set.Find("Tele2_ru")!.DeviceEvidence!.List=="outside"&&set.Find("MTN_cy")!.VoiceModes![0].Receive=="0"&&
            set.Find("MobiCom_mn")!.VoiceModes![0].Receive==null&&set.Find("Vodafone_hu")!.VoiceModes![0].Receive=="2",
            "real file values for one board");
        using var stream=typeof(Handbook).Assembly.GetManifestResourceStream("CarrierSelector.GuideDetails.json");
        var data=JsonSerializer.Deserialize<GuideDetails>(stream!,JsonFormat.Options)!;
        var expected=data.Sets.Single(m=>m.Target.Same(set.Target));
        var clean=set with{Files=set.Files.Select(f=>f with{DeviceEvidence=null,VoiceModes=null}).ToArray()};
        var invalid=expected.Indices.ToArray();invalid[^1]=-1;
        Lab.Require(!data.Attach(clean with{Target=clean.Target with{Hardware="Blank"}})&&
            !data.Attach(clean with{Files=clean.Files.Reverse().ToArray()})&&
            !(data with{Sets=[expected,expected]}).Attach(clean)&&
            !(data with{Sets=[expected with{Indices=invalid}]}).Attach(clean)&&
            clean.Files.All(f=>f.DeviceEvidence==null)&&data.Attach(clean)&&clean.Files.All(f=>f.DeviceEvidence!=null),
            "wrong board, row order, duplicate, last index rejected atomically");
    }
    void EvidenceFlow(Demo fake)
    {
        var feed=fake.PhoneRead();
        int index=Array.FindIndex(feed.Rows,x=>x.Name=="Tele2_ru");
        var data=feed.Rows[index];
        var row=profiles.Model.Row(data.Key)!;
        var target=feed.Target!;
        var json=JsonFormat.Options;
        PackageData Read(string list,string rate)
        {
            var raw=JsonSerializer.SerializeToNode(data,json)!;
            raw["deviceEvidence"]=JsonSerializer.SerializeToNode(new{list,scope="common",exact=true,conditions=false});
            raw["voiceModes"]=JsonSerializer.SerializeToNode(new[]{new{band="nb-swb",rate,receive="2"}});
            return raw.Deserialize<PackageData>(json)!;
        }
        bool Has(object d,string rate,string list)
        {
            JsonNode? ReadField(string prop)=>JsonSerializer.SerializeToNode(d.GetType().GetProperty(prop)?.GetValue(d),json);
            return ReadField("VoiceModes")?[0]?["rate"]?.GetValue<string>()==rate&&
                   ReadField("DeviceEvidence")?["list"]?.GetValue<string>()==list;
        }
        feed.Rows[index]=Read("outside","5.9-24.4");
        bool repaint=!profiles.Model.HasSameRows(feed);
        profiles.Model.Apply([feed.Rows[index] with{Eligible=!data.Eligible}]);
        bool received=Has(GuideFile.From(row),"5.9-24.4","outside");
        Lab.Require(row.Data.Eligible==data.Eligible&&profiles.Model.HasSameRows(feed),"merge keeps slot and eligibility");
        feed.Rows[index]=Read("listed","5.9-24.4");
        bool board=!profiles.Model.HasSameRows(feed);
        profiles.Model.Apply([feed.Rows[index]]);
        feed.Rows[index]=Read("listed","5.9-13.2");
        bool voice=!profiles.Model.HasSameRows(feed);
        profiles.Model.Apply([feed.Rows[index]]);
        bool changed=Has(row.Data,"5.9-13.2","listed");
        Lab.Require(ApplyTransfer(target,new("interrupted","",target,1,0,0,0,[],[new(data.Key,"","","space")],0,"")),"issue handled");
        Lab.Require(!Has(row.Data,"5.9-13.2","listed")&&!Has(GuideFile.From(row),"5.9-13.2","listed")&&!row.CanCompare,"no stale evidence");
        Lab.Log($"Repaint {repaint}, guide {received}, board {board}, voice {voice}, changed {changed}");
        Lab.Require(repaint&&received&&board&&voice&&changed,"structured facts reach guide");
    }
    void HostLogoChecks()
    {
        int mismatches=0;
        var known=new[]{("250","02","mega"),("250","20","t2"),("250","50","sber"),("250","11","yota"),
                       ("250","01","mts"),("250","99","beeline"),("257","01","a1"),("257","02","mtsby"),("257","04","life")};
        void Check(SimLine line,string expected)
        {
            if(OperatorIdentity.Line(line)!=expected||GuidedSetup.Network(line)?.Id!=(expected.Length==0?null:expected))mismatches++;
        }
        foreach(var (country,network,expected) in known)
        {
            var line=new SimLine{Mcc=country,Mnc=network,Operator=country+"-"+network,Profile="MobiCom_mn",Usable=true};
            Check(line,expected);Check(line with{Usable=false},"");
            Check(line with{Operator="Оператор не определён"},"");
            Check(line with{Operator="250-000"},"");Check(line with{Operator="Своя сеть"},"");
        }
        Check(new SimLine{Operator="МТС",Mcc="",Profile="MTS_ru",Usable=true},"");
        Check(new SimLine{Operator="250-2",Mcc="250",Mnc="2",Usable=true},"mega");
        Check(new SimLine{Operator="250-002",Mcc="250",Mnc="002",Usable=true},"");
        foreach(var op in new[]{"Т-Банк Мобайл","Tinkoff Mobile","Т-Мобайл","250-62","T-Mobile","Carrier"})
        {
            var line=new SimLine{Operator=op,Mcc="250",Mnc="62",Profile="MobiCom_mn",Usable=true};
            Check(line,"tm");
            Check(line with{Mcc="310",Mnc="260"},"");
        }
        Check(new SimLine{Operator="250-062",Mcc="250",Mnc="062",Usable=true},"");
        Check(new SimLine{Operator="T-Mobile",Mcc="",Mnc="",Usable=true},"");
        Check(new SimLine{Operator="T-Mobile",Mcc="250",Mnc="20",Usable=true},"");
        Check(new SimLine{Operator="250-62",Mcc="250",Mnc="62",Usable=false},"");
        Check(new SimLine{Operator="Оператор не определён",Mcc="250",Mnc="62",Usable=false},"");
        Lab.Require(GuidedSetup.Keys("tm",SetupGoal.Wifi).Length==0&&
            GuidedSetup.Keys("tm",SetupGoal.Both).Length==0&&
            GuidedSetup.Keys("tm",SetupGoal.FiveG).Length==0,"no host suggestion for T-Mobile");
        int shown=0;
        foreach(var (country,network,expected) in known.Append(("250","62","tm")))
        foreach(var placeholder in new[]{"","Carrier","Unknown",country+"-"+network})
        {
            var line=new SimLine{Mcc=country,Mnc=network,Operator=placeholder,Profile="MobiCom_mn",Usable=true};
            var watched=new WatchedProfile(1,expected,"MobiCom_mn","73.0");
            var wire=System.Text.Json.JsonSerializer.Serialize(line);
            if(line.DisplayName!=watched.Operator||line.Operator!=placeholder||wire.Contains("DisplayName"))
                mismatches++;
            shown++;
        }
        var guest=new SimLine{Mcc="310",Mnc="260",Operator="T-Mobile",Profile="Tele2_ru",Usable=true};
        Lab.Require(guest.DisplayName=="T-Mobile"&&(guest with{Mcc="250",Mnc="20",Operator="Своя сеть"}).DisplayName=="Своя сеть"&&
            (guest with{Operator="Unknown",Kind="eSIM"}).DisplayName=="eSIM"&&
            (guest with{Usable=false,Operator="Carrier",Mcc="250",Mnc="02"}).DisplayName=="Оператор не определён",
            "no foreign, host or unusable substitution");
        Lab.Log($"Known captions {shown}");
        Lab.Log($"Host mismatches {mismatches}");
        Lab.Require(mismatches==0,"host and guide agree");
    }
    async Task IdentityChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize)
    {
        void CheckRow()
        {
            var buttons=((Panel)quickTheme.Parent).Children.OfType<ActionButton>().ToArray();
            double[] ys=buttons.Select(b=>b.TranslatePoint(new Point(b.ActualWidth/2,b.ActualHeight/2),topbar).Y).ToArray();
            Lab.Require(ys.Length==4 && ys.Max()-ys.Min()<=0.3,"theme and caption buttons aligned in "+WindowState+" · "+string.Join("/",ys));
        }
        theme("light",false,false);
        await wait(120);CheckRow();
        WindowState=WindowState.Maximized;await wait(300);CheckRow();
        await shot("max",1);
        resize(1348,844);await wait(220);CheckRow();
        Lab.Require(operators.Count==13&&operators.Select(x=>x.Id).Distinct().Count()==13&&
            operators.All(x=>OperatorIdentity.Image(x.Id)!=null),"13 operators, 13 individual resources");
        Lab.Require(operators.Count(x=>x.Region=="Беларусь")==3,"3 Belarus cards");
        var marked=profiles.Model.Rows.Where(x=>x.OperatorImage!=null).ToArray();
        Lab.Require(marked.Length==9&&marked.Select(x=>x.OperatorImage).Distinct().Count()==9,"all 9 local profiles on 24B156");
        foreach(var test in new[]{("T2","250","20","t2"),("Yota","250","02","yota"),("СберМобайл","250","20","sber"),
            ("МТС","257","02","mtsby"),("MTS","250","01","mts"),("A1","257","01","a1"),("A1","232","01",""),
            ("МегаФон","250","02","mega"),("life:)","257","04","life"),("Новая сеть","250","02","")})
        {
            var line=new SimLine{Operator=test.Item1,Mcc=test.Item2,Mnc=test.Item3,Profile="MobiCom_mn"};
            Lab.Require(OperatorIdentity.Line(line)==test.Item4,"network "+test.Item1+" "+test.Item2);
        }
        ChooseSim("kOne");Navigate(Section.Guide);await wait(100);
        Lab.Require(guideSelection=="t2","opening on selected T2 line");
        await shot("guide",1);
        theme("dark",false,false);
        OpenOperator("mtsby",true);
        await shot("belarus",1.25);
        searchApn.Text="мтс";await wait(100);
        Lab.Require(operators.Count(x=>x.Button.IsVisible)==2,"both MTS entries found");
        searchApn.Text="йота";await wait(100);
        Lab.Require(guideSelection=="yota"&&operators.Count(x=>x.Button.IsVisible)==1,"cyrillic alias");
        searchApn.Text="Нет такой сети";await wait(100);
        Lab.Require(noApn.IsVisible&&!guideBody.IsVisible,"empty guide");
        searchApn.Text="";
        resize(570,590);await wait(120);CheckRow();await shot("narrow",1.5);
        theme("light",true,true);OpenOperator("life",true);
        await wait(350);await shot("narrow-life",1);
        Navigate(Section.Recovery);await wait(70);
        Lab.Require((recoverIcon.Child as Vector)?.Symbol=="phoneOK","connected heading");
        fake.found=false;await Detect();await wait(125);
        Lab.Require((recoverIcon.Child as Vector)?.Symbol=="phoneCable"&&recoverHeading.Text=="Подключите iPhone или iPad","USB prompt for iPhone or iPad");
        await shot("narrow-restore",1.25);
        resize(1348,844);await wait(210);await shot("connect",1);
    }
}
#endif
