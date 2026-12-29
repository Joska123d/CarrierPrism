#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    static void VerifyServerGaps()
    {
        int tested=0;
        foreach(var guide in Handbook.Examples.Snapshots.Concat(Handbook.Matches))
        {
            var files=guide.Files.Where(f=>!f.Bundled).ToArray();
            var absent=files.Where(f=>f.Field(Handbook.Server)==Handbook.Absent).Take(2).ToArray();
            var declared=files.Where(f=>f.Field(Handbook.Server)!=Handbook.Hidden&&
                Handbook.HasServer(f.Field(Handbook.Server))).Take(2).ToArray();
            bool ShowsServer(GuideFile a,GuideFile b)=>
                new ProfileComparison(a,b,tablet:guide.Target.Tablet).Filter(false,new ProfileSearch(""),true)
                    .SelectMany(g=>g.Items).Any(row=>row.Name==Handbook.Server);
            if(!ShowsServer(absent[0],absent[1])||!ShowsServer(absent[0],declared[0])||
               !ShowsServer(declared[0],absent[0])||ShowsServer(declared[0],declared[1]))
                throw new Exception("Incorrect server gap filter "+guide.Title);
            if(!guide.Target.Tablet&&guide.Find("MegaFon_ru") is {} native&&guide.Find("MobiCom_mn") is {} donor)
            {
                var check=new ProfileComparison(native,donor);
                var search=new ProfileSearch("VoWiFi");
                if(check.Filter(false,search).SelectMany(g=>g.Items).Any(row=>row.Name==Handbook.Server)||
                    check.Filter(false,search).SelectMany(g=>g.Items).Count(row=>row.Name=="Приоритет звонков")!=1)
                    throw new Exception("Server notes displaced Wi-Fi calling rows "+guide.Title);
            }
            tested++;
        }
        Lab.Require(tested==41&&!ComparedValue.Incomplete("VoLTE по умолчанию","Выключено")&&
            !ComparedValue.Incomplete("VoLTE по умолчанию","Включено"),"server gaps across all guides, on and off remain explicit");
    }

    // Recreate the examples printed in docs/portable/Operators.md. Additional
    // device and speech observations make the denominator depend on the pair.
    static void CheckGuideExamples()
    {
        var fields=Handbook.Examples.Fields;
        var examples=Handbook.Examples.Snapshots.Where(x=>x.Target.Product=="iPhone18,1"
            && x.Target.Build is "24C69" or "24B156").ToArray();
        Lab.Require(examples.Length==2&&fields.Length==31,"two guide editions with all base observations");
        (string Left,string Right)[] pairs=[
            ("MTS_ru","Vodafone_tr"),("VimpelCom_ru","MobiCom_mn"),("MegaFon_ru","MTN_cy"),
            ("Tele2_ru","MTN_cy"),("MegaFon_Yota_ru","MTN_cy"),("Tele2_Sberbank_ru","MTN_cy"),
            ("MTS_by","Telia_dk"),("life_by","MTS_ua"),("mobilkom_by","MTN_cy"),
            ("Tele2_ru","MobiCom_mn"),("Tele2_ru","Vodafone_hu"),("MegaFon_ru","MobiCom_mn")];
        foreach(var set in examples)
        foreach(var (a,b) in pairs)
        {
            var x=set.Find(a)!;
            var y=set.Find(b)!;
            Lab.Require(x is {Bundled:false}&&y is {Bundled:false},"guide pair from Apple "+a+" / "+b);
            var ab=new ProfileComparison(x!,y!);
            var ba=new ProfileComparison(y!,x!);
            var items=ab.Groups.SelectMany(g=>g.Items).ToArray();
            var names=items.Select(r=>r.Name).ToHashSet(StringComparer.Ordinal);
            var baseline=items.Where(r=>fields.Contains(r.Name)).ToArray();
            var changed=baseline.Count(r=>r.Changed);
            Lab.Require(names.Count==ab.Total&&baseline.Length==fields.Length&&
                ab.Total==ba.Total&&ab.Differences==ba.Differences&&
                items.SequenceEqual(ba.Groups.SelectMany(g=>g.Items).Select(r=>new ComparedValue(r.Name,r.Right,r.Left)))&&
                changed==x!.Values.Zip(y!.Values).Count(v=>v.First!=v.Second)&&
                ab.Total>=fields.Length+2&&ab.Differences>=changed,"base, details and reverse comparison");
            Lab.Log($"GUIDE {set.Target.Build} {a} {b} {changed} {ab.Differences} {ab.Total}");
        }
    }

    async Task ComparisonGaps(Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        CheckGuideExamples();
        VerifyServerGaps();
        Activate();Navigate(Section.Profiles);resize(1260,820);await wait(140);
        var target=profiles.Model.Rows.First(r=>r.Name=="MobiCom_mn");
        Compare(profiles,target);await wait(150);
        var toggles=BookVisual<CheckBox>(sheet).ToArray();
        var search=BookVisual<TextBox>(sheet).Single(t=>t.Name=="SearchBox");
        bool Includes(string label)=>BookVisual<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text.Contains(label));
        ActionButton ByName(string label)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==label);
        await shot("initial",1);
        foreach(string value in new[]{Handbook.Hidden,Handbook.Absent,"Не указано","Неизвестно","Не задан","Нет данных","IMS"})
        {
            string key=value=="IMS"?"Приоритет звонков":Handbook.Server;
            string text=ComparisonText.Format("a","b","c","s","n",[new("g",[new(key,value,value)])],false);
            Lab.Require(!text.Contains("одинаково")&&text.Contains("в обоих файлах"),"no false match "+value);
        }
        var gaps=toggles.Single(t=>AutomationProperties.GetName(t)=="Неполные данные");
        gaps.IsChecked=true;await wait(120);
        Lab.Require(toggles[0].IsChecked==false&&Includes("Приоритет звонков")&&Includes("Неполные данные   "),"exclusive gaps view");
        string payload="";publishToClipboard=t=>payload=t;
        search.Text="Приоритет звонков";await wait(125);
        click(ByName("Скопировать"));await wait(60);
        Lab.Require(payload.Contains("Приоритет звонков")&&payload.Contains("Неполные данные")&&!payload.Contains("Режим модема")&&!payload.Contains("одинаково"),"scope of copied gap list");
        search.Clear();theme("dark",false,false);resize(498,687);await wait(155);
        Lab.Require(gaps.IsChecked==true&&Includes("Приоритет звонков"),"narrow update retains selection");
        await shot("narrow",1);
        click(ByName("Поменять местами"));await wait(90);
        Lab.Require(gaps.IsChecked==true&&Includes("Приоритет звонков"),"symmetric missing data");
        toggles[0].IsChecked=true;await wait(90);
        Lab.Require(gaps.IsChecked==false&&!Includes("Приоритет звонков")&&plan.Count==0,"standard view restored");
        sheet.Dismiss();
    }

    async Task ComparisonChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                               Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Activate();Navigate(Section.Profiles);
        await wait(150);
        int reads=fake.reads;
        var before=plan.ToArray();
        var original=NativeCurrent(profiles)!;
        Lab.Require(original!=null&&original.Name=="Tele2_ru","active line exact profile");
        var selected=profiles.Model.Rows.First(r=>r.Name=="MobiCom_mn");
        Compare(profiles,selected);
        await wait(160);
        var pair=BookVisual<ComboBox>(sheet).ToArray();
        Lab.Require(pair.Length==2&&pair[0].SelectedItem is BookRevision { Local.Name:"Tele2_ru" }&&
            pair[1].SelectedItem is BookRevision {Local.Name:"MobiCom_mn"},"opens with SIM and selection");
        var stored=new ProfileComparison(GuideFile.From(original!),GuideFile.From(selected),original!.Data,selected.Data);
        Lab.Require(stored.Total==16&&BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Различий   "+stored.Differences+" из 16"),
            "partial fixtures do not fabricate additional parameters");
        var extra=selected.Data with{Features=new(selected.Data.Features){["Новый параметр"]="Появился"}};
        var later=new ProfileComparison(GuideFile.From(original),GuideFile.From(selected),original.Data,extra);
        Lab.Require(later.Total==17&&later.Differences==stored.Differences+1&&later.Groups[^1].Items[0].Name=="Новый параметр",
                    "unknown future field stays visible once");
        foreach(var table in new[]{true,false})
        {
            var clean=GuideFile.From(original);
            var trio=new ProfileTrio(clean,[clean,clean],0,1);
            foreach(var pairTest in new[]{("IMEI 2","SyntheticOnly"),("s.e.s.s.i.o.n_Id","SyntheticOnly"),
                    ("SSID","SyntheticOnly"),("номер телефона","SyntheticOnly"),("ICCID[1]","SyntheticOnly"),
                    ("UDID","SyntheticOnly"),("Пример","IMEI: SyntheticOnly"),("Пример","Bearer SyntheticOnly"),
                    ("Пример",@"C:\Users\SyntheticOnly\work"),("Пример","SyntheticOnly@test.invalid"),
                    ("Пример","LPA:1$example.invalid$SyntheticOnly"),("Пример","+7 900 000 11 22"),
                    ("Новый параметр","89 0000 1234 5678 9012"),("Пример","access_token=SyntheticOnly")})
            {
                string key=pairTest.Item1,value=pairTest.Item2;
                string dual=ComparisonText.Format("Источник","Слева","Справа","Кратко","Конец",
                    [new("Другие параметры",[new(key,value,"Нет данных")])],table);
                string triple=trio.Export("Источник",0,1,[new("Раздел",key,value,"Нет данных",value)],table);
                foreach(string text in new[]{dual,triple})
                    Lab.Require(!text.Contains(value)&&!text.Contains("SyntheticOnly")&&text.Contains("Источник")&&
                                text.Contains("Скрыто"),"comparison output privacy "+key);
            }
        }
        var samples=Handbook.Examples.Snapshots.SelectMany(s=>s.Files)
            .SelectMany(f=>f.Values.Append(f.LongTitle)).Distinct().ToArray();
        Lab.Require(samples.Length>50&&samples.All(v=>ComparisonText.Cell(v)==(v.StartsWith('+')?"'"+v:v)),"unchanged public values "+samples.Length);
        foreach(var token in new[]{"\"=1+2\"","\"line","\u2069＝1","\"a\"\t=1"})
            Lab.Require(ComparisonText.Cell(token).StartsWith("'"),"literal table contents");
        var options=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(options.Length>=2&&options[0].IsChecked==true,"same toggles as in guide");
        options[1].IsChecked=true;
        await wait(120);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text==Handbook.Tip("EVS")),"plain language explanation");
        await shot("catalog-diff",1);
        var search=BookVisual<TextBox>(sheet).Single(t=>t.Name=="SearchBox");
        bool Visible(string field)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text==field);
        search.Text="раздача";await wait(70);
        Lab.Require(Visible("Режим модема")&&!Visible("EVS"),"search by a service synonym");
        search.Text="hotspot";await wait(55);
        string clipboard="";
        publishToClipboard=text=>clipboard=text;
        ActionButton CopyButton(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        var swap=CopyButton("Поменять местами");
        click(swap);await wait(90);
        Lab.Require(pair[0].SelectedItem is BookRevision { Local.Name:"MobiCom_mn" }&&
                pair[1].SelectedItem is BookRevision { Local.Name:"Tele2_ru" }&&search.Text=="hotspot"&&
                options[1].IsChecked==true,"swap retains search and hints");
        click(swap);
        Press(sheet,Key.F,true);await wait(60);
        Lab.Require(search.IsKeyboardFocused&&search.SelectedText=="hotspot","find in comparison");
        Press(search,Key.Escape);await wait(55);
        Lab.Require(sheet.Active&&search.Text.Length==0,"escape clears before closing");
        search.Text="hotspot";await wait(60);
        click(CopyButton("Скопировать"));await wait(55);
        var note=BookVisual<TextBlock>(sheet).Single(t=>t.Text=="Скопировано для сообщения");
        Lab.Require(Ui.Parent<ScrollViewer>(note)==null,"copy feedback remains pinned");
        Lab.Require(Visible("Скопировано для сообщения")&&clipboard.Contains("Режим модема")&&clipboard.Contains(" → ")&&
            !clipboard.Contains("hotspot")&&!clipboard.Contains("EVS")&&!clipboard.Contains("SIM 1")&&
            !clipboard.Contains('\t'),"only visible fields in message, no user search");
        click(CopyButton("В таблицу"));await wait(55);
        var cells=clipboard.Split(Environment.NewLine);
        Lab.Require(cells.Length==2&&cells.All(line=>line.Split('\t').Length==5)&&cells[1].Contains("Режим модема"),
            "filtered table consistent columns");
        foreach(var bad in new[]{" =111+1","\t+100","\u200e@bad","-1","\n＝test"})
            Lab.Require(ComparisonText.Cell(bad).StartsWith("'")&&!ComparisonText.Cell(bad).Any(char.IsControl),
                        "literal spreadsheet cell");
        publishToClipboard=_=>throw new InvalidOperationException("test");
        click(CopyButton("Скопировать"));await wait(50);
        Lab.Require(Visible("Буфер обмена занят. Повторите копирование."),"clipboard refused, no success label");
        search.Text="VoWiFi";await wait(60);
        Lab.Require(!Visible("Режим модема")&&!Visible("Приоритет звонков")&&
                    Visible("В найденных строках нет видимых различий. Часть значений может быть неизвестна."),"matching unchanged fields explained");
        Lab.Require(!CopyButton("Скопировать").IsEnabled&&!CopyButton("В таблицу").IsEnabled,"empty fields cannot export");
        var reveal=BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Показать все значения");
        click(reveal);await wait(80);
        Lab.Require(options[0].IsChecked==false&&Visible("Приоритет звонков")&&!Visible("EVS"),"targeted reveal");
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("По запросу   0 из 4")),"filtered count separate");
        var unknown=ComparisonText.Format("a","b","c","s","n",[new("g",[new("f","Нет данных","Нет данных")])],false);
        Lab.Require(unknown.Contains("в обоих файлах")&&!unknown.Contains("одинаково"),"unknown never promises same behavior");
        foreach(var width in new[]{480,620,930,1240})
        {
            resize(width,width<650?630:780);theme(width is 480 or 930?"dark":"light",false,false);
            await wait(140);
            Lab.Require((Grid.GetRow(pair[1])==1)==(width<650)&&Visible("Приоритет звонков")&&
                pair[1].SelectedItem is BookRevision { Local.Name:"MobiCom_mn" }&&search.Text=="VoWiFi",
                "responsive pair retains selection and filter "+width);
            var label=BookVisual<TextBlock>(sheet).First(t=>t.Text=="Приоритет звонков");
            var link=Ui.Parent<ActionButton>(label);
            Lab.Require(link is {Name:"GlossaryField",Parent:Grid}&&Grid.GetColumnSpan(link)==(width<650?2:1),
                "layout changes at threshold "+width);
            if(width==480)
            {
                var previous=pair.Select(p=>p.SelectedItem).ToArray();
                click(link!);await wait(110);
                Lab.Require(Visible("IP Multimedia Subsystem")&&search.Text=="VoWiFi"&&
                    pair.Select(p=>p.SelectedItem).SequenceEqual(previous),"inline glossary keeps both profiles and the query");
                click(link!);await wait(75);
                Lab.Require(!Visible("IP Multimedia Subsystem"),"inline glossary closes without leaving the comparison");
            }
            await shot("fields-"+width,1);
        }
        search.Text="абвxyz000";await wait(60);
        Lab.Require(Visible("Параметры не найдены. Проверьте запрос."),"zero results");
        search.Text="смс";await wait(90);
        Lab.Require(Visible("SMS через IMS в LTE")&&!Visible("Режим модема"),"localized SMS");
        search.Clear();await wait(80);
        Lab.Require(Visible("EVS")&&Visible("Режим модема"),"clearing search preserves all rows");
        pair[1].SelectedIndex=pair[0].SelectedIndex;
        await wait(110);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Выберите разные профили."),"same profile prompt");
        sheet.Dismiss();await wait(100);
        Navigate(Section.Downloads);
        var row=downloads.Model.Rows.First(r=>r.Name=="MegaFon_ru");
        Compare(downloads,row);
        await wait(115);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text.StartsWith("Загрузки · ")),"catalog source visible");
        await shot("catalog-download",1);
        sheet.Dismiss();
        Lab.Require(fake.reads==reads&&before.SequenceEqual(plan),"comparison never reads USB or changes plan");
    }
}
#endif
