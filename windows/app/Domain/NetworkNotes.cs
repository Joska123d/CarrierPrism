namespace CarrierSelector;

// Optional, profile-only context. These data never affect the installation
// plan, comparison verdicts, device matching or the effective service flags.
// Schema A mirrors _NOTE_SWITCHES and _NOTE_CONTACTS in profile_info.py.
internal sealed class NetworkNotes
{
    enum Option
    {
        Rcs, RcsMenu, EncryptedRcs, PhysicalTransfer, OnDevice, CrossPlatform,
        EditAttach, SimApn, StopTethering, ShortCode, Flight, DropCs, ReRegister,
        EndOnTimeout, Prefix, SdpFallback, RingFallback, VolteUnavailable,
        ReferPeer, SubscribeAfter, Partial, SaWifi, SuppressSa, Vops, ClientTrash,
        OrderEvs, BlockCs, BlockRedial, RoamingMenu, SmsJunk,
        TetherUrl, TetherPhone, RcsServer, PushWifi, VolteHelp, WifiHelp, Transfer,
        AlternateData, AlternateShare, Count
    }

    readonly string[] parts;
    NetworkNotes(string[] values)=>parts=values;
    char this[Option key]=>parts[0][1+(int)key];

    // Restrict the optional list to SIP response numbers and classes. The
    // nonstandard token 4XXX is displayed literally and never interpreted.
    static bool InviteCodes(string list)
    {
        if(list is "" or "e")return true;
        if(list.Length>240)return false;
        int n=0;
        foreach(string value in list.Split(','))
        {
            if(++n>48)return false;
            if(value=="4XXX")continue;
            var s=value.AsSpan();
            if(s.StartsWith("-"))s=s[1..];
            if(s.Length!=3||s[0] is <'3' or >'6'||
               !(s[1]=='X'&&s[2]=='X'||char.IsAsciiDigit(s[1])&&char.IsAsciiDigit(s[2])))return false;
        }
        return true;
    }

    static bool Number(string raw,int maximum,bool allowText=false)
    {
        if(raw.Length==0)return true;
        var s=raw.AsSpan();
        if(allowText&&s[0]=='s')s=s[1..];
        if(s.Length is 0 or >6||s[0]=='0')return false;
        int n=0;
        foreach(char c in s)
        {
            if(!char.IsAsciiDigit(c))return false;
            n=n*10+(c-'0');
        }
        return n<=maximum;
    }

    internal static NetworkNotes? Parse(string raw)
    {
        if(raw.Length is <48 or >324||raw[0]!='A')return null;
        var values=raw.Split('.');
        if(values.Length!=9||values[0].Length!=1+(int)Option.Count)return null;
        bool any=false;
        for(int i=1;i<values[0].Length;i++)
        {
            char c=values[0][i];
            if(c=='-')continue;
            if(c!='1'&&(c!='0'||i-1>=(int)Option.TetherUrl))return null;
            any=true;
        }
        if(!any&&values.Skip(1).All(s=>s==""))return null;
        string bt=values[1];
        if(bt!=""&&(bt.Length is <2 or >4||bt[0] is not ('n' or 'l')||
           !(bt.AsSpan(1).SequenceEqual("0")||Number(bt[1..],255))))return null;
        if(!Number(values[2],65535)||!Number(values[3],86400,true)||!Number(values[4],600000)||
           !Number(values[5],600000,true)||!Number(values[6],3600)||
           values[7] is not ("" or "1" or "2" or "3" or "4")||!InviteCodes(values[8]))return null;
        return new(values);
    }

    string Switch(Option key,string description)=>this[key] switch
    {
        '1'=>description+" — да.",
        '0'=>description+" — нет.",
        _=>""
    };
    string Note(Option key,string message)=>this[key]=='1'?message:"";
    string Amount(int index,string title,string unit)
    {
        string raw=parts[index];
        return raw.Length==0?"":title+" — "+(raw[0]=='s'?raw[1..]:raw)+unit+
            (raw[0]=='s'?" (в файле записано текстом).":".");
    }
    static string Join(params string[] labels)=>string.Join(" ",labels.Where(l=>l.Length>0));

    internal string CallSetup()
    {
        string items=parts[8];
        string responses=items switch
        {
            ""=>"",
            "e"=>"Список ответов на INVITE для перехода к обычному вызову в файле пуст.",
            _=>"Ответы на INVITE в правиле CSFB — "+items.Replace(",",", ")+"."
        };
        var detail=Join(responses,
            items.Contains("4XXX",StringComparison.Ordinal)?"В профиле буквально указано «4XXX». Это нестандартная запись, её смысл не установлен.":"",
            Switch(Option.SdpFallback,"Резерв при ошибке согласования SDP"),
            Switch(Option.RingFallback,"Резерв при истечении времени ожидания сигнала вызова"),
            Switch(Option.DropCs,"Сброс регистрации IMS при CSFB"));
        return detail==""?"":detail+" CSFB относится к установлению звонка через 2G или 3G. Сохранение уже начатого разговора при смене сети проверяется отдельно.";
    }

    string Messages()
    {
        string options=Join(Switch(Option.Rcs,"RCS по умолчанию"),
            Switch(Option.RcsMenu,"Показывать переключатель RCS"),
            Switch(Option.EncryptedRcs,"Флаг сквозного шифрования RCS (SupportsE2EE)"),
            Note(Option.RcsServer,"Для настройки RCS задан сервер."));
        return options==""?"":options+" Это параметры файла. Уточните тип сообщения при отправке. Зелёным показаны также RCS и MMS.";
    }

