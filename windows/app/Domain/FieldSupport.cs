namespace CarrierSelector;

// Extra evidence belongs next to the file, never in the write or scoring path.
// An overlay or a regional setting is not a measurement on a subscriber's line.
internal static class FieldSupport
{
    internal readonly record struct Witness(string Path,string Value,string Source,string Note);
    // Only a fully enumerated list can substantiate a count or a zero.
    // These are facts about the file, never a service entitlement.
    internal static string ListFacts(FileTrace? trace,int i)
    {
        if(trace==null)return "";
        if(i==6&&trace.OnlyAmr)
            return "В AudioCodecs одна запись. В PayloadTypeItem задан кодек AMR. Для EVS в этом списке записи нет.";
        if(i is 11 or 12 or 23 or 24&&trace.SmsDomains is {Length:5} bits)
        {
            string[] names=["GSM","UMTS","LTE","NR","eHRPD"];
            string flags=string.Join(", ",names.Select((name,n)=>bits[n] switch
            {
                '0'=>name+" выкл.",'1'=>name+" вкл.",_=>""
            }).Where(x=>x!=""));
            return "Все флаги в IMSConfig.SMS.SupportedDomains — "+flags.TrimEnd('.')+
                ". Для остальных сетей в этом списке нет отдельного флага. Маршрут конкретного SMS выбирают телефон и сеть.";
        }
        if(i is 14 or 15 or 25&&trace.Access is {} list)
        {
            int index=i==14?0:i==15?1:2;
            int type=i==14?1:i==15?16:4;
            string use=i==14?"интернета":i==15?"раздачи":"MMS";
            string result=(list.Roles&(1<<index))==0?
                "В списке нет записи с битом "+type+" для "+use+".":"Для "+use+" указан бит "+type+" в type-mask.";
            string tested="Проверено записей с type-mask — "+(list.Primary+list.Options)+
                (list.Options==0?"":", из них в configuration — "+list.Options)+".";
            return tested+" "+result+" Наличие услуги на тарифе проверяется отдельно.";
        }
        return "";
    }

    internal static string XcapFacts(FileTrace? trace)
    {
        if(trace?.Xcap is not {Length:4} x)return "";
        string Note(int index,string name)=>x[index] switch
        {
            '1'=>name+" — да", '0'=>name+" — нет", _=>""
        };
        string features=string.Join(", ",new[]{Note(0,"поддержка"),Note(1,"ожидание вызова"),
            Note(2,"скрытие номера"),Note(3,"запрет вызовов")}.Where(s=>s.Length>0));
        return "В IMSConfig.XCAP указаны отдельные настройки услуг ("+features+"). "+
            "Эти флаги не определяют маршрут USSD или подключение услуги на номере.";
    }
    internal static Witness? Companion(FileTrace? trace,int i)
    {
        if(trace==null)return null;
        var t=trace.Tags;
        string? Flag(string name)=>t.Contains("+"+name)?"Включено":t.Contains("-"+name)?"Выключено":null;
        const string separate="В профиле нашлось отдельное правило в другой ветке. Учитывает ли его эта модель, по файлу не определить.";
        switch(i)
        {
            case 11 when Flag("oldlte") is {} lte:
                return new("IMSConfig.SMS.LTE",lte,"В разделе SMS",separate);
            case 12 when Flag("xmlwlan") is {} wlan && Flag("xmlsms") is {} sms:
                return new("carrier.ims → SMSoIMS → WLAN",wlan,"WLAN в carrier.ims",
                    "В блоке SMSoIMS значение Enabled — "+sms.ToLowerInvariant()+
                    ". Здесь показан флаг WLAN этого блока. Применимость правила к модему и фактическую доставку SMS файл не доказывает.");
            case 13 when Flag("uims") is {} ussd:
                return new("IMSConfig.ussdEnabled",ussd,"В разделе IMS",separate);
            case 16 when trace.WifiSuffix is {Length:>0} suffix:
                return new("WiFiOperatorNameSuffix",suffix,"Суффикс",
                    "Полное имя для вызовов по Wi-Fi в профиле не задано. В файле указано только окончание «"+suffix+
                    "». Название сети перед ним может зависеть от SIM.");
            case 19 when Flag("oldvonr") is {} voice:
                return new("EnableVoNRByDefault",voice,"В корне файла",separate);
            case 23 when Flag("oldnr") is {} nr:
                return new("IMSConfig.SMS.NR",nr,"В разделе SMS",separate);
            case 24 when Flag("fallback") is {} fallback:
                return new("IMSConfig.allowCSFBInVolteMode",fallback,"В разделе IMS",separate);
            case 27 when t.Contains("regblank"):
                return new("PhoneNumberRegistrationGatewayAddress","Пустая строка","В самом профиле",
                    "Поле присутствует, но в нём нет номера для регистрации. SIM может получать настройки другим способом.");
            case 28 when t.Contains("blankvm"):
                return new("VoicemailPilotNumber","Пустая строка","В самом профиле",
                    "Номер в профиле явно оставлен пустым. Это не отключает голосовую почту у оператора.");
            default:return null;
        }
    }

