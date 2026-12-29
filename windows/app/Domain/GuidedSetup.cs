namespace CarrierSelector;

// Only data from the currently connected device can become a selection.
// The guide explains why to compare a file. It cannot grant eligibility.
internal enum SetupGoal { Wifi, FiveG, Both, Tether, Data }
internal sealed record SetupOption(ProfileRow Row,string Why,string Risk,GuideFile? Evidence,bool Reference);
internal sealed record SetupExclusion(string Key,string Reason);
internal sealed record SetupSession(string Session,string Context,string Handle,Firmware Firmware,string Slot,SimLine Line)
{
    internal static SetupSession? Capture(CatalogData? data,string slot)=>
        data is {Ready:true,Summary:not null,Target:{} target,Handle.Length:>0}&&
        data.Lines.TryGetValue(slot,out var line)&&line.Usable
            ? new(data.Session,data.Context,data.Handle,target,slot,line) : null;
}

internal sealed record SetupBaseline(ProfileRow? Row,GuideFile? File,bool Ambiguous)
{
    // The device reports the carrier name and version, not a local catalog id.
    // An ambiguous pair may not fall back to the example for the same name.
    internal static SetupBaseline Resolve(SetupSession session,IEnumerable<ProfileRow> rows)
    {
        var line=session.Line;
        if(string.IsNullOrWhiteSpace(line.Profile)||string.IsNullOrWhiteSpace(line.Version))return new(null,null,false);
        var choices=rows.Where(r=>r.Name==line.Profile&&r.Version==line.Version).Take(2).ToArray();
        if(choices.Length>1)return new(null,null,true);
        var row=choices.SingleOrDefault();
        return new(row,GuidedSetup.Evidence(row,session.Firmware,line.Profile,line.Version),false);
    }
}

internal static class GuidedSetup
{
    internal static GuideOperator? Network(SimLine line)=>Handbook.Manual.ById(OperatorIdentity.Line(line));
    internal static string Title(SetupGoal goal)=>goal switch
    {
        SetupGoal.Wifi=>"Звонки по Wi-Fi",SetupGoal.FiveG=>"Выбор 5G",
        SetupGoal.Both=>"Wi-Fi и 5G",SetupGoal.Tether=>"Режим модема",_=>"Мобильный интернет"
    };
    internal static string Explain(SetupGoal goal)=>goal switch
    {
        SetupGoal.Wifi=>"Для вызовов по Wi-Fi нужна поддержка оператора и регистрация этой линии в сети Wi-Fi Calling.",
        SetupGoal.FiveG=>"Пункт 5G в меню не подтверждает подключение к сети. Нужны подходящие частоты, тариф и покрытие.",
        SetupGoal.Both=>"Для звонков нужна регистрация у оператора. Пункт 5G в меню не гарантирует подключение к сети.",
        SetupGoal.Tether=>"Сравните APN для раздачи с данными оператора. Тариф должен разрешать режим модема.",
        _=>"Проверьте APN у оператора. Неподходящий адрес может оставить устройство без мобильного интернета."
    };
    // Keep the entry point, back navigation and possible plan choices
    // consistent. A menu flag in a carrier file is not a hardware feature.
    internal static bool Allows(Firmware t,SetupGoal goal)=>goal switch
    {
        SetupGoal.Wifi=>!t.Tablet,
        SetupGoal.Both=>!t.Tablet&&NetworkGuide.For(t.Product)!=RadioClass.LteOnly,
        SetupGoal.FiveG=>NetworkGuide.For(t.Product)!=RadioClass.LteOnly,
        SetupGoal.Tether=>true,
        SetupGoal.Data=>t.Tablet,
        _=>false
    };
    internal static string[] Fields(Firmware t,SetupGoal goal)
    {
        if(!Allows(t,goal))return [];
        if(NetworkGuide.For(t.Product)==RadioClass.LteOnly)return ["APN интернета","Режим модема"];
        if(!t.Tablet&&goal==SetupGoal.FiveG)
            return ["Выбор 5G в меню","5G Авто по умолчанию","5G по умолчанию","VoWiFi в роуминге","Приоритет звонков","APN интернета","Режим модема"];
        return BasicFields(goal);
    }
    static string[] BasicFields(SetupGoal goal)=>goal switch
    {
        SetupGoal.Wifi=>["VoWiFi без проверки услуги","Приоритет звонков","VoWiFi в роуминге","SMS через IMS в Wi-Fi","Режим модема"],
        SetupGoal.FiveG=>["Выбор 5G в меню","5G Авто по умолчанию","5G по умолчанию","APN интернета","Режим модема"],
        SetupGoal.Both=>["VoWiFi без проверки услуги","Приоритет звонков","VoWiFi в роуминге","Выбор 5G в меню","5G Авто по умолчанию","Режим модема"],
        _=>["APN интернета","Режим модема","Выбор 5G в меню","5G Авто по умолчанию"]
    };
    internal static string FieldTitle(string key)=>key switch
    {
        "VoWiFi без проверки услуги"=>"Проверка услуги VoWiFi",
        "5G Авто по умолчанию"=>"Автовыбор 5G",
        "SMS через IMS в Wi-Fi"=>"SMS через Wi-Fi",
        "APN интернета"=>"APN интернета",_=>key
    };
    internal enum Match { Unknown, Same, Different }
    // Compare explicit file settings. Two missing values do not prove that
    // the service will behave identically, even when both files are verified.
    internal static Match Compare(string field,GuideFile? current,GuideFile? next)
    {
        if(current==null||next==null)return Match.Unknown;
        bool Known(GuideFile f,string value)=>field switch
        {
            Handbook.Server=>value==Handbook.Absent||value!=Handbook.Hidden&&Handbook.HasServer(value),
            "Приоритет звонков" or "Приоритет в роуминге"=>value is "Wi-Fi" or "Сотовая сеть",
            "APN интернета" or "Режим модема"=>SetupBenefits.AccessPoint(f,field)!=null,
            _=>value is "Включено" or "Выключено"
        };
        var a=current.Field(field);
        var b=next.Field(field);
        if(!Known(current,a)||!Known(next,b))return Match.Unknown;
        if(field is "Режим модема" or "APN интернета"&&
           string.Equals(SetupBenefits.AccessPoint(current,field),SetupBenefits.AccessPoint(next,field),StringComparison.OrdinalIgnoreCase)&&
           (a.EndsWith(" · нет флага правки",StringComparison.Ordinal)||b.EndsWith(" · нет флага правки",StringComparison.Ordinal)))
            return Match.Unknown;
        return string.Equals(a,b,StringComparison.OrdinalIgnoreCase)?Match.Same:Match.Different;
    }

