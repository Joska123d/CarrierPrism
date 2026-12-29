namespace CarrierSelector;

// Facts about neighbouring settings and other public examples. Only values
// declared in the selected file contribute to a direct comparison. The line
// below a missing declaration is a separate observation and has its own scope.
internal static class FieldContext
{
    // Only the embedded first-hand examples enter this index. A derivative
    // release referring to the same set of files is not another observation.
    sealed class Statistics
    {
        public int Total;
        public readonly int[] Direct=new int[31];
        public readonly FieldSupport.Seen?[] One=new FieldSupport.Seen?[31];
    }
    // Looking up one network must not parse all twelve thousand field traces.
    // Reuse the read-only index used in «Другие выпуски». A table is retained
    // only for a matching (platform, profile) pair that has been opened.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FieldSupport.Seen[],Statistics> history=new();
    static Statistics? Seen(GuideFile f,int i)
    {
        if(i is <0 or >=31||f.Bundled||Platform(f) is not {} tablet||
           FieldSupport.Samples(tablet,f.Name) is not {} samples)return null;
        return history.GetValue(samples,static same=>
        {
            var row=new Statistics();
            foreach(var sample in same)
            {
                var file=sample.File;
                if(FileTrace.Read(file).Trace is not {} trace)continue;
                row.Total++;
                for(int n=0;n<31;n++)
                {
                    if(trace.Sources[n] is not ('p' or 'b'))continue;
                    string value=file.Values[n];
                    if(FieldReading.Empty(value)||value==Handbook.Absent||value==Handbook.Hidden)continue;
                    row.Direct[n]++;
                    row.One[n]??=sample;
                }
            }
            return row;
        });
    }
    internal static string History(GuideFile f,int i)
    {
        if(Seen(f,i) is not {Total:>0} stats)return "";
        return stats.Direct[i]>0?$"В гиде · задано в {stats.Direct[i]} из {stats.Total}":
            stats.Total==1?"В гиде · без значения в одном примере":
            $"В гиде · не задано в {stats.Total} из {stats.Total}";
    }
    internal static string HistoryNote(GuideFile f,int i)
    {
        if(Seen(f,i) is not {Total:>0} stats||stats.Direct[i]!=0)return "";
        return stats.Total==1?"В единственном примере этого профиля в гиде параметр тоже не задан.":
            $"В гиде проверены все примеры этого профиля для той же платформы ({stats.Total} из {stats.Total}). "+
            "Отдельного значения нет ни в одном.";
    }
    internal static string ExampleNote(GuideFile f,int i)
    {
        if(Seen(f,i)?.One[i] is not {} sample)return "";
        var profile=sample.File;
        string location=FileTrace.Read(profile).Trace?.Sources[i]=='b'?"в дополнении для модели":"в основном файле";
        string value=i switch
        {
            18 or 30=>"есть запись об адресе",
            27 or 28=>"есть запись о номере",
            _=>profile.Values[i]
        };
        return $"Для сравнения в гиде — {sample.Set.Title}, {profile.Caption}. Там {location} указано «{value}». "+
            "К выбранному профилю это значение не применяется.";
    }
    internal static bool? Platform(GuideFile f)
    {
        if(f.CatalogFamily is not {} family)return f.Observed?.Tablet;
        if(string.IsNullOrEmpty(family.Product)||!family.Product.StartsWith("iPhone",StringComparison.Ordinal)&&
           !family.Product.StartsWith("iPad",StringComparison.Ordinal))return null;
        return f.Observed!=null&&f.Observed.Tablet!=family.Tablet?null:family.Tablet;
    }
    static FieldReference? Operator(GuideFile f,int i)=>
        !f.Bundled&&Platform(f) is {} tablet?Handbook.Manual.OperatorReference(f,tablet,i):null;
    internal sealed record Topic(int Row,string Caption,string Tip,string Local,string External="",string Source="");
    // Never infer RCS or eSIM from generic help text. External facts carry the
    // operator's own SIM scope and stay independent from settings in the file.
    internal static IEnumerable<Topic> Topics(GuideFile file,bool tablet)
    {
        if(Platform(file)!=tablet)yield break;
        var extra=FileTrace.Read(file).Trace?.Notes;
        var help=Handbook.Manual.OperatorReference(file,tablet,30);
        if(help!=null&&!help.Fact.Contains("eSIM",StringComparison.Ordinal))help=null;
        string transfer=file.Field(Handbook.Server)==Handbook.Hidden?"":extra?.Describe(30)??"";
        if(file.Field(Handbook.Server)!=Handbook.Hidden&&ServiceEvidence.Find(file)?.Moving is {Length:>0} action)
            transfer=transfer.Length==0?action:transfer+"\n"+action;
        if(help!=null||transfer!="")
            yield return new(30,help!=null||transfer.Contains("eSIM",StringComparison.Ordinal)?"eSIM":"Перенос SIM",
                "Подключение и перенос SIM.",transfer,help?.Fact??"",help?.Source??"");
        // Use the ordinary projections. A conditional access point can never
        // become a universal recommendation in the summary.
        if(file.Values is {Length:31})
        {
            var fields=Handbook.Examples.Fields;
            var data=FieldReading.For(file,fields[14]);
            var share=FieldReading.For(file,fields[15]);
            static bool Known(FieldReading f)=>f.Kind is not (ReadingSource.Masked or ReadingSource.Unavailable)
                &&!FieldReading.Empty(f.Value);
            if(Known(data)&&Known(share))
            {
                var instructions=Handbook.Manual.OperatorReference(file,tablet,14)??
                    Handbook.Manual.OperatorReference(file,tablet,15);
                string apn="Интернет · "+data.Short+"\nРаздача · "+share.Short;
                yield return new(14,"APN","Интернет и режим модема.",apn,instructions?.Fact??"",instructions?.Source??"");
            }
        }
        if(extra==null)yield break;
        if(!tablet&&extra.Describe(12) is {Length:>0} rcs)
            yield return new(12,"RCS","Настройки сообщений в файле.",rcs);
        if(extra.BluetoothLimit is {Length:>0} bluetooth)
            yield return new(15,"Bluetooth","Лимит подключений в режиме модема.",bluetooth);
        if(!tablet&&extra.CallSetup() is {Length:>0} calls)
            yield return new(0,"Начало звонка","Переход с LTE до начала разговора.",calls);
    }
    internal static string MainHint(GuideFile file,int i)=>
        Operator(file,i) is {Highlight:true} advice?advice.Hint:"";
    internal static bool LteTablet(GuideFile file,int i)=>
        i is 7 or 8 or 9 or 10&&Platform(file)==true&&
        (file.CatalogFamily is {} target?NetworkGuide.For(target.Product):file.Observed?.Radio)==RadioClass.LteOnly;
    internal static string Declaration(GuideFile f,int i)=>Operator(f,i)?.Fact??"";
    // Only positive listings may add context when the current file is silent.
    // They describe a service on that network's own SIM. They never fill the raw flag.
    static (char Flag,string Service,string Limit) Offer(int i)=>i switch
    {
        0 or 1 or 21=>('v',"VoLTE","Отметка не задаёт видимость меню или выбор 3G."),
        6=>('v',"VoLTE","По списку услуг нельзя определить кодек конкретного звонка."),
        18=>('v',"VoLTE","Работа конференций и адрес сервера требуют отдельной проверки."),
        2 or 3 or 16=>('w',"вызовы по Wi-Fi","В справке нет правил выбора сети и текста индикатора."),
        4 or 5=>('w',"вызовы по Wi-Fi","Доступность в роуминге и приоритет сети уточняйте отдельно."),
        12=>('w',"вызовы по Wi-Fi","Приём и отправка SMS без сотового сигнала могут отличаться."),
        17=>('w',"вызовы по Wi-Fi","Перенос уже начатого разговора этим не подтверждается."),
        7 or 8 or 9 or 10=>('5',"5G","Выбор режима и доступность переключателей зависят и от устройства."),
        19=>('5',"5G","Из этого списка нельзя установить поддержку VoNR."),
        23=>('5',"5G","Это не определяет маршрут SMS."),
        15=>('p',"режим модема","APN и ограничения для выбранного тарифа уточняйте отдельно."),
        20 or 22=>('l',"LTE","Обозначение сети и выбор 3G определяются отдельно."),
        28 or 29=>('m',"визуальная почта","Номер для прослушивания и параметры IMAP здесь не приводятся."),
        _=>default
    };
    static NetworkReference? Positive(GuideFile f,int i,string near)
    {
        var flag=Offer(i).Flag;
        if(flag=='\0'||f.Bundled||near.Contains("Apple",StringComparison.Ordinal)||
           Platform(f) is not {} tablet||Operator(f,i)!=null||LteTablet(f,i))return null;
        if(tablet&&i is not (7 or 8 or 9 or 10 or 15 or 20 or 22))return null;
        var match=Handbook.NetworksFor(tablet)?.Find(f,tablet);
        return match?.Network.Offers.Contains(flag)==true?match:null;
    }
    internal static string NetworkNote(GuideFile f,int i,string near)
    {
        if(Positive(f,i,near) is not {} item)return "";
        var info=Offer(i);
        string device=item.Network.Tablet?"iPad":"iPhone";
        return $"{item.Caption}. Справка Apple для {device}, статья {item.Network.Article} от {item.Date}. "+
            $"В сети оператора для собственной SIM указана услуга «{info.Service}». "+info.Limit;
    }
    internal static NetworkReference? ReadingLink(GuideFile f,int i,FieldReading cell)=>
        Citation(f,i,cell.Secondary)??(cell.Kind==ReadingSource.Omitted?Positive(f,i,cell.Secondary):null);

