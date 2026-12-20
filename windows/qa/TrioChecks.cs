#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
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
                    if(rows.Length!=31||rows.Select(row=>row.Label).Distinct().Count()!=31
                        ||!rows.All(row=>row.A==trio.Options[l].Field(row.Label)&&row.B==trio.Options[r].Field(row.Label)&&
                            row.Baseline==trio.Native.Field(row.Label)&&row.Different==(row.A!=row.B||row.B!=row.Baseline)))
                        throw new Exception("cells "+set.Title+op.Name);
                    if(rows.Count(x=>x.Includes(new ProfileSearch("VoWiFi")))!=6)throw new Exception("six fields expected");
                    if(!rows.Any(x=>x.Includes(new ProfileSearch("раздача"))&&x.Label=="Режим модема"))throw new Exception("alias");
                    ++pairs;
                }
            }
        Lab.Log($"Scope {all} entries, {opened} valid series, {pairs} ordered pairs in {ops.Count} networks");
        Require(all==224&&opened>45&&pairs>370,"all models and operator cards checked, iPad has no voice suggestions");
        var sample=sources.Single(x=>x.Set.Target.Product=="iPhone14,5"&&x.Set.Target.Build=="24C5049f");
        var mts=Handbook.Manual.ById("mts")!;
        var chosen=ProfileTrio.Create(sample.Set,mts,sample.Set.Find("Vodafone_tr"))!;
        Require(chosen.Options[chosen.First].Name=="Vodafone_tr"&&chosen.Options[chosen.Second].Name=="Vodafone_ro"&&
            chosen.Native.Name=="MTS_ru","MTS keeps two providers of the same OS, not the bundled file");
        Require(chosen.Rows(-1,1).Length==0&&chosen.Rows(0,0).Length==0&&chosen.Rows(0,500).Length==0,"invalid or duplicate indices");
        var tied=sample.Set with{Files=[..sample.Set.Files,chosen.Native]};
        Require(ProfileTrio.Create(tied,mts,null)==null,"no ambiguous baseline");
        var absent=sample.Set with{Files=sample.Set.Files.Where(x=>x.Name!="Vodafone_ro"&&!(x.Name=="Telia_dk"&&x.Version=="68.0")).ToArray()};
        Require(ProfileTrio.Create(absent,mts,null)==null,"different version is not a substitute");
        var previewTest=chosen with { Options=chosen.Options.Select((f,j)=>f with {Preview=j==chosen.Second}).ToArray() };
        Require(previewTest.UsesPreview(chosen.First,chosen.Second)&&!chosen.UsesPreview(chosen.First,chosen.Second)&&
            previewTest.Export("Обзор",chosen.First,chosen.Second,chosen.Rows(chosen.First,chosen.Second),false).Contains("из примера"),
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
            Visible("Показано 31 из 31"),"native and two options show the same exact build");
        click(ByName("Фильтр · VoWiFi"));await wait(110);
        Require(query.Text=="VoWiFi"&&Visible("Показано 6 из 31")&&Visible("Приоритет в роуминге"),"Wi-Fi preset keeps all six rows");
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
        Require(Visible("Показано "+a+" из 31"),"visible count follows combined filters");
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
        Require(Visible("Tele2_ru 74.0")&&Visible("MTN_cy 74.0")&&Visible("MobiCom_mn 74.0")&&Visible("Показано 6 из 31"),
            "t2 includes MTN and MobiCom with the native carrier");
        Require(Visible("По ним нельзя определить")&&Visible("Нет явных значений"),"unknown Wi-Fi flags explain uncertainty");
        await shot("t2-wifi",1);
        click(ByName("Скопировать"));
        Require(copied.Contains("Tele2_ru")&&copied.Contains("MobiCom_mn")&&copied.Contains("MTN_cy")&&
            copied.Contains("Приоритет звонков")&&!copied.Contains("APN")&&!copied.Contains("частоты"),"message contains filtered settings only");
        Require(copied.Contains(ProfileTrio.UnknownNote),"uncertainty survives copying");
        var differences=BookVisual<CheckBox>(sheet).Single();
        differences.IsChecked=true;await wait(100);
        Require(Visible("Снимите фильтр отличий")&&!ByName("Скопировать").IsEnabled,"zero visible unknown rows do not imply identical service");
        differences.IsChecked=false;await wait(120);
        publishToClipboard=_=>throw new System.Runtime.InteropServices.COMException();
        click(ByName("Скопировать"));await wait(60);Require(Visible("Буфер обмена занят"),"busy clipboard can retry");
        click(ByName("Фильтр · EVS"));await wait(155);
        Require(Visible("Показано 1 из 31")&&!Visible("Буфер обмена занят"),"new selection clears stale share feedback");
        sheet.Dismiss();
        Require(Connected&&plan.SequenceEqual(old)&&reads==fake.readAttempts,"no changes to SIM, plan or USB");
    }
}
#endif