    // Side-by-side clues only. A setting for one network never fills a
    // different network's flag and does not influence comparison or eligibility.
    // An adjacent setting is labelled and never supplies the original value.
    // Only explicit, bounded enums from a different, named column are used.
    internal static string Connected(GuideFile f,FileTrace? trace,int i)
    {
        string peer=NearValue(trace,i);
        if(peer.Length!=0||trace==null||f.Values.Length!=31)return peer;
        string Read(int n,string label)
        {
            if(trace.Sources[n] is not ('p' or 'b'))return "";
            var choice=f.Values[n] switch {
                "Выключено"=>"выкл.", "Включено"=>"вкл.", "IMS"=>"IMS",
                "Wi-Fi"=>"Wi-Fi", "Сотовая сеть"=>"сотовая сеть",
                "Есть"=>"есть", "До SWB"=>"до SWB", "LTE"=>"LTE", "4G"=>"4G",
                "Короткий номер" when n==28=>"короткий номер", "Номер задан" when n==28=>"номер задан",
                _ when n==28&&f.Values[n].StartsWith("Международный",StringComparison.Ordinal)=>"международный номер",
                _=>""
            };
            return choice==""?"":label+" · "+choice;
        }
        string Pair(int n,string a,int m,string b)=>Read(n,a) is {Length:>0} one?one:Read(m,b);
        return i switch
        {
            0=>Read(1,"Переключатель VoLTE"),
            1=>Read(0,"VoLTE по умолчанию"),
            2=>Read(5,"VoWiFi в роуминге"),
            3=>Read(4,"В роуминге"),
            4=>Read(3,"Основной приоритет"),
            5=>Read(4,"Приоритет в роуминге"),
            7=>Read(8,"5G Авто"),
            8=>Pair(7,"5G по умолчанию",9,"Показ 5G в меню"),
            9=>Pair(8,"5G Авто",7,"5G по умолчанию"),
            10=>Read(9,"Показ 5G в меню"),
            11 or 12 or 23=>Read(24,"Резерв SMS через 2G/3G"),
            17=>Read(3,"Основной приоритет"),
            19=>Read(9,"Показ 5G в меню"),
            20=>Pair(21,"Выбор 3G при VoLTE",10,"Выбор 4G при 5G"),
            21=>Pair(20,"Выбор 3G при 4G",0,"VoLTE по умолчанию"),
            24=>Pair(11,"SMS через IMS в LTE",23,"SMS через IMS в 5G"),
            28=>Read(29,"Настройки IMAP"),
            29=>Read(28,"Голосовая почта"),
            30=>Read(2,"VoWiFi без проверки услуги"),
            _=>""
        };
    }
    internal static string SurroundingValue(GuideFile f,string system,int i)
    {
        if(f.Observed?.Hint(i) is {Length:>0} label)return label;
        if(f.Observed?.Tablet!=false)return "";
        string General(int n,string label)=>FieldReading.Encoded(system[n]) switch
        {
            "Включено"=>"ОС · "+label+" вкл.", "Выключено"=>"ОС · "+label+" выкл.",
            "IMS" or "Сотовая сеть" or "Wi-Fi"=>"ОС · "+label+" — "+FieldReading.Encoded(system[n]),
            _=>""
        };
        return i switch
        {
            4=>General(3,"основной приоритет"),
            5=>General(3,"приоритет дома"),
            11 or 12 or 23 or 24 when f.Observed.Status(2) is {} flag=>"ОС · SMS вне VoLTE "+flag,
            17=>General(3,"приоритет звонков"),
            19 when system[32+7]=='0'&&system[64+7]=='0'=>"РФ и РБ · 5G по умолчанию выкл.",
            30 when system[32+2]=='0'=>"РФ · VoWiFi без проверки выкл.",
            _=>""
        };
    }

