#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task TabletTests(Func<int,Task> wait,Func<string,double,Task> shot,
                     Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Lab.Require(filesOnly&&!Connected&&models.Length==65&&models.Count(m=>m.Tablet)==34,"official phone and Cellular model lists");
        Lab.Require(models.Select(m=>m.Label).Distinct().Count()==models.Length,"no two identical model labels");
        Lab.Require(models.All(m=>m.Product is not ("iPad13,5" or "iPad16,3" or "iPad19,1"))&&
                    models.Any(m=>m.Product=="iPad13,6"&&m.Hardware=="J518AP"),"Wi-Fi versions excluded");
        var pad=models.Single(m=>m.Product=="iPad17,2");
        var old=models.Single(m=>m.Product=="iPad11,7");
        theme("light",false,false);
        Navigate(Section.Downloads);
        await UntilPicker(()=>!ListingVersions&&!busy,wait);
        iphone.SelectedItem=pad;
        var build=releases[pad.Product].Single(v=>v.Build=="24C69");
        ios.SelectedItem=build;
        await wait(240);
        Lab.Require(SelectedTarget is {Tablet:true,Build:"24C69",SystemName:"iPadOS"}&&versionLabel.Text.Contains("iPadOS"),"iPadOS caption");
        await OpenCatalog(true);await wait(250);
        Lab.Require(HasIndex&&downloads.Model.Total==315&&downloads.Model.Included==0&&downloads.Model.Saved>=1&&
                    downloads.Model.Rows.All(r=>r.Data.Source=="apple"),"actual iPad-only 27.3 catalog");
        var row=downloads.Model.Rows.Single(r=>r.Name=="MobiCom_mn");
        Lab.Require(row.Data.Eligible&&row.Available&&row.Version=="74.0","tablet package verified");
        downloads.Select(row);await wait(190);
        await shot("ipad",1);
        BookForFile(downloads,row);await wait(220);
        Lab.Require(current==Section.Library&&BookSet.Target.Tablet&&BookSet.Files.Length==315,"tablet guide isolated");
        await shot("ipad-facts",1);
        bookSource.SelectedIndex=3;await wait(100);
        Lab.Require(BookSet.Target.Tablet&&BookSet.Files.Length==315&&BookSet.Files.All(f=>f.Values.Length==31),"offline tablet reference");
        Lab.Require(tabletCriteria.All(criterion=>BookSet.Files.Any(criterion.Accept)),"all eight filters have matches");
        BookFilterDialog();await wait(90);
        var filters=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(filters.Length==8,"eight tablet-specific criteria");
        filters[1].IsChecked=true;await shot("ipad-filter",1);sheet.Dismiss();await wait(90);
        bookSelected.Add(tabletCriteria[1]);
        bookSource.SelectedIndex=1;await wait(90);
        Lab.Require(!BookSet.Target.Tablet&&BookSet.Files.Length==684&&bookSelected.Count==0,"tablet-only criteria cleared on phone");
        bookSelected.Add(bookCriteria[0]);
        bookSource.SelectedIndex=3;await wait(90);
        Lab.Require(BookSet.Target.Tablet&&bookSelected.Count==0,"phone-only criteria cleared on tablet");
        BookForOperator("mts");await wait(180);
        Lab.Require(BookSet.Target.Tablet&&!bookPackages,"carrier view retained tablet source");
        await shot("ipad-guide",1);
        Navigate(Section.Releases);
        Lab.Require(WatchModel==pad&&ReleaseRunning,"iPad from Downloads gets automatic release check");
        await UntilPicker(()=>!ReleaseRunning,wait);
        Lab.Require(WatchModel==pad&&releaseHeading.Text.Contains("iPad"),"tablet releases caption");
        releasePhone.SelectedItem=old;
        Lab.Require(ReleaseRunning,"model change starts another release check");
        await UntilPicker(()=>!ReleaseRunning,wait);
        Lab.Require(SelectedTarget is {Product:"iPad17,2",Build:"24C69"},"release check did not change Downloads");
        Navigate(Section.Downloads);
        iphone.SelectedItem=old;
        ios.SelectedItem=releases[old.Product].Single(v=>v.Build=="23H226");
        await UntilPicker(()=>!busy,wait);
        await OpenCatalog(true);await wait(160);
        Lab.Require(SelectedTarget is {Product:"iPad11,7",Build:"23H226"}&&downloads.Model.Total==309&&
                    downloads.Model.Included==0&&downloads.Model.Rows.Single(r=>r.Name=="MobiCom_mn").Version=="70.0","26.7.4 cache independent");
        theme("dark",false,false);
        await shot("ipad-26",1);
        iphone.SelectedItem=pad;await wait(160);
        Lab.Require(SelectedTarget is {Product:"iPad17,2",Build:"24C69"}&&!HasIndex,"previous build restored without wrong catalog");
        iphone.IsDropDownOpen=true;await wait(140);
        var area=(ScrollViewer)iphone.Template.FindName("PART_Choices",iphone);
        var jump=(ChoicePicker)iphone;
        jump.JumpFamily(false);await wait(90);
        Lab.Require(area.VerticalOffset<1&&iphone.IsDropDownOpen,"jump to iPhone");
        jump.JumpFamily(true);await wait(90);
        Lab.Require(area.VerticalOffset>400&&iphone.IsDropDownOpen&&SelectedTarget?.Product==pad.Product,"jump to Cellular without changing selection");
        iphone.IsDropDownOpen=false;
        resize(505,650);await wait(150);
        await shot("ipad-small",1);
    }
}
#endif
