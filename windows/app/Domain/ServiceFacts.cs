namespace CarrierSelector;

// Descriptive evidence only. Keep the label of a related item alongside its
// value, including in compact columns, so it cannot impersonate the main switch.
internal static class ServiceFacts
{
    // Only the two public proposal fields are displayed. Match codes m/b/g/o
    // represent entire previously verified dictionaries, including these names.
    // Upper-case codes keep the same negative/full-reference distinction as x.
    static string ProposalNames(string pair)
    {
        if(pair.Length!=2)return "";
        static string Read(char tag,bool child)=>tag switch
        {
            'm' or 'b' or 'A'=>"AES-128",
            'g' or 'B'=>"AES-256",
            'o' when !child=>"AES-256",
            'o' or 'C'=>"AES-128 и AES-256",
            _=>""
        };
        var first=Read(pair[0],false);
        var second=Read(pair[1],true);
        if(first.Length==0&&second.Length==0)return "";
        string phrase=first==second?"в обоих разделах "+first:
            first==""?"для ChildSAs "+second:second==""?"для IKE "+first:
            "для IKE "+first+", для ChildSAs "+second;
        return " В профиле (EncryptionAlgorithm) "+phrase+".";
    }

    // These are reference matches between public settings only. They are never
    // consumed by eligibility, recommendation scores or device operations.
    internal static string Connection(GuideFile f,FileTrace? trace,bool exactSystem)
    {
        if(trace==null||FieldContext.Platform(f)!=false)return "";
        string Reference(char c)=>c switch
        {
            'm'=>"MTS_ru",'b'=>"VimpelCom_ru",'g'=>"MegaFon_ru",'o'=>"общей настройки iOS",
            _=>""
        };
        bool observed=exactSystem&&f.Observed?.Survey?.WifiPair==true;
        string none=observed?" Оба раздела есть в Default.bundle этой сборки. "+
            "В общих настройках iOS (EncryptionAlgorithm) для IKE указан AES-256, для ChildSAs — AES-128 и AES-256. "+
            "В региональных файлах России и Беларуси отдельных значений нет.":"";
        string missing="В профиле нет собственных разделов IKE и ChildSAs."+none;
        var pair=trace.ConnectionId;
        if(pair==""&&trace.Tags.Contains("tech"))return "";
        string note;
        if(pair is "" or "--")note=missing;
        else
        {
            bool both=pair[0]!='-'&&pair[1]!='-';
            string first=Reference(pair[0]),second=Reference(pair[1]);
            if(!both)
                note=(pair[0]=='-'?"В профиле задан ChildSAs, раздел IKE отсутствует.":
                    "В профиле задан IKE, раздел ChildSAs отсутствует.")+none;
            else if(first!=""&&first==second)
            {
                if(pair[0]=='o')
                    note="Оба раздела профиля совпадают с общей настройкой iOS из 37 каталогов гида.";
                else if(first==f.Name)
                    note="В профиле заданы оба раздела. Они совпадают с настройками "+first+" во всех 17 основных примерах iPhone.";
                else
                    note="Оба раздела совпадают с настройками "+first+" из 17 основных примеров iPhone.";
            }
            else if(first!=""||second!="")
                note="В профиле заданы оба раздела. "+(first!=""?"Раздел IKE совпадает с образцом "+first+". ":"")+
                    (second!=""?"Раздел ChildSAs совпадает с образцом "+second+". ":"")+
                    "Полного совпадения одновременно по двум разделам с образцами МТС, билайна и МегаФона в гиде нет.";
            else note="В профиле заданы оба раздела. Полного совпадения с образцами MTS_ru, VimpelCom_ru и MegaFon_ru в гиде нет.";
        }
        return "Защищённое соединение по Wi-Fi (IKE и ChildSAs). "+note+ProposalNames(pair)+
            " Это предложенные настройки. Факт регистрации VoWiFi проверяется на самой линии.";
    }

