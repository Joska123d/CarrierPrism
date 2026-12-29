namespace CarrierSelector;

// This reference has no dependency on a device, the user's profiles or the network.
// The short reference printed on each card can also be looked up independently.
internal sealed record GlossaryEntry(string Id,string Russian,string English,string BodyRu,string BodyEn,
                                    string Source,string Aliases="")
{
    internal string Title(bool english)=>english?English:Russian;
    internal string Explanation(bool english)=>english?BodyEn:BodyRu;
    internal string Code {get;}=ProfileRow.Normalize(Id);
    internal string Names {get;}=ProfileRow.Normalize(string.Join(' ',Russian,English,Aliases));
    internal string Content {get;}=ProfileRow.Normalize(string.Join(' ',BodyRu,BodyEn,Source));
    internal bool Abbreviation=>Id.Any(char.IsUpper)||Id.Any(char.IsDigit);
}

internal static class ProfileGlossary
{
    const string Voice="GSMA IR.92 · IR.51",Evs="3GPP TS 26.441 · TR 26.952, 5.1";
    const string Nr="3GPP TS 38.101-1, 5.2",Services="GSMA TS.43",Apn="Apple 102483";
    const string Radio="Apple 108383 · 108787",Settings="Apple 109324",Messaging="Apple 104972";