    // Descriptive context must not alter eligibility, equality or recommendations.
    internal static string ShownValue(GuideFile? data,string field)
    {
        if(data==null)return "Нет файла";
        var reading=FieldReading.For(data,field);
        if(reading.Direct)return Value(data,field);
        if(field=="VoWiFi без проверки услуги"&&reading.Indirect)
        {
            string note=reading.Value switch {
                "Включено" or "Выключено"=>EntitlementLabel(reading.Value),
                _=>reading.Value
            };
            return reading.Source+" · "+note;
        }
        if(reading.Kind==ReadingSource.Unavailable&&data.Field(field)=="Неизвестно")
            return Value(data,field);
        return reading.Display;
    }

    static string EntitlementLabel(string state)=>state=="Включено"
        ?"Флаг «без проверки» включён":"Флаг «без проверки» выключен";

    internal static string Value(GuideFile? data,string field)
    {
        if(data==null)return "Нет файла";
        string raw=data.Field(field);
        if(field=="VoWiFi без проверки услуги")return raw switch
        {
            "Включено" or "Выключено"=>EntitlementLabel(raw),
            _=>"Нет явной настройки"
        };
        return raw switch
        {
            "Нет данных" or "Не задан" or ""=>"Не указано",
            "IMS" when field is "Приоритет звонков" or "Приоритет в роуминге"=>"IMS · выбор сети не указан",
            "Неизвестно"=>"Не распознано",
            "Включено" when field=="Выбор 5G в меню"=>"Показать",
            "Выключено" when field=="Выбор 5G в меню"=>"Скрыть",
            _=>raw
        };
    }

    // A match is only about the APN strings. It says nothing about the plan,
    // credentials, the ability to edit the fields, or actual service.
    internal static string ModemCheck(GuideOperator? op,GuideFile? file,Firmware target,LineConditions where=default)
    {
        if(target.Tablet||op==null||Handbook.Manual.Advice(op.Id) is not {} tips)return "";
        string limitation=tips.Limitation(op,target,where);
        if(limitation!="")return limitation;
        if(file==null)return tips.Scope;
        var matches=new List<string>();
        var changes=new List<string>();
        var unknown=new List<string>();
        void Compare(string field,string label,string? expected)
        {
            if(expected==null)return;
            string? value=SetupBenefits.AccessPoint(file,field);
            if(value==null)
                unknown.Add(label);
            else if(expected.Equals(value,StringComparison.OrdinalIgnoreCase))matches.Add(label);
            else changes.Add(label);
        }
        Compare("APN интернета","интернета",tips.Cellular);
        Compare("Режим модема","раздачи",tips.Modem);
        var facts=new List<string>();
        if(changes.Count==2&&tips.Cellular==tips.Modem)
            facts.Add("В инструкции для интернета и раздачи указан другой APN — "+tips.Cellular+".");
        else foreach(var item in changes)
            facts.Add("В инструкции для "+item+" указан другой APN — "+(item=="раздачи"?tips.Modem:tips.Cellular)+".");
        if(matches.Count>0)facts.Add("APN для "+string.Join(" и ",matches)+" совпадает с инструкцией. Проверьте остальные поля.");
        if(unknown.Count>0)facts.Add("В файле не удалось определить APN для "+string.Join(" и ",unknown)+".");
        facts.Add(tips.Scope);
        return string.Join(" ",facts);
    }

