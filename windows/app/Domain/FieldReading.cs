namespace CarrierSelector;

// One reading for the inspector, full card, two and three way views, and export.
// Only the unmodified raw field enters eligibility and write warnings.
internal enum ReadingSource { File, Board, System, Region, Companion, Conditional, Omitted, Masked, Unavailable }
internal readonly record struct FieldReading(string Label,string Value,string Source,ReadingSource Kind,
    string Path,string Detail)
{
    internal string? Neighbour {get;init;}
    internal string Secondary=>Neighbour??"";
    // A public instruction can take the prominent line without displacing
    // the related setting from the readout, full-text search or export.
    internal string? RelatedHint {get;init;}
    internal string Summaries=>string.IsNullOrEmpty(RelatedHint)?Secondary:
        Secondary==""?RelatedHint:Secondary+"\n"+RelatedHint;
    internal bool Direct=>Kind is ReadingSource.File or ReadingSource.Board;
    internal bool Indirect=>Kind is ReadingSource.System or ReadingSource.Region or ReadingSource.Companion or ReadingSource.Conditional;
    internal string Short=>Indirect?Source+" · "+Value:Value;
    internal string Display=>Summaries==""?Short:Short+"\n"+Summaries;
    internal string ForCopy=>ComparisonText.Value(Label,Direct?Value+" · "+Source:Summaries==""?Short:Short+" · "+Summaries.Replace("\n"," · ",StringComparison.Ordinal));
    // Keep compound screen labels intact. Flatten them only after translating
    // each line, and never pass a personal field or value to a formatter.
    internal string CopyFor(Func<string,string>? display)
    {
        string safe=ForCopy;
        if(display==null||safe=="Скрыто")return ComparisonText.Share(safe,display);
        string[] labels=Direct?[Value,Source]:Display.Split('\n');
        return ComparisonText.Cell(string.Join(" · ",labels.Select(s=>ComparisonText.Share(s,display))));
    }
    internal string Search=>ProfileRow.Normalize(string.Join(' ',Label,Path,Source,Value,Summaries));
    internal string Help=>string.Join("\n",new[]{Source+(Path==""?"":"  ·  "+Path),Secondary,Detail,Handbook.Tip(Label)}
        .Where(x=>x!="").Distinct());
    internal static bool Empty(string? value)=>string.IsNullOrWhiteSpace(value)||
        value is "—" or "Нет данных" or "Не указано" or "Неизвестно" or "Не задан" or "Не задано";

    // Absent labels describe the exact missing declaration, never the state of
    // a subscriber's service. Each row has an independent, actionable explanation.
    internal static readonly (string Key,string Missing,string Check)[] Rules=
    [
        ("IMSConfig.Voice.EnableVolteByDefault","Нет предустановки","Позвоните с выбранной линии без Wi-Fi и проверьте, осталась ли она в LTE."),
        ("ShowVolteSwitch","Видимость не задана","Посмотрите раздел «Голос и данные» для этой SIM. Без переключателя VoLTE тоже может работать."),
        ("IMSConfig.EnableWiFiCallingWithoutEntitlement","Нет правила проверки","Параметр определяет, нужна ли предварительная проверка услуги. Значение «Выключено» само по себе не запрещает вызовы по Wi-Fi."),
        ("TechSettings.iRatPolicies.PreferredTechnology","Без приоритета в файле","При хорошем LTE проверьте, по какой сети проходит звонок."),
        ("TechSettings.iRatPolicies.PreferredTechnologyRoaming / PreferredTechnologyInRoaming","Нет отдельного приоритета","Домашнее правило не доказывает выбор сети за границей. Проверьте условия роуминга у оператора."),
        ("TechSettings.WifiCallingAllowedInRoaming","Нет правила для роуминга","Уточните, разрешает ли оператор звонки по Wi-Fi в стране пребывания, и проверьте тарификацию."),
        ("IMSConfig.Media.AudioCodecs → EVS","EVS не объявлен","Кодек IMS-звонка согласуется при установлении соединения (3GPP TS 26.114). Переключатель VoLTE сам по себе не подтверждает EVS."),
        ("Enable5GByDefault","Нет предустановки 5G","Проверьте выбранный режим в параметрах SIM. Для «5G Авто» есть отдельная строка."),
        ("Enable5GAutoByDefault","Нет предустановки «Авто»","Проверьте «Голос и данные» или «Режим данных». Флаг отличается от постоянного использования 5G."),
        ("Show5GSwitch","Нет правила для меню","Проверьте варианты сети в настройках линии. Есть ли в этом месте сеть 5G, по меню не определить."),
        ("Show4GSwitchWith5G","Нет правила 4G при 5G","Проверьте, можно ли выбрать LTE рядом с режимами 5G. Общий переключатель 4G настраивается отдельно."),
        ("IMSConfig.SMS.SupportedDomains.LTE","LTE отдельно не указан","Попросите прислать обычное SMS при подключении к LTE. Его доставка сама по себе не доказывает маршрут IMS."),
        ("IMSConfig.SMS.SupportedDomains.WiFi","Нет отдельного правила Wi-Fi","При активных вызовах по Wi-Fi без сотового сигнала проверьте входящее обычное SMS. Звонок, RCS и iMessage этого не подтверждают."),
        ("IMSConfig.Signaling.ussdEnabled","USSD отдельно не задан","Уточните у оператора доступность USSD через IMS. Успешный запрос может пройти и по другой сети."),
        ("apns → type-mask 1","Нет отдельного APN","Сравните APN с данными оператора. Для проверки мобильного интернета отключите Wi-Fi на время теста."),
        ("apns → type-mask 16","Нет APN для раздачи","Проверьте подключение и доступ в интернет со второго устройства. APN интернета и раздачи могут различаться."),
        ("OverrideOperatorWiFiName","Без замены названия","При регистрации VoWiFi откройте Пункт управления. Итоговое имя может зависеть от SIM."),
        ("TechSettings.SupportCallHandover","Переход не задан","Если это безопасно, проверьте обычный звонок при выходе из зоны Wi-Fi. Переход LTE → 3G проверяют отдельно."),
        ("IMSConfig.ConferenceCalling.conferenceServer","Адрес не задан","Для объединения звонков нужна услуга конференц-связи. Стандарт 3GPP TS 23.003 допускает формирование адреса по домашнему домену IMS. Это не подтверждает адрес в сети этой SIM."),
        ("IMSConfig.Voice.EnableVoNRByDefault","Нет предустановки VoNR","Нужны автономная сеть 5G и поддержка голоса оператором. Значок 5G не подтверждает VoNR."),
        ("Show3GSwitchWith4G","Нет правила 3G при 4G","Проверьте выбор 3G при доступном LTE. Наличие сети и сохранение разговора зависят от оператора."),
        ("Show3GSwitchWithVolte","Нет правила 3G при VoLTE","Проверьте список режимов при активном VoLTE. Этот ключ не отвечает за переход текущего разговора в 3G."),
        ("DataIndicatorOverrideForLTE","Без замены подписи","Сверьте индикатор на устройстве. Название сети в строке состояния не показывает скорость или частоту."),
        ("IMSConfig.SMS.SupportedDomains.NR","5G отдельно не указан","SMS при подключении к 5G может пройти через LTE. Фактический маршрут уточняет оператор."),
        ("IMSConfig.SMS.allowCSFBInVolteMode","Нет правила резерва","Для отправки через 2G или 3G нужно соответствующее покрытие. Резервный путь доставки выбирается отдельно."),
        ("apns → type-mask 4","Нет APN для MMS","Уточните у оператора APN для MMS. Для этой услуги также может понадобиться адрес центра MMS."),
        ("MMS.MMSC","Центр не указан","Сверьте адрес центра MMS в настройках сети с данными оператора. iMessage и MMS используют разные службы."),
        ("PhoneNumberRegistrationGatewayAddress","Номер не задан","Статус активации виден в настройках «Сообщения». Повторная активация может привести к отправке платного SMS."),
        ("VoicemailPilotNumber","Номер не задан","Уточните способ прослушивания у оператора. На USIM номер может храниться в EF_MBDN (3GPP TS 31.102, раздел 4.2.60). Программа не читает эту запись и не звонит на сервисные номера."),
        ("com.apple.voicemail.imap","Без настроек IMAP","Проверьте в «Телефоне», показывается ли список сообщений. Визуальная почта зависит от оператора. Обычный звонок на автоответчик не подтверждает наличие IMAP."),
        ("CarrierEntitlements.ServerAddress","Сервер не указан","По GSMA TS.43 адрес может определяться отдельно по соглашению с оператором. Программа не вычисляет его и не отправляет запросов.")
    ];
    internal static string Encoded(char c)=>c switch
    {
        '1'=>"Включено",'0'=>"Выключено",'w'=>"Wi-Fi",'c'=>"Сотовая сеть",'i'=>"IMS",
        'l'=>"LTE",'4'=>"4G",_=>""
    };
    static (string Source,string Value,ReadingSource Kind) Surrounding(string? system,int i)
    {
        if(system!=null)
        {
            var ru=Encoded(system[i+32]);var by=Encoded(system[i+64]);var os=Encoded(system[i]);
            if(ru!=""||by!="")
            {
                if(ru==by)return ("Правило РФ и РБ",ru,ReadingSource.Region);
                if(ru=="")return ("Правило РБ",by,ReadingSource.Region);
                if(by=="")return ("Правило РФ",ru,ReadingSource.Region);
                return ("Регион","РФ · "+ru+" / РБ · "+by,ReadingSource.Region);
            }
            if(os!="")return ("В ОС",os,ReadingSource.System);
        }
        return ("","",ReadingSource.Omitted);
    }
    static string Related(FileTrace? trace,int i)
    {
        if(trace==null)return "";
        var tags=trace.Tags;
        string On(string name,string title)=>
            tags.Contains("+"+name)?title+" · вкл.":tags.Contains("-"+name)?title+" · выкл.":"";
        string Prefer(string name)=>tags.Contains(name+"wifi")?"Wi-Fi":tags.Contains(name+"cellular")?"сотовая сеть":
            tags.Contains(name+"ims")?"IMS":"";
        var value=i switch
        {
            0 or 1=>On("volte","Признак поддержки VoLTE"),
            2=>On("join","Связь включения VoLTE и VoWiFi"),
            3 or 4=>Prefer(i==3?"pref":"away") is {Length:>0} p?"В дополнительном правиле указан приоритет "+p+". Условия его применения здесь не подтверждены.":"",
            5=>On("roam","Переключатель Wi-Fi в роуминге"),
            6 when tags.Contains("wb")=>"В профиле отдельно указано ограничение полосы EVS до WB.",
            7 or 8 or 19=>On("sa","Отдельный режим 5G SA"),
            9=>On("samenu","Отдельный переключатель 5G SA"),
            10=>On("four","Общий переключатель 4G"),
            11 or 12 or 23=>On("imssms","SMS вне режима VoLTE"),
            13=>On("incoming","Приём сеансов USSD"),
            16 when trace.WifiSuffix!=""=>trace.Sources[i] is 'p' or 'b'?
                "Для подписи сети также задан суффикс «"+trace.WifiSuffix+"».":"",
            16 when tags.Contains("suffix")=>"Для названия оператора предусмотрен суффикс Wi-Fi.",
            17=>On("handoff","Переход при роуминге"),
            18 when tags.Contains("conf")=>"Профиль содержит другие параметры конференц-связи.",
            20 or 21=>On("three","Общий переключатель 3G"),
            24=>On("fallback","В отдельном разделе IMS есть правило резерва"),
            26 when tags.Contains("mms")=>"В профиле есть отдельный раздел MMS.",
            28 or 29=>On("hidden","Скрывать меню почты"),
            30 when tags.Contains("billing")=>"Есть дополнительные параметры проверки услуг.",
            _=>""
        };
        if(value==""&&i is 0 or 1 or 2 or 3 or 11 or 12 or 13 or 17 or 23)value=On("ims","Признак поддержки IMS");
        return value;
    }
    static FieldReading Extra(GuideFile file,string key,string raw)
    {
        const string model="supported_devices.plist";
        var value=key switch
        {
            ProfileAttribute.Listed=>(model,"Список моделей из пакета. Наличие модели в списке не гарантирует работу услуги."),
            ProfileAttribute.Scope=>("carrier.plist · overrides_*.plist","Показано, есть ли дополнения под аппаратную плату из выбранной сборки."),
            ProfileAttribute.Conditions=>(model,"Это условия применения в файле. Совпадение с конкретной SIM здесь не проверяется."),
            ProfileAttribute.Airplane=>("IMSConfig.AllowWiFiCallingInAirplaneMode","Отдельное правило профиля для авиарежима. Регистрацию в сети и доставку SMS проверяют по отдельности."),
            _ when key.StartsWith("Режим EVS ",StringComparison.Ordinal)=>("IMSConfig.Media.AudioCodecs → EVS","Каждая строка описывает один режим. Параметры разных режимов не объединяются."),
            _=>("","")
        };
        if(!Empty(raw)&&key.StartsWith("Режим EVS ",StringComparison.Ordinal)&&
            int.TryParse(key.AsSpan("Режим EVS ".Length),out int at)&&at>=1&&at<=8&&
            file.VoiceModes?.ElementAtOrDefault(at-1) is {} voice&&voice.Description==raw&&
            EvsChoices.Explain([voice]) is {Length:>0} note)
            return new(key,raw,"Профиль",ReadingSource.File,value.Item1,value.Item2+"\n"+note);
        if(key==ProfileAttribute.Airplane&&FileTrace.Read(file).Trace?.Notes?.Describe(NetworkNotes.AirplaneRow) is {Length:>0} flight)
            value.Item2+="\n"+flight;
        if(key==ProfileAttribute.Listed&&file.DeviceEvidence?.Partial==true&&!Empty(raw))
            return new(key,raw,"Точное написание",ReadingSource.File,model+" → SupportedDevicesExactMatch",
                DeviceEvidence.Incomplete+" "+value.Item2);
        if(!Empty(raw))return new(key,raw,"Профиль",ReadingSource.File,value.Item1,value.Item2);
        if(key==ProfileAttribute.Airplane&&FileTrace.Read(file).Trace!=null)
            return new(key,"Без отдельного разрешения или запрета","В профиле",ReadingSource.Omitted,value.Item1,value.Item2);
        if(key.StartsWith("Режим EVS ",StringComparison.Ordinal)&&file.DeviceEvidence!=null)
        {
            int length=file.VoiceModes?.Length??0;
            var text=length>0?"Режимов в списке — "+length:"Нет отдельного режима EVS";
            return new(key,text,"В профиле",ReadingSource.Omitted,value.Item1,value.Item2);
        }
        string fallback=key switch
        {
            ProfileAttribute.Airplane=>"Нет отдельного правила",
            ProfileAttribute.Listed or ProfileAttribute.Scope or ProfileAttribute.Conditions=>"Список не прочитан",
            _ when key.StartsWith("Режим EVS ",StringComparison.Ordinal)=>"Такого режима в списке нет",
            _=>"Значение не прочитано"
        };
        return new(key,fallback,"Сведения о файле",ReadingSource.Unavailable,value.Item1,value.Item2);
    }
    internal static FieldReading For(GuideFile file,string key,string? value=null)
    {
        int i=Array.IndexOf(Handbook.Examples.Fields,key);
        var raw=value??file.Field(key);
        if(i<0||i>=Rules.Length)return Extra(file,key,raw);
        var (path,missing,check)=Rules[i];
        if(file.Values.Length!=Handbook.Examples.Fields.Length&&Empty(raw))
            return new(key,"Нужна проверка файла","Не прочитан",ReadingSource.Unavailable,path,
                "Откройте проверенный каталог или скачайте пакет для этой модели. "+check);
        var (trace,system)=FileTrace.Read(file);
        bool lteTablet=FieldContext.LteTablet(file,i);
        if(lteTablet)check="Этот iPad поддерживает мобильную связь до LTE. Меню 5G на нём искать не нужно. Наличие ключа в файле не меняет возможности модели.";
        char mark=trace?.Sources[i]??' ';
        bool board=mark=='b';
        string origin=board?"Для модели":"Профиль";
        string location=board?"Дополнение профиля для выбранной аппаратной платы.":"Настройка профиля оператора.";
        var (from,other,kind)=Surrounding(system,i);
        string nearby=Related(trace,i);
        string context=other==""?"":kind==ReadingSource.System
            ?"Общая настройка ОС для этой модели и сборки — "+other+"."
            :"Региональное правило прошивки ("+from+") — "+other+".";
        string Join(params string[] notes)=>string.Join(" ",notes.Where(n=>n!="").Select(n=>n.EndsWith('.')?n:n+"."));
        var local=FieldContext.Local(file,trace,i);
        string extra="";
        bool apn=i is 14 or 15 or 25;
        int role=i==14?1:i==15?16:4;
        if(apn&&trace!=null)
        {
            string names=trace.Conditional[i==14?0:i==15?1:2];
            extra=names switch{"*"=>"Несколько APN",_=>names.Replace(","," / ")};
            nearby=Join(extra!=""?"Варианты APN для отдельных технологий связи — "+extra:"",
                trace.Tags.Contains("empty"+role)?"В одной из конфигураций имя APN пустое":"",
                trace.Tags.Contains("cap")?"Список вариантов превышает предел проверки":"",
                trace.Tags.Contains("edit")?"Необычный формат правила редактирования":"");
        }
        string? specific=trace?.SimRules?.GetValueOrDefault(i);
        if(specific!=null)nearby=Join(nearby,"В отдельной конфигурации для части SIM — "+specific+
            ". Совпадение условий с вашей SIM не проверялось");
        string extraFacts=Join(FieldSupport.Neighbours(trace,i),FieldSupport.Additional(trace,i),
            ServiceFacts.Describe(trace,i),ServiceFacts.NetworkEvidence(trace,i),FieldContext.Declaration(file,i),
            system!=null?file.Observed?.Extra(i)??"":"");
        if(extraFacts!=""||local.Explanation!="")nearby=Join(nearby,extraFacts,local.Explanation);
        if(FieldSupport.ListFacts(trace,i) is {Length:>0} counted)
            nearby=nearby==""?counted:nearby+"\n"+counted;
        if(i==6&&file.CatalogFamily?.Tablet!=true&&EvsChoices.Explain(file.VoiceModes,includeFile:true) is {Length:>0} speech)
            nearby=nearby==""?speech:nearby+"\n"+speech;
        if(i==13&&FieldSupport.XcapFacts(trace) is {Length:>0} services)
            nearby=nearby==""?services:nearby+"\n"+services;
        if(AccessProtocols.Describe(trace,i) is {Length:>0} ip)
            nearby=nearby==""?ip:nearby+"\n"+ip;
        if(i==2&&ServiceFacts.Connection(file,trace,system!=null) is {Length:>0} link)
            nearby=nearby==""?link:nearby+"\n"+link;
        if(trace?.Notes?.Describe(i) is {Length:>0} notes)
            nearby=nearby==""?notes:nearby+"\n"+notes;
        // A separate closed data set, never derived from raw address text.
        var serviceRecord=i==30&&file.Values.Length==31&&raw==file.Values[30]?ServiceEvidence.Find(file):null;
        if(raw==Handbook.Hidden)
        {
            // Do not reuse the address, surrounding values or the URL, even in a tooltip.
            const string hidden="Запись найдена. Адрес целиком исключён из просмотра и копирования для защиты данных.";
            string publicNote=i==30?FieldContext.Declaration(file,i):"";
            string summary=string.Join("\n",new[]{hidden,serviceRecord?.Connection,publicNote}.Where(s=>!string.IsNullOrEmpty(s)));
            return new(key,raw,"Скрыто",ReadingSource.Masked,path,summary){Neighbour=FieldContext.Reason(trace)};
        }
        if(serviceRecord!=null)
            nearby=string.Join("\n",new[]{nearby,serviceRecord.Moving,serviceRecord.Connection}.Where(s=>s.Length>0));
        if(!Empty(raw)&&raw!=Handbook.Absent)
        {
            string annotation=Join(location,nearby,other!=""&&other!=raw?context:"",check);
            if(i==26&&raw=="Есть"&&Handbook.Center(trace) is {} service)
                return new(key,raw,origin,board?ReadingSource.Board:ReadingSource.File,path,
                    string.Join("\n",new[]{location,service.Details,FieldContext.Declaration(file,i),check}.Where(s=>s.Length>0))){Neighbour=service.Summary};
            if(i==30)annotation=Join(location,nearby);
            return new(key,raw,origin,board?ReadingSource.Board:ReadingSource.File,path,annotation);
        }
        if(raw!="Неизвестно"&&mark!='?'&&FieldSupport.Companion(trace,i) is {} literal)
            return new(key,literal.Value,literal.Source,ReadingSource.Companion,literal.Path,
                Join(literal.Note,other!=""&&other!=literal.Value?context:"",nearby,check));
        if(raw=="Неизвестно"||mark=='?'||!apn&&i!=6&&(mark is 'b' or 'p')&&i!=30)
            return new(key,"Особый формат","Проверить",ReadingSource.Masked,path,Join("В файле есть запись без однозначного значения",check));
        if(apn&&extra!="")
            return new(key,extra,"По типу сети",ReadingSource.Conditional,"apns → configuration → "+path[7..],
                Join(nearby,"Какой APN получит SIM, зависит от условий сети",check));
        if(apn&&trace!=null)
        {
            if(trace.Tags.Contains("invalid"+role)||trace.Tags.Contains("cap"))
                return new(key,"Проверить APN","Особый формат",ReadingSource.Masked,path,Join(nearby,check));
            if(trace.Tags.Contains("blank"+role)||trace.Tags.Contains("empty"+role))missing="Имя APN пустое";
        }
        if(mark==' '&&trace==null&&raw!=Handbook.Absent)
            return new(key,"Нужна проверка","Нет описания ключа",ReadingSource.Unavailable,path,check);
        if(specific!=null)
            return new(key,specific,"Для части SIM",ReadingSource.Companion,
                "OverrideConfiguration → "+path,Join(nearby,context,check));
        if(other!="")
            return new(key,other,from,kind,path,Join("Сам профиль не задаёт значение",context,
                "Это ориентир, фактическое поведение определяют также сеть и SIM",nearby,check))
                {Neighbour=kind==ReadingSource.System&&local.Value!=""&&local.Value!=other
                    ?"Файл региона · "+local.Label+" · "+local.Value.ToLowerInvariant():""};
        if(i==6&&trace?.Tags.Contains("clist")==true)missing="EVS в списке не найден";
        if(i==16&&trace?.Tags.Contains("suffix")==true)missing="Есть суффикс Wi-Fi";
        if(i==29&&trace!=null&&mark=='-')
            missing=ServiceFacts.MailType(trace) switch
            {
                "none"=>"Тип не выбран (none) · без IMAP",
                "IMAP"=>"Тип IMAP · без блока настроек",
                _=>missing
            };
        if(trace!=null)missing=FieldSupport.Absence(trace,i,missing);
        var survey=system!=null&&FieldContext.Platform(file)!=null?file.Observed?.Survey:null;
        string inspected=survey?.ScopeFact(i)??"";
        if(inspected=="")inspected=system==null?"Проверены настройки пакета и дополнения для модели.":
            "Проверены настройки пакета, дополнения для модели, общие и региональные правила для России и Беларуси.";
        if(i==12)inspected+=" Если пакет содержит carrier.ims, учитывается также правило SMSoIMS для WLAN.";
        string peer=FieldSupport.Connected(file,trace,i);
        if(peer==""&&system!=null)peer=FieldSupport.SurroundingValue(file,system,i);
        if(peer=="")peer=FieldContext.Related(file,trace,i);
        string emphasis=lteTablet?"":FieldContext.MainHint(file,i);
        if(lteTablet)missing="iPad без 5G";
        // Read the exact edition. Radio capability does not set the switch.
        if(peer==""&&emphasis==""&&i is (7 or 8 or 9 or 10 or 20)&&
            file.ArchiveTarget is {Tablet:true} tablet&&tablet.Same(file.CatalogFamily)&&
            system!=null&&Handbook.OsLibrary?.For(tablet) is {} originRules&&
            originRules.Policy==system&&originRules.Survey.Count==225&&originRules.Survey.Omitted(i))
        {
            string modem=NetworkGuide.For(tablet.Product) switch
            {
                RadioClass.FiveG=>"Модем с 5G",
                RadioClass.LteOnly=>"Модем до LTE",
                _=>"iPadOS"
            };
            peer=modem+" · в ОС и 225 регионах ключа нет";
        }
        string before=peer;
        if(emphasis!="")peer=emphasis;
        // Keep the independent observation in the explanation when a named
        // carrier instruction is more useful than a neighbouring switch.
        string secondary=before==peer||before==""?"":"Связанная настройка · "+before;
        string facts=Join(nearby,secondary,FieldContext.Evidence(file,trace,i,before));
        string compare=FieldContext.ExampleNote(file,i);
        if(compare==""&&!peer.StartsWith("В гиде ·",StringComparison.Ordinal))
            compare=FieldContext.HistoryNote(file,i);
        // A public listing, a check on the phone and another release have different scopes.
        string detail=string.Join("\n",new[]{inspected,facts,FieldContext.NetworkNote(file,i,peer),check,compare}.Where(s=>s.Length>0));
        return new(key,missing,"В профиле",ReadingSource.Omitted,path,detail){Neighbour=peer,RelatedHint=secondary==""?null:before};
    }
}