    internal static string NearValue(FileTrace? trace,int i)
    {
        if(trace==null)return "";
        var t=trace.Tags;
        string On(string name,string title)=>
            t.Contains("+"+name)?title+" · вкл.":t.Contains("-"+name)?title+" · выкл.":"";
        string Names(params (string Token,string Label)[] args)
        {
            string Group(string sign)=>string.Join(", ",args.Where(p=>t.Contains(sign+p.Token)).Select(p=>p.Label));
            string yes=Group("+"),no=Group("-");
            return yes==""?(no==""?"":no+" · выкл."):yes+" · вкл."+(no==""?"":" / "+no+" · выкл.");
        }
        static string First(params string[] labels)=>labels.FirstOrDefault(x=>x!="")??"";
        string Codecs()
        {
            var names=new List<string>();
            if(t.Contains("amrwb"))names.Add("AMR-WB");
            if(t.Contains("amr"))names.Add("AMR");
            if(t.Contains("pcma"))names.Add("PCMA");
            if(t.Contains("pcmu"))names.Add("PCMU");
            return names.Count>0?"В списке "+string.Join(", ",names):On("voiceamr","Поддержка AMR-WB");
        }
        return i switch
        {
            0 or 1=>First(On("volte","Поддержка VoLTE"),On("ims","Поддержка IMS"),On("ltesecond","Только VoLTE с несколькими SIM")),
            2=>First(On("wifistart","VoWiFi по умолчанию"),On("setcheck","Настройка через проверку услуги"),On("provision","Автонастройка VoWiFi")),
            3 or 4=>First(On("requires","Требование сотовой сети"),On("air","VoWiFi в авиарежиме")),
            5=>First(On("wireless","Показ переключателя роуминга"),On("roam","Показ переключателя роуминга"),On("handoff","Переход в роуминге"),On("voicepref","Меню голосового роуминга")),
            6=>First(Codecs(),ServiceFacts.AudioHint(trace),On("legacy","Поддержка AMR-NB")),
            7 or 8=>First(On("sa","Отдельный режим 5G SA"),On("updated","5G Авто после обновления"),On("nsa","Поддержка 5G NSA")),
            9=>First(On("samenu","Переключатель 5G SA"),On("sacheck","Проверка услуги для меню SA")),
            10=>First(On("four","Общий выбор 4G"),On("fourinit","4G по умолчанию"),On("ltelater","LTE после обновления")),
            11=>First(Names(("sms5","5G"),("sms3","3G"),("sms2","2G"),("smse","eHRPD")),On("imssms","SMS вне VoLTE")),
            12=>First(Names(("sms4","LTE"),("sms5","5G"),("sms3","3G"),("sms2","2G"),("smse","eHRPD")),
                On("voicemsg","Связь SMS с голосовой услугой"),On("imssms","SMS вне VoLTE")),
            13=>First(On("incoming","Приём USSD"),On("ssims","Доп. услуги через IMS"),On("sscell","Доп. услуги через 3GPP"),On("ss","Доп. услуги")),
            14 or 15 or 25=>First(On(i==14?"editdata":i==15?"editshare":"editpicture","Право менять APN"),
                i==25?On("mmsgroup","Групповые MMS"):""),
            16=>Handbook.BaseName(trace) is {Length:>0} label?"Имя в CarrierName · "+label:"",
            17=>First(On("woims","Переход без голоса IMS"),On("handoff","Переход в роуминге"),On("context","Смена сетевого контекста"),On("srvcc","Сброс регистрации IMS при SRVCC")),
            18=>First(On("confmode","Поддержка конференций"),On("confnotice","Подписка на события")),
            19=>First(Names(("vonr","Поддержка VoNR"),("nrmenu","Переключатель VoNR")),On("sa","Режим 5G SA"),On("eps","Регистрация при возврате в LTE")),
            20 or 21=>First(On("three","Общий выбор 3G"),On("three5","Выбор 3G при 5G")),
            23=>First(Names(("sms4","LTE"),("sms3","3G"),("sms2","2G"),("smse","eHRPD")),On("imssms","SMS вне VoLTE")),
            24=>First(On("smstransport","Общий резерв SMS"),On("imssms","SMS вне VoLTE")),
            26=>First(On("mmsgroup","Групповые MMS"),On("mmstrip","MMS в роуминге"),On("mmsoff","MMS без мобильных данных")),
            27=>On("local","Знак «+» при замене префикса SMS"),
            28=>First(On("vmself","Свой номер для почты"),On("hidden","Скрывать меню почты")),
            29=>First(On("vmdata","VVM игнорирует запрет роуминга данных"),On("vmtrip","Служебные SMS в роуминге"),On("hidden","Скрывать меню почты"),On("vmdisk","Отдельное хранилище"),On("vmgreet","Замена приветствия")),
            30=>t.Contains("simserver")?"Вариант для части SIM · есть адрес":"",
            _=>""
        };
    }