    // Only documented comparisons, never infer a recommendation for an MVNO
    // from a shared parent network. A versioned choice must match literally.
    internal static string[] Keys(string id,SetupGoal goal)=> (id,goal) switch
    {
        ("mts",SetupGoal.Wifi)=>["Vodafone_tr","Vodafone_ro","Telia_dk@68.0"],
        ("mts",SetupGoal.Both or SetupGoal.FiveG)=>["Vodafone_ro"],
        ("t2",SetupGoal.Wifi)=>["MTN_cy","MobiCom_mn","Vodafone_hu"],
        ("mega",SetupGoal.Wifi)=>["MTN_cy","MobiCom_mn","Ncell_np"],
        ("beeline",SetupGoal.Wifi)=>["MobiCom_mn","MTN_cy","Vodafone_hu"],
        ("t2" or "mega" or "beeline",SetupGoal.Both or SetupGoal.FiveG)=>["MTN_cy","Vodafone_hu"],
        ("t2" or "mega" or "beeline",SetupGoal.Tether)=>["MTN_cy","Vodafone_hu"],
        ("yota",SetupGoal.FiveG)=>["MTN_cy"],
        ("mtsby",SetupGoal.FiveG)=>["Telia_dk","Vodafone_hu"],
        ("mtsby",SetupGoal.Wifi)=>["Vodafone_hu","Vodafone_tr"],
        ("life",SetupGoal.FiveG)=>["MTS_ua","MTN_cy"],
        _=>[]
    };

    internal static GuideFile? Evidence(ProfileRow? row,Firmware target,string name,string version)
    {
        if(string.IsNullOrEmpty(name)||string.IsNullOrEmpty(version)||
           row!=null&&(row.Name!=name||row.Version!=version||row.State is "checking" or "error"))return null;
        if(row is {CanCompare:true}&&row.Data.Features.Count>0)
            return GuideFile.From(row);
        // A SIM reports a name/version, not the path of a bundled donor.
        // Use the firmware example only, never infer a portable file.
        if(row?.Data.Source=="app")return null;
        return Handbook.Reference(target)?.Selected(name+"@"+version);
    }

    internal static string ReferenceOrigin(Firmware target)=>Handbook.Reference(target)?.Match is {} match
        ? $"Файлы совпали с образцом из {match.SourceLabel}."
        : "Встроенный пример этой сборки.";

    internal static string VoicePreference(ProfileRow? row,Firmware target,SimLine line)
    {
        if(target.Tablet)return "";
        const string unknown="Для этой версии нет точных данных о приоритете звонков.";
        if(row!=null&&(row.Name!=line.Profile||row.Version!=line.Version||row.State is "checking" or "error"))return unknown;
        var source=Evidence(row,target,line.Profile,line.Version);
        if(source==null)return unknown;
        bool file=row is {CanCompare:true}&&row.Data.Features.Count>0;
        string origin=!file?ReferenceOrigin(target)+" ":
            row!.Preview?"Сведения из прошивки Apple. ":
            row.Bundled?"Комплектный пакет. ":"Проверенный пакет на ПК. ";
        string home=source.Field("Приоритет звонков") switch
        {
            "Wi-Fi"=>"При подходящих условиях предпочтителен Wi-Fi. Выбор зависит от сети.",
            "IMS"=>"Указано IMS. Это не означает приоритета Wi-Fi или LTE.",
            "Сотовая сеть"=>"Предпочтительна сотовая сеть. При хорошем сигнале вызовы могут идти через неё.",
            "Не задан"=>"Явный приоритет звонков не задан. Выбор зависит от сети и устройства.",
            _=>""
        };
        string flight=GuideFile.AirplaneNote(source.AirplaneCalls,false) is {} note?" "+note:"";
        // The preference and the permission are separate carrier fields.
        // Some profiles explicitly prefer Wi-Fi but disable it while away.
        var pref=source.Field("Приоритет в роуминге");
        string away=source.Field("VoWiFi в роуминге") switch
        {
            "Выключено"=>" В профиле отключены звонки по Wi-Fi в роуминге.",
            "Включено" when pref=="Wi-Fi"&&source.Field("Приоритет звонков")!=pref=>
                " В роуминге предпочтителен Wi-Fi.",
            "Включено" when pref=="Сотовая сеть"&&source.Field("Приоритет звонков")!=pref=>
                " В роуминге предпочтительна сотовая сеть.",
            "Включено"=>"",
            _ when pref is "Wi-Fi" or "Сотовая сеть"=>
                " В файле задан приоритет для поездок, разрешение на звонки по Wi-Fi в роуминге не указано.",
            _=>""
        };
        if(home.Length==0)return away.Length+flight.Length==0?unknown:origin+unknown+away+flight;
        return origin+home+away+flight;
    }

