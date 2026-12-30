using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

// Evidence shared by the read-only assignment view and the opt-in summary.
// A row can be usable for the engine without being positively identified.
internal static class AssignmentReading
{
    static string L(string ru,string en)=>Locale.Choose(ru,en);
    internal static Func<bool> Capture(CatalogData? source)
    {
        if(source==null)return ()=>true;
        var rows=source.Lines.ToArray();
        return ()=>rows.Length==source.Lines.Count&&
            rows.All(row=>ReferenceEquals(row.Value,source.Lines.GetValueOrDefault(row.Key)));
    }
    internal static string Incomplete=>L("Сведения о слоте неполные. Наличие SIM не подтверждено.",
        "Slot data is incomplete. SIM presence is unconfirmed.");
    internal static string Generic=>L("Устройство сообщает общий пакет. Профиль оператора не определён.",
        "The device reports a generic package. The carrier profile is unknown.");
    internal static string Active(SimLine line)
    {
        if(string.IsNullOrWhiteSpace(line.Profile))
            return L("Имя не прочитано","Could not read the profile name");
        if(string.IsNullOrWhiteSpace(line.Version)||!line.Version.Any(c=>c is >= '1' and <= '9'))
            return line.Profile+L(" · версия неизвестна"," · version unknown");
        return line.Now;
    }
    internal static string Notice(SimLine line)=>line.HistoryState switch
    {
        "pending"=>L("Исход предыдущей операции неизвестен. Обновите данные по USB перед новым действием.",
            "The previous result is unknown. Refresh over USB before another action."),
        "observed"=>L("Профиль совпал с прошлой сверкой. Итоговая запись не завершена.",
            "The profile matched a past check. The final record is incomplete."),
        "foreign"=>L("Запись относится к другому устройству. Она не подтверждает историю этой линии.",
            "The record belongs to another device. It cannot confirm this line’s history."),
        "changed"=>L("Профиль отличается от прошлой записи. Причина изменения неизвестна.",
            "The profile differs from the past record. The cause is unknown."),
        "incomplete"=>L("Недостаточно данных для сверки с прошлой записью.",
            "There is not enough information to compare with the past record."),
        "unreadable"=>L("Историю этой линии не удалось прочитать. Сохраните папку Data.",
            "This line’s history could not be read. Keep the Data folder."),
        "unbound"=>L("Подтверждался сброс IPCC. Удаление прежнего правила AirLift не подтверждено.",
            "An IPCC reset was confirmed. Removal of an older AirLift rule is unconfirmed."),
        "" or "match"=>"",
        _=>L("Статус истории неизвестен. Сначала обновите сведения.",
            "The history status is unknown. Refresh the information first.")
    };
    internal static bool MayOfferSelection(SimLine line)=>line.Identified==true&&line.Usable&&
        line.HistoryState is "" or "match" or "unbound" or "changed";
}
internal sealed partial class ShellWindow
{
    ActionButton? assignmentsOpen;
    Border AssignmentCard()
    {
        assignmentsOpen=Btn("Сверить привязки",ShowAssignments,"compare");
        assignmentsOpen.Name="AssignmentsOpen";
        return RecoveryAction("compare","После другой программы",
            Body("Сравните профиль каждой SIM с каталогом. Работает и без истории CarrierPrism.",13.5),assignmentsOpen);
    }

    static string AssignmentFinding(SimLine line)
    {
        string L(string ru,string en)=>Locale.Choose(ru,en);
        return AssignmentComparison.Verified(line) switch
        {
            "different"=>L("Другой профиль","Different profile"),
            "same"=>L("Имя и версия совпадают с каталогом","Name and version match the catalog"),
            "older"=>L("На устройстве более ранняя версия","Earlier version on device"),
            "newer"=>L("На устройстве более новая версия","Newer version on device"),
            "same-id"=>L("Профиль совпадает, версия не подтверждена","Profile matches, version unconfirmed"),
            _=>L("Сравнение недоступно","Comparison unavailable")
        };
    }

