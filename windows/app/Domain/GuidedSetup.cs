namespace CarrierSelector;

// Only data from the currently connected device can become a selection.
// The guide explains why to compare a file. It cannot grant eligibility.
internal enum SetupGoal { Wifi, FiveG, Both, Tether, Data }
internal sealed record SetupOption(ProfileRow Row,string Why,string Risk,GuideFile? Evidence,bool Reference);
internal sealed record SetupSession(string Session,string Context,string Handle,Firmware Firmware,string Slot,SimLine Line)
{
    internal static SetupSession? Capture(CatalogData? data,string slot)=>
        data is {Ready:true,Summary:not null,Target:{} target,Handle.Length:>0}&&
        data.Lines.TryGetValue(slot,out var line)&&line.Usable
            ? new(data.Session,data.Context,data.Handle,target,slot,line) : null;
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
        SetupGoal.Wifi=>"Приоритет Wi-Fi действует, только если звонки по Wi-Fi уже разрешены на этой линии.",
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
    internal static string Value(GuideFile? data,string field)
    {
        if(data==null)return "Нет файла";
        string raw=data.Field(field);
        if(field=="VoWiFi без проверки услуги")return raw switch
        {
            "Включено"=>"Флаг проверки отключён","Выключено"=>"Нужна проверка",
            _=>"Нет явной настройки"
        };
        return raw switch
        {
            "Нет данных" or "Не задан" or ""=>"Не указано",
            "Включено" when field=="Выбор 5G в меню"=>"Показать",
            "Выключено" when field=="Выбор 5G в меню"=>"Скрыть",
            _=>raw
        };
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
        if(row is {CanCompare:true}&&row.Data.Features.Count>0&&row.Name==name&&row.Version==version)
            return GuideFile.From(row);
        if(row?.State=="error"||string.IsNullOrEmpty(name)||string.IsNullOrEmpty(version))return null;
        return Handbook.Exact(target)?.Find(name+"@"+version);
    }

    internal static ChangeNote[] Notices(SetupSession session,GuideFile? before,GuideFile after,string risk)
    {
        var firmware=session.Firmware;
        var notes=before==null?[]:PlanReview.Check(new ProfileComparison(before,after).Groups,firmware.Tablet,NetworkGuide.For(firmware.Product));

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

    internal static IReadOnlyList<SetupOption> Options(SetupSession session,SetupGoal goal,IEnumerable<ProfileRow> rows)
    {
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
            var row=matching.Where(r=>key==r.Name+"@"+r.Version||key==r.Name&&!r.Bundled)
                .OrderByDescending(r=>System.Version.TryParse(r.Version,out var parsed)?parsed:null)
                .FirstOrDefault();
            if(row==null||output.Any(x=>x.Row.Key==row.Key))continue;
            var file=Evidence(row,session.Firmware,row.Name,row.Version);
            // Never promise a requested capability when the matching file
            // explicitly disables it, even if an old guide named the operator.
            if(goal is SetupGoal.FiveG or SetupGoal.Both&&file?.Field("Выбор 5G в меню")=="Выключено")continue;
            if(goal is SetupGoal.Wifi or SetupGoal.Both&&file?.Field("VoWiFi без проверки услуги")=="Выключено")continue;
            bool reference=file!=null&&(!row.Available||row.Data.Features.Count==0);
            string why=tablet
                ?"Пакет из каталога iPadOS для вашей модели. Сравните параметры мобильных данных."
                :choice.Benefit;
            string risk=tablet
                ?"Поддержка iPad экспериментальная. Проверьте APN и сохраните доступ к Wi-Fi для возврата."
                :network.Id=="mts"&&row.Name=="Vodafone_ro"?file?.Field("VoWiFi в роуминге") switch
                {
                    "Выключено"=>"В профиле отключены звонки по Wi-Fi в роуминге. Сверьте APN для интернета и раздачи.",
                    "Включено"=>"В профиле разрешены звонки по Wi-Fi в роуминге. Проверьте доступность и стоимость у оператора.",
                    _=>"Если важны звонки по Wi-Fi в роуминге, проверьте настройки этого пакета. Сверьте APN для интернета и раздачи."
                }:choice.Risk;
            output.Add(new(row,why,risk,file,reference));
        }
        return output;
    }
}