    internal static readonly GlossaryEntry[] All=[
        new("2G","Связь второго поколения","Second-generation mobile networks",
            "В сетях GSM можно звонить и отправлять SMS. Резервный путь через 2G поможет только там, где сеть работает и доступна вашей SIM.",
            "GSM networks can carry calls and texts. A 2G fallback only helps where that network is still available to your SIM.",
            "3GPP TS 23.040","GSM GPRS EDGE резерв"),
        new("3G","Связь третьего поколения","Third-generation mobile networks",
            "Во время звонка iPhone может перейти с LTE на 3G. Если оператор уже отключил 3G, пункт в меню не вернёт эту сеть.",
            "An iPhone can move from LTE to 3G for a call. A menu option cannot restore a 3G network that the carrier has shut down.",
            "3GPP TS 23.216","UMTS WCDMA HSPA"),
        new("4G","Связь четвёртого поколения","Fourth-generation mobile networks",
            "Оператор может обозначить LTE на экране как 4G. Параметр подписи меняет текст значка. Для разговора через LTE дополнительно нужна услуга VoLTE.",
            "A carrier may label LTE as 4G on screen. The label controls the icon text. Calls over LTE also require VoLTE.",
            "Apple · iPhone · iphef7bb57dc","4джи индикатор значок подпись сети"),
        new("5G","Связь пятого поколения","Fifth-generation mobile networks",
            "Для подключения нужны совместимые модель, тариф и покрытие. В режиме «Авто 5G» устройство может выбрать LTE ради экономии заряда. Один значок 5G не доказывает передачу данных через 5G.",
            "You need a compatible device, plan and coverage. In 5G Auto the device can choose LTE to save battery. A 5G icon alone does not confirm that data is flowing over 5G.",
            Radio,"5джи Show5GSwitch 5G Auto авто переключатель"),
        new("AMR-WB","Широкополосный речевой кодек","Adaptive Multi-Rate Wideband",
            "Передаёт более широкий диапазон звуков речи, чем узкополосный AMR. Даже если EVS в файле не указан, разговор может идти с широкополосным звуком.",
            "Carries more of the speech spectrum than narrowband AMR. A call may still use wideband audio even when EVS is absent from the file.",
            "3GPP TS 26.171 · TS 26.446","HD Voice"),
        new("APN","Имя точки доступа","Access Point Name",
            "По этому имени оператор выбирает подключение для интернета, раздачи или MMS. Значения могут различаться. Неверный APN может оставить вас без связи с интернетом. Уточните его у оператора.",
            "The carrier uses this name to select a data connection for internet access, tethering or MMS. Values can differ. An incorrect APN may interrupt data service. Check it with your carrier.",
            Apn,"апн apns точка доступа интернет internet"),
        new("bitrate","Битрейт речи","Voice bitrate",
            "Сколько данных в секунду кодек тратит на звук. Например, EVS со скоростью 13,2 кбит/с допускает несколько полос звука. По одной скорости нельзя определить качество звонка.",
            "How much data the codec uses per second of audio. For example, EVS at 13.2 kbit/s supports several audio bandwidths. Bitrate alone cannot tell you how a call sounds.",
            Evs,"скорость звука кбит kbps br send br recv"),
        new("board","Аппаратная плата","Hardware board",
            "У устройств с одинаковым названием могут быть разные платы. Например, у iPad Pro M1 есть отдельные варианты для 1 и 2 ТБ. Правила из файла для другой платы могут не подойти.",
            "Devices sold under the same name can use different boards. For example, iPad Pro M1 models with 1 or 2 TB use a different variant. Settings for another board may not apply.",
            "CarrierPrism · TabletVariants · RadioVariants","плата модель ProductType DeviceClass hardware SupportedDevices"),
        new("bundle","Профиль оператора","Carrier settings bundle",
            "Набор настроек сети в iOS или iPadOS. У пакета есть своя версия. Например, 74.0 рядом с названием профиля обозначает версию настроек. Смена такого пакета не переносит номер и не заменяет eSIM.",
            "A set of network settings in iOS or iPadOS. It has its own version. For example, 74.0 beside the profile name is the settings version. Changing it does not port your number or replace your eSIM.",
            Settings,"ipcc carrier plist пакет профиль настройки оператора"),
        new("conference","Конференц-связь","Conference calling",
            "Объединение нескольких звонков в один. В файле может быть адрес сервера конференций или правило, по которому он строится. Итог зависит от поддержки оператора.",
            "Combines several calls into one. A profile may specify a conference server address or a rule for building it. The carrier also needs to support the service.",
            "3GPP TS 24.147","conference factory uri конференция объединение звонков"),
        new("entitlement","Проверка доступности услуги","Service entitlement",
            "Оператор может проверять, доступна ли услуга конкретной линии. Адрес сервера в профиле показывает, куда устройство может обратиться. По нему нельзя узнать ответ оператора.",
            "A carrier may check whether a line can use a service. A server address shows where a device may ask. It cannot tell you what the carrier will answer.",
            Services,"сервер проверки услуг entitlement server provisioning"),
        new("eSIM","Цифровая SIM","Embedded SIM",
            "Позволяет активировать номер без вставки пластиковой карты. eSIM с вашим номером и пакет настроек оператора — разные вещи. Удалять eSIM ради смены настроек не требуется.",
            "Lets you activate a line without inserting a plastic card. The eSIM for your number and the carrier settings bundle are separate. You do not need to erase an eSIM to change carrier settings.",
            "Apple 119606","есим есимка цифровая сим"),
        new("EVS","Кодек для передачи речи","Enhanced Voice Services",
            "Сжимает звук для передачи во время разговора. Полоса и битрейт могут меняться. Для EVS нужна совместимость обоих устройств и сети. Запись в профиле перечисляет варианты для согласования.",
            "Compresses audio during a call. Bandwidth and bitrate can vary. EVS depends on both devices and the network. A profile lists options that may be negotiated.",
            Evs,"евс кодек качество голоса речь звук HD Voice"),
        new("FB","Полная полоса звука","Fullband",
            "Самая широкая полоса звука в EVS. Для неё предусмотрены режимы от 16,4 кбит/с. Даже если в файле есть FB, стороны могут выбрать более узкую полосу.",
            "The widest audio bandwidth in EVS. It is supported at rates starting at 16.4 kbit/s. A call can use a narrower mode even if the file lists FB.",
            Evs,"полная полоса"),
        new("handover","Передача звонка между сетями","Call handover",
            "Продолжение текущего разговора при смене сети, например с Wi-Fi на LTE. Правило передачи Wi-Fi-звонка и переход из LTE в 3G или 2G проверяются отдельно.",
            "Keeps a call going when connections change, for example from Wi-Fi to LTE. A Wi-Fi handover setting and continuity from LTE to 3G or 2G are separate checks.",
            "Apple 108066 · 3GPP TS 23.216","переход передача звонка handoff обрыв"),
        new("hotspot","Режим модема","Personal Hotspot",
            "iPhone или iPad Wi-Fi + Cellular раздаёт мобильный интернет другим устройствам. Для раздачи оператор может требовать отдельный APN и подходящий тариф.",
            "An iPhone or Wi-Fi + Cellular iPad shares its mobile connection with other devices. Your carrier may require a separate APN and an eligible plan.",
            "Apple 119837 · 102483","раздача привязка tethering модем"),
        new("IMAP","Доступ к сообщениям на сервере","Internet Message Access Protocol",
            "Позволяет получать список сообщений и открывать их по одному. Оператор может использовать IMAP для визуальной голосовой почты. Его настройки в профиле не подтверждают активацию услуги.",
            "Lets a device list messages on a server and open them individually. Carriers can use IMAP for visual voicemail. Its settings alone do not confirm activation.",
            "IETF RFC 9051 · GSMA TS.46","visual voicemail визуальная почта"),
        new("iMessage","Сообщения Apple","Apple messaging service",
            "Отправляет сообщения через интернет. Для активации номера iPhone может отправить служебное SMS. Оператор может взять за него плату. Получение iMessage не проверяет доставку SMS.",
            "Sends messages over the internet. To activate a number, iPhone may send an SMS that your carrier can charge for. Receiving an iMessage does not test SMS delivery.",
            "Apple 104972 · 119859","активация аймесседж FaceTime"),
        new("IMS","Система оператора для звонков и сообщений","IP Multimedia Subsystem",
            "Через IMS оператор может обслуживать звонки по LTE и Wi-Fi, SMS и сервисные команды. Каждая услуга проверяется отдельно. Если в приоритете указано только IMS, предпочтение Wi-Fi или сотовой сети неизвестно.",
            "Carriers can use IMS for calls over LTE and Wi-Fi, texts and service requests. Each service needs its own check. If a preference only says IMS, it does not specify whether Wi-Fi or cellular comes first.",
            Voice+" · 3GPP TS 24.390","имс регистрация IP multimedia subsystem приоритет"),
        new("LTE","Мобильная сеть 4G","Long Term Evolution",
            "Технология сотовой передачи данных. На экране она может обозначаться LTE или 4G. Для звонков в этой сети нужна поддержка VoLTE.",
            "A cellular data technology. The display may say LTE or 4G. Calls on this network require VoLTE support.",
            Voice,"лте лтэ 4г"),
        new("MCC","Код страны мобильной сети","Mobile Country Code",
            "Первые три цифры кода сети. Например, 250 относится к России. Вместе с MNC помогает определить сеть SIM. Страна сети может отличаться от вашего текущего местоположения.",
            "The first three digits of a network code. For example, 250 identifies Russia. Together with the MNC it helps identify the SIM network, which can differ from your current location.",
            "ITU-T E.212","код страны 250"),
        new("MMS","Мультимедийные сообщения","Multimedia Messaging Service",
            "Операторская служба для отправки фото и других вложений. Для неё могут быть заданы отдельные APN и адрес центра MMS. Сообщение с фото через iMessage не проверяет MMS.",
            "A carrier service for sending photos and other attachments. It may have a separate APN and message centre address. Sending a photo via iMessage does not test MMS.",
            Messaging+" · 3GPP TS 23.140","ммс фото"),
        new("MMSC","Центр мультимедийных сообщений","Multimedia Messaging Service Centre",
            "Сервер оператора, через который проходят MMS. Профиль может указывать его адрес. Если мобильный интернет работает, а MMS нет, проверьте у оператора и адрес центра, и APN для MMS.",
            "The carrier server that handles MMS. A profile can include its address. If mobile data works but MMS fails, check both the centre address and MMS APN with your carrier.",
            "3GPP TS 23.140","центр ммс адрес центра MMS"),
        new("MNC","Код мобильной сети","Mobile Network Code",
            "Две или три цифры после кода страны MCC. Начальный ноль важен. При выборе правил профиля устройство может учитывать и другие условия для SIM.",
            "Two or three digits after the MCC. Leading zeros matter. A device can also check other SIM conditions when selecting profile rules.",
            "ITU-T E.212","код сети PLMN"),
        new("NB","Узкая полоса звука","Narrowband",
            "Базовая полоса для передачи речи. В ней слышно меньше высоких частот, чем в WB или SWB. Буквы NB в режимах EVS описывают звук.",
            "A basic speech bandwidth that carries fewer high frequencies than WB or SWB. In EVS settings, NB refers to audio.",
            Evs,"узкополосный частоты речи"),
        new("NR","Радиосвязь 5G","New Radio",
            "Радиотехнология 5G. Обозначение n перед числом указывает диапазон NR. Даже если устройство поддерживает нужную частоту, доступ зависит от сети, настроек и тарифа.",
            "The 5G radio technology. An n before a number identifies an NR band. Even with the right radio band, access depends on the network, settings and plan.",
            Nr,"диапазоны band"),
        new("n1","Диапазон 5G около 2100 МГц","5G band around 2100 MHz",
            "n1 обозначает полосу 5G. У LTE есть отдельное обозначение B1. Увидеть B1 на устройстве недостаточно, чтобы подтвердить подключение к n1.",
            "n1 identifies a 5G band. The corresponding LTE label is B1. Seeing B1 alone does not show that the device connected to n1.",
            Nr,"частота band 2100"),
        new("n78","Диапазон 5G 3300–3800 МГц","5G band at 3300–3800 MHz",
            "Эта полоса включает 3,5 ГГц. Способность устройства работать в n78 ничего не говорит о покрытии n79 по вашему адресу.",
            "This band includes 3.5 GHz. Support for n78 says nothing about n79 coverage at your location.",
            Nr,"частота band 3500"),
        new("n79","Диапазон 5G 4400–5000 МГц","5G band at 4400–5000 MHz",
            "В эту полосу входят и 4,7, и 4,9 ГГц. Для подключения нужны подходящая модель, работающая сеть и доступ для SIM. Переключатель 5G не добавляет аппаратную поддержку частот.",
            "This band includes both 4.7 and 4.9 GHz. You need compatible hardware, coverage and access for your SIM. A 5G menu option cannot add radio hardware.",
            Nr,"частота band 4700 4900"),
        new("NSA","5G с опорой на LTE","Non-Standalone 5G",
            "В распространённом варианте NSA устройство сначала соединяется с LTE, а сеть добавляет 5G для передачи данных. Поэтому одновременное упоминание LTE и NR возможно.",
            "In a common NSA setup the device connects to LTE first and the network adds 5G for data. This is why LTE and NR may both appear in a connection report.",
            "3GPP TS 37.340","EN-DC якорь"),
        new("priority","Приоритет звонков","Calling preference",
            "Порядок выбора между Wi-Fi и сотовой сетью. На выбор также влияют сигнал, оператор и система. Для роуминга в профиле может быть отдельное правило.",
            "How the phone chooses between Wi-Fi and cellular calls. Signal quality, carrier policy and the system matter too. The profile may have a separate roaming rule.",
            "CarrierPrism · PreferredTechnology","приоритет связи preferredtechnology wifi preferred"),
        new("redundancy","Резервирование звука","Audio redundancy",
            "В особом режиме EVS для WB и SWB при 13,2 кбит/с часть данных кадра повторяется на случай потери. Смещение измеряется в кадрах. Это правило не гарантирует разговор без пропусков.",
            "In a special EVS mode for WB and SWB at 13.2 kbit/s, partial frame data is repeated to help with loss. The offset is measured in frames. Speech may still break up.",
            "3GPP TS 26.114 · TR 26.952","ch-aw-recv channel aware сдвиг смещение потеря пакетов"),
        new("roaming","Роуминг","Roaming",
            "Устройство обслуживает гостевая сеть. Звонки, интернет и SMS могут работать на других условиях, чем дома. Перед поездкой уточните у оператора доступность услуг и стоимость.",
            "A visited network serves your device. Calls, data and SMS may have different terms from those at home. Check service availability and charges with your carrier before travelling.",
            "Apple 109037","поездка за границей"),
        new("SA","Автономная сеть 5G","Standalone 5G",
            "В этом режиме сеть 5G может работать без опоры на LTE. Для голосовых вызовов оператор может использовать VoNR или перевести соединение в LTE.",
            "In this mode 5G can operate without an LTE anchor. For calls, the carrier may use VoNR or move the connection to LTE.",
            "GSMA NG.114","5G standalone"),
        new("SIM","Модуль идентификации абонента","Subscriber Identity Module",
            "Помогает оператору распознать вашу линию. Некоторые настройки профиля применяются только при совпадении условий для SIM. При двух номерах проверяйте каждую линию отдельно.",
            "Helps your carrier recognise a line. Some profile rules apply only when the SIM meets certain conditions. If you have two lines, check them separately.",
            "3GPP TS 31.102","сим симка override"),
        new("SMS","Короткие текстовые сообщения","Short Message Service",
            "Оператор может передавать SMS через IMS или другими путями. Работа звонков по Wi-Fi сама по себе не подтверждает приём SMS без сотового сигнала.",
            "Carriers can deliver SMS through IMS or other routes. Working Wi-Fi calls alone do not prove that texts arrive without cellular coverage.",
            Voice+" · 3GPP TS 23.040","смс доставка"),
        new("SRVCC","Продолжение разговора при уходе из LTE","Single Radio Voice Call Continuity",
            "Уже начатый звонок через LTE может продолжиться в 3G или 2G при поддержке устройства и сети. Правило перехода между Wi-Fi и сотовой сетью не показывает доступность SRVCC.",
            "An ongoing LTE call may continue over 3G or 2G if both device and network support it. A Wi-Fi handover rule cannot establish SRVCC support.",
            "3GPP TS 23.216","4G 3G handover переход"),
        new("SWB","Сверхширокая полоса звука","Super-wideband",
            "Сохраняет больше высоких частот речи, чем WB. «До SWB» означает верхнюю границу, указанную в файле. Во время звонка устройства и сеть могут выбрать более узкую полосу.",
            "Carries more high-frequency speech detail than WB. “Up to SWB” is the upper limit listed in the file. The call may use a narrower bandwidth.",
            Evs,"свб сверхширокополосный качество голоса звук полоса EVS"),
        new("USSD","Короткая команда оператору","Unstructured Supplementary Service Data",
            "Так можно запросить баланс или открыть меню оператора. Команда часто начинается со звёздочки и заканчивается решёткой. «USSD через IMS» описывает способ её передачи. Используйте коды своего оператора.",
            "A request such as a balance check or a carrier menu. It often starts with an asterisk and ends with a hash. “USSD over IMS” describes how the request travels. Use the codes your carrier provides.",
            "3GPP TS 24.390","уссд баланс команда код balance code"),
        new("voicemail","Голосовая почта","Voicemail",
            "Когда вы не отвечаете, оператор может записать сообщение. Кнопка вызова почты набирает служебный номер. Визуальная почта позволяет выбрать запись из списка и требует отдельной поддержки.",
            "Your carrier can record a message when you miss a call. A voicemail button dials a service number. Visual voicemail lets you pick recordings from a list and needs separate support.",
            "GSMA TS.46","автоответчик visual voicemail VVM голосовая почта"),
        new("VoLTE","Звонки по LTE","Voice over LTE",
            "Обычные звонки с вашего номера через сеть LTE. Нужна поддержка устройства и оператора для вашей линии. Настройка «по умолчанию» и наличие переключателя в меню — отдельные параметры.",
            "Regular calls from your number over LTE. Your device and carrier must support it on your line. The default setting and the visibility of the switch are separate options.",
            "GSMA IR.92","волте волтэ звонки по 4G"),
        new("VoNR","Звонки по сети 5G NR","Voice over New Radio",
            "Передача голоса по радиосети 5G. При отсутствии VoNR телефон может перейти на LTE для разговора. Значок 5G до звонка не показывает, как пойдёт голос.",
            "Carries voice over 5G radio. Without VoNR, the phone may move to LTE for a call. The 5G icon before dialling does not tell you how voice will be carried.",
            "GSMA NG.114","звонки по 5G EPS fallback"),
        new("VoWiFi","Вызовы по Wi-Fi","Voice over Wi-Fi",
            "Звонки с обычного номера через Wi-Fi. Услугу должен поддерживать оператор. Проверьте входящий и исходящий вызовы. Пункт меню, разрешение в авиарежиме и фактическое соединение — разные вещи.",
            "Calls from your regular number over Wi-Fi. Your carrier must support the service. Test incoming and outgoing calls. The menu switch, permission in airplane mode and an actual connection are separate things.",
            "Apple 108066 · GSMA IR.51","вовайфай войвайфай вай фай звонки wifi calling авиарежим airplane"),
        new("WB","Широкая полоса звука","Wideband",
            "Передаёт больше деталей речи, чем NB. Обозначение WB описывает ширину полосы звука. Скорость передачи звука в кбит/с указана отдельно.",
            "Carries more speech detail than NB. WB describes audio bandwidth. The data rate in kbit/s is a separate value.",
            Evs,"широкополосный HD Voice")
    ];
    static readonly Dictionary<string,GlossaryEntry> ById=All.ToDictionary(e=>e.Id,StringComparer.Ordinal);

