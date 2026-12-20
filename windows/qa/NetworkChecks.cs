#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task NetworkChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.Library);await wait(100);
        int reads=fake.reads;
        var before=plan.ToArray();
        var products=BuiltInReleases.All.Keys.ToArray();
        int phones=products.Count(x=>x.StartsWith("iPhone"));
        int lte=products.Count(x=>NetworkGuide.For(x)==RadioClass.LteOnly);
        int nr=products.Count(x=>x.StartsWith("iPad")&&NetworkGuide.For(x)==RadioClass.FiveG);
        Lab.Log($"Radio coverage: {phones} iPhone, {lte} LTE, {nr} 5G tablets");
        Lab.Require(phones==31&&products.Where(x=>x.StartsWith("iPhone")).All(x=>NetworkGuide.For(x)==RadioClass.FiveG),
            "radio: all listed iPhones include SE3");
        Lab.Require(lte==12&&nr==22&&phones+lte+nr==products.Length,"radio: 34 Cellular models split by modem");
        var unknown=NetworkGuide.Read(new("iPad99,2","Z9AP","40.0","37A1"),null,"");
        Lab.Require(unknown.Radio==RadioClass.Unlisted&&unknown.Menu.Contains("не прочитаны")&&!unknown.Operator.Contains("МТС"),
            "radio: unknown future model, no carrier or bundle guessed");
        var sources=bookSource.Items.OfType<BookSource>().Where(x=>x.Pane==null).ToArray();
        var guide=Handbook.Manual;
        foreach(var src in sources)
        foreach(var op in guide.Entries)
        {
            var n=NetworkGuide.Read(src.Set.Target,src.Set.Find(op.Native),op.Id);
            Lab.Require(n.Sources.All(k=>guide.Sources.GetValueOrDefault(k)?.Allowed==true)&&
                (op.Id=="mts")==n.Operator.Contains("МТС")&&
                src.Set.Target.Tablet!=n.Action.Contains("Голос и данные")&&
                (op.Id=="mts")==n.Sources.Contains("mtsNr"),
                "radio: "+src.Set.Title+" / "+op.Id);
        }
        Lab.Require(sources.Length==16&&guide.Entries.Length==14,"radio: 224 operator and reference combinations");
        GuideSet Data(string product)=>sources.First(x=>x.Set.Target.Product==product).Set;
        string Equip(string product)=>NetworkGuide.Read(Data(product).Target,null,"").Equipment;
        Lab.Require(Equip("iPhone13,2").Contains("A2403")&&Equip("iPhone14,5").Contains("A2635")&&
            Equip("iPhone14,6").Contains("третьего поколения")&&!Equip("iPhone14,7").Contains("A2635"),
            "radio: marketing models and regional A numbers");
        var phone=Data("iPhone14,5");
        var no=NetworkGuide.Read(phone.Target,phone.Find("MTS_ru"),"mts");
        var yes=NetworkGuide.Read(phone.Target,phone.Find("Vodafone_ro"),"mts");
        var temp=phone.Find("MTS_ru")!;
        var off=temp with{Values=[..temp.Values]};
        off.Values[Array.IndexOf(Handbook.Examples.Fields,"Выбор 5G в меню")]="Выключено";
        Lab.Require(no.Menu.Contains("не найдено")&&yes.Menu.Contains("включён показ")&&yes.Menu.Contains("5G Авто")&&
            NetworkGuide.Read(phone.Target,off,"mts").Menu.Contains("отключён"),
            "radio: missing, true and explicit false are distinct");
        Lab.Require(no.Operator.Contains("n1 (2100")&&no.Operator.Contains("n79 (4900")&&no.Operator.Contains("n78 (около 3500")&&
            no.Action.Contains("только флаг"),"radio: MTS Russia service conditions");
        var air=Data("iPad13,2");
        var pad=NetworkGuide.Read(air.Target,air.Find("MTS_ru"),"mts");
        Lab.Require(pad.Radio==RadioClass.LteOnly&&pad.Action.Contains("по LTE")&&!pad.Action.Contains("звонки"),
            "radio: Air 4 remains LTE even if carrier flags differ");
        async Task Open(string product,string op,string choice)
        {
            bookSource.SelectedItem=sources.Single(x=>x.Set.Target.Product==product&&
                x.Set.Target.Build==(product=="iPad13,2"?"24D5036h":"24C69"));
            BookForOperator(op,choice);await wait(110);
            var btn=BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="От чего зависит 5G");
            click(btn);await wait(120);
        }
        bool Has(string text)=>BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains(text));
        resize(1240,840);
        await Open("iPhone14,5","mts","Vodafone_ro");
        Lab.Require(Has("Vodafone_ro 74.0")&&Has("n79")&&Has("включён показ")&&Has("A2635"),"radio: MTS selected variant carried to sheet");
        await shot("network-mts",1);sheet.Dismiss();await wait(90);
        theme("dark",false,false);resize(506,705);
        await Open("iPad13,2","mts","Vodafone_ro");
        Lab.Require(Has("до LTE")&&Has("MTS_ru")&&!Has("Vodafone_ro"),"radio: switching to tablet discards phone pick");
        await shot("network-lte",1.25);sheet.Dismiss();await wait(110);
        resize(1150,770);
        await Open("iPhone13,2","mtsby","Telia_dk");
        Lab.Require(Has("Беларусь")&&!Has("МТС сообщает"),"radio: MTS Belarus avoids Russian network facts");
        sheet.Dismiss();await wait(70);
        BookFile(BookSet.Find("MTS_ru")!.Id);
        await wait(100);
        click(BookVisual<ActionButton>(bookCanvas).Single(b=>AutomationProperties.GetName(b)=="От чего зависит 5G"));
        await wait(140);
        Lab.Require(Has("MTS_ru 74.0")&&Has("A2403")&&Has("не найдено явного"),"radio: package entry uses selected model");
        await shot("network-profile",1);
        click(BookVisual<ActionButton>(sheet).Single(b=>AutomationProperties.GetName(b)=="Источники"));
        await wait(120);
        Lab.Require(Has("8 декабря 2026")&&Has("частоты iPhone 12"),"radio: source links accessible without opening a browser");
        sheet.Dismiss();
        Lab.Require(reads==fake.reads&&plan.SequenceEqual(before),"radio: guide read only");
    }
}
#endif