    internal static string Additional(FileTrace? trace,int i)
    {
        if(trace==null)return "";
        var t=trace.Tags;
        string State(string name,string title)=>
            t.Contains("+"+name)?title+" — да.":t.Contains("-"+name)?title+" — нет.":"";
        static string Join(params string[] parts)=>string.Join(" ",parts.Where(p=>p.Length>0));
        return i switch
        {
            0 or 1=>Join(State("nwlte","Предупреждение о неподдерживаемом VoLTE"),State("ltesecond","Только VoLTE с несколькими SIM"),
                State("ltelater","Включение LTE после обновления")),
            2=>State("nwwifi","Предупреждение о неподдерживаемых звонках по Wi-Fi"),
            3 or 4=>State("air","Отдельное разрешение VoWiFi в авиарежиме"),
            6=>Join(State("codecrtp","Указание полосы пропускания в описании сеанса"),
                State("evsio","Включение режимов EVS IO"),State("evsrestrict","Ограничение полосы EVS для сеанса"),
                trace.EvsRate?"В EVSHardBrLimit указано 5,9–24,4 кбит/с. Этот предел не подтверждает использование EVS.":"",
                t.Contains("swb")?"Предельная полоса по EVSHardBwLimit — NB–SWB. Это не результат звонка.":""),
            7=>Join(State("nsa","Признак поддержки 5G NSA"),State("nsaroam","Входящий роуминг в 5G NSA")),
            8=>Join(State("saupgrade","5G SA после обновления"),State("highdata","Пункт расширенного режима данных в меню")),
            10=>State("ltelater","Включение LTE после обновления"),
            9=>Join(State("sacheck","Переключатель SA только после проверки услуги"),State("nwmobile","Предупреждение о неподдерживаемом 5G")),
            11 or 23=>State("smsoncall","Использование IMS для SMS во время звонка в сети с коммутацией каналов"),
            12=>Join(State("travelmsg","Поддержка SMS вне режима VoLTE в роуминге"),State("smsown","Собственное правило оператора для SMS")),
            13=>Join(State("ssims","Дополнительные услуги через IMS"),State("imsut","Дополнительные услуги по интерфейсу Ut в сети VoPS")),
            16=>Handbook.BaseName(trace) is {Length:>0} name?"В CarrierName указано «"+name+"». При звонке через Wi-Fi имя может отличаться.":"",
            17=>Join(State("context","Переключение сетевого контекста"),State("woims","Переход без голосовой службы IMS"),
                t.Contains("fromlte")?"В AllowHandOverFromDataModeList перечислена только LTE. Направление LTE → 3G этим не подтверждается.":""),
            18=>Join(State("confmode","Общий признак поддержки конференций"),State("confnotice","Постоянная подписка на события конференции"),
                State("confinvite","Добавление участников в приглашение"),State("confpre","Предварительные условия сеанса конференции")),
            19=>State("nwvoice","Предупреждение о неподдерживаемом VoNR"),
            24=>t.Contains("+smstransport")||t.Contains("-smstransport")?
                State("smstransport","Общий параметр SMSSettings.TransportFallback")+" Он не уточняет использование 2G или 3G.":"",
            25 or 26=>Join(State("mmsgroup","Групповые MMS"),State("mmstrip","MMS в роуминге"),State("mmsoff","Режим MMS при отключённых данных")),
            29=>Join(State("vmdata","Игнорировать ограничение роуминга данных для голосовой почты (VVMIgnoresIntlDataRoaming)"),
                State("vmport","Альтернативный порт для SMS визуальной почты"),State("vmtrip","Служебные SMS визуальной почты в международном роуминге"),
                State("vmssl","SSL для IMAP"),State("vmmwi","Индикатор новых сообщений для IMAP")),
            30=>State("wrequest","Проверка услуг через веб-сервис"),
            _=>""
        };
    }

