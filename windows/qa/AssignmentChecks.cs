#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task AssignmentChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
          Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.Recovery);
        resize(1100,887);
        theme("light",false,false);
        await wait(160);
        var original=connected!;
        var initial=plan.ToArray();
        int reads=fake.reads;
        var first=original.Lines["kOne"] with{Profile="MobiCom_mn",Version="73.0",CatalogSource="firmware",
            CatalogMatch="different",CatalogVersion="73.0",CatalogIdentifier="com.apple.Tele2_ru",Original="",HistoryState=""};
        var second=original.Lines["kTwo"] with{CatalogSource="firmware",CatalogMatch="same",CatalogVersion="73.0",
            Profile="MegaFon_ru",Version="73.0",CatalogIdentifier="com.apple.MegaFon_ru",Original="",HistoryState=""};
        var demo=original with{Lines=new(){["kOne"]=first,["kTwo"]=second}};
        void Set(CatalogData model){connected=model;RenderRecovery();SetRepairAccess();}
        ActionButton[] Buttons(string name)=>BookVisual<ActionButton>(sheet).Where(b=>b.IsVisible&&b.Name==name).ToArray();
        bool Contains(string value)=>BookVisual<TextBlock>(sheet).Any(t=>t.IsVisible&&t.Text.Contains(value));
        Set(demo);
        chosenLines["kTwo"].IsChecked=true;
        click(assignmentsOpen!);
        await wait(320);
        Lab.Require(sheet.Active&&Contains("MobiCom_mn")&&Contains("Tele2_ru")&&Contains("MegaFon_ru"),"both lines and reference");
        Lab.Require(Contains("Другой профиль")&&Contains("Имя и версия совпадают с каталогом"),"match and difference distinguished");
        Lab.Require(Buttons("AssignmentReport").Length==1&&Buttons("AssignmentsRead").Single().IsEnabled,"import and fresh read available");
        await shot("Assignments",1);
        var select=Buttons("AssignmentSelectkOne").Single();
        Set(demo with{Handle="other"});
        click(select);
        Lab.Require(sheet.Active&&!chosenLines.Values.Any(c=>c.IsChecked==true),"stale dialog cannot change selection");
        sheet.Hide();
        Set(demo);
        chosenLines["kTwo"].IsChecked=true;
        ShowAssignments();await wait(250);
        click(Buttons("AssignmentSelectkOne").Single());
        Lab.Require(!sheet.Active&&chosenLines["kOne"].IsChecked==true&&chosenLines["kTwo"].IsChecked==false&&repairs["reset"].IsEnabled,
            "select exactly one line without confirmation or writes");
        Set(demo with{Lines=new(){["kOne"]=first with{CatalogIdentifier="",CatalogMatch="unknown",HistoryState="pending"}}});
        theme("dark",false,false);
        resize(870,620);
        Locale.SetLanguage("en");
        ShowAssignments();await wait(300);
        Lab.Require(Buttons("AssignmentSelectkOne").Length==0&&Contains("Comparison unavailable"),"pending and unknown never offered as proven");
        await shot("Assignments-narrow",1);
        sheet.Hide();
        Locale.SetLanguage("ru");
        Set(demo with{Target=demo.Target! with {Product="iPad14,2"},Lines=new(){["kOne"]=first}});
        ShowAssignments();await wait(220);
        Lab.Require(ConnectedTablet&&Buttons("AssignmentSelectkOne").Length==0&&Contains("Сброс привязки отключён"),"read-only tablet");
        sheet.Hide();
        Set(demo);
        Lab.Require(fake.reads==reads&&plan.SequenceEqual(initial)&&!writing&&operation=="","checks did not mutate the plan or start a command");
        ShowAssignments();await wait(210);
        click(Buttons("AssignmentsRead").Single());
        await wait(590);
        Lab.Require(sheet.Active&&fake.reads==reads+1&&operation==""&&!writing,"single explicit USB reread, no write");
        sheet.Hide();
    }
}
#endif