    internal string BluetoothLimit=>parts[1]==""?"":Tethering();
    string Tethering()
    {
        string bt=parts[1];
        string limit=bt==""?"":"Лимит подключений по Bluetooth в профиле — "+bt[1..]+
            (bt[0]=='l'?" (одно значение в списке).":".")+" Он не задаёт число клиентов Wi-Fi и не подтверждает доступность раздачи по тарифу.";
        bool site=this[Option.TetherUrl]=='1',phone=this[Option.TetherPhone]=='1';
        string info=site&&phone?"Для раздачи указаны адрес сайта и номер для связи.":
            site?"Для раздачи указан адрес сайта.":phone?"Для раздачи указан номер для связи.":"";
        return Join(limit,info,Switch(Option.StopTethering,"Отключать соединение раздачи при проверке доступа"),
            Note(Option.AlternateShare,"В fallback-apns есть отдельная резервная запись для раздачи."));
    }

    string Transfer()
    {
        string options=Join(Switch(Option.PhysicalTransfer,"Перенос физической SIM на eSIM"),
            Switch(Option.OnDevice,"Преобразование SIM в eSIM на этом устройстве"),
            Switch(Option.CrossPlatform,"Перенос SIM между платформами"),
            Note(Option.Transfer,"В списке действий есть TransferSIMService."));
        return options==""?"":options+" Это настройки профиля. Нужна поддержка оператора. Перенос своего номера к другому оператору оформляют отдельно.";
    }

    string VoiceRestrictions()
    {
        string settings=Join(Switch(Option.BlockCs,"Блокировка вызовов через сети 2G и 3G (BlockCallsOverCS)"),
            Switch(Option.BlockRedial,"Запрет автоматического повтора вызова через 2G или 3G"));
        return settings==""?"":settings+" Ограничения из профиля сами по себе не определяют, пройдёт ли звонок с этой SIM.";
    }

    string FlightRule()
    {
        string rule=Switch(Option.Flight,"Сброс регистрации IMS при переключении авиарежима");
        return rule==""?"":rule+" Повторная регистрация и разрешение звонков по Wi-Fi задаются отдельно.";
    }

    internal string Describe(int row)=>row switch
    {
        0=>Join(CallSetup(),Amount(3,"Срок регистрации IMS в файле"," с")),
        1=>Join(Switch(Option.VolteUnavailable,"Отключать переключатель VoLTE в несовместимом состоянии"),
                Switch(Option.Vops,"Не связывать видимость переключателя VoLTE с признаком поддержки голоса VoPS в сети"),
                Note(Option.VolteHelp,"В профиле указан сайт поддержки VoLTE.")),
        2=>Join(Note(Option.PushWifi,"В файле есть отдельная тема уведомлений VoWiFi."),
                Note(Option.WifiHelp,"В профиле указан сайт поддержки VoWiFi.")),
        4=>Switch(Option.RoamingMenu,"Отдельный переключатель передачи данных в международном роуминге"),
        6=>Switch(Option.OrderEvs,"Сортировка предложений EVS по идентификатору кодека"),
        7=>Switch(Option.SaWifi,"Разрешать 5G SA при подключении к Wi-Fi (AllowSAOnWiFiAssociation)"),
        10=>Switch(Option.SuppressSa,"Ограничивать SA при смене сети (SuppressSAInOverCellHandover)"),
        11=>Switch(Option.SmsJunk,"Показывать возможность пожаловаться на SMS"),
        12=>Messages(),
        13=>Amount(4,"Время ожидания ответа USSD в IMS"," мс"),
        14=>Join(Switch(Option.EditAttach,"Правка APN регистрации (AllowAttachAPNEditing)"),
                 this[Option.EditAttach]!='-'?"Правка APN интернета и раздачи задаётся отдельно.":"",
                 Switch(Option.SimApn,"Флаг SupportsSIMAPN"),
                 Note(Option.AlternateData,"В fallback-apns указана резервная точка доступа для данных.")),
        15=>Tethering(),
        17=>Join(Switch(Option.ReRegister,"Повторная регистрация IMS при переходе между сотовыми сетями"),
                 Switch(Option.EndOnTimeout,"Снимать регистрацию IMS при истечении времени перехода"),
                 Switch(Option.Prefix,"Задавать префикс IPv6 при переходе")),
        18=>Join(Switch(Option.ReferPeer,"Отправлять запрос REFER участнику"),
                 Switch(Option.SubscribeAfter,"Подписка на статус конференции после REFER"),
                 Switch(Option.Partial,"Считать все уведомления конференции частичными"),
                 Amount(5,"Ожидание удержания при объединении вызовов"," мс")),
        21=>VoiceRestrictions(),
        22=>parts[7] switch
        {
            ""=>"",
            var n=>"Для 5G mmWave отдельно задана метка "+
                (n switch{"1"=>"NRPlus","2"=>"NRCA","3"=>"NRUWB",_=>"NRUC"})+
                ". Она не меняет подпись LTE и не подтверждает наличие покрытия."
        },
        25=>Join(Amount(2,"Порог перехода от SMS к MMS по размеру сообщения"," байт"),
                 Switch(Option.ShortCode,"Отправлять текстовые MMS на короткие номера как SMS")),
        29=>Join(Switch(Option.ClientTrash,"Корзиной голосовой почты управляет клиент"),
                 Amount(6,"Значение MaxGreetingDuration в файле","")),
        30=>Transfer(),
        // The extra row is deliberately separate from the 31 policy fields.
        AirplaneRow=>FlightRule(),
        _=>""
    };

    internal const int AirplaneRow=31;
}
