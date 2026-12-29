using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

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
        if(line.CatalogSource is not ("firmware" or "local")||line.CatalogProfile.Length==0||
           string.IsNullOrWhiteSpace(line.Profile))
            return L("Сравнение недоступно","Comparison unavailable");
        return line.CatalogMatch switch
        {
            "different"=>L("Другой профиль","Different profile"),
            "same"=>L("Имя и версия совпадают с каталогом","Name and version match the catalog"),
            "older"=>L("На устройстве более ранняя версия","Earlier version on device"),
            "newer"=>L("На устройстве более новая версия","Later version on device"),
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
                        "iOS reports the active profile, but not which app set it. A match with the catalog does not rule out an assignment."),14).Pad(0,0,0,12));
        bool seen=false,canPick=false;
        if(Connected&&source!=null&&!adapterUncertain)
        {
            foreach(var key in Slots)
            {
                if(!source.Lines.TryGetValue(key,out var line)||!(line.Usable||line.Identified==true))continue;
                seen=true;
                var panel=Stack();
                var head=panel.Put(Cols(0,-1));
                head.Put(CarrierMark(line,true).Pad(0,1,11));
                head.Put(Stack(Text(Slot(key)+"   ·   "+line.DisplayName,16,"Ink",true,true),
                    Text(AssignmentFinding(line),13.5,line.CatalogMatch=="different"?"Warning":"Secondary",true,true).Pad(0,2)),1);
                var catalog=line.CatalogSource switch{
                    "firmware"=>L("Каталог этой сборки","Catalog for this build"),
                    "local"=>L("Локальная справка","Local reference"),
                    _=>L("Каталог","Catalog")};
                void Fact(string title,string value)
                {
                    var pair=panel.Put(Cols(-2,-3).Pad(0,6));
                    pair.Put(Body(title,13.5,"Secondary"));
                    pair.Put(Text(value,13.5,"Ink",true,true),1);
                }
                Fact(L("На устройстве · USB","On device · USB"),string.IsNullOrWhiteSpace(line.Profile)?
                    L("Имя не прочитано","Could not read the name"):line.Now);
                Fact(catalog,line.CatalogProfile.Length>0?(line.CatalogProfile+" "+line.CatalogVersion).Trim():
                     L("Нет однозначного соответствия","No single match"));
                if(line.Original.Length>0)Fact(L("Запись в Data","Local record"),line.Original);
                bool pending=line.HistoryState=="pending";
                if(pending)
                    panel.Put(Body(L("Исход предыдущей операции неизвестен. Обновите данные по USB перед новым действием.",
                                     "The previous result is unknown. Refresh over USB before another action."),13,"Warning").Pad(0,6));
                if(!pending&&CanChange&&!ConnectedTablet&&line.Usable&&chosenLines.ContainsKey(key))
                {
                    canPick=true;
                    var pick=Btn(L("Выбрать только ","Select only ")+Slot(key),()=>{
                        if(!sheet.Owns(body)||!ReferenceEquals(source,connected)||!CanChange||ConnectedTablet||
                           current!=Section.Recovery||!ReferenceEquals(source.Lines.GetValueOrDefault(key),line)||
                           !chosenLines.TryGetValue(key,out var box))return;
                        // The modal disables its owner. Only inspect the live checkbox after dismissal.
                        sheet.Hide();
                        if(!box.IsEnabled||!ReferenceEquals(source,connected)||!CanChange)return;
                        foreach(var entry in chosenLines)entry.Value.IsChecked=entry.Key==key;
                        box.BringIntoView();
                        box.Focus();
                    });
                    pick.Name="AssignmentSelect"+key;
                    pick.HorizontalAlignment=HorizontalAlignment.Left;
                    panel.Put(pick.Pad(0,10));
                }
                body.Put(Card(panel,15).Pad(0,0,0,10));
            }
        }
        if(!seen)body.Put(BoxedInfo(L("Для сверки разблокируйте устройство, подключите его по USB и прочитайте SIM. Историю CarrierSIM можно посмотреть без подключения.",
                                      "For a comparison, unlock and connect the device via USB, then read the SIMs. You can view CarrierSIM history without a device."),"phoneCable").Pad(0,0,0,12));
        else if(ConnectedTablet)body.Put(BoxedInfo(L("На iPad доступна только сверка. Сброс привязки отключён.","On iPad you can compare profiles only. Assignment reset is disabled.")));
        else if(canPick)body.Put(Body(L("Выбор SIM меняет только галочки. Для сброса нажмите «Сбросить…» и проверьте линию перед подтверждением. Старые привязки CarrierSIM могут сохраниться.",
                             "Selecting a SIM only changes the checkboxes. To reset, choose Reset… and check the line before confirming. Older CarrierSIM assignments may remain."),13.5));
        var usb=Btn("Прочитать по USB",async ()=>{
            if(!sheet.Owns(body)||busy||closing||current!=Section.Recovery||trustPaused||filesOnly)return;
            sheet.Hide();
            await ReadPhone(false);
            if(!sheet.Active&&current==Section.Recovery&&!busy&&!closing&&Connected&&!adapterUncertain)ShowAssignments();
        },"refresh","Primary");
        usb.IsEnabled=ready&&!filesOnly&&!trustPaused&&!waitingForClose&&!busy;
        usb.Name="AssignmentsRead";
        sheet.ShowContent(L("Сверка привязок","Check assignments"),body,
            [AssignmentReportButton(),Btn("Закрыть",sheet.Dismiss),usb],"compare",688);
    }
}
