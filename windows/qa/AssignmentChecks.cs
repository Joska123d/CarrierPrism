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
        string Summary(SimLine line)=>SupportReport.AssignmentSummary(demo with{Lines=new(){["kOne"]=line}})??"";
        static void Check(int id,bool value,string label)=>Lab.Require(value,"D"+id+" "+label);
        Lab.Require(first.Identified==true&&second.Identified==true&&first.Usable&&second.Usable,
            "two specifically identified, usable demo lines");
        foreach(bool? known in new bool?[]{null,false})
        {
            var partial=first with{Identified=known};
            Set(demo with{Lines=new(){["kOne"]=partial,["kTwo"]=second}});
            Lab.Require(Summary(partial)==""&&!chosenLines.ContainsKey("kOne")&&chosenLines.ContainsKey("kTwo"),
                "the usable flag alone cannot authorize an unknown line "+(known?.ToString()??"missing"));
        }
        Set(demo);
        var offlineEvidence=demo with{Ready=false};
        string noCatalog=SupportReport.AssignmentSummary(offlineEvidence)!;
        Lab.Require(noCatalog.Contains("Каталог сборки недоступен")&&noCatalog.Contains("MobiCom_mn")&&
            !noCatalog.Contains("Tele2_ru")&&!noCatalog.Contains("Имя и версия совпадают")&&
            AssignmentComparison.Verified(AssignmentComparison.ForDisplay(offlineEvidence,second))=="unknown"&&
            ReferenceEquals(AssignmentComparison.ForDisplay(demo,second),second),
            "stale catalog evidence hidden on USB-only reads without changing the original row");
        string both=SupportReport.AssignmentSummary(demo)!;
        Check(76,both.StartsWith("CarrierPrism "+SupportReport.AppVersion+" · Сверка привязок",StringComparison.Ordinal)&&both.Contains("iPhone 17 Pro")&&both.Contains("27.2.1")&&both.Contains("24B156"),"Справочное название модели и известный выпуск iOS");
        Check(77,both.Contains("SIM 1")&&both.IndexOf("SIM 2")>both.IndexOf("SIM 1")&&both.Contains("MegaFon_ru"),"Две линии в стабильном порядке");
        Check(78,Summary(first).Contains("MobiCom_mn 73.0")&&Summary(first).Contains("Tele2_ru 73.0")&&Summary(first).Contains("Названия различаются"),"Разные пакеты на устройстве и в каталоге");
        Check(79,Summary(second).Contains("Имя и версия совпадают")&&!Summary(second).Contains("SIM 2"),"Совпадение на одной SIM без лишней второй строки");
        foreach(var pair in new[]{("73.0","73.0.0"),("73.0.0","73.0"),("73.01","73.1.0")})
        {
            var padded=second with{Version=pair.Item1,CatalogVersion=pair.Item2};
            Lab.Require(AssignmentFinding(padded).Contains("совпадают")&&Summary(padded).Contains("совпадают"),
                "padded carrier version matches core in dialog and export "+pair);
        }
        Check(80,Summary(second with{CatalogMatch="older",Version="69.0"}).Contains("более ранняя"),"Более ранняя версия профиля на устройстве");
        Check(81,Summary(second with{CatalogMatch="newer",Version="74.1"}).Contains("более новая"),"Более новая версия профиля на устройстве");
        Check(82,Summary(second with{CatalogMatch="same-id",Version=""}).Contains("версия не подтверждена"),"Совпадение имени при непрочитанной версии");
        Check(83,Summary(first with{CatalogSource="local"}).Contains("Локальная справка")&&!Summary(first with{CatalogSource="local"}).Contains("Каталог сборки"),"Локальная справка отделена от каталога прошивки");
        string noRef=Summary(first with{CatalogSource="bad"});
        Check(84,noRef.Contains("Нет подтверждённого")&&!noRef.Contains("Tele2_ru"),"Неизвестный источник исключён из сравнения");
        Check(85,Summary(first with{HistoryState="pending"}).Contains("Исход предыдущей операции неизвестен"),"Незавершённое действие отмечено отдельно");
        Check(86,Summary(first with{Profile=""}).Contains("не прочитан"),"Непрочитанное имя не выдано за штатный профиль");
        Check(87,Summary(first with{Usable=false,Identified=false})==""&&SupportReport.AssignmentSummary(demo with{Target=null})==null,"Без прочитанной SIM или устройства сводки нет");
        const string privateText="PRIVATE_123456789012345";
        string restricted=Summary(first with{Operator=privateText,Kind=privateText,Mcc=privateText,Mnc=privateText,
            Status=privateText,Native=privateText,Original=privateText,History=privateText,BaselineState=privateText});
        Check(88,restricted==Summary(first),"Подпись линии, сетевые коды и личная история исключены");
        var hidden=Summary(first with{Profile="MobiCom_mn\n"+privateText,CatalogIdentifier="com.apple."+privateText});
        Check(89,!hidden.Contains(privateText)&&hidden.Contains("имя скрыто")&&!hidden.Contains("MobiCom_mn"),"Произвольные имена и переносы строк отфильтрованы");
        var masked=Summary(second with{Version=privateText,CatalogVersion="73.0\0"+privateText});
        Check(90,!masked.Contains(privateText)&&!masked.Contains('\0')&&masked.Contains("сравнения не подтверждён"),"Неверные версии и нулевой символ исключены");
        var future=SupportReport.AssignmentSummary(demo with{Target=demo.Target! with{Version="29.1",Build=privateText},Handle=privateText,Session=privateText,Context=privateText})!;
        Check(91,future.Contains("29.1")&&!future.Contains(privateText),"Будущая версия без неизвестного кода сборки и данных сеанса");
        var tablet=SupportReport.AssignmentSummary(demo with{Target=demo.Target! with{Product="iPad14,2"},Lines=new(){["kTwo"]=first}})!;
        Check(92,tablet.Contains("iPad mini 6")&&tablet.Contains("iPadOS")&&tablet.Contains("SIM 2")&&!tablet.Contains("SIM 1"),"iPad Cellular с одной SIM во втором слоте");
        Check(93,AssignmentFinding(first with{CatalogMatch="same"})=="Сравнение недоступно"&&Summary(first with{CatalogMatch="same"}).Contains("сравнения не подтверждён")&&both.Contains("нельзя определить")&&both.Contains("AirLift"),"Противоречивый результат не доказывает снятие AirLift");
        Locale.SetLanguage("en");
        var foreign=SupportReport.AssignmentSummary(demo)!;
        foreach(var product in new[]{"iPhone14,6","iPad13,10","iPad13,11","iPad13,6","iPad13,7","iPad8,3","iPad8,4","iPad8,7","iPad8,8"})
        {
            var localized=SupportReport.AssignmentSummary(demo with{Target=demo.Target! with{Product=product}})!;
            Lab.Require(!localized.Any(c=>c>='А'&&c<='я')&&localized.Contains(product=="iPhone14,6"?"3rd generation":"iPad Pro"),
                "localized assignment model "+product);
        }
        Check(94,foreign.StartsWith("CarrierPrism "+SupportReport.AppVersion+" · Assignment check",StringComparison.Ordinal)&&foreign.Contains("Different profile names")&&foreign.Contains("AirLift")&&!foreign.Any(c=>c>='А'&&c<='я'),"Английские итоги сверки и пояснение по AirLift");
        Locale.SetLanguage("ru");
        var originalClipboard=submitClipboard;
        string? copied=null;
        int copies=0;
        publishToClipboard=text=>{copies++;copied=text;};
        Set(demo);
        click(assignmentsOpen!);await wait(250);
        click(Buttons("AssignmentsPreview").Single());await wait(260);
        string PreviewText()=>BookVisual<TextBlock>(sheet).Single(t=>t.Name=="AssignmentsPayload"&&t.IsVisible).Text;
        Check(95,PreviewText()==both&&copies==0,"Точный предпросмотр без записи в буфер обмена");
        await shot("Summary-RU",1);
        click(Buttons("AssignmentsBack").Single());await wait(240);
        Check(96,Buttons("AssignmentsPreview").Length==1&&copies==0,"Возврат к сверке без копирования");
        click(Buttons("AssignmentsPreview").Single());await wait(220);
        publishToClipboard=_=>throw new System.InvalidOperationException();
        click(Buttons("AssignmentsCopy").Single());await wait(100);
        Check(97,Contains("Буфер обмена занят")&&copies==0,"Занятый буфер обмена оставляет возможность повтора");
        publishToClipboard=text=>{copies++;copied=text;};
        click(Buttons("AssignmentsCopy").Single());await wait(100);
        Check(98,copied==both&&copies==1&&Contains("Сводка скопирована"),"Повтор передаёт ровно показанный текст без изменений");
        var stale=Buttons("AssignmentsCopy").Single();
        Set(demo with{Handle="other"});
        click(stale);await wait(220);
        Check(99,copies==1&&Contains("Данные изменились"),"При смене устройства повторное копирование заблокировано");
        sheet.Hide();
        Set(demo);
        Locale.SetLanguage("en");theme("dark",false,false);resize(820,600);
        ShowAssignments();await wait(260);click(Buttons("AssignmentsPreview").Single());await wait(280);
        await shot("Summary-EN-narrow",1);
        click(Buttons("AssignmentsCopy").Single());await wait(170);
        Check(100,copies==2&&copied==foreign&&Contains("Summary copied")&&fake.reads==reads&&plan.SequenceEqual(initial)&&!writing&&operation=="","Узкое окно, тёмная тема, английский текст, без команд устройству и изменения плана");
        sheet.Hide();submitClipboard=originalClipboard;
        Locale.SetLanguage("ru");theme("light",false,false);resize(1100,887);await wait(230);
        Set(demo);
        chosenLines["kTwo"].IsChecked=true;
        click(assignmentsOpen!);
        await wait(320);
        Lab.Require(sheet.Active&&Contains("MobiCom_mn")&&Contains("Tele2_ru")&&Contains("MegaFon_ru"),"both lines and reference");
        Lab.Require(Contains("Другой профиль")&&Contains("Имя и версия совпадают с каталогом"),"match and difference distinguished");
        Lab.Require(Buttons("AssignmentReport").Length==1&&Buttons("AssignmentsRead").Single().IsEnabled,"import and fresh read available");
        Lab.Require(Contains("Сброс IPCC не подтверждает снятие AirLift"),"explicit IPCC scope before choice");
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
        Locale.SetLanguage("en");
        ShowAssignments();await wait(250);
        Lab.Require(Contains("does not confirm AirLift removal"),"English legacy guidance");
        await shot("Assignments-EN",1);
        sheet.Hide();
        string ResetMessage(bool checkedResult)=>string.Join(" ",BookVisual<TextBlock>(ResetScope(checkedResult)).Select(x=>x.Text));
        foreach(var language in new[]{"ru","en"})
        {
            Locale.SetLanguage(language);
            var prior=ResetMessage(false);
            var seen=ResetMessage(true);
            Lab.Require(prior.Contains("AirLift")&&seen.Contains("AirLift")&&prior.Contains("IPCC")&&seen.Contains("IPCC")&&
                prior.Contains(language=="ru"?"отмените":"Cancel")&&seen.Contains(language=="ru"?"не подтверждено":"does not confirm"),
                "IPCC confirmation and outcome must describe the legacy limit, "+language);
        }
        Locale.SetLanguage("ru");
        Lab.Require(fake.reads==reads&&plan.SequenceEqual(initial)&&!writing&&operation=="","checks did not mutate the plan or start a command");
        ShowAssignments();await wait(210);
        click(Buttons("AssignmentsRead").Single());
        await wait(590);
        Lab.Require(sheet.Active&&fake.reads==reads+1&&operation==""&&!writing,"single explicit USB reread, no write");
        sheet.Hide();
    }
}
#endif
