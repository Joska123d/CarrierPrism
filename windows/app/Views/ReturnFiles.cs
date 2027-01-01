using System.Windows;
using System.Windows.Controls;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    ActionButton checkReturns=null!;

    static (string Text,string Tone) ReturnDetail(ReturnFact fact)=>fact.State switch
    {
        "record"=>(fact.Caption,"Ink"),
        "missing"=>("В Data нет исходной записи. При возврате программа проверит прежнюю историю.","Secondary"),
        "general"=>("Указан общий профиль. Оператора определить нельзя.","Warning"),
        "unreadable"=>("Запись не читается или относится к другой SIM. Сохраните Data.","Warning"),
        "changed"=>("Файл изменился во время проверки. Повторите чтение.","Warning"),
        "prepared"=>(fact.Caption+" · подпись и соответствие этой SIM проверены.","Good"),
        "listed"=>(fact.Caption+" есть в каталоге. При возврате может понадобиться интернет.","AccentInk"),
        "included"=>(fact.Caption+" · "+Locale.Choose(
            "Есть в комплекте CarrierPrism. Перед возвратом программа проверит файл и совместимость с SIM.",
            "Included with CarrierPrism. The app will check the file and SIM compatibility before restoring it."),"AccentInk"),
        "both"=>(fact.Caption+" · "+Locale.Choose(
            "Есть в прошивке и в комплекте. По имени и версии нельзя определить источник исходного пакета.",
            "Found in both the firmware and the included files. The name and version do not identify the original package’s source."),"Secondary"),
        "unconfirmed"=>("Копия не прошла проверку для этой SIM и сборки. Сохраните Data.","Warning"),
        "unchecked"=>("Для проверки нужна исходная запись.","Secondary"),
        "stored"=>(fact.Caption+" · файлы совпадают с записью для этого устройства.","Ink"),
        "legacy"=>("В старой точке нет данных об устройстве. Сохраните Data.","Warning"),
        "other"=>("Точка создана на другом устройстве или его не удалось подтвердить.","Warning"),
        "draft"=>(fact.Caption+" · есть незавершённое обновление. Сначала проверьте состояние обеих версий.","Warning"),
        "damaged"=>("Копию не удалось проверить. Сохраните Data и проверьте доступ к файлам.","Warning"),
        "interrupted"=>("Сохранение прервано. Оставьте всю папку Data на месте.","Warning"),
        "unsupported"=>("Формат неизвестен. Сохраните Data и проверьте обновления CarrierPrism.","Warning"),
        "tablet"=>("Откат обновления на iPad недоступен. Для возврата нужен точный исходный пакет.","Secondary"),
        _=>("Не найдено","Secondary")
    };

    static string? PackageCaution(ReturnLine row,SimLine line)
    {
        string L(string ru,string en)=>Locale.Choose(ru,en);
        if(line.HistoryState=="pending")
            return L("Сначала обновите данные по USB. Даже целый файл не подтверждает прошлую операцию.",
                "Refresh over USB first. Even an intact file cannot confirm a previous operation.");
        if(row.Point.State=="tablet")
            return row.Package.State=="listed"
                ?L("В каталоге iPadOS указана точная версия. Перед возвратом программа отдельно проверит подлинность пакета и совместимость с этой SIM.",
                   "The iPadOS catalog lists the exact version. Before a restore, the app will check the package signature and compatibility with this SIM.")
                :L("Для iPad нужен точный исходный пакет этой сборки. Другой версией его заменить нельзя.",
                   "An iPad needs the exact original package for this build. A different version cannot be substituted.");
        if(row.Package.State=="prepared"&&row.Package.Caption!=row.Baseline.Caption)
            return ConfirmationCheck.CompareVersions(row.Baseline.Version,row.Package.Version)==0
                ?L("Числа версий равны, но запись отличается. Точное совпадение не подтверждено.",
                   "The version numbers compare equal, but their labels differ. An exact match is unconfirmed.")
                :L("Для возврата сохранён более новый пакет того же оператора. Сверьте версию перед подтверждением.",
                   "A newer package for the same carrier is saved for restore. Check its version before confirming.");
        return null;
    }
    static void ReturnValue(Panel panel,string title,ReturnFact value,string empty)
    {
        var row=Cols(132,-1);
        var (label,tone)=ReturnDetail(value);
        var name=row.Put(Text(title,13.2,"Muted",false,true).Pad(0,0,10));
        name.VerticalAlignment=VerticalAlignment.Top;
        row.Put(Text(value.State=="absent"?empty:label,13.5,tone,value.State is "prepared" or "record",true),1);
        panel.Put(row.Pad(0,9,0,0));
    }

    async Task InspectReturns()
    {
        if(!CanChange||sheet.Active||operation!=""||current!=Section.Recovery)return;
        var owner=connected!;
        var unchanged=AssignmentReading.Capture(owner);
        var report=await Run<ReturnInventory>("return_files","Проверяем файлы для возврата",new{handle=owner.Handle});
        if(report==null||closing||!CanChange||sheet.Active||current!=Section.Recovery||
           !ReferenceEquals(connected,owner)||!unchanged())return;
        var body=Stack();
        body.Put(Body("Программа сверила SIM по USB и проверила файлы в Data. На устройстве ничего не изменилось.",14,"Secondary").Pad(0,0,0,12));
        var changes=report.Lines.Where(p=>p.Value.ChangedSince(owner.Lines[p.Key]))
            .OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>Slot(p.Key)).ToArray();
        if(changes.Length>0)
        {
            string reason="После чтения по USB "+(changes.Length==1?"изменилась запись":"изменились записи")+
                " в Data для "+string.Join(" и ",changes)+".";
            string reset=plan.Count>0?" План установки сброшен.":"";
            Disconnect("Нужна сверка",reason+reset+" Нажмите «Обновить», чтобы заново прочитать устройство.");
            recoverHeading.Text="Проверьте файлы для возврата";
            recoverSub.Text=deviceInfo;
            strip.Idle("Нужно обновить сведения об устройстве","Warning");
            body.Put(BoxedInfo(reason+reset+" Закройте окно и нажмите «Обновить».",
                "warning","Warning","WarningTint").Pad(0,0,0,12));
        }
        foreach(var (key,row) in report.Lines.OrderBy(x=>x.Key,StringComparer.Ordinal))
        {
            var line=owner.Lines[key];
            var content=Stack();
            var header=Cols(0,-1);
            header.Put(CarrierMark(line,true).Pad(0,0,12));
            header.Put(Stack(Text(Slot(key)+"   ·   "+line.DisplayName,15,"Ink",true,true),
                Text("Сейчас по USB   ·   "+line.Now,13.2,"Secondary",false,true).Pad(0,2)),1);
            content.Put(header);
            content.Put(Divider().Pad(0,13,0,2));
            ReturnValue(content,"Запись в Data",row.Baseline,"");
            ReturnValue(content,"Пакет возврата",row.Package,"Точная версия не найдена для этой сборки.");
            ReturnValue(content,"Точка отката",row.Point,"Предыдущее обновление не сохранено.");
            if(PackageCaution(row,line) is {} caution)
                content.Put(Body(caution,13.5,"Warning").Pad(0,10,0,0));
            if(row.Point.State=="stored")
            {
                string text=row.Point.Caption==line.Now
                    ?"Название и версия точки совпадают с текущими. По ним нельзя судить о совпадении всех настроек."
                    :row.Baseline.State=="record"&&row.Point.Caption!=row.Baseline.Caption
                        ?"Цели различаются. Возврат использует запись в Data. Откат относится к профилю до обновления."
                        :"Точка сохраняет профиль до обновления. Возможность отката проверяется отдельно.";
                content.Put(Body(text,13.5,"Secondary").Pad(0,10,0,0));
            }
            body.Put(Card(content,16,"Subtle",12,null).Pad(0,0,0,10));
        }
        body.Put(BoxedInfo("Снимок служит для сравнения и не содержит пакетов. Запись в Data может отличаться от заводских настроек. Перед записью программа снова проверит файлы и запросит подтверждение.","info"));
        sheet.ShowContent("Файлы для возврата",body,[Btn("Закрыть",sheet.Dismiss)],"restore",654);
    }
}