    internal static string Neighbours(FileTrace? trace,int i)
    {
        if(trace==null)return "";
        var t=trace.Tags;
        string Flag(string name,string title)=>
            t.Contains("+"+name)?title+" включено.":t.Contains("-"+name)?title+" выключено.":"";
        string Describe(string name,string title)=>
            t.Contains("+"+name)?title+" — да.":t.Contains("-"+name)?title+" — нет.":"";
        string Join(params string[] values)=>string.Join(" ",values.Where(s=>s.Length>0));
        return i switch
        {
            0 or 1=>Describe("ltecheck","Разрешение VoLTE при неизвестном статусе услуги"),
            2=>Join(Describe("secondwifi","Во втором наборе правил VoWiFi без проверки услуги"),
                Flag("wifistart","Значение VoWiFi по умолчанию"),Describe("provision","Предусмотрена автонастройка"),
                Describe("setcheck","Настройка через проверку услуги")),
            3 or 17=>Describe("requires","Для регистрации по Wi-Fi нужен сигнал сотовой сети"),
            4 or 5=>Describe("wireless","Показ переключателя роуминга в правилах IMS"),
            7 or 8=>Join(Describe("updated","Активация «5G Авто» после обновления"),Describe("nrsa","Признак поддержки 5G SA")),
            10 or 20=>Describe("fourinit","4G по умолчанию"),
            11 or 23 or 24=>Describe("oldnon","Отдельное правило SMS вне VoLTE в разделе IMS"),
            12=>Join(Describe("voicemsg","Связь SMS с голосовой службой"),Describe("awaymsg","Связь SMS с голосовой службой в роуминге"),
                Describe("wifiall","Общее управление службами через Wi-Fi Calling"),Describe("imssign","Индикация сигнализации IMS")),
            14 or 15 or 25=>Join(Describe(i==14?"editdata":i==15?"editshare":"editpicture","Разрешение правки в маске APN"),
                t.Contains("attach")?"Указан отдельный APN для регистрации в сети. Его нельзя автоматически подставлять в это поле.":""),
            16=>t.Contains("networkname")&&Handbook.BaseName(trace)==""?"Есть отдельное название сотовой сети, оно может отличаться от подписи при звонке по Wi-Fi.":"",
            18 when t.Contains("secondconf")=>"Есть адрес сервера и во втором наборе правил.",
            30 when t.Contains("secondserver")=>"Есть адрес и во втором наборе правил проверки услуг.",
            19=>Join(Describe("vonr","Поддержка VoNR по флагу профиля"),Describe("nrmenu","Переключатель VoNR")),
            21=>Describe("three5","Выбор 3G при 5G"),
            26=>t.Contains("mmslimits")?"Есть ограничения на параметры MMS.":"",
            28 or 29=>Join(Describe("vmself","Собственный номер для голосовой почты"),
                t.Contains("vmabroadshort")?"Отдельно указан короткий номер для роуминга.":
                t.Contains("vmabroadintl")?"Отдельно указан международный номер для роуминга.":
                t.Contains("vmabroadset")?"Есть отдельный номер для роуминга.":""),
            _=>""
        };
    }

