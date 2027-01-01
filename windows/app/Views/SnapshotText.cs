using System.Globalization;
using static CarrierSelector.Locale;
namespace CarrierSelector;

// Translate only on presentation. No translated field, user text, USB identifier
// or path is accepted from a file, or sent to the clipboard.
internal static class SnapshotText
{
    internal static string Mark(SnapshotMark mark)=>mark switch
    {
        SnapshotMark.Earlier=>Choose("Из прежней версии","Earlier version"),
        SnapshotMark.BeforeUpdate=>Choose("До обновления ОС","Before OS update"),
        SnapshotMark.AfterUpdate=>Choose("После обновления ОС","After OS update"),
        SnapshotMark.BeforeChange=>Choose("До смены профиля","Before profile change"),
        SnapshotMark.AfterChange=>Choose("После смены профиля","After profile change"),
        SnapshotMark.BeforeReturn=>Choose("До возврата","Before restoring"),
        SnapshotMark.AfterReturn=>Choose("После возврата","After restoring"),
        SnapshotMark.Check=>Choose("Контрольное чтение","Follow-up"),
        _=>Choose("Состояние SIM","SIM status")
    };
    internal static string Title(SnapshotEntry e)=>e.Id==0?Choose("Последнее чтение по USB","Last USB read"):Mark(e.Mark);
    internal static string When(SnapshotEntry e)=>e.Seen.Taken.ToLocalTime().ToString("dd.MM.yyyy · HH:mm:ss",CultureInfo.InvariantCulture);
    internal static string System(SnapshotEntry e)=>Locale.Display(e.Seen.Model)+" · "+Locale.Display(e.Seen.SystemLabel)+
        (e.Seen.Build==""?Choose(" · сборка не подтверждена"," · unconfirmed build"):"");
    internal static string Network(WatchedProfile l)=>l.Network==""?Choose("Оператор не определён","Unknown network"):Display(l.Operator);
    internal static string Identity(WatchedProfile l)=>$"SIM {l.Slot} · {Network(l)}";
    internal static string Profile(WatchedProfile? l)=>l switch
    {
        null=>"—",
        {Profile:""}=>Choose("Профиль не распознан","Unrecognised profile"),
        {Version:""}=>l.Profile+Choose(" · версия неизвестна"," · version unknown"),
        _=>l.Profile+" "+l.Version
    };
    internal static string Name(SnapshotPair p)=>p switch
    {
        {Old:{} a, New:{} b} when a.Network!=b.Network=>Identity(a)+" → "+Identity(b),
        {Moved:true}=>$"SIM {p.Old!.Slot} → SIM {p.New!.Slot} · {Network(p.New)}",
        _=>Identity((p.New??p.Old)!)
    };
    internal static string Change(SnapshotPair p,SnapshotDiff diff)
    {
        if(!p.Paired)
        {
            if(p.Old==null)return diff.Left==null?Choose("Сведения о линии","Line details"):
                Choose("Во втором снимке · пара не установлена","Second reading · no match");
            return diff.Right==null?Choose("Сохранённое наблюдение","Saved observation"):
                Choose("В первом снимке · нет пары во втором","First reading · no match in second");
        }
        if(p.ChangedName)return Choose("Другой профиль","Different profile");
        if(p.ChangedVersion)return Choose("Изменилась версия профиля","Profile version changed");
        if(!p.SameProfile)return Choose("Сравнение неполное","Incomplete comparison");
        return Choose("Название и версия совпадают","Same name and version");
    }
    internal static string Value(SnapshotPair p)=>p.Paired&& !p.SameProfile?Profile(p.Old)+"  →  "+Profile(p.New):Profile(p.New??p.Old);
    internal static string Link(SnapshotPair p)=>p.Link switch
    {
        SnapshotLink.Manual=>Choose("Пара выбрана вручную","Paired manually"),
        SnapshotLink.Suggested=>Choose("Оператор совпадает · проверьте SIM","Same network · confirm the SIM"),
        _=>Choose("Без сопоставления","Not paired")
    };
    internal static string Catalog(SnapshotContext? context)=>context is not {CatalogName.Length:>0} c?
        Choose("Сведений нет","Not observed"):
        (c.LocalCatalog?Choose("Локальная копия","Local copy"):Choose("Каталог ОС","OS catalog"))+
        " · "+c.CatalogName+" "+(c.CatalogVersion==""?Choose("· версия неизвестна","· version unknown"):c.CatalogVersion);
    internal static string FileStatus(SnapshotPair p)
    {
        if(!p.CanCompareFiles)
            return p.OldContext?.Local!=null||p.NewContext?.Local!=null?
                Choose("Для сравнения файлов нужна вторая проверенная копия.","File comparison needs a second verified copy."):
                Choose("Файлы для этой пары не сверялись.","No verified file comparison.");
        int n=p.Changes().Length;
        return n==0?Choose("Проверенные файлы в кеше совпадают.","Verified cache files match."):
            Choose("Различий в проверенных файлах кеша","Changes in verified cache files")+" · "+n;
    }
    internal static string OffPlan(SnapshotPair p)=>p.Link==SnapshotLink.Suggested?
        Choose("Возможно, изменилась линия вне плана. Сверьте пару вручную.","A line outside the plan may have changed. Check the pairing."):
        Choose("Изменение вне плана по выбранной паре. Причина неизвестна.","This pair changed outside the plan. The cause is unknown.");
    internal static string Hint(SnapshotDiff d)
    {
        if(d.Left==null||d.Right==null)return Choose("Сохраните чтение до изменения. После него прочитайте устройство снова.",
            "Save a reading before the change. Read the device again afterwards.");
        if(d.DifferentDevice)return Choose("Другая модель. Снимки показаны отдельно.","Different models. Readings are shown separately.");
        if(d.Pairs.Any(p=>p.Outside))return Choose("Сначала проверьте линию вне плана и повторите чтение. Ничего не устанавливайте.",
            "Check the line outside the plan and read again before making any changes.");
        if(d.Unpaired)return Choose("Сопоставьте линии вручную, если уверены. Пропуск строки не означает удаления SIM.",
            "Pair only lines you recognise. A missing row does not mean a SIM was deleted.");
        if(d.Pairs.Any(p=>!p.Old!.Known||!p.New!.Known))return Choose("Повторите чтение. Нет точной версии или имени профиля.",
            "Read again. A profile name or version is missing.");
        if(d.Pairs.Any(p=>p.ChangedName||p.ChangedVersion||p.Changes().Length>0))
            return Choose("Сравните настройки. Изменение файла само по себе не подтверждает работу услуги.",
                "Compare settings. A file change alone does not confirm service.");
        return Choose("Если связь работает, можно оставить всё как есть.","If service works, no changes are needed.");
    }