    static NetworkReference? Listed(GuideFile f,int i)
    {
        if(i==30&&Platform(f)==true)
        {
            var tablet=Handbook.NetworksFor(true)?.Find(f,true);
            return tablet?.Network.Offers.Contains('e')==true?tablet:null;
        }
        if(i is not (6 or 18 or 28 or 29)||Platform(f)!=false)return null;
        return Handbook.Networks?.Find(f,false);
    }
    static string DirectoryNote(NetworkReference source,int i)
    {
        if(i==30)return "Apple · у оператора есть eSIM для iPad";
        bool voice=i is 6 or 18;
        if(source.Network.Offers.Contains(voice?'v':'m'))
            return voice?"Apple · VoLTE у оператора":"Apple · визуальная почта у оператора";
        return voice?"В перечне Apple нет отметки VoLTE":"У Apple нет отметки визуальной почты";
    }
    internal static NetworkReference? Citation(GuideFile f,int i,string near)=>
        near.Contains("Apple",StringComparison.Ordinal)&&Listed(f,i) is {} listed&&
        DirectoryNote(listed,i)==near?listed:null;
    internal static string DirectoryExplanation(GuideFile f,int i,string near)
    {
        if(Citation(f,i,near) is not {} listed)return "";
        if(i==30)return $"{listed.Caption}. Справка Apple для iPad, статья {listed.Network.Article} от {listed.Date}. "+
            "Для собственной SIM этого оператора указана поддержка eSIM. Адрес сервера проверки услуг в справке не приводится.";
        string explanation=near.StartsWith("Apple ·",StringComparison.Ordinal)?
            "Услуга указана для собственной SIM этого оператора. На другую сеть это не переносится.":
            "Для собственной SIM этого оператора в списке нет отдельной отметки. Услуга всё равно может работать.";
        return $"{listed.Caption}. Справка Apple для iPhone, статья {listed.Network.Article} от {listed.Date}. "+explanation;
    }