    internal static string Absence(FileTrace trace,int i,string original)
    {
        var t=trace.Tags;
        if(i==12)return t.Contains("domains")?"Домен Wi-Fi не перечислен":t.Contains("msg")?
            "Для SMS нет списка сетей":t.Contains("stack")?"В IMS нет раздела SMS":"В файле нет раздела IMS";
        if(i==6&&trace.OnlyAmr)return "В списке только AMR";
        if(i is 14 or 15 or 25&&trace.Access is {} list)
        {
            int bit=i==14?1:i==15?2:4;
            if((list.Roles&bit)==0)return "С этой ролью · 0 из "+(list.Primary+list.Options);
        }
        if(i==6)return t.Contains("clist")?"Список кодеков без EVS":t.Contains("stack")?"Список кодеков не задан":"В файле нет раздела IMS";
        if(i is 0 or 2 or 11 or 13 or 18 or 19 or 23 or 24&&!t.Contains("stack"))return "В файле нет раздела IMS";
        if(i is 3 or 4 or 5 or 17&&!t.Contains("tech"))return "В файле нет TechSettings";
        if(i is 11 or 23 or 24&&!t.Contains("msg"))return "В IMS нет раздела SMS";
        if(i==26&&!t.Contains("mms"))return "В файле нет раздела MMS";
        if(i==30&&!t.Contains("billing"))return "В файле нет CarrierEntitlements";
        return original;
    }

    // Case-sensitive native names, no cross-platform borrowing, no kit donors.
    // These are links to separate examples. They never fill the current row.
    internal readonly record struct Seen(GuideSet Set,GuideFile File);
    static readonly Lazy<Dictionary<(bool,string),Seen[]>> Series=new(()=>
        Handbook.Examples.Snapshots.SelectMany(s=>s.Files.Where(f=>!f.Bundled&&f.Values.Length==31)
            .Select(f=>new Seen(s,f))).GroupBy(x=>(x.Set.Target.Tablet,x.File.Name))
            .ToDictionary(g=>g.Key,g=>g.ToArray()));
    internal static Seen[]? Samples(bool tablet,string name)=>Series.Value.GetValueOrDefault((tablet,name));
    internal static string OtherExamples(GuideFile current,bool tablet,int index)
    {
        if(index is <0 or >=31||current.Bundled||current.Values.Length!=31||
            Samples(tablet,current.Name) is not {} same)return "";
        int total=0;
        var groups=new Dictionary<(string Source,string Value),List<Seen>>();
        foreach(var seen in same)
        {
            if(ReferenceEquals(seen.File,current)||current.CatalogFamily?.Same(seen.Set.Target)==true)continue;
            total++;
            var item=FieldReading.For(seen.File,Handbook.Examples.Fields[index]);
            if(!item.Direct&&item.Kind is not (ReadingSource.Companion or ReadingSource.Conditional))continue;
            var key=(item.Direct?"Прямое значение":item.Source,item.Value);
            if(!groups.TryGetValue(key,out var files))groups.Add(key,files=[]);
            files.Add(seen);
        }
        if(groups.Count>0)
        {
            var samples=groups.OrderByDescending(g=>g.Value.Any(s=>s.File.Version==current.Version))
                .ThenByDescending(g=>g.Value.Count).ThenBy(g=>g.Key.Value,StringComparer.Ordinal).ToList();
            var notes=new List<string>();
            foreach(var pair in samples.Take(2))
            {
                var other=pair.Value.FirstOrDefault(x=>x.File.Version==current.Version);
                if(other.File==null)other=pair.Value[0];
                notes.Add(pair.Key.Source+" «"+pair.Key.Value+"» — "+other.Set.Title+", профиль "+other.File.Version+".");
            }
            int matched=samples.Sum(g=>g.Value.Count);
            return $"Примеры из других каталогов · {matched} из {total}. "+string.Join(" ",notes)+
                (samples.Count>2?$" Других вариантов — {samples.Count-2}.":"");
        }
        if(total>0)return $"Проверено других примеров — {total}. Отдельного значения и дополнительных условий у них нет.";
        return "";
    }
}