    // Every profile row resolves explicitly, including the additional iPad
    // file appendix. Unknown rows should never get a guessed definition.
    static (string Ids,string English) Row(string field)=>field switch
    {
        "VoLTE по умолчанию"=>("VoLTE IMS","VoLTE by default"),
        "Переключатель VoLTE"=>("VoLTE IMS","VoLTE switch"),
        "VoWiFi без проверки услуги"=>("VoWiFi entitlement","Wi-Fi calling without an entitlement check"),
        ProfileAttribute.Airplane=>("VoWiFi","Wi-Fi calling in Airplane Mode"),
        "Имя при Wi-Fi-звонке"=>("VoWiFi","Wi-Fi calling label"),
        "Приоритет звонков" or "Приоритет связи"=>("priority IMS","Calling preference"),
        "Приоритет в роуминге"=>("roaming priority IMS","Calling preference while roaming"),
        "VoWiFi в роуминге"=>("VoWiFi roaming","Wi-Fi calling while roaming"),
        "EVS"=>("EVS SWB bitrate","EVS"),
        ProfileAttribute.SpeechGroup=>("EVS NB WB SWB FB bitrate redundancy","EVS voice modes"),
        _ when field.StartsWith("Режим EVS ",StringComparison.Ordinal)
            &&field.Length==11&&field[^1] is >= '1' and <= '8'=>("EVS NB WB SWB FB bitrate redundancy","EVS mode "+field[^1]),
        "5G по умолчанию"=>("5G NR","5G by default"),
        "5G Авто по умолчанию"=>("5G NR","5G Auto by default"),
        "Выбор 5G в меню"=>("5G NR","Show the 5G option"),
        "Выбор 4G при 5G"=>("4G 5G","Show 4G when 5G is available"),
        "SMS через IMS в LTE"=>("SMS IMS","SMS over IMS on LTE"),
        "SMS через IMS в Wi-Fi"=>("SMS IMS","SMS over IMS on Wi-Fi"),
        "SMS через IMS в 5G"=>("SMS IMS","SMS over IMS on 5G"),
        "USSD через IMS"=>("USSD IMS","USSD over IMS"),
        "APN интернета"=>("APN","Mobile data APN"),
        "Режим модема"=>("hotspot APN","Personal Hotspot"),
        "Передача звонка между сетями"=>("handover SRVCC","Call handover"),
        "Сервер конференций"=>("conference","Conference server"),
        "VoNR по умолчанию"=>("VoNR SA","VoNR by default"),
        "Выбор 3G при 4G"=>("3G 4G","Show 3G when 4G is available"),
        "Выбор 3G при VoLTE"=>("3G VoLTE","Show 3G with VoLTE"),
        "Подпись сети LTE"=>("LTE 4G","LTE network label"),
        "Резервная отправка SMS через 2G/3G"=>("SMS 2G 3G","SMS fallback to 2G/3G"),
        "APN для MMS"=>("MMS APN","MMS APN"),
        "Адрес центра MMS"=>("MMSC MMS","MMS centre address"),
        "Номер активации iMessage"=>("iMessage SMS","iMessage activation number"),
        "Кнопка голосовой почты"=>("voicemail","Voicemail button"),
        "Визуальная почта · настройки IMAP"=>("IMAP voicemail","Visual voicemail · IMAP settings"),
        Handbook.Server=>("entitlement","Entitlement server"),
        ProfileAttribute.Scope=>("board","Board-specific settings"),
        ProfileAttribute.Listed=>("board","Listed device model"),
        ProfileAttribute.Conditions=>("SIM MCC MNC","SIM conditions"),
        _=>("",field)
    };

