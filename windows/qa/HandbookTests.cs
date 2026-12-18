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
        Lab.Require(manual.Sources.Values.All(s=>s.Allowed)&&manual.Sources.Count==33&&entries.SelectMany(e=>e.Refs)
            .Concat(manual.Notes.Values.SelectMany(n=>n.Refs)).All(key=>manual.Sources.ContainsKey(key)),"all references valid and allowlisted");
        Lab.Require(entries.Where(x=>x.Id!="other").All(x=>operators.Any(e=>e.Id==x.Id)),"APN access for all 13 operators");
        var ipad=examples.Snapshots.Single(s=>s.Target.Tablet&&s.Target.Build=="24C69");
        Lab.Require(ipad.Files.Length==315&&ipad.Target.Build=="24C69"&&ipad.Files.All(f=>!f.Bundled&&f.Values.Length==30)&&
             Handbook.Exact(ipad.Target)==ipad&&Handbook.Exact(examples.Snapshots[1].Target)!=ipad,"distinct iPad and iPhone 24C69 reference catalogs");
        var all=examples.Snapshots.Where(s=>!s.Target.Tablet).SelectMany(s=>s.Files).ToArray();
        var names=new HashSet<string>(all.Select(f=>f.Name));
        Lab.Require(examples.Fields.Length==30&&all.Length==6143&&names.Count==715&&all.All(f=>f.Values.Length==30),"6,143 complete rows, 715 names");
        Lab.Require(Handbook.Groups.SelectMany(x=>x.Index).Order().SequenceEqual(Enumerable.Range(0,30)),"30 rows in 6 groups, no duplicates");
        var a=examples.Snapshots[0];
        Lab.Require(a.Files.Length==681&&a.Find("Telia_dk@68.0")?.Version=="68.0"&&examples.Snapshots[2].Find("Telia_dk@68.0")==null,"exact versions without fallback");
        Lab.Require(BookDifferences(a.Find("Tele2_ru")!,a.Find("MTN_cy")!)==9&&BookDifferences(a.Find("MegaFon_ru")!,a.Find("MTN_cy")!)==16,"t2 9 and MegaFon 16 differences out of 30");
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
        theme("dark",false,false);
        BookForOperator("mega");await shot("mega",1);
        BookCompare(a.Find("MegaFon_ru")!,a.Find("MTN_cy")!);await shot("comparison",1);
        var toggles=BookVisual<CheckBox>(sheet).ToArray();
        Lab.Require(toggles.Length>=2,"compare controls available");
        toggles[0].IsChecked=false;toggles[1].IsChecked=true;await shot("tips",1);sheet.Dismiss();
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
        Lab.Require(filters.Length==14,"14 combinable file filters");
        filters[0].IsChecked=true;await shot("filters",1);
        var done=BookVisual<ActionButton>(sheet).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Показать");
        click(done);await wait(70);
        Lab.Require(bookSelected.Count==1&&BookSet.Files.Count(BookMatches)==58&&bookRows.All(x=>BookSet.Find(x.Id)?.Values[3]=="Wi-Fi"),"58 entries with Wi-Fi preference");
        await shot("filtered",1);
        BookClearFilter();
        bookQuery.Text="Кипр";await wait(60);
        Lab.Require(bookRows.Any(x=>x.Id=="MTN_cy@73.0"),"search by country");
        bookQuery.Text="no such profile zzz";await wait(40);
        Lab.Require(bookRows.Count==0,"no false search matches");
        BookTab(false);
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