    internal static (string Label,string Value,string Explanation) Local(GuideFile f,FileTrace? trace,int i)
    {
        if(i is not (0 or 1 or 2 or 7 or 8 or 9)||f.Observed is not {Regions:true} observed||observed.Tablet&&i<7||
           Handbook.Markets?.Home(trace) is not {} region||
           observed.Country(region.Key) is not {Length:2} flags||
           flags[0] is not {Length:31} main||main[i] is not ('1' or '0'))return ("","","");
        string flag=FieldReading.Encoded(main[i]);
        string text=$"HomeBundleIdentifier в профиле ссылается на {region.Bundle}. В этом файле для того же параметра указано «{flag}». "+
            "Это настройка исходного региона профиля, а не указание страны вашей SIM.";
        return (region.Caption,flag,text);
    }
    internal static string Reason(FileTrace? trace)
    {
        if(trace==null)return "";
        bool space=trace.Tags.Contains("spaceurl"),user=trace.Tags.Contains("restrictedurl");
        return space==user?"":space?"Есть адрес с пробельным символом":"Есть адрес с закрытой частью";
    }
    internal static string StatusLabel(FileTrace? trace)=>Handbook.IndexedName(trace,"barname");
    static string Voicemail(GuideFile file,FileTrace trace)
    {
        if(trace.Sources[28] is not ('b' or 'p'))return "";
        return file.Values[28] switch
        {
            "Короткий номер"=>"Указан короткий номер почты",
            "Номер задан"=>"Есть номер голосовой почты",
            { } n when n.StartsWith("Международный",StringComparison.Ordinal)=>"Есть международный номер почты",
            _=>trace.Tags.Contains("blankvm")?"Номер почты оставлен пустым":""
        };
    }
    static string Role(FileTrace trace,int index)
    {
        var t=trace.Tags;
        if(t.Contains("apnnone"))return "В пакете нет списка APN";
        if(t.Contains("apnzero"))return "Список APN пуст";
        if(index is 25 or 26)
        {
            int codes=Handbook.NumberTag(trace,"routes");
            if(t.Contains("techonly"))return "Есть APN только с маской технологии";
            if(codes is >=0 and <=7)
            {
                if((codes&4)!=0)return "Роль MMS есть в вариантах APN";
                return codes==3?"Варианты APN · интернет и раздача":"В вариантах APN нет роли MMS";
            }
        }
        int roles=Handbook.NumberTag(trace,"roles");
        if(roles is <0 or >6)return "";
        return index switch
        {
            14 when (roles&1)!=0=>"Есть запись для интернета",
            15 when (roles&2)!=0=>"Есть запись для раздачи",
            15 when (roles&1)!=0=>"Для интернета есть отдельная запись",
            25 or 26 when (roles&4)!=0=>"Есть запись APN для MMS",
            26=>"В списке APN нет роли MMS",
            _=>roles switch
            {
                1=>"Среди трёх ролей · интернет",
                3=>"Есть роли интернета и раздачи",
                5=>"Есть роли интернета и MMS",
                0=>"Ролей интернета, раздачи и MMS нет",
                _=>""
            }
        };
    }
    internal static string Related(GuideFile f,FileTrace? trace,int i)
    {
        if(trace==null||f.Values.Length!=31||i is <0 or >=31)return "";
        var t=trace.Tags;
        if(t.Contains("triinfo"))return "В файле только правила SIM и сведения TRI";
        string Flag(string token,string label)=>t.Contains("+"+token)?label+" · вкл.":
            t.Contains("-"+token)?label+" · выкл.":"";
        string Ims()
        {
            if(Flag("ims","Поддержка IMS") is {Length:>0} cap)return cap;
            if(t.Contains("imsrole"))return "Есть запись APN для IMS";
            if(t.Contains("imsbranch"))return "Есть вариант APN для IMS";
            if(Flag("volte","Поддержка VoLTE") is {Length:>0} available)return available;
            return Direct(0)&&f.Values[0] is "Включено" or "Выключено"
                ?"VoLTE по умолчанию · "+f.Values[0].ToLowerInvariant():"";
        }
        bool Direct(int k)=>trace.Sources[k] is 'p' or 'b'&&!FieldReading.Empty(f.Values[k])&&
            f.Values[k]!=Handbook.Absent&&f.Values[k]!=Handbook.Hidden;
        switch(i)
        {
            case 6:
                if(Flag("sdpmode","Смена режима в SDP") is {Length:>0} change)return change;
                if(Flag("codecrtp","Указание полосы в SDP") is {Length:>0} width)return width;
                if(Ims() is {Length:>0} audio)return audio;
                break;
            case 14 or 15 or 25:
                if(Role(trace,i) is {Length:>0} roles)return roles;
                if(i==25&&Direct(26))return "Указан адрес центра MMS";
                if(t.Contains("attach"))return "Есть отдельный Attach APN";
                break;
            case 16:
                if(StatusLabel(trace) is {Length:>0} name)return "Подпись сотовой сети · "+name;
                break;
            case 18:
                if(Flag("confserial","SerializeParticipants") is {Length:>0} serial)return serial;
                if(Flag("confdialog","Подписка в отдельном диалоге") is {Length:>0} dialog)return dialog;
                if(t.Contains("conf"))return "Есть другие правила конференций";
                if(Flag("ssims","Доп. услуги через IMS") is {Length:>0} extra)return extra;
                if(Flag("ss","Доп. услуги") is {Length:>0} other)return other;
                if(Ims() is {Length:>0} ims)return ims;
                break;
            case 26:
                if(Direct(25))return "Указан APN для MMS";
                if(Role(trace,i) is {Length:>0} config)return config;
                break;
            case 27:
                if(Flag("regopt","Запрос согласия на регистрацию") is {Length:>0} opt)return opt;
                if(Direct(11)&&f.Values[11] is "Включено" or "Выключено")return "SMS через IMS в LTE · "+f.Values[11].ToLowerInvariant();
                if(Flag("smstransport","Резервный маршрут SMS") is {Length:>0} route)return route;
                if(Flag("regstorage","Ответ при заполнении памяти SMS") is {Length:>0} store)return store;
                if(t.Contains("+multinet"))return "Есть признак GlobalMVNO";
                break;
            case 28:
                if(t.Contains("vmname"))return "Указано имя почтовой службы";
                if(t.Contains("vmabroadshort")||t.Contains("vmabroadintl")||t.Contains("vmabroadset"))return "Указан номер для роуминга";
                if(ServiceFacts.MailType(trace) is {Length:>0} format)return "Поле службы · "+format;
                if(t.Contains("vvm"))return "Есть запись о типе почтовой службы";
                if(Direct(29))return "Заданы параметры IMAP";
                break;
            case 29:
                if(Flag("vmport","Отдельный порт SMS для почты") is {Length:>0} port)return port;
                if(Voicemail(f,trace) is {Length:>0} vm)return vm;
                break;
            case 30:
                if(Flag("servicecfg","Настройка услуг оператором") is {Length:>0} setup)return setup;
                break;
        }
        if(i is 28 or 29)
        {
            if(t.Contains("vmrole"))return "Есть APN для визуальной почты";
            if(t.Contains("vmbranch"))return "Есть вариант APN для визуальной почты";
        }
        if((i is 6 or 18 or 27 or 28 or 29)&&t.Contains("+onlydata"))
            return "Профиль · только передача данных";
        if(i is 28 or 29)
        {
            if(t.Contains("vmtopic"))return "Есть настройки уведомлений о почте";
            if(t.Contains("+vmpass")||t.Contains("-vmpass"))return Flag("vmpass","Смена пароля VVM");
            if(t.Contains("vmreset"))return "Есть отдельный номер сброса пароля";
            if(t.Contains("+nomsisdn"))return "Допускается SIM без номера";
            if(i==28&&t.Contains("+vmdata"))return "VVM · без ограничения роуминга";
            if(i==29&&(t.Contains("vmabroadshort")||t.Contains("vmabroadintl")||t.Contains("vmabroadset")))
                return "Есть номер почты для роуминга";
        }
        if(i==27)
        {
            if(t.Contains("+nomsisdn"))return "Допускается SIM без номера";
            if(t.Contains("+smszone"))return "SMS · местный часовой пояс";
        }
        if(i==30)
        {
            if(t.Contains("planquery"))return "Есть запрос состояния подписки";
            if(t.Contains("planinfo"))return "Есть адрес настройки тарифа";
            if(t.Contains("setupplan"))return "Есть настройки подключения тарифа";
            if(t.Contains("dataplan"))return "Есть настройки тарифного плана";
            if(t.Contains("esimsetup"))return "Есть настройки подключения SIM";
            if(t.Contains("-repeatsetup"))return "Повторная активация в меню выкл.";
        }
        // A highlighted note has its own headline. Preserve independent evidence
        // from the directory in the details, including a missing service mark.
        if(i is 6 or 18 or 28 or 29&&Operator(f,i) is {} service&&
           (!service.Highlight||Listed(f,i)==null))return service.Hint;
        if(Listed(f,i) is {} listing)return DirectoryNote(listing,i);
        if(i is 28 or 29)
        {
            if(t.Contains("techonly"))return "У части APN указана только технология";
            if(t.Contains("vmclear")&&!t.Contains("vmrole")&&!t.Contains("vmbranch"))return "В списке APN нет роли почты";
        }
        if(i==30)
        {
            if(t.Contains("+onlyactions"))return "Есть действия с подпиской на данные";
            if(t.Contains("onenetwork")&&!t.Contains("severalnetworks"))return "В SupportedSIMs одна сеть";
            if(t.Contains("severalnetworks")&&!t.Contains("onenetwork"))return "В SupportedSIMs несколько сетей";
            if(t.Contains("plmns"))return "Есть список сетей SupportedPLMNs";
            if(t.Contains("simcriteria"))return "В файле есть условия выбора SIM";
            if(t.Contains("attach"))return "Есть APN для регистрации в сети";
            if(t.Contains("apnzero"))return "Список APN пуст";
            if(t.Contains("+editdata"))return "Разрешено менять APN интернета";
        }
        if(f.Observed!=null&&Platform(f)!=null&&f.Observed.Services(i) is {Length:>0} context)return context;
        return History(f,i);
    }
    internal static string Evidence(GuideFile f,FileTrace? trace,int i,string near)
    {
        if(trace==null||near=="")return "";
        if(DirectoryExplanation(f,i,near) is {Length:>0} source)return source;
        if(f.Observed?.Corroboration(i,near) is {Length:>0} common)return common;
        if(near.StartsWith("В гиде ·",StringComparison.Ordinal))
            return "Проверены первичные примеры с тем же названием профиля отдельно для iPhone и iPad. "+
                "Считались только явные значения в основном файле и дополнении для модели. "+
                "Один и тот же файл может входить в несколько прошивок. Значения из других выпусков не переносятся.";
        if(trace.Tags.Contains("triinfo"))return "В словаре только SupportedSIMs, DerTriFileName и DerTriFileVersion. "+
            "Из этого служебного набора нельзя определить условия обслуживания.";
        return i switch
        {
            6 or 18 when near=="Есть вариант APN для IMS"=>
                "В apns → configuration отмечена роль IMS (type-mask 131072). Она не определяет кодек или работу конференций.",
            6 or 18 when near.StartsWith("VoLTE по умолчанию",StringComparison.Ordinal)=>
                "EnableVolteByDefault найден в том же профиле. Это отдельное правило для голосовых вызовов в LTE.",
            6 or 18 when near=="Есть запись APN для IMS"=>
                "В списке APN отмечена роль IMS (type-mask 131072). По ней нельзя определить кодек или возможность объединения вызовов.",
            6 or 18 when near.StartsWith("Поддержка IMS",StringComparison.Ordinal)=>
                "Проверен SupportsImsCapability. Этот признак относится к IMS в целом.",
            18 when near.StartsWith("Доп. услуги",StringComparison.Ordinal)=>
                "SupportsSupplementaryServices и SupportsSupplementaryServicesOverIMS не указывают адрес сервера конференций.",
            25 or 26 when near=="Есть APN только с маской технологии"=>
                "В списке есть запись с tech-type-mask без type-mask. По ней одной нельзя назначить APN для MMS.",
            25 or 26 when near.Contains("вариант",StringComparison.OrdinalIgnoreCase)=>
                "Сверены биты 1 для интернета, 16 для раздачи и 4 для MMS в type-mask основного списка и всех вариантов apns → configuration. Адрес MMSC настраивается отдельно.",
            14 or 15 or 25 or 26 when near=="Есть отдельный Attach APN"=>
                "AttachAPN относится к регистрации устройства в сети. Не подставляйте его вместо APN интернета, MMS или раздачи.",
            14 or 15 or 25 or 26 when near.Contains("рол",StringComparison.Ordinal)||near.Contains("запись",StringComparison.Ordinal)=>
                "В списке apns отдельно проверены маски для интернета (1), раздачи данных (16) и MMS (4). Наличие роли не гарантирует, что имя точки заполнено.",
            16 when StatusLabel(trace)!=""=>
                "В StatusBarImages указан StatusBarCarrierName для сотовой сети. Он не задаёт подпись при Wi-Fi-звонке.",
            27 when near.StartsWith("Запрос согласия",StringComparison.Ordinal)=>
                "RegistrationOptInRequired описывает согласие на регистрацию, но не содержит номер активации iMessage.",
            27 when near=="Есть признак GlobalMVNO"=>
                "В файле проверен GlobalMVNO. Он не указывает, куда будет отправлено сообщение для активации.",
            28 or 29 when near.EndsWith("APN для визуальной почты",StringComparison.Ordinal)=>
                "В type-mask точки доступа отмечен бит 2 для визуальной почты. Номер для набора и параметры IMAP из этого признака не следуют.",
            28 or 29 when near=="В списке APN нет роли почты"=>
                "У всех точек доступа и их вариантов проверены type-mask. Бит 2 для визуальной почты не выставлен. По этому признаку нельзя судить о наличии почты у оператора.",
            28 or 29 when near=="У части APN указана только технология"=>
                "В списке есть tech-type-mask без type-mask. Маска технологии не определяет, для чего используется точка доступа.",
            30 when near=="В файле есть условия выбора SIM"=>
                "В SupportedSIMs есть правила сопоставления профиля с SIM. Эти правила не задают адрес сервера.",
            30 when near=="Разрешено менять APN интернета"=>
                "В маске редактирования APN установлен бит 1 для интернета. Это разрешение профиля, а не адрес сервера или гарантия наличия меню.",
            30 when near=="Есть APN для регистрации в сети"=>
                "В AttachAPN есть запись для регистрации в сети. Это отдельная настройка, не связанная с адресом проверки услуг.",
            30 when near.StartsWith("Настройка услуг",StringComparison.Ordinal)=>
                "Проверен RequiresServiceProvisioning. Он не указывает, к какому серверу обратится устройство.",
            _=>""
        };
    }
}
