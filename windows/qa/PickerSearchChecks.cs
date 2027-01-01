#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task PickerSearchChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        if(!ReferenceEquals(bridge,fake))throw new InvalidOperationException("Demo adapter only");
        SetReleaseOptions(false,false);
        Activate();resize(830,690);Navigate(Section.Downloads);await wait(320);
        var source=models.Where(m=>!m.Tablet).ToList();
        // Synthetic prefix pair to exercise numeric boundaries, not a support list.
        source.Add(new("iPad13,1","J307AP","iPad test 4"));
        source.Add(new("iPad13,10","J523AP","iPad Pro 12,9″ · до 512 ГБ"));
        source.Add(new("iPad13,11","J523XAP","iPad Pro 12,9″ · 1–2 ТБ"));
        void Check(int id,bool value,string label)=>Lab.Require(value,"picker "+id+" · "+label);
        bool Models(string q,params string[] products)=>PickerSearch.Models(source,q).Select(m=>m.Product)
            .Order().SequenceEqual(products.Order());
        Check(26,Models("iPhone 17 Pro Max","iPhone18,2"),"marketing name");
        Check(27,Models(" iPhone  17  pRO\u00a0MaX  ","iPhone18,2"),"nonbreaking and doubled spaces");
        Check(28,Models("17ProMax","iPhone18,2")&&Models("17-pro-max","iPhone18,2"),"joined and hyphenated");
        Check(29,Models("17 PM","iPhone18,2"),"PM abbreviation");
        Check(30,Models("айфон 17 про макс","iPhone18,2"),"Russian name");
        Check(31,Models("iPhone18, 1","iPhone18,1"),"ProductType is not a family name");
        Check(32,Models("iPad13,1","iPad13,1")&&Models("iPad13,10","iPad13,10"),"never use ProductType prefix");
        Check(33,Models("v64sAP","iPhone19,7")&&Models("v64ap","iPhone19,3"),"two board variants");
        Check(34,Models("18 Pro Max","iPhone19,3","iPhone19,7"),"two markets remain separate");
        Check(35,Models("18 Pro Max USA","iPhone19,3")&&Models("18 Pro Max international","iPhone19,7"),"English market names");
        Check(36,Models("SE 3","iPhone14,6"),"SE generation");
        Check(37,Models("iPad Pro 12.9","iPad13,10","iPad13,11"),"two capacities remain separate");
        Lab.Require(Models("Up to 512 GB","iPad13,10")&&Models("iPad Pro 12.9″ · up to 512 GB","iPad13,10")&&
            Models("iPad Pro 12,9″ до 512 ГБ","iPad13,10")&&Models("1–2 TB","iPad13,11")&&
            Models("iPad Pro 12,9″ · ≤512 ГБ","iPad13,10")&&Models("up to 515 GB"),
            "localized capacity, complete and compact names, wrong storage");
        PhoneModel[] olderTablets=[
            new("iPad8,7","J321AP","iPad Pro 12,9″ (2018) · до 512 ГБ"),
            new("iPad8,8","J321xAP","iPad Pro 12,9″ (2018) · 1 ТБ")];
        Lab.Require(PickerSearch.Models(olderTablets,"iPad Pro 12.9").Length==2&&
            PickerSearch.Models(olderTablets,"iPad Pro 12.9″ (2018) Up to 512 GB") is [{Product:"iPad8,7"}]&&
            PickerSearch.Models(olderTablets,"2018").Length==2&&
            PickerSearch.Models(olderTablets,"iPad8,1").Length==0,
            "a year must not become part of a diagonal, identifier, or capacity");
        Check(38,Models("A3473 A3717")&&Models("17\nPro")&&Models(new string(' ',81)+"17")&&
            !PickerSearch.Models([new("iPhone19,3","V64sAP","iPhone 18 Pro Max")],"18 Pro Max").Any(),
            "conflicting or malformed query, invalid board");
        IosChoice[] releases=[new("27.2.1","27.2.1","24B156"),new("27.2.10","27.2.10","24B157"),
            new("27.4 beta","27.4","24D5036h","beta"),new("27.4 beta 10","27.4","24D5955a","beta"),
            new("27.4 RC","27.4","24D88","rc"),new("27.5 · OTA","27.5","24E10")];
        bool Versions(string q,params int[] expected)=>PickerSearch.Versions(releases,"iOS",q)
            .SequenceEqual(expected.Select(i=>releases[i]));
        Check(39,Versions("27.2.1",0),"avoid 27.2.10");
        Check(40,Versions("24b156",0)&&Versions("24 D 5036h",2),"case and spaces in build number");
        Check(41,Versions("iOS 27.4 beta 1 (24D5036h)",2),"paste complete label");
        Check(42,Versions("27,4 бета1",2)&&Versions("beta 1",2),"beta 1 is not beta 10");
        Check(43,Versions("release candidate",4)&&Versions("27.4 rc",4),"release candidate");
        Check(44,Versions("iPadOS 27.2.1")&&PickerSearch.Versions(releases,"iPadOS","iPadOS 27.2.1").Single()==releases[0],"OS isolation");
        Check(45,Versions("27.4",2,3,4)&&Versions("  ",0,1,2,3,4,5),"keep order and all channels");
        Check(46,Versions("27.5 (24E10) · OTA",5)&&Versions("27.5 (24B156)")&&Versions("27.5\n"),"OTA and conflicting data");
        Lab.Require(Models("7 Pro")&&Models("8 PM")&&Models("2 mini")&&Models("12 ТБ")&&
            Models("iPad Pro 12,9","iPad13,10","iPad13,11")&&Models("1–2 ТБ","iPad13,11")&&
            PickerSearch.Models(source.Where(m=>m.Product!="iPad13,1"),"iPad13,1").Length==0,
            "numeric boundaries, localized diagonal, capacity range, missing exact ProductType");
        IosChoice[] closeVersions=[new("27.1","27.1","24B156"),new("27.1.1","27.1.1","24B176"),
            new("27.10","27.10","24T114"),new("27.4 RC 2","27.4","24D665","rc")];
        Lab.Require(PickerSearch.Versions(closeVersions,"iOS","27.1").SequenceEqual(closeVersions.Take(2))&&
            PickerSearch.Versions(closeVersions,"iOS","27.12 (4B156)").Length==0&&
            PickerSearch.Versions(closeVersions,"iOS","27.1 (24B156)").Single()==closeVersions[0]&&
            PickerSearch.Versions(closeVersions,"iOS","RC").Single()==closeVersions[3]&&
            Versions("iOS 24")&&Versions("24")&&Versions("бета",2,3)&&Versions("24D5036x")&&Versions("24D5036H",2)&&
            Versions("27.4 (24D5036h)",2)&&Versions("27.4 beta 1 (24D5036h")&&Versions("27.4 beta 1 (24D5036h) · OTA")&&
            !PickerSearch.ExactVersion(closeVersions[1],"iOS","27.1")&&!PickerSearch.ExactVersion(releases[2],"iOS","24D5036"),
            "version families, exact channels, letter suffixes, mismatched labels and incomplete matches");
        Lab.Require(Versions("iOS 2/7.2.1 (24B156)")&&Versions("27.2.1 (24B1+56)")&&
            Versions("24B1/56")&&Versions("24B1#56")&&Versions("24B–156")&&Versions("27.2.1 (24B156)?")&&
            Versions("27.5 (24E10) ·")&&Versions("27.5 (24E10) · · OTA")&&
            Versions("27.5 (24 E 10) · ota",5)&&Versions("27.5 (24E10) OTA",5)&&
            Versions("27,2,1 (24 B 156)",0),"pasted separators cannot join unrelated build digits");
        int checkedLabels=0;
        foreach(var pair in BuiltInReleases.All)
        {
            string os=pair.Key.StartsWith("iPad",StringComparison.Ordinal)?"iPadOS":"iOS";
            foreach(var record in pair.Value)
            {
                var hits=PickerSearch.Versions([record],os,record.Describe(os));
                if(hits.Length!=1||hits[0]!=record)throw new InvalidOperationException("label "+pair.Key+" "+record);
                checkedLabels++;
            }
        }
        Lab.Require(checkedLabels>0,"all embedded OS labels round-trip individually: "+checkedLabels);
        var old=iphone.SelectedItem;
        int reads=fake.readAttempts;
        TextBox Input()=>RenderedItems<TextBox>(sheet).Single();
        ActionButton Button(string name)=>RenderedItems<ActionButton>(sheet).Single(x=>AutomationProperties.GetName(x)==name);
        ListBox Rows()=>RenderedItems<ListBox>(sheet).Single(b=>b.Name=="PickerMatches");
        LookupModel(iphone);await wait(270);
        var top=AtStage(Input()).Top;
        Input().Text="18 Pro Max";await wait(120);
        Check(47,Rows().Items.Count==2&&!Button("Выбрать модель").IsEnabled&&iphone.SelectedItem==old&&
            Math.Abs(AtStage(Input()).Top-top)<=1,"no automatic region selection or input movement");
        await shot("two-markets",1);
        Input().Text="17 PM";await wait(90);
        Lab.Require(Button("Выбрать модель").IsEnabled,"one result is selectable");
        Input().Text="A3473 A3717";await wait(90);
        Check(48,!Button("Выбрать модель").IsEnabled&&iphone.SelectedItem==old,"invalid edit clears selection");
        Input().Text="iPhone18,1";await wait(100);
        click(Button("Выбрать модель"));await wait(520);
        Check(49,iphone.SelectedItem is PhoneModel {Product:"iPhone18,1"}&&ios.Items.Count>1&&fake.readAttempts==reads,
            "explicit model selection loads local build list");
        var before=(IosChoice)ios.SelectedItem;
        var other=ios.Items.Cast<IosChoice>().First(x=>x!=before);
        Locale.SetLanguage("en");
        theme("dark",false,false);resize(535,620);await wait(180);
        ios.IsDropDownOpen=true;await wait(210);
        var bar=(ContentControl)ios.Template.FindName("PART_Families",ios);
        click(BookVisual<ActionButton>(bar).Single(x=>x.Name=="SearchBuilds"));await wait(245);
        Lab.Require(Input().IsKeyboardFocused,"build search takes focus");
        var searchTop=AtStage(Input()).Top;
        Input().Text="beta";await wait(120);
        Lab.Require(Rows().Items.Count>1&&!Button("Select build").IsEnabled,"channel does not pick a beta automatically");
        Input().Text="no-build";await wait(95);
        Lab.Require(!Button("Select build").IsEnabled&&Math.Abs(AtStage(Input()).Top-searchTop)<=1,"empty result keeps input stable");
        Input().Text=other.Build;await wait(160);
        Lab.Require(ReferenceEquals(ios.SelectedItem,before)&&Rows().Items.Count==1&&Math.Abs(AtStage(Input()).Top-searchTop)<=1,
            "query itself does not change build or move input");
        await shot("build-number",1);
        click(Button("Select build"));await wait(175);
        Check(50,!sheet.Active&&ReferenceEquals(ios.SelectedItem,other)&&fake.readAttempts==reads,"English build search, explicit commit only");
        // A refresh may replace the version list while the dialog is open.
        // Simulate that change in the picker only, without contacting any service.
        var prior=ios.ItemsSource;
        var chosen=ios.SelectedItem;
        LookupBuild();await wait(220);
        Input().Text=before.Build;await wait(95);
        var commit=Button("Select build");
        Lab.Require(commit.IsEnabled,"pre-refresh selection ready");
        loadingPickers=true;
        try
        {
            ios.ItemsSource=new[]{other};ios.SelectedItem=other;
            click(commit);await wait(90);
            Lab.Require(sheet.Active&&!commit.IsEnabled&&ReferenceEquals(ios.SelectedItem,chosen)&&
                RenderedItems<TextBlock>(sheet).Any(t=>t.Text.Contains("The list changed.")),
                "a replaced version list invalidates a stale choice");
        }
        finally
        {
            sheet.Dismiss();ios.ItemsSource=prior;ios.SelectedItem=chosen;loadingPickers=false;
        }
        Locale.SetLanguage("ru");
    }
}
#endif