    void ShowAssignments()
    {
        if(current!=Section.Recovery||closing||busy||writing||sheet.Active)return;
        string L(string ru,string en)=>Locale.Choose(ru,en);
        var source=connected;
        var body=Stack();
        body.Put(Body(L("iOS сообщает активный профиль, но не имя программы, которая его назначила. Даже совпадение с каталогом не исключает привязку.",
                        "iOS shows the active profile but cannot identify which app set it. An assignment may still be active even if the profile matches the catalog."),14).Pad(0,0,0,12));
        bool seen=false,canPick=false;
        var currentRows=AssignmentReading.Capture(source);
        bool Reviewing()=>ReferenceEquals(source,connected)&&currentRows()&&!closed&&!closing&&!waitingForClose&&!busy&&!writing&&!filesOnly&&!trustPaused&&
            ready&&current==Section.Recovery;
        if(Connected&&!trustPaused&&source!=null&&!adapterUncertain&&!source.Ready)
            body.Put(Body(L("Каталог сборки недоступен. Сведения USB доступны только для просмотра.",
                "Build catalog unavailable. USB information is read-only."),13,"Warning").Pad(0,0,0,8));
        if(Connected&&!trustPaused&&source!=null&&!adapterUncertain)
        {
            foreach(var key in Slots)
            {
                if(!source.Lines.TryGetValue(key,out var line))continue;
                if(line.Identified!=true)
                {
                    body.Put(Body(Slot(key)+" · "+AssignmentReading.Incomplete,13,"Warning").Pad(0,0,0,8));
                    continue;
                }
                seen=true;
                var panel=Stack();
                var factRow=AssignmentComparison.ForDisplay(source,line);
                var head=panel.Put(Cols(0,-1));
                head.Put(CarrierMark(line,true).Pad(0,1,11));
                head.Put(Stack(Text(Slot(key)+"   ·   "+line.DisplayName,16,"Ink",true,true),
                    Text(AssignmentFinding(factRow),13.5,AssignmentComparison.Verified(factRow)=="different"?"Warning":"Secondary",true,true).Pad(0,2)),1);
                var catalog=factRow.CatalogSource switch{
                    "firmware"=>L("Каталог этой сборки","Catalog for this build"),
                    "local"=>L("Локальная справка","Local reference"),
                    _=>L("Каталог","Catalog")};
                void Fact(string title,string value)
                {
                    var pair=panel.Put(Cols(-2,-3).Pad(0,6));
                    pair.Put(Body(title,13.5,"Secondary"));
                    pair.Put(Text(value,13.5,"Ink",true,true),1);
                }
                Fact(L("На устройстве · USB","On device · USB"),AssignmentReading.Active(line));
                if(ConfirmationCheck.General(line.Profile))
                    panel.Put(Body(AssignmentReading.Generic,13,"Warning").Pad(0,6));
                Fact(catalog,factRow.CatalogSource is ("firmware" or "local")&&factRow.CatalogProfile.Length>0?(factRow.CatalogProfile+" "+factRow.CatalogVersion).Trim():
                     L("Нет однозначного соответствия","No unique match"));
                if(!string.IsNullOrWhiteSpace(line.Original))Fact(L("Запись в Data","Local record"),line.Original);
                var notice=AssignmentReading.Notice(line);
                if(notice!="")panel.Put(Body(notice,13,"Warning").Pad(0,6));
                ActionButton? quickSelect=null;
                var selectionAllowed=AddMethodGuide(panel,key,line,source,Reviewing,
                    allowed=>quickSelect?.Show(allowed));
                if(Reviewing()&&CanChange&&!ConnectedTablet&&AssignmentReading.MayOfferSelection(line)&&chosenLines.ContainsKey(key))
                {
                    canPick=true;
                    var pick=Btn(L("Выбрать только ","Select only ")+Slot(key),()=>{
                        if(!selectionAllowed()||!Reviewing()||!sheet.Owns(body)||!ReferenceEquals(source,connected)||!CanChange||ConnectedTablet||
                           current!=Section.Recovery||!ReferenceEquals(source.Lines.GetValueOrDefault(key),line)||
                           !chosenLines.TryGetValue(key,out var box))return;
                        // The modal disables its owner. Only inspect the live checkbox after dismissal.
                        sheet.Hide();
                        if(!Reviewing()||!box.IsEnabled||!ReferenceEquals(source,connected)||!CanChange)return;
                        foreach(var entry in chosenLines)entry.Value.IsChecked=entry.Key==key;
                        box.BringIntoView();
                        box.Focus();
                    });
                    quickSelect=pick;
                    pick.Name="AssignmentSelect"+key;
                    pick.HorizontalAlignment=HorizontalAlignment.Left;
                    panel.Put(pick.Pad(0,10));
                }
                body.Put(Card(panel,15).Pad(0,0,0,10));
            }
        }
        if(!seen&&filesOnly)body.Put(BoxedInfo(L("Доступ USB отключён. История доступна локально.",
            "USB access is disabled. Local history is available."),"phoneCable"));
        else if(!seen&&trustPaused)body.Put(BoxedInfo(L("Связь по USB приостановлена. Можно посмотреть локальную историю.",
            "USB communication is paused. You can review local history."),"phoneCable"));
        else if(!seen&&adapterUncertain&&Connected)body.Put(BoxedInfo(L("Прошлые данные могли устареть. Сначала прочитайте устройство по USB.",
            "Previous information may be stale. Read the device over USB first."),"phoneCable"));
        else if(!seen&&Connected)body.Put(BoxedInfo(L("Устройство подключено. Распознанных линий нет. Проверьте активные SIM и обновите данные.",
            "Device connected. No lines were identified. Check active SIMs and refresh."),"phoneCable"));
        else if(!seen)body.Put(BoxedInfo(L("Для сверки разблокируйте устройство, подключите его по USB и прочитайте SIM. Историю CarrierSIM можно посмотреть без подключения.",
                                      "Unlock the device, connect it via USB and read the SIM details to compare profiles. You can view CarrierSIM history without a device."),"phoneCable").Pad(0,0,0,12));
        else if(ConnectedTablet)body.Put(BoxedInfo(L("На iPad здесь доступна сверка. Сброс привязки отключён. Для возврата отдельно проверяются исходная запись и пакет этой сборки.","This iPad view compares profiles. Assignment reset is disabled. Restoring requires a separate check of the original record and a package for this build.")));
        else if(canPick)body.Put(Body(L("Выбор SIM меняет только галочки. Каждую операцию нужно подтвердить отдельно. Сброс IPCC не подтверждает снятие AirLift. Прежний профиль может вернуться.",
                             "Selecting a SIM only changes the checkboxes. Each operation requires separate confirmation. An IPCC reset does not confirm AirLift removal. The previous profile may reappear."),13.5));
        if(seen&&source!=null&&Reviewing())
        {
            var preview=Btn(L("Сводка для 4PDA…","Preview summary…"),()=>{
                if(!Reviewing()||!sheet.Owns(body))return;
                ShowAssignmentSummary(source);
            },"copy");
            preview.Name="AssignmentsPreview";
            preview.HorizontalAlignment=HorizontalAlignment.Left;
            body.Put(preview.Pad(0,12));
        }
        var usb=Btn("Прочитать по USB",async ()=>{
            if(!Reviewing()||!sheet.Owns(body))return;
            sheet.Hide();
            await ReadPhone(false);
            if(!sheet.Active&&current==Section.Recovery&&!busy&&!closing&&!waitingForClose&&!closed&&!writing&&!filesOnly&&!trustPaused&&Connected&&!adapterUncertain)ShowAssignments();
        },"refresh","Primary");
        usb.IsEnabled=Reviewing();
        usb.Name="AssignmentsRead";
        sheet.ShowContent(L("Сверка привязок","Check assignments"),body,
            [AssignmentReportButton(),Btn("Закрыть",sheet.Dismiss),usb],"compare",688);
    }
}
