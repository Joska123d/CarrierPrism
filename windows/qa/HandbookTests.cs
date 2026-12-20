#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    static IEnumerable<T> BookVisual<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in BookVisual<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    async Task HandbookTests(Demo demo,Func<int,Task> wait,Func<string,double,Task> shot,
                  Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        var manual=Handbook.Manual;var examples=Handbook.Examples;
        var entries=manual.Entries;
        int reads=demo.reads,updates=demo.newsCalls;
        var plans=plan.ToArray();
        Lab.Require(entries.Length==14&&entries.Count(e=>e.Country=="Россия")==10&&entries.Count(e=>e.Country=="Беларусь")==3,"10 RU, 3 BY, other");
        Lab.Require(manual.Sources.Values.All(s=>s.Allowed)&&manual.Sources.Count==43&&entries.SelectMany(e=>e.Refs)
            .Concat(manual.Notes.Values.SelectMany(n=>n.Refs)).All(key=>manual.Sources.ContainsKey(key)),"all references valid and allowlisted");
        Lab.Require(entries.Where(x=>x.Id!="other").All(x=>operators.Any(e=>e.Id==x.Id)),"APN access for all 13 operators");
        var ipad=examples.Snapshots.Single(s=>s.Target.Tablet&&s.Target.Build=="24C69");
        Lab.Require(ipad.Files.Length==315&&ipad.Target.Build=="24C69"&&ipad.Files.All(f=>!f.Bundled&&f.Values.Length==31)&&
             Handbook.Exact(ipad.Target)==ipad&&Handbook.Exact(examples.Snapshots[1].Target)!=ipad,"distinct iPad and iPhone 24C69 reference catalogs");
        var all=examples.Snapshots.Where(s=>!s.Target.Tablet).SelectMany(s=>s.Files).ToArray();
        var names=new HashSet<string>(all.Select(f=>f.Name));
        Lab.Require(examples.Fields.Length==31&&all.Length==9519&&names.Count==715&&all.All(f=>f.Values.Length==31),"9,519 complete rows, 715 names");
        Lab.Require(Handbook.Groups.SelectMany(x=>x.Index).Order().SequenceEqual(Enumerable.Range(0,31)),"31 rows in 7 groups, no duplicates");
        var a=examples.Snapshots[0];
        Lab.Require(a.Files.Length==681&&a.Find("Telia_dk@68.0")?.Version=="68.0"&&examples.Snapshots[2].Find("Telia_dk@68.0")==null,"exact versions without fallback");
        Lab.Require(BookDifferences(a.Find("Tele2_ru")!,a.Find("MTN_cy")!)==9&&BookDifferences(a.Find("MegaFon_ru")!,a.Find("MTN_cy")!)==16,"t2 9 and MegaFon 16 differences out of 31");
        Navigate(Section.Library);await wait(180);
        Lab.Require(bookRows.Count==14&&BookSet==a,"opens with exact matching example");
        Lab.Log("Default operator "+bookId);
        BookForOperator("t2");await shot("guide",1);
        BookForOperator("beeline");await shot("beeline",1);
        BookForOperator("mts","Telia_dk@68.0");await shot("mts",1);
        BookForOperator("mtsby");await shot("belarus",1);
        resize(1490,960);await wait(100);
        BookForOperator("t2","MTN_cy");await shot("main",1);
        resize(1390,870);await wait(120);
        BookReferences(entries[0].Refs);await shot("sources",1);sheet.Dismiss();
        foreach(var op in entries)
            foreach(var c in op.Choices)
            {
                BookForOperator(op.Id,c.Key);UpdateLayout();
                if(c.Key!="")Lab.Require(a.Find(c.Key)!=null,"example "+op.Id+" "+c.Key);
            }
        BookFile("MTN_cy@73.0");await wait(80);
        var mtn=a.Find("MTN_cy@73.0")!;
        var versions=BookHistory(mtn);
        Lab.Require(versions.Length==3&&versions.All(x=>!x.File.Bundled&&x.Source?.Set.Target.Product=="iPhone18,1")&&
            versions[0].File.Field(Handbook.Server)=="Не указан"&&versions[1].File.Field(Handbook.Server)=="es.epic.com.cy",
            "history stays on this board and never substitutes an included bundle");
        Lab.Require(BookHistory(a.Find("MTN_cy@72.0")!).Length==0,"included packages are not releases");
        BookCompareVersions(mtn);await wait(120);
        var pair=BookVisual<ComboBox>(sheet).ToArray();
        Lab.Require(pair.Length==2&&pair[0].SelectedIndex==0&&pair[1].SelectedIndex==1,"adjacent releases");
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text=="es.epic.com.cy"),"new server visible");
        await shot("version-light",1);
        resize(542,635);await wait(120);
        Lab.Require(Grid.GetRow(pair[1])==1,"version pickers stack on narrow screen");
        await shot("version-narrow",1);
        pair[1].SelectedIndex=2;await wait(50);
        Lab.Require(pair[1].SelectedItem is BookRevision picked&&picked.Title.Contains("iOS 27.4 beta 1 (24D5036h)"),"beta build code visible with label");
        sheet.Dismiss();resize(1390,870);await wait(100);
        theme("dark",false,false);
        BookCompareVersions(mtn);await shot("version-dark",1);sheet.Dismiss();
        BookForOperator("mega");await shot("mega",1);
        BookCompare(a.Find("MegaFon_ru")!,a.Find("MTN_cy")!);await shot("comparison",1);
        var toggles=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(toggles.Length>=2,"compare controls available");
        toggles[0].IsChecked=false;toggles[1].IsChecked=true;await shot("tips",1);sheet.Dismiss();
        BookCompare(a.Find("MegaFon_ru")!,a.Find("MobiCom_mn")!);await wait(130);
        var parameters=BookVisual<TextBox>(sheet).Single(b=>b.Name=="SearchBox");
        parameters.Text="VoWiFi";
        BookVisual<CheckBox>(sheet).First().IsChecked=false;
        await wait(125);
        Lab.Require(BookVisual<TextBlock>(sheet).Any(t=>t.Text=="Приоритет звонков")&&
            BookVisual<TextBlock>(sheet).Any(t=>t.Text.Contains("По запросу   6 из 6")),"real comparison by VoWiFi");
        await shot("calls-dark",1);
        theme("light",false,false);await shot("calls-light",1);
        theme("dark",false,false);sheet.Dismiss();
        BookFile("MobiCom_mn");await shot("package",1);
        bookSource.SelectedIndex=1;await wait(60);
        Lab.Require(bookKey==""&&BookSet==examples.Snapshots[1],"no silent swap after changing iOS");
        bookSource.SelectedIndex=0;await wait(40);
        Lab.Require(bookKey=="MobiCom_mn@73.0","returning to original build preserves the explicit choice");
        bookSource.SelectedIndex=1;await wait(40);
        BookFile("MobiCom_mn",false);await wait(40);
        Lab.Require(bookKey=="MobiCom_mn@74.0","explicitly selected version");
        bookSource.SelectedIndex=0;
        bookQuery.Clear();await shot("package-index",1);
        BookFilterDialog();await wait(30);
        var filters=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(filters.Length==16,"16 file filters");
        filters[^2].IsChecked=true;filters[^1].IsChecked=true;
        Lab.Require(filters[^2].IsChecked==false&&filters[^1].IsChecked==true,"one address criterion at a time");
        filters[^1].IsChecked=false;
        filters[0].IsChecked=true;await shot("filters",1);
        var done=BookVisual<ActionButton>(sheet).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Показать");
        click(done);await wait(70);
        Lab.Require(bookSelected.Count==1&&BookSet.Files.Count(BookMatches)==58&&bookRows.All(x=>BookSet.Find(x.Id)?.Values[3]=="Wi-Fi"),"58 entries with Wi-Fi preference");
        await shot("filtered",1);
        BookClearFilter();
        bookQuery.Text="es-tr.vodafone.com.tr";await wait(95);
        Lab.Require(bookRows.Any(x=>x.Id=="Vodafone_tr@73.0"),"search by public server");
        await shot("service-search",1);
        bookQuery.Text="ьщишсщь";await wait(70);
        Lab.Require(bookRows.Any(x=>x.Id=="MobiCom_mn@73.0"),"package search in alternate layout");
        bookQuery.Text="Кипр";await wait(60);
        Lab.Require(bookRows.Any(x=>x.Id=="MTN_cy@73.0"),"search by country");
        bookQuery.Text="no such profile zzz";await wait(40);
        Lab.Require(bookRows.Count==0,"no false search matches");
        BookTab(false);
        bookQuery.Text="vtufajy";await wait(30);
        Lab.Require(bookRows.Any(x=>x.Id=="mega"),"operator search in alternate layout");
        bookQuery.Text="Тинькофф";await wait(30);
        Lab.Require(bookRows.Count==1&&bookId=="tm","alias search");
        BookForOperator("life");
        resize(900,620);await shot("medium",1);
        resize(530,600);await shot("small",1);
        BookFocus();await shot("small-index",1);
        click(bookRows.First(x=>x.Id=="a1").Button);
        await shot("small-a1",1);
        BookHelp();await shot("small-help",1);sheet.Dismiss();
        resize(1390,870);theme("light",false,false);await wait(90);
        var local=profiles.Model.Rows.First(x=>x.Name=="MTN_cy"&&x.Version=="73.0");
        var remote=profiles.Model.Rows.First(x=>x.State=="cloud");
        BookForFile(profiles,local);await shot("local",1);
        Lab.Require(bookActive.Pane==profiles&&BookSet.Find(bookKey)?.Field("APN интернета")==local.Data.Features.GetValueOrDefault("APN интернета"),"live local selected");
        BookForFile(profiles,remote);await wait(40);
        Lab.Require(BookSet.Find(bookKey)?.Values.Length==0,"cloud entry remains empty");
        demo.setupView=connected;
        var chosenKey=bookKey;string query=bookQuery.Text;
        var get=BookVisual<ActionButton>(bookCanvas).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Скачать пакет");
        click(get);
        for(int i=0;i<100&&busy;i++)await wait(30);
        await wait(95);
        Lab.Require(!busy&&demo.setupDownloads==1&&remote.Available&&bookKey==chosenKey&&bookQuery.Text==query&&
            BookSet.Find(chosenKey)?.Values.Length==31&&bookActive.Pane==profiles&&current==Section.Library,
            "one local download, the current guide refreshes with no F5 or USB reread");
        Lab.Require(!BookVisual<ActionButton>(bookCanvas).Any(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Скачать пакет"),
            "no duplicate download after verification");
        BookForOperator("mts");
        Navigate(Section.Guide);OpenOperator("mtsby",true);await wait(40);
        BookForOperator("mtsby");await wait(40);
        Lab.Require(bookId=="mtsby"&&current==Section.Library,"APN navigation");
        Lab.Require(reads==demo.reads&&updates==demo.newsCalls&&plan.SequenceEqual(plans)&&!writing&&!busy,"no adapter reads, release queries or plan edits");
        Navigate(Section.Profiles);profiles.Select(local);await shot("sim",1);
        ViewProfile(profiles,local);await shot("integrated",1);sheet.Dismiss();
    }
}
#endif
