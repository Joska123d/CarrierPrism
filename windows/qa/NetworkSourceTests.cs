using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task TestMarket(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        int initial=demo.reads,updates=demo.newsCalls;var picks=plan.ToArray();
        var index=Handbook.Networks??throw new Exception("Unavailable iPhone directory");
        Lab.Require(index.Rows.Length==571&&index.Pairs.Count==505&&
            index.Rows.Select(r=>r.Network.Code).Distinct().Count()==196&&index.Rows.All(r=>r.Network.Valid&&
                new GuideLink(r.Caption,r.Network.Url).Allowed&&r.Source.Contains("2026")),"6 Apple directories cross-checked");
        Lab.Require(index.Select("Россия VoWiFi").Select(q=>q.Network.Name).Order().SequenceEqual(new[]{"Beeline","MTS"})&&
            index.Select("Беларусь VoLTE") is [{Network.Name:"MTS"}]&&
            index.Select("MobiCom_mn") is [{Network.Code:"MN",Network.Name:"MobiCom"}]&&
            index.Select("Vodafone_hu") is [{Network.Code:"HU",Network.Name:"One"}]&&
            index.Select("FaroeseTelecom_fo") is [{Network.Code:"FO",Network.Name:"Faroe Telecom"}]&&
            index.Select("MTN_cy") is [{Network.Code:"CY",Network.Name:"Epic"}],"countries and file brands resolved without cross-SIM guesses");
        Lab.Require(new CarrierListing("RU","MTS","v","other").Valid==false&&
            new CarrierListing("BY","A1","wz","108048").Valid==false&&
            new CarrierListing("MN","MobiCom","vv","109510").Valid==false,"article allowlist and service indicators");
        var tablets=Handbook.NetworksFor(true)??throw new Exception("Unavailable iPad directory");
        Lab.Require(tablets.Rows.Length==202&&tablets.Pairs.Count==194&&tablets.IsTablet&&!index.IsTablet&&
            tablets.Rows.Select(r=>r.Network.Code).Distinct().Count()==74&&
            tablets.Rows.All(r=>r.Network.Valid&&r.Network.Tablet&&new GuideLink(r.Caption,r.Network.Url).Allowed)&&
            tablets.Rows.Sum(r=>r.Network.Offers.Length)==1103,"5 Apple iPad lists, links and features");
        Lab.Require(new CarrierListing("RU","MTS","v","101586").Valid==false&&
            new CarrierListing("RU","MTS","i","108048").Valid==false&&!index.Select("МегаФон").Any()&&
            tablets.Select("МегаФон") is [{Network.Code:"RU",Network.Name:"MegaFon"}]&&
            tablets.Select("Россия Режим модема").Length==3&&tablets.Select("Россия VoLTE").Length==0&&
            !tablets.Select("MobiCom_mn").Single().Network.Offers.Contains('p'),"device-specific facts and aliases");
        int mappedTablets=0;
        foreach(var set in Handbook.Examples.Snapshots)
        foreach(var file in set.Files)
        {
            var record=tablets.Find(file,set.Target.Tablet);
            if(record==null)continue;
            if(file.Bundled||!set.Target.Tablet||record.Network.Code!=file.Region.Code||
               !record.Names.Contains(file.Name))throw new Exception("iPad association in wrong dataset");
            mappedTablets++;
        }
        Lab.Require(mappedTablets==385,"only exact iPad file-and-region associations");
        int matched=0,all=0;
        foreach(var set in Handbook.Examples.Snapshots)
        foreach(var file in set.Files)
        {
            all++;
            var record=index.Find(file,set.Target.Tablet);
            if(file.Bundled||set.Target.Tablet||file.Name is "MegaFon_ru" or "Tele2_ru" or "Telia_dk")
            {
                if(record!=null)throw new Exception("False match for "+file.Name);
                continue;
            }
            if(record==null)continue;
            if(record.Network.Code!=file.Region.Code||!record.Names.Contains(file.Name))throw new Exception("Wrong region");
            matched++;
        }
        Lab.Log($"Network references {matched} / {all}");
        Lab.Require(all==12183&&matched==8408,"precise local associations");
        Navigate(Section.Library);await wait(150);
        ActionButton Button(string name)=>BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)==name);
        TextBox Input()=>BookVisual<TextBox>(sheet).Single(b=>b.Name=="SearchBox");
        bool Shows(string label)=>BookVisual<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text.Contains(label,StringComparison.Ordinal));
        foreach(var (w,h,dark) in new[]{(1260,868,false),(464,696,true)})
        {
            resize(w,h);theme(dark?"dark":"light",false,false);
            BookHelp();await wait(94);
            click(Button("Сети и услуги"));await wait(103);
            Lab.Require(sheet.Active&&sheet.Title=="Сети и услуги"&&Shows("1–12 из 571"),"open full Apple list");
            click(Button("Следующие сети"));await wait(82);
            Lab.Require(Shows("13–24 из 571"),"paging preserved");
            click(Button("Предыдущие сети"));
            Input().Text="Беларусь";await wait(97);
            Lab.Require(Shows("MTS · Беларусь")&&Shows("A1 · Беларусь")&&Shows("Life · Беларусь")&&!Shows("MobiCom · Монголия"),"filter by country");
            await shot(dark?"apple-by-narrow":"apple-by",1);
            Input().Text="MobiCom_mn";await wait(70);
            Lab.Require(Shows("MobiCom · Монголия")&&Shows("Режим модема")&&!Shows("VoLTE"),"precise listing");
            Input().Text="no_such_market_xyz";await wait(80);
            Lab.Require(Shows("Совпадений нет."),"empty query result");
            click(Button("Все сети"));await wait(50);
            Lab.Require(Input().Text==""&&Shows("1–12 из 571"),"clear and restore all rows");
            sheet.Dismiss();await wait(130);
            NetworkBrowser("MTN_cy");await wait(97);
            Lab.Require(Shows("Epic · Кипр")&&Shows("Вызовы по Wi-Fi"),"Cyprus does not replace user's operator");
            await shot(dark?"apple-cy-narrow":"apple-cy",1);
            click(Button("iPad"));await wait(88);
            Lab.Require(Shows("Совпадений нет.")&&Input().Text=="MTN_cy","not present in the iPad reference, no data leakage");
            Input().Text="МегаФон";await wait(85);
            Lab.Require(Shows("MegaFon · Россия")&&Shows("iMessage")&&Shows("Режим модема")&&!Shows("VoLTE"),"iPad data services");
            await shot(dark?"apple-ipad-narrow":"apple-ipad",1);
            click(Button("iPhone"));await wait(80);
            Lab.Require(Shows("Совпадений нет.")&&Input().Text=="МегаФон","iPad entry not used on iPhone");
            sheet.Dismiss();await wait(102);
        }
        var markets=Handbook.Markets??throw new InvalidOperationException("No country catalogue");
        var names=markets.Items;
        Lab.Require(markets.Valid()&&names.Length==225&&markets.Providers.Count==238&&
            names.Count(b=>b.Key=="Unknown")==1&&markets.Select("",true,false).Length==18&&
            markets.Select("",true,true).Length==0&&markets.Select("250",false,false) is [{Key:"Russia"}]&&
            markets.Select("CY",false,false).Any(z=>z.Key=="Cyprus")&&
            markets.Select("авиарежим",false,false).Select(z=>z.Key).Order()
                .SequenceEqual(new[]{"Bangladesh","SaudiArabia","UnitedArabEmirates"}),
            "verified selection by network, territory, field and platform");
        Lab.Require(!(markets with{Items=names.Reverse().ToArray()}).Valid()&&
            !(markets with{Items=[names[0] with{Label="\t"},..names.Skip(1)]}).Valid()&&
            !(markets with{HighDataOff=["France"]}).Valid()&&
            !(markets with{Providers=new()}).Valid(),"invalid attribution rejected");
        FileTrace Tokens(string tags)=>FileTrace.Parse("1|"+new string('-',31)+"|"+tags+"|||")!;
        Lab.Require(markets.NetworkCountry(Tokens("market250"))=="Россия"&&
            markets.NetworkCountry(Tokens("market250257"))==""&&
            markets.NetworkCountry(Tokens("market250,market257"))==""&&
            markets.Home(Tokens("home0,home1"))==null&&markets.Home(Tokens("home000"))==null&&
            markets.Home(Tokens("home226"))==null,"multiple or invalid references never select a region");
        var phone=Handbook.Examples.Snapshots.Single(x=>x.Target.Product=="iPhone18,1"&&x.Target.Build=="24B156");
        RegionBundle? Lookup(string key)=>markets.Home(FileTrace.Read(phone.Find(key)!).Trace);
        var homeCy=Lookup("MTN_cy");
        Lab.Require(Lookup("Tele2_ru")?.Key=="Russia"&&Lookup("MegaFon_ru")?.Key=="Russia"&&
            Lookup("MobiCom_mn")?.Key=="Mongolia"&&homeCy?.Key=="Cyprus"&&
            markets.Policy(Lookup("Tele2_ru")!,false).Count()==6&&
            !markets.Policy(homeCy!,false).Any()&&!markets.Policy(Lookup("MegaFon_ru")!,true).Any(),
            "a file reference never borrows the active country or phone settings for iPad");
        foreach(var (w,h,dark) in new[]{(1260,868,false),(464,696,true)})
        {
            resize(w,h);theme(dark?"dark":"light",false,false);
            var activePhone=Handbook.ContextFor(phone.Target,Handbook.SystemFor(phone.Target))!;
            RegionBrowser(phone.Target,activePhone,markets,homeCy);await wait(105);
            Lab.Require(sheet.Active&&sheet.Title==LocationsTitle&&Shows("Cyprus.bundle")&&Shows("Из профиля")&&
                Shows("Найдено файлов · 1")&&!Shows("Выбор 5G в меню"),"home file and no borrowed flags");
            click(Button("Регион · Россия"));await wait(110);
            Lab.Require(Shows("Russia.bundle")&&Shows("Выбор 5G в меню")&&Shows("VoWiFi без проверки услуги")&&
                Shows("Выключено")&&!Shows("HomeBundleIdentifier"),"country card is not a setting on the SIM");
            await shot(dark?"markets-ru-compact":"markets-ru",1);
            click(Button("Регион · С правилами"));await wait(100);
            Lab.Require(Shows("1–8 из 18"),"policy subset after text filter");
            click(Button("Следующие регионы"));await wait(98);
            Lab.Require(Shows("9–16 из 18"),"region pagination");
            click(Button("Регион · С правилами"));await wait(90);
            Lab.Require(Shows("1–8 из 225"),"second press shows all files");
            Input().Text="авиарежим";await wait(94);
            Lab.Require(Shows("Найдено файлов · 3")&&Shows("Bangladesh.bundle")&&Shows("SaudiArabia.bundle")&&
                Shows("UnitedArabEmirates.bundle")&&!Shows("Russia.bundle"),"search by a rule");
            await shot(dark?"markets-flight-compact":"markets-flight",1);
            sheet.Dismiss();await wait(99);
        }
        Lab.Require(initial==demo.reads&&updates==demo.newsCalls&&plan.SequenceEqual(picks),"no device, offer or plan changes");
    }
}