    internal static ChangeNote[] Notices(SetupSession session,GuideFile? before,GuideFile after,string risk)
    {
        var firmware=session.Firmware;
        var notes=before==null?[]:PlanReview.Check(new ProfileComparison(before,after,tablet:firmware.Tablet).Groups,firmware.Tablet,NetworkGuide.For(firmware.Product));

        // For this combination the actual bundle answers the roaming question.
        // Never repeat the static guide's example over a different release.
        if(!firmware.Tablet&&Network(session.Line)?.Id=="mts"&&after.Name=="Vodafone_ro")
        {
            if(after.Field("VoWiFi в роуминге")=="Выключено"&&!notes.Any(n=>n.Key=="roaming-off"))
                notes=[new("roaming-off","В выбранном профиле отключены звонки по Wi-Fi в роуминге.",true),..notes];
            risk="Если звонки по Wi-Fi уже работают за границей, разумнее сохранить рабочий профиль.";
        }
        var extra=new ChangeNote("operator",risk,true);
        return notes.FirstOrDefault()?.Attention==true?[..notes,extra]:[extra,..notes];
    }

    internal static IReadOnlyList<SetupOption> Options(SetupSession session,SetupGoal goal,IEnumerable<ProfileRow> rows)=>
        Options(session,goal,rows,out _,out _);
    internal static IReadOnlyList<SetupOption> Options(SetupSession session,SetupGoal goal,IEnumerable<ProfileRow> rows,
        out List<string> ambiguous,out List<SetupExclusion> excluded)
    {
        ambiguous=[];
        excluded=[];
        var line=session.Line;
        var network=Network(line);
        bool tablet=session.Firmware.Tablet;
        if(network==null||network.Id=="other"||!Allows(session.Firmware,goal))return [];
        var matching=rows.Where(r=>r.Data.Eligible&&!r.Current&&r.Name!=line.Profile&&r.Name!=network.Native&&
                (r.Available||r.CanFetch)&&(!tablet||!r.Bundled&&r.Data.Source=="apple")).ToArray();
        var output=new List<SetupOption>();
        foreach(string key in Keys(network.Id,goal==SetupGoal.Data?SetupGoal.Tether:goal))
        {
            var choice=network.Choices.FirstOrDefault(c=>c.Key==key);
            if(choice==null)continue;
            // A guide key is a human label, never a physical package id.
            // Do not guess by cache status, order, or fallback to an older file.
            var matches=matching.Where(r=>key==r.Name+"@"+r.Version||key==r.Name&&!r.Bundled)
                .OrderByDescending(r=>r.Sortable,StringComparer.Ordinal).Take(2).ToArray();
            if(matches.Length==0)continue;
            var row=matches[0];
            if(matches.Length==2&&row.Sortable==matches[1].Sortable)
            {
                ambiguous.Add(row.Caption);
                continue;
            }
            if(output.Any(x=>x.Row.Key==row.Key))continue;
            if(row.Data.IncomingNotice(network.Id,tablet) is {} warning)
            {
                excluded.Add(new(row.Key,$"Мастер исключил {row.Caption}. {warning}"));
                continue;
            }
            var file=Evidence(row,session.Firmware,row.Name,row.Version);
            // Never promise a requested capability when the matching file
            // explicitly disables it, even if an old guide named the operator.
            if(goal is SetupGoal.FiveG or SetupGoal.Both&&file?.Field("Выбор 5G в меню")=="Выключено")
            {
                excluded.Add(new(row.Key,$"Мастер исключил {row.Caption}. В параметрах профиля отключён выбор 5G в меню."));
                continue;
            }
            // EnableWiFiCallingWithoutEntitlement only controls the service
            // check. A required check is not an explicit ban on Wi-Fi calling.
            bool reference=file!=null&&(!row.CanCompare||row.Data.Features.Count==0);
            string why=tablet
                ?"Сравните параметры мобильных данных для iPad."
                :SetupFacts.Voice(file);
            string risk=SetupFacts.Risk(network,file,tablet);
            output.Add(new(row,why,risk,file,reference));
        }
        return output;
    }
}