    static string Single(FileTrace trace,string prefix)
    {
        string? value=null;
        foreach(string t in trace.Tags)
        {
            if(!t.StartsWith(prefix,StringComparison.Ordinal))continue;
            if(value!=null)return "";
            value=t[prefix.Length..];
        }
        return value??"";
    }
    static string Audio(FileTrace trace,bool wide,bool detailed)
    {
        var prefix=wide?"wide":"narrow";
        var label=wide?"AMR-WB":"AMR-NB";
        var limit=wide?'8':'7';
        var mode=Single(trace,prefix+"m");
        var list=Single(trace,prefix+"s");
        bool chosen=mode.Length==1&&char.IsAsciiDigit(mode[0])&&mode[0]<=limit;
        bool group=list.Length>0&&list.Length<=9;
        for(int i=0;group&&i<list.Length;i++)
            group=char.IsAsciiDigit(list[i])&&list[i]<=limit&&(i==0||list[i]>list[i-1]);
        if(!chosen&&!group)return "";
        string values=group?string.Join(", ",list.ToCharArray()):"";
        if(!detailed)return label+(chosen?" · режим "+mode:" · режимы "+values);
        string suit=chosen?"Предпочтительный режим "+label+" — "+mode+".":"";
        string modes=group?"Набор режимов "+label+" — "+values+".":"";
        return (suit+" "+modes).Trim();
    }
    static string Count(FileTrace trace,string prefix)
    {
        string count=Single(trace,prefix+"count");
        if(count.Length is <1 or >2 || count[0]=='0' || !count.All(char.IsAsciiDigit)||
           !int.TryParse(count,out int n)||n is <1 or >12)return "";
        return "Различных номеров в списке — "+n+".";
    }
    internal static string AudioHint(FileTrace trace)
    {
        var wide=Audio(trace,true,false);
        return wide.Length>0?wide:Audio(trace,false,false);
    }
    // The following annotations describe individual keys. None are used
    // to decide whether a profile may be installed.
    internal static string MailType(FileTrace trace)
    {
        var t=trace.Tags;
        // A contradictory or old trace is insufficient to identify a service.
        if(t.Contains("vvm")||t.Contains("vno")==t.Contains("vim"))return "";
        return t.Contains("vno")?"none":"IMAP";
    }
    internal static string NetworkEvidence(FileTrace? trace,int i)
    {
        if(trace==null||i is not (6 or 18 or 27 or 28 or 29 or 30))return "";
        var keys=trace.Tags;
        var facts=new List<string>();
        void Mark(string key,string note)
        {
            if(keys.Contains(key))facts.Add(note);
        }
        Mark("+onlydata","Флаг DataOnlySubscription помечает подписку как предназначенную только для передачи данных.");
        Mark("+onlyactions","Установлен флаг DataOnlySubscriptionActions для действий с подпиской. Сам тип тарифа этот ключ не определяет.");
        if(i==18)
        {
            if(keys.Contains("meetdynamic")&&!keys.Contains("meetfixed"))
                facts.Add("Адрес MMTel в самом файле — шаблон с кодами страны и сети SIM. Шаблон соответствует формату 3GPP TS 23.003, раздел 13.10.");
            if(keys.Contains("meetfixed")&&!keys.Contains("meetdynamic"))
                facts.Add("В файле указан адрес MMTel с фиксированными кодами страны и сети. Формат описан в 3GPP TS 23.003, раздел 13.10.");
        }
        if(i==27)
        {
            Mark("+smszone","Для SMS указан местный часовой пояс (SMSUseLocalTZ).");
            Mark("+nomsisdn","SupportsSimWithNoMsisdn разрешает SIM без записанного номера. Это не определяет адрес активации.");
        }
        if(i is 28 or 29)
        {
            if(MailType(trace) is {Length:>0} type)
            {
                string message=type=="none"?"В VisualVoicemailServiceName указано «none». В этом поле служба не выбрана.":
                    "В VisualVoicemailServiceName указан тип «IMAP».";
                if(i==28)message+=" Это не номер для звонка.";
                if(i==29)message+=trace.Sources[i]=='-'?" Отдельного блока com.apple.voicemail.imap в профиле нет.":
                    " Блок com.apple.voicemail.imap проверен отдельно.";
                facts.Add(message);
            }
            else Mark("vvm","В VisualVoicemailServiceName есть запись. Само наличие поля не подтверждает работу почты.");
            Mark("vmtopic","Для уведомлений о голосовой почте указана отдельная тема PushSettings.VVMTopic.");
            Mark("vmreset","В файле есть отдельный контакт для сброса пароля почты. Набирать его для прослушивания не следует.");
            Mark("-vmpass","В VVMPasswordChangesSupported указано, что изменение пароля не поддерживается.");
            Mark("+vmpass","В VVMPasswordChangesSupported разрешено изменение пароля.");
            Mark("+nomsisdn","Профиль допускает SIM без записанного номера (SupportsSimWithNoMsisdn).");
        }
        if(i==30)
        {
            Mark("grantformat","Имя сервера из файла совпадает с формой на основе кодов сети из GSMA TS.43, раздел 2. Сервер не опрашивался.");
            Mark("planquery","В CellularPlanSettings есть отдельный запрос GetSubscriptionDetails для проверки подписки.");
            Mark("planinfo","В DataPlanProfileURL указан адрес для тарифного плана. Это не адрес проверки услуг.");
            if(!keys.Contains("planinfo")&&!keys.Contains("planquery"))Mark("dataplan","В CellularDataPlanSettings есть отдельные параметры тарифа.");
            Mark("setupplan","Найден раздел CellularPlanProvisioningSettings для настройки тарифного плана.");
            Mark("esimsetup","Есть настройки удалённого подключения SIM (RemoteCardProvisioningSettings).");
            Mark("-repeatsetup","Флаг повторного запуска активации пользователем (UserCanReinitiateActivation) выключен.");
            Mark("-primarysetup","В PrimaryDeviceGetsProvisioningInformation указано «нет» для получения настроек основным устройством.");
        }
        if(i is 18 or 30)
        {
            if(keys.Contains("onenetwork")&&!keys.Contains("severalnetworks"))facts.Add("В SupportedSIMs указан один код сети.");
            if(keys.Contains("severalnetworks")&&!keys.Contains("onenetwork"))facts.Add("В SupportedSIMs перечислены несколько кодов сети.");
            if(!keys.Contains("onenetwork")&&!keys.Contains("severalnetworks"))Mark("plmns","Есть отдельный список сетей SupportedPLMNs.");
        }
        return string.Join(" ",facts);
    }
    internal static string Describe(FileTrace? trace,int i)
    {
        if(trace==null)return "";
        var t=trace.Tags;
        string Record(string flag,string title)=>t.Contains("+"+flag)?title+" — да.":
            t.Contains("-"+flag)?title+" — нет.":"";
        string Join(params string[] parts)=>string.Join(" ",parts.Where(p=>p.Length!=0));
        return i switch
        {
            4 or 5=>Record("voicepref","Показывать переключатель голосового роуминга"),
            6=>Join(Audio(trace,true,true),Audio(trace,false,true),Record("legacy","Поддержка AMR-NB"),
                Record("sdpmode","Параметр режима в SDP (IncludeSDPModeChangeCapability)")),
            12 or 27=>Join(Record("local","Обязательный знак «+» при замене местного префикса SMS"),
                i==27?Count(trace,"reg"):"",i==27&&t.Contains("regblank")?"Поле номера регистрации оставлено пустым.":""),
            13=>Record("mmicenter","Разрешена команда MMI для SMS-центра"),
            16=>Handbook.BaseName(trace,true) is {Length:>0} label?"В дополнительном разделе IMS указано имя «"+label+"».":"",
            17 when t.Contains("+srvcc")||t.Contains("-srvcc")=>
                Record("srvcc","Сбрасывать регистрацию IMS при SRVCC")+" Это настройка при переходе из голосового вызова IMS в сеть с коммутацией каналов. Успешный переход она не гарантирует.",
            18=>Join(Record("confserial","Параметр списка участников конференции (SerializeParticipants)"),
                Record("confdialog","Отдельный диалог для подписки на события конференции")),
            19=>Record("eps","Повторная регистрация при возврате в LTE для звонка"),
            22=>Record("ratlabel","Показывать индикатор технологии доступа"),
            28=>Join(Count(trace,"mail"),t.Contains("vmname")?"В VoicemailPilotName есть название службы.":""),
            29=>Join(Record("vmdisk","Отдельное хранилище визуальной почты"),Record("vmgreet","Можно менять приветствие визуальной почты")),
            30=>Join(t.Contains("simserver")?"В отдельном наборе правил для части SIM есть адрес сервера. Применимость к этой линии неизвестна.":"",
                Record("epdg","Резервный поиск шлюза ePDG при подключении по Wi-Fi")),
            _=>""
        };
    }
}