    internal static string Label(string field,bool english)=>english?Row(field).English:field;
    internal static GlossaryEntry[] ForField(string field)
    {
        string keys=Row(field).Ids;
        return keys.Length==0?[]:keys.Split(' ').Select(key=>ById[key]).ToArray();
    }
    internal static IEnumerable<GlossaryEntry> Search(string query,bool english)
    {
        string full=ProfileRow.Normalize(query);
        var words=query.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)
            .Select(ProfileRow.Normalize).Where(w=>w.Length>0).Distinct().ToArray();
        int Rank(GlossaryEntry entry)
        {
            if(full=="")return 0;
            if(entry.Code==full)return 0;
            if(entry.Code.StartsWith(full,StringComparison.Ordinal))return 1;
            if(entry.Names.Contains(full,StringComparison.Ordinal))return 2;
            if(words.All(w=>entry.Code.Contains(w,StringComparison.Ordinal)||entry.Names.Contains(w,StringComparison.Ordinal)))return 3;
            if(words.All(w=>entry.Code.Contains(w,StringComparison.Ordinal)||entry.Names.Contains(w,StringComparison.Ordinal)||
                entry.Content.Contains(w,StringComparison.Ordinal)))return 4;
            return 5;
        }
        var order=StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo(english?"en":"ru"),true);
        return All.Select(x=>(entry:x,rank:Rank(x))).Where(x=>x.rank<5).OrderBy(x=>x.rank)
            .ThenBy(x=>x.entry.Abbreviation?x.entry.Id:x.entry.Title(english),order).Select(x=>x.entry);
    }
}