    internal static readonly (string Ru,string En)[] Fields=[
        ("Wi-Fi-звонки без проверки услуги","Wi-Fi calling without entitlement check"),
        ("VoLTE по умолчанию","VoLTE by default"),("SMS через IMS по Wi-Fi","SMS over IMS on Wi-Fi"),
        ("SMS через IMS в LTE","SMS over IMS on LTE"),("Режим модема · APN","Personal Hotspot APN"),
        ("Интернет · APN","Internet APN"),("Wi-Fi-звонки в роуминге","Wi-Fi calling when roaming"),
        ("5G по умолчанию","5G by default"),("Переключатель 5G","5G switch"),
        ("Приоритет звонков","Calling preference"),("Приоритет в роуминге","Roaming preference")
    ];
    internal static string Fact(int code)=>code switch
    {
        1=>Choose("Включено","On"),2=>Choose("Выключено","Off"),
        3=>Choose("Задан · редактируется","Set · editable"),4=>Choose("Задан · фиксирован","Set · fixed"),
        5=>Choose("Задан · возможность правки неизвестна","Set · editing unknown"),
        6=>"Wi-Fi",7=>Choose("Сотовая сеть","Cellular"),8=>"IMS",
        _=>Choose("Нет подтверждения","Unconfirmed")
    };
    internal static IEnumerable<string> Explain(SnapshotPair pair,bool tablet)
    {
        for(int i=0;i<Fields.Length;i++)
        {
            if(!ReleaseFocus.VisibleField(i,tablet))continue;
            var (ru,en)=Fields[i];
            var left=pair.OldContext?.Local?.Facts[i]??0;
            var right=pair.NewContext?.Local?.Facts[i]??0;
            string values=pair.Paired?Fact(left)+" → "+Fact(right):Fact(pair.New==null?left:right);
            yield return Choose(ru,en)+" · "+values;
        }
    }

    // Only the two saved observations are summarised. No device handle, file
    // names or hashes, paths, subscription labels or diagnostic logs.
    internal static string Summary(SnapshotDiff diff)
    {
        List<string> text=[Choose("CarrierPrism · сравнение SIM","CarrierPrism · SIM comparison")];
        foreach(var entry in new[]{diff.Left,diff.Right})
            if(entry!=null)text.Add(Title(entry)+" · "+System(entry)+" · "+When(entry));
        if(diff.DifferentDevice)text.Add(Choose("Модели различаются.","Different models."));
        if(diff.Incomplete)text.Add(Choose("Есть неполное чтение или старый формат.","Partial or legacy reading."));
        if(diff.OutOfOrder)text.Add(Choose("Даты не подтверждают порядок.","Dates do not confirm the order."));
        foreach(var row in diff.Pairs)
        {
            text.Add(Name(row)+" · "+Value(row));
            text.Add(Link(row)+" · "+Change(row,diff));
            if(row.Outside)text.Add(OffPlan(row));
            if(row.CatalogChanged)text.Add(Choose("Изменился каталог ОС.","OS catalog changed."));
            if(row.CanCompareFiles)text.Add(FileStatus(row));
        }
        text.Add(Choose("Снимки не подтверждают снятие привязки и работу услуг.",
            "Readings do not confirm assignment removal or service availability."));
        return string.Join(Environment.NewLine,text);
    }
}
