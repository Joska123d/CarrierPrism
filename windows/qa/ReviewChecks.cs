#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task ReviewChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.Library);await wait(100);
        var before=plan.ToArray();
        int reads=fake.reads;
        var source=bookSource.Items.OfType<BookSource>().Single(x=>x.Pane==null&&
            x.Set.Target.Product=="iPhone14,5"&&x.Set.Target.Build=="24C5049f");
        bookSource.SelectedItem=source;
        await wait(120);
        Lab.Require(BookSet.Title=="iPhone 13 · iOS 27.3 beta 2 (24C5049f)","review: exact beta title");
        var mts=BookSet.Find("MTS_ru@74.0")!;
        var ro=BookSet.Find("Vodafone_ro@74.0")!;
        var tr=BookSet.Find("Vodafone_tr@74.0")!;
        static ChangeNote[] Check(GuideFile a,GuideFile b,bool tablet=false)=>
            PlanReview.Check(new ProfileComparison(a,b).Groups,tablet);
        static bool Has(ChangeNote[] info,string key)=>info.Any(x=>x.Key==key);
        var from=Check(mts,ro);
        Lab.Log("MTS to RO "+string.Join(" ",from.Select(r=>r.Key)));
        Lab.Require(from[0] is {Key:"roaming-off", Attention:true}&&Has(from,"ims")&&Has(from,"menu-5g")&&Has(from,"apn"),
            "review: roaming takes precedence over a menu flag");
        var back=Check(ro,mts);
        Lab.Require(Has(back,"wifi")&&Has(back,"roaming-on")&&!Has(back,"menu-off")&&!Has(back,"roaming-off"),
            "review: missing flag is unknown on return");
        Lab.Require(Has(Check(mts,tr),"cellular")&&!Has(Check(mts,tr),"roaming-off")&&Has(Check(mts,tr),"imessage"),
            "review: Turkish policy and activation billing");
        var data=Check(mts,ro,true);
        Lab.Require(data.Length==2&&Has(data,"menu-5g")&&Has(data,"apn"),"review: tablet keeps data and omits calls");
        Lab.Require(Check(mts,mts).Length==0,"review: identical files have no suggestions");
        static ChangeNote[] One(string name,string a,string b)=>PlanReview.Check([new("one",[new(name,a,b)])],false);
        Lab.Require(One("Новый параметр","Wi-Fi","Выключено").Length==0&&
            One("VoWiFi в роуминге","Включено","Нет данных").Length==0&&
            One("APN интернета","Нет данных","internet").Length==0,
            "review: missing APN, roaming and unrelated inputs");
        Lab.Require(One("Выбор 5G в меню","Включено","Выключено").Single() is { Key:"menu-off",Attention:true }&&
            One("5G Авто по умолчанию","Нет данных","Включено").Single().Key=="auto-5g",
            "review: Auto differs from showing a switch");
        Lab.Require(One("SMS через IMS в Wi-Fi","Включено","Выключено").Single() is {Key:"sms",Attention:true}&&
            One("VoLTE по умолчанию","Включено","Выключено").Single().Key=="volte",
            "review: explicit IMS and VoLTE losses flagged");
        Lab.Require(One("Режим модема","internet","net").Single().Text.Contains("режима модема")&&
            !One("APN интернета","old","new").Single().Text.Contains("модема"),
            "review: Internet and tethering differentiated");
        resize(1240,835);
        BookCompare(mts,ro);await wait(160);
        var review=BookVisual<ReviewPanel>(sheet).Single();
        bool Shows(string part)=>BookVisual<TextBlock>(review).Any(x=>x.IsVisible&&x.Text.Contains(part));
        var toggle=BookVisual<ActionButton>(review).Single();
        Lab.Require(review.IsVisible&&Shows("в роуминге")&&!Shows("показ 5G")&&
            AutomationProperties.GetName(toggle).StartsWith("Все подсказки"),"review: compact panel and accessible control");
        await shot("roaming",1);
        click(toggle);await wait(70);
        Lab.Require(Shows("показ 5G")&&AutomationProperties.GetName(toggle)=="Свернуть подсказки","review: full list");
        await shot("review",1);
        var pair=BookVisual<ComboBox>(sheet).ToArray();
        theme("dark",true,false);resize(510,740);await wait(230);
        Lab.Require(review.IsVisible&&Shows("показ 5G")&&Shows("Что учесть · Vodafone_ro 74.0")&&review.ActualWidth<510&&toggle.ActualWidth<review.ActualWidth,
            "review: small screen keeps the expanded list");
        await shot("review-narrow",1.25);
        click(toggle);await wait(70);
        Lab.Require(!Shows("показ 5G")&&Shows("Что учесть · Vodafone_ro 74.0")&&
            toggle.TranslatePoint(new Point(),sheet).Y<sheet.ActualHeight-70,
            "review: titled by package and collapse stays reachable");
        var swap=BookVisual<ActionButton>(sheet).Single(x=>AutomationProperties.GetName(x)=="Поменять местами");
        click(swap);await wait(120);
        Lab.Require(!Shows("Vodafone_ro")&&Shows("MTS_ru 74.0")&&!Shows("показ 5G")&&Shows("разрешены звонки"),
            "review: reversed side updates without stale tip");
        var search=BookVisual<TextBox>(sheet).Single(x=>x.Name=="SearchBox");
        search.Text="EVS";await wait(70);
        Lab.Require(review.Visibility==Visibility.Collapsed,"review: query hides side advice");
        search.Clear();await wait(70);
        Lab.Require(Shows("разрешены звонки"),"review: clearing restores correct pair");
        pair[1].SelectedIndex=pair[0].SelectedIndex;await wait(65);
        Lab.Require(review.Visibility==Visibility.Collapsed,"review: same side collapses panel");
        sheet.Dismiss();await wait(80);
        Lab.Require(fake.reads==reads&&before.SequenceEqual(plan),"review: no USB or plan change");
    }
}
#endif
