"""Read-only, evidence-based annotations for the carrier catalog.

No active-device probing or network calls here. An absent key is not a
negative answer. The engine is the sole authority on package eligibility.
"""
from __future__ import annotations
import re
from urllib.parse import urlsplit


SERVICE_FIELD = "Сервер проверки услуг"
NO_SERVER = "Не указан"
HIDDEN_SERVER = "Адрес скрыт"


def service_host(settings):
    """Report only a short DNS name from the selected board's entitlement URL.

    This is metadata, never a request, a link, or evidence of any traffic.
    Missing settings, an absent address and a redacted address are different.
    """
    if not isinstance(settings, dict) or not settings:
        return "Нет данных"
    if "CarrierEntitlements" not in settings:
        return NO_SERVER
    group = settings["CarrierEntitlements"]
    if not isinstance(group, dict):
        return HIDDEN_SERVER
    if "ServerAddress" not in group:
        return NO_SERVER
    value = group["ServerAddress"]
    if (not isinstance(value, str) or not 1 <= len(value) <= 2048 or
            any(c.isspace() or ord(c) < 32 or ord(c) == 127 for c in value) or "\\" in value):
        return HIDDEN_SERVER
    try:
        parts = urlsplit(value)
        host = (parts.hostname or "").removesuffix(".")
        if (parts.scheme not in ("https", "http") or "@" in parts.netloc or
                parts.netloc.endswith(":") or parts.port == 0 or
                not host.isascii() or not 3 < len(host) <= 110):
            return HIDDEN_SERVER
    except (ValueError, UnicodeError):
        return HIDDEN_SERVER
    labels = host.split(".")
    if (len(labels) < 2 or not re.fullmatch("[a-z]{2,24}", labels[-1]) or
            re.search("[0-9]{7,}", host) or
            any(not re.fullmatch("[a-z0-9](?:[a-z0-9-]{0,38}[a-z0-9])?", label)
                or label.startswith("xn--") or re.fullmatch("[0-9a-f]{16,}", label)
                for label in labels)):
        return HIDDEN_SERVER
    return host


def review_host(core, row, line):
    """Reload a local package for a confirmation. Never infer from an example."""
    try:
        path = row.get("path")
        hardware = line.get("hardware")
        if not path or not isinstance(hardware, str) or not hardware:
            return "Нет данных"
        board = re.sub("AP$", "", hardware, flags=re.I)
        load = core.bundle_settings
        clear = getattr(load, "cache_clear", None)
        if callable(clear):
            clear()
        return service_host(load(str(path), board))
    except (OSError, ValueError, TypeError, KeyError, AttributeError, RecursionError, core.BuildError):
        return "Нет данных"


def nested(obj, *parts):
    for part in parts:
        if not isinstance(obj, dict):
            return None
        obj = obj.get(part)
    return obj


def flag(value):
    return 'Включено' if value is True else 'Выключено' if value is False else 'Нет данных'


def _uint32(item):
    # plist booleans are subclasses of int. Neither they nor decimal strings
    # authorize editing or establish the role of an access point.
    return type(item) is int and 0 <= item < 2**32


def mask(item):
    return item if _uint32(item) else 0


def _apn_rule(settings):
    for key in ('APNEditabilityTypemaskNew','APNEditabilityTypemask'):
        if key in settings:
            bits=settings[key]
            return (bool(bits & 1),bool(bits & 16)) if _uint32(bits) else None
    override=settings.get('AllowEDGEEditing')
    return (override,override) if type(override) is bool else None


def apn_policy(settings):
    return _apn_rule(settings) or (False,False)


def _evs_records(root):
    """Only codec dictionaries. Limit the entire walk, including repeated plist references."""
    seen=set()
    todo=[root]
    budget=512
    while todo:
        item=todo.pop()
        if not isinstance(item,(dict,list,tuple)) or id(item) in seen:
            continue
        seen.add(id(item))
        if isinstance(item,dict):
            name=item.get('EncodingName')
            if isinstance(name,str) and len(name)==3 and name.upper()=='EVS':
                yield item
        if len(item)<=budget:
            budget-=len(item)
            todo.extend(reversed(item.values() if isinstance(item,dict) else item))


def audio_evs(obj):
    return next(_evs_records(obj),None) is not None


_RATE=r'[0-9]{1,3}(?:\.[0-9]{1,2})?'


def _speech_value(record,field,pattern):
    if field not in record:
        return None
    value=record[field]
    if type(value) is int and -1<=value<=999:
        value=str(value)
    if isinstance(value,str) and len(value)<=13 and re.fullmatch(pattern,value):
        return value
    return '?'


def evs_modes(settings):
    """Raw bounded fields from the package, not the negotiated SDP or call quality."""
    modes=[]
    for record in _evs_records(nested(settings,'IMSConfig','Media','AudioCodecs')):
        fields=dict(band=_speech_value(record,'bw',r'nb|wb|swb|fb|nb-(?:wb|swb|fb)|wb-(?:swb|fb)|swb-fb'),
                    rate=_speech_value(record,'br',rf'{_RATE}(?:-{_RATE})?'),
                    receive=_speech_value(record,'ch-aw-recv',r'-1|[02357]'))
        if fields not in modes:
            modes.append(fields)
            if len(modes)==8:
                break
    return modes


def beeline_incoming_risk(values):
    """Observed pattern only. False is not a guarantee of working calls."""
    signal=nested(values,'IMSConfig','Signaling')
    if not isinstance(signal,dict) or not isinstance(signal.get('Preconditions'),str):
        return None
    return signal['Preconditions']=='None' and 'RequirePreconditionsWhenMandatory' not in signal


def profile_details(files,board,product=''):
    from carrier_semantics import board_parameters,device_evidence
    changes=[]
    values=board_parameters(files,board,applied=changes)
    facts=device_evidence(files,board,product)
    try:
        basis=field_basis(values,changes,files.get('carrier.ims'))
        if basis:
            facts['fieldBasis']=basis
    except (ValueError,TypeError,KeyError,AttributeError,RecursionError,OverflowError,IndexError):
        # A diagnostic failure has no effect on a package or its approval.
        pass
    # Only the effective IMS policy is relevant. In particular, a reconnect
    # cause or an IMS-registration setting is not a voice-call permission.
    aircraft=nested(values,'IMSConfig','AllowWiFiCallingInAirplaneMode')
    if not str(product).startswith('iPad'):
        if type(aircraft) is bool:
            facts['airplaneCalls']=aircraft
        risk=beeline_incoming_risk(values)
        if risk is not None:
            facts['beelineIncomingRisk']=risk
    voice=evs_modes(values)
    if voice:
        facts['voiceModes']=voice
    return values,facts



def label_text(value):
    """Bounded public carrier label, never a full service address or credential."""
    if not isinstance(value, str):
        return 'Нет данных'
    return ' '.join(''.join(c for c in value[:160] if c.isprintable()).split())[:52] or 'Нет данных'


def address_kind(value):
    """Service-number type only. No dialable phone numbers in the guide."""
    entries = value if isinstance(value, (list, tuple)) else (value,)
    labels = []
    for item in entries[:12]:
        if not isinstance(item, str):
            continue
        compact = ''.join(c for c in item if c in '+0123456789')
        if not compact or not any(c.isdigit() for c in compact):
            continue
        if compact.startswith('+') and len(compact) >= 7:
            prefix = next((p for p in ('+357','+380','+375','+976','+977','+994','+995',
                                      '+90','+45','+44','+40','+36','+92','+7')
                           if compact.startswith(p)), '')
            kind = ('Международный ' + prefix).strip()
        elif len(compact) <= 6:
            kind = 'Короткий номер'
        else:
            kind = 'Номер задан'
        if kind not in labels:
            labels.append(kind)
    return ' / '.join(labels[:2]) or 'Нет данных'


def conference_address(value):
    if not isinstance(value, str) or not value.strip():
        return 'Нет данных'
    low = value.casefold()
    if '{mcc}' in low and '{mnc}' in low:
        return 'По коду сети SIM'
    code = low.partition('.mcc')[2].split('.',1)[0]
    if len(code)==3 and code.isascii() and code.isdigit():
        return 'Задан в файле · MCC ' + code
    return 'Задан в файле'


def apn_points(s):
    """Public APN names by role. A bit can belong to more than one entry."""
    points = {1:{}, 4:{}, 16:{}}
    entries = s.get('apns')
    if isinstance(entries,list):
        for item in entries:
            if not isinstance(item,dict):
                continue
            name=item.get('apn')
            bits=mask(item.get('type-mask'))
            if (not bits & 21 or not isinstance(name,str) or not 1<=len(name)<=90
                    or not re.fullmatch(r'[A-Za-z0-9._-]+',name) or not name.strip('.-_')):
                continue
            for bit,names in points.items():
                if bit & bits and len(names)<4:
                    names.setdefault(name.lower(),name)
            if all(len(x)==4 for x in points.values()):
                break
    return {bit:tuple(names[k] for k in sorted(names)) for bit,names in points.items()}


def _named_apns(names,prefix=False):
    if not names:
        return 'Нет данных'
    if len(names)==1:
        return names[0]
    listing=' / '.join(names)
    if len(names)>3 or len(listing)>(72 if prefix else 86):
        return 'Несколько APN'
    return ('Несколько APN · ' if prefix else '')+listing


def apn_notices(settings):
    """Keep unknown editability, explicit restrictions and multiple APNs distinct."""
    names=apn_points(settings)
    rule=_apn_rule(settings)
    ambiguous=[]
    restricted=[]
    for index,(bit,label) in enumerate(((1,'интернета'),(16,'раздачи'))):
        if len(names[bit])>1:
            ambiguous.append(label)
        if names[bit] and (rule is None or not rule[index]):
            restricted.append(label)
    result=[]
    if ambiguous:
        result.append('В файле несколько точек доступа для '+' и '.join(ambiguous)+'. Сверьте APN с оператором.')
    if restricted:
        scope='для '+' и '.join(restricted)
        if rule is None:
            result.append(f'В файле нет флага правки APN {scope}. Проверьте, доступны ли эти поля на устройстве.')
        else:
            result.append(f'В профиле ограничена правка APN {scope}. Если нужен другой адрес, проверьте параметры у оператора.')
    return result


def extras(s, ims, mms):
    def configured(value):
        return 'Есть' if isinstance(value,(str,dict,list)) and value else 'Нет данных'
    return (
        ('Имя при Wi-Fi-звонке',label_text(s.get('OverrideOperatorWiFiName'))),
        ('Передача звонка между сетями',flag(nested(s,'TechSettings','SupportCallHandover'))),
        ('Сервер конференций',conference_address(nested(ims,'ConferenceCalling','conferenceServer'))),
        ('VoNR по умолчанию',flag(nested(ims,'Voice','EnableVoNRByDefault'))),
        ('Выбор 3G при 4G',flag(s.get('Show3GSwitchWith4G'))),
        ('Выбор 3G при VoLTE',flag(s.get('Show3GSwitchWithVolte'))),
        ('Подпись сети LTE',label_text(s.get('DataIndicatorOverrideForLTE'))),
        ('SMS через IMS в 5G',flag(nested(ims,'SMS','SupportedDomains','NR'))),
        ('Резервная отправка SMS через 2G/3G',flag(nested(ims,'SMS','allowCSFBInVolteMode'))),
        ('APN для MMS',_named_apns(mms)),
        ('Адрес центра MMS',configured(nested(s,'MMS','MMSC'))),
        ('Номер активации iMessage',address_kind(s.get('PhoneNumberRegistrationGatewayAddress'))),
        ('Кнопка голосовой почты',address_kind(s.get('VoicemailPilotNumber'))),
        ('Визуальная почта · настройки IMAP',configured(s.get('com.apple.voicemail.imap'))),
    )


def describe(s):
    if not isinstance(s,dict) or not s:
        return ()
    ims = s.get('IMSConfig')
    media = nested(ims,'Media')
    evs = audio_evs(nested(media,'AudioCodecs'))
    band = str(nested(media,'EVSHardBwLimit') or '').lower()
    wifi = nested(ims,'EnableWiFiCallingWithoutEntitlement')
    priority = nested(s,'TechSettings','iRatPolicies','PreferredTechnology')
    def technology(value):
        if not isinstance(value,str):return 'Не задан'
        return {'wifi':'Wi-Fi','ims':'IMS','cellular':'Сотовая сеть'}.get(value.casefold(),'Неизвестно')
    kind=technology(priority)
    roaming=technology(nested(s,'TechSettings','iRatPolicies','PreferredTechnologyRoaming') or
                       nested(s,'TechSettings','iRatPolicies','PreferredTechnologyInRoaming'))
    points=apn_points(s)
    edit_rule=_apn_rule(s)
    def point(names,editable):
        if not names:return 'Нет данных'
        return _named_apns(names,True)+(' · редактируется' if editable else (' · фиксирован' if edit_rule is not None else ' · нет флага правки'))
    data_edit,share_edit = edit_rule or (False,False)
    return (
        ('VoLTE по умолчанию', flag(nested(ims,'Voice','EnableVolteByDefault'))),
        ('Переключатель VoLTE', flag(s.get('ShowVolteSwitch'))),
        ('VoWiFi без проверки услуги', flag(wifi)),
        ('Приоритет звонков',kind),
        ('Приоритет в роуминге',roaming),
        ('VoWiFi в роуминге',flag(nested(s,'TechSettings','WifiCallingAllowedInRoaming'))),
        ('EVS', 'До SWB' if evs and band=='nb-swb' else 'Есть' if evs else 'Нет данных'),
        ('5G по умолчанию',flag(s.get('Enable5GByDefault'))),
        ('5G Авто по умолчанию',flag(s.get('Enable5GAutoByDefault'))),
        ('Выбор 5G в меню',flag(s.get('Show5GSwitch'))),
        ('Выбор 4G при 5G',flag(s.get('Show4GSwitchWith5G'))),
        ('SMS через IMS в LTE',flag(nested(ims,'SMS','SupportedDomains','LTE'))),
        ('SMS через IMS в Wi-Fi',flag(nested(ims,'SMS','SupportedDomains','WiFi'))),
        ('USSD через IMS',flag(nested(ims,'Signaling','ussdEnabled'))),
        ('APN интернета',point(points[1],data_edit)),
        ('Режим модема',point(points[16],share_edit)),
        *extras(s, ims, points[4]),
        (SERVICE_FIELD, service_host(s)),
    )


# Presentation-only metadata. Do not merge a related switch, a country value
# or an alternative APN into describe(), filters, plans or signature checks.
# Position follows the published 31 labels. Paths may contain literal dots.
_FIELD_KEYS = (
    ('IMSConfig','Voice','EnableVolteByDefault'), ('ShowVolteSwitch',),
    ('IMSConfig','EnableWiFiCallingWithoutEntitlement'),
    ('TechSettings','iRatPolicies','PreferredTechnology'),
    ('TechSettings','iRatPolicies','PreferredTechnologyRoaming'),
    ('TechSettings','WifiCallingAllowedInRoaming'),
    ('IMSConfig','Media','AudioCodecs'), ('Enable5GByDefault',),
    ('Enable5GAutoByDefault',), ('Show5GSwitch',), ('Show4GSwitchWith5G',),
    ('IMSConfig','SMS','SupportedDomains','LTE'),
    ('IMSConfig','SMS','SupportedDomains','WiFi'),
    ('IMSConfig','Signaling','ussdEnabled'), ('apns',), ('apns',),
    ('OverrideOperatorWiFiName',), ('TechSettings','SupportCallHandover'),
    ('IMSConfig','ConferenceCalling','conferenceServer'),
    ('IMSConfig','Voice','EnableVoNRByDefault'),
    ('Show3GSwitchWith4G',), ('Show3GSwitchWithVolte',), ('DataIndicatorOverrideForLTE',),
    ('IMSConfig','SMS','SupportedDomains','NR'), ('IMSConfig','SMS','allowCSFBInVolteMode'),
    ('apns',), ('MMS','MMSC'), ('PhoneNumberRegistrationGatewayAddress',),
    ('VoicemailPilotNumber',), ('com.apple.voicemail.imap',), ('CarrierEntitlements','ServerAddress')
)
_ROAM_ALTERNATE = ('TechSettings','iRatPolicies','PreferredTechnologyInRoaming')
# These are neighbouring facts, never synonyms for the missing setting.
_RELATED_SWITCHES = (
    ('ims', 'SupportsImsCapability'), ('volte','SupportsVolteCapability'),
    ('join','IMSConfig.Voice.EnableVoLTEWithVoWiFi'),
    ('roam','ShowWiFiCallingRoamingSwitch'), ('handoff','TechSettings.AllowRoamingHandover'),
    ('sa','Enable5GStandaloneByDefault'), ('samenu','Show5GStandaloneSwitch'),
    ('four','Show4GSwitch'), ('three','Show3GSwitch'), ('three5','Show3GSwitchWith5G'),
    ('imssms','IMSConfig.SMS.enableInNonVoLTEMode'),
    ('fallback','IMSConfig.allowCSFBInVolteMode'),
    ('incoming','IMSConfig.Signaling.AllowIncomingUssdSessions'),
    ('air','IMSConfig.AllowWiFiCallingInAirplaneMode'), ('hidden','ShouldHideAllVoicemailUI'),
    ('oldlte','IMSConfig.SMS.LTE'), ('oldnr','IMSConfig.SMS.NR'),
    ('oldvonr','EnableVoNRByDefault'), ('oldnon','IMSConfig.enableInNonVoLTEMode'),
    ('wifiall','TechSettings.WiFiCallingControlsAlliWLanServices'),
    ('wifistart','IMSConfig.EnableWiFiCallingByDefault'),
    ('wireless','IMSConfig.ShowWiFiCallingRoamingSwitch'),
    ('requires','IMSConfig.Signaling.RequiresCellularFootprintForVoWiFiRegistration'),
    ('provision','IMSConfig.AllowWiFiCallingAutoProvisioning'),
    ('setcheck','IMSConfig.ProvisionWiFiCallingWithSetEntitlement'),
    ('voicemsg','IMSConfig.SMS.SMSBundleToVoice'),
    ('awaymsg','IMSConfig.SMS.SMSBundleToVoiceRoaming'),
    ('vonr','SupportsVoNR'), ('nrmenu','ShowVoNRSwitch'),
    ('updated','Enable5GAutoAfterUpgrade'), ('fourinit','Enable4GByDefault'),
    ('ltecheck','CarrierEntitlements.EnableVolteWhileEntitlementStatusIsUnknown'),
    ('vmself','PhoneNumberIsVoiceMailNumber'),
    ('nrsa','Supports5GStandalone'),
    ('secondwifi','IMSConfigSecondaryOverlay.EnableWiFiCallingWithoutEntitlement'),
    ('sms2','IMSConfig.SMS.SupportedDomains.GSM'),
    ('sms3','IMSConfig.SMS.SupportedDomains.UMTS'),
    ('sms4','IMSConfig.SMS.SupportedDomains.LTE'),
    ('sms5','IMSConfig.SMS.SupportedDomains.NR'),
    ('smse','IMSConfig.SMS.SupportedDomains.EHRPD'),
    ('travelmsg','IMSConfig.SMS.supportInNonVoLTEModeWhenRoaming'),
    ('smstransport','SMSSettings.TransportFallback'),
    ('smsoncall','SMSSettings.UseIMSDuringCSCall'),
    ('ssims','SupportsSupplementaryServicesOverIMS'),
    ('sscell','SupportsSupplementaryServicesOver3GPP'),
    ('ss','SupportsSupplementaryServices'),
    ('confmode','IMSConfig.ConferenceCalling.ConferenceSupport'),
    ('confnotice','IMSConfig.ConferenceCalling.AlwaysSubscribeToConferenceEvents'),
    ('mmsgroup','MMS.GroupModeEnabled'), ('mmstrip','MMS.OnWhileRoaming'),
    ('vmtrip','SMSSettings.AllowVVMSMSWhileIntlRoaming'),
    ('nwvoice','ShowVoNRWarningUnsupportedCarrier'),
    ('nwmobile','Show5GWarningUnsupportedCarrier'),
    ('nwlte','ShowVolteWarningUnsupportedCarrier'),
    ('nwwifi','ShowWiFiCallingWarningUnsupportedCarrier'),
    ('nsa','SupportsNRNSA'), ('nsaroam','SupportsNRNSAInboundRoaming'),
    ('saupgrade','Enable5GStandaloneAfterUpgrade'),
    ('sacheck','Show5GStandaloneSwitchOnlyWhenEntitled'),
    ('context','TechSettings.SupportContextSwitchOver'),
    ('voiceamr','IMSConfig.Media.SupportAMRWB'),
    ('codecrtp','IMSConfig.Media.EnableBandwidthSpecifiers'),
    ('ltesecond','MultiSimVoLteOnly'),
    ('vmdata','VVMIgnoresIntlDataRoaming'), ('vmport','SMSSettings.UseAlternateVVMPort'),
    ('woims','IMSConfig.AllowHandoverWithoutIMSVoiceService'),
    ('imssign','SupportsIMSSignalingIndication'),
    ('ltelater','EnableLTEAfterUpgrade'), ('highdata','ShowHighDataModeSwitch'),
    ('mmsoff','MMS.OnWhileDataOff'), ('imsut','SupportsSupplementaryServicesOverUtOnVoPSNetwork'),
    ('confinvite','IMSConfig.Signaling.AddConferenceParticipantsToInvite'),
    ('confpre','IMSConfig.Signaling.SupportPreconditionsInConferenceSessions'),
    ('wrequest','CarrierEntitlements.EntitlementRequestViaWebService'),
    ('evsio','IMSConfig.Media.IncludeEVSIOModes'),
    ('evsrestrict','IMSConfig.Media.RestrictSessionEVSBandwidth'),
    ('smsown','CarrierOverridesSmsSupport'),
)
_RELATED_SWITCHES = tuple((name,tuple(path.split('.'))) for name,path in _RELATED_SWITCHES)


# Fixed public operator labels observed in verified Apple bundles. Append only.
# The transport carries a bounded index. No label supplied by a device,
# unrecognised carrier, override or subscriber is forwarded to the UI.
CARRIER_LABELS = (
    "+Movil", "1&1", "1GLOBAL", "1O1O / csl", "2degrees", "3 DK", "3 Ireland", "3 Macau", "3 SE",
    "9mobile", "A1", "A1 BG", "A1 BY", "A1 HR", "A1 MK", "A1 SI", "A1 SRB", "ACS", "AIRSIMe",
    "AIS", "ALCOM", "APUA inet", "ASTCA", "AT&T", "ATOM", "AWCC", "Afrimax", "AirTel", "Airalo",
    "Airtel", "Al Madar", "Algar", "Algar TELECOM", "Altel", "Altice", "AlwaysOnline",
    "AndorraTelecom", "Antel", "AppWire", "Appalachian", "Asiacell", "Avantel", "Azercell",
    "B-Mobile", "BAKCELL", "BASE", "BBBackbone", "BH Mobile", "BICS", "BIGLOBE", "BT-C", "BT-OP",
    "BTBD", "BTC", "Banglalink", "Batelco", "Beeline", "Bell", "Bite", "BlueSky", "Bluegrass",
    "Boost", "Boost Mobile", "Bouygues Telecom", "Bravado Wireless", "C Spire", "CC", "CELCOM",
    "CHIPPIE", "CLARO", "CLARO Argentina", "CLARO PA", "CLARO PERU", "CLARO Paraguay", "CLARO SV",
    "CLARO Uruguay", "CMHK", "CMLink", "COSMOTE", "CREDO", "CSL", "CTExcel", "CTM", "CUniq",
    "CW Seychelles", "Cape", "Carolina West", "Carolina West Wireless", "Carrier", "Carrier Lab",
    "CelcomDigi", "Cell C", "Cellcard", "Cellcom", "Cellfie", "Cellusina", "Chariton",
    "Chat Mobility", "Cityfone", "Claro", "Claro Brasil", "Claro Costa Rica", "Claro Dominicana",
    "Claro Guatemala", "Claro Honduras", "Claro Nicaragua", "Claro Puerto Rico",
    "Comcast Business", "Comviq", "Connect", "Consumer Cellular", "Copper Valley Telecom",
    "Coriolis", "Cox Mobile", "Cricket", "Cyta", "DENT", "DHIRAAGU", "DNA", "DOCOMO PACIFIC",
    "DSTCom", "Dhiraagu", "Dialog", "Digi", "DigiCell", "Digicel", "Djezzy", "Drei", "ECONET",
    "EE", "ELISA", "ENet", "Eastlink", "Eir", "Elisa", "Emtel", "Entel", "Eskimo", "Etisalat",
    "Extend", "FL1", "FLOW", "FSMTC", "Factory - Multimode", "Factory - UMTS only", "Fastweb",
    "Fido", "FirstNet", "Fizz", "Flexiroam", "Free", "Freedom Mobile", "Føroya Tele", "GCI",
    "GLO", "GOLAN T", "GT", "GTA", "Gibtel", "GigSky", "Globe", "Goodspeed", "Grameenphone",
    "HKBN", "HOT mobile", "HT HR", "HUTCH", "Holafly", "Hutch", "Hutchison HK", "IAM", "INDOSAT",
    "IPKO", "IT&E", "IZI", "Ice Norway", "Iliad", "Illinois Valley Cellular", "Imagine",
    "Inland Cellular", "J:COM", "JAWWAL", "Jazz", "Jersey Telecom", "Jio", "KDDI", "KKTCELL",
    "KOREK", "KPN", "KPN NL", "KT", "Kcell", "Kena Mobile", "Kolbi ICE", "Koodo", "Kyivstar",
    "LG U+", "LIBERTY", "LMT", "LUM Mobile", "La Poste Mobile", "LaoTel", "Lebara", "Liberty",
    "Life", "Lowi", "Lucky", "Lucky Mobile", "M1 Singapore", "MAGTICOM", "MASMOVIL", "MEO", "MTC",
    "MTN", "MTN CI", "MTN ZM", "MTS", "MTS.BY", "MTXC", "Magenta-T-", "Manuia", "Manx Telecom",
    "Mascom", "Maxis", "MegaFon", "Melita", "Metfone", "Metro", "MobiCom", "Mobifone",
    "Mobile TeleSystems", "Mobilis", "Mobily", "Mobitel", "MoldCell", "Monaco Telecom", "Moov",
    "Movicel", "Movistar", "MultiByte", "NAR", "NATCOM", "NOS", "NOVA", "NTW", "NWM", "Ncell",
    "Nemont", "Nepal Telecom", "Nomad", "Non-Public Network", "Norlys", "O2", "O2 - SK", "O2.CZ",
    "OMANTEL", "ONDO", "ONE", "OPT", "OPTUS", "ORA MOBILE", "OUI movil", "Odido NL", "Oi", "One",
    "One HU", "One NZ", "One.al", "OneCall", "Only", "Ooredoo", "Ooredoo TN", "Open Mobile",
    "Optimum", "Orange", "Orange B", "Orange BF", "Orange Botswana", "Orange Cameroon",
    "Orange Caraibe", "Orange Central Africa", "Orange España", "Orange France", "Orange Guinea",
    "Orange Ivory Coast", "Orange Jordan", "Orange LBR", "Orange Luxembourg", "Orange Madagascar",
    "Orange Mali", "Orange Moldova", "Orange Niger", "Orange Poland", "Orange Reunion",
    "Orange Romania", "Orange SL", "Orange Senegal", "Orange Slovensko", "Orange Tunisia",
    "PC Mobile", "POST", "PTCI", "PURE TALK", "PalauCel", "Paradise", "Partner", "Pelephone",
    "Pepephone", "Personal", "Pioneer", "Pioneer Cellular", "Play", "Plus", "Prime Mobile",
    "PrimeTel", "Progresif", "Proximus", "Public Mobile", "Puretalk", "Rakuten", "RedPocket",
    "RedteaMobile", "Roamless", "Robi", "Rogers", "Roshan", "SETAR", "SFR", "SK Telecom", "SMART",
    "SMC HK", "SMILE", "SORACOM", "SPM Telecom", "STRATA", "SUNMobile", "SYN", "Safaricom",
    "Salt", "SaskTel", "Saunalahti", "Sberbank", "Shaw", "Silknet", "Silver Star", "Siminn",
    "Simly", "Singtel", "Skinny", "Sky", "Sky IE", "SmarTone", "Smart", "Smartfren", "Spark",
    "Spark NZ", "Spectrum", "Sprint", "StarHub", "Strata", "Sunrise", "Sure", "Swisscom",
    "T-Mobile", "T-Mobile CZ", "T-Mobile.pl", "TANGO", "TCC", "TCELL", "TDC", "TDC DK",
    "TELEKOM.RO", "TELEMACH", "TELIA", "TELMA", "TELUS", "TESCO", "TFW", "TIGO", "TIGO HND",
    "TIM", "TM HR", "TRUE", "TRUE-H", "TT", "TUNTEL", "Talkmobile", "Tashicell",
    "Team Telecom Armenia", "Telcel", "Tele2", "Tele2 LT", "Telecom Cook", "Telekom",
    "Telekom HU", "Telekom SK", "Telekom.de", "Telekom.me", "Telekom.mk", "Telenet", "Telenor",
    "Telenor DK", "Telenor PK", "Telesur", "Telfort NL", "Telia", "Telia FI", "Telia LT",
    "Telia N", "Telkom", "TelkomSA", "Telkomsel", "Telstra", "Three", "Thumb Cellular", "Tigo",
    "Ting", "Transatel", "Triangle Mobile", "Tuenti", "Turk Telekom", "Turkcell", "Tusass",
    "U Mobile", "UNEFON", "UNITEL", "UPeSIM", "UQ mobile", "USIMS", "UScellular", "Ucom Armenia",
    "Ufone", "Ultra/Mint Mobile", "Umniah", "Union", "United", "Unitel", "Uztelecom", "VF CZ",
    "VINI", "VIVACOM", "VIVO", "VIYA", "VODACOM", "VODAFONE TR", "Verizon", "Verizon Response",
    "Very", "Vi", "Viaero", "Videotron", "Viettel", "VinaPhone", "Virgin", "Virgin Plus",
    "Visible", "Viva", "VodaCom", "Vodacom", "Vodafone", "Vodafone AL", "Vodafone IT",
    "Vodafone Kiribati", "Vodafone OM", "Vodafone QA", "Vodafone RO", "Vodafone Travel",
    "Vodafone UA", "Vodafone.de", "WCW", "WIM", "WINDTRE", "WOM", "Webbing", "Wingo", "XL Axiata",
    "Xfinity Mobile", "Xplore", "YES", "YOTA", "Yesim", "Yettel", "Yettel HU", "Yoigo", "ZANTEL",
    "ZET-MOBILE", "Zain", "Zain BH", "Zain JO", "Zain KSA", "Zain KW", "Zeop", "Zong", "airtel",
    "alfa", "aliv", "aloSIM", "bMobile", "bmobile", "bne", "cablenet", "chatr", "csl", "csl.",
    "dtac", "du", "e&", "e& Egypt", "eSIM Go", "eSimFLAG", "elisa", "entel", "epic", "etisalat",
    "etisalat Egypt", "fido", "giffgaff", "giga", "glo", "go mobile", "ho.", "iConnect", "iD",
    "iPad", "iPhone", "iWireless", "inwi", "izi", "lifecell", "m:tel", "mcel", "mobilcom-debitel",
    "mobitel", "movistar", "mt:s", "my.t", "o2 - de", "o2-de", "povo", "rain", "salam mobile",
    "seatel", "stc", "stc KW", "tbaytel", "tnmobile", "touch", "vf GR", "vf nl", "voda AU",
    "vodafone ES", "vodafone HU", "vodafone IE", "vodafone P", "vodafone UK", "vodafone US",
    "vtr", "we", "yoodo", "ソフトバンク", "ドコモ", "ワイモバイル", "中国广电", "中国电信", "中国电信(澳门)", "中国移动", "中国联通",
    "中國聯通", "中華電信", "台灣之星", "台灣大哥大", "遠傳電信",
    # Historical labels from matching Apple catalog entries. Append only.
    "Blicnet", "Cyta-Voda", "GT&T", "IV Cellular", "JAZZTEL",
    "KORE", "Mobiland", "Mobile-X", "T-Mobile NL", "UZTELECOM",
    "VIVA Armenia", "Vimla!", "WONET", "dna", "mobi",
    "tele.ring", "upc ch",
)
_LABEL_IDS = {name: str(i) for i,name in enumerate(CARRIER_LABELS)}

def _path_kind(record,path):
    for part in path:
        if not isinstance(record,dict):
            return '?'
        if part not in record:
            return '-'
        record=record[part]
    return 'p' if record is not None else '?'


def _conditional_points(obj,tags):
    """Report only public DNS-like names. Never copy user names or mask secrets.

    An alternative varies by access technology. Its presence does not assert
    that the operator selects it for this SIM. Cap even repeated plist nodes.
    """
    if isinstance(obj,list) and len(obj)>160:
        tags.add('cap')
    if not isinstance(obj,list) or len(obj)>160:
        return ('','','')
    roles=(1,16,4)
    more={role:set() for role in roles}
    seen=set()
    budget=512
    for entry in obj:
        if not isinstance(entry,dict):
            continue
        direct=mask(entry.get('type-mask'))
        for role in roles:
            if direct & role:
                if entry.get('apn')=='':
                    tags.add('blank'+str(role))
                elif not isinstance(entry.get('apn'),str) or not re.fullmatch(
                        r'[a-zA-Z0-9._-]{1,90}',entry['apn']) or not entry['apn'].strip('.-_'):
                    tags.add('invalid'+str(role))
        variants=entry.get('configuration')
        if not isinstance(variants,list) or id(variants) in seen:
            continue
        seen.add(id(variants))
        if len(variants)>budget:
            tags.add('cap')
            return ('','','')
        budget-=len(variants)
        for option in variants:
            if not isinstance(option,dict):
                continue
            bits=mask(option.get('type-mask'))
            name=option.get('apn')
            for role in roles:
                if not bits & role:
                    continue
                if name=='':
                    tags.add('empty'+str(role))
                elif (isinstance(name,str) and re.fullmatch(r'[A-Za-z0-9._-]{1,64}',name)
                      and not name.startswith('-') and name.strip('.-_') and not re.search(r'[0-9]{7,}|[0-9a-fA-F]{16}',name)):
                    more[role].add(name.lower())
                else:
                    tags.add('invalid'+str(role))
    return tuple(','.join(sorted(more[b])) if len(more[b])<=3 else '*' for b in roles)


def _ims_service(data):
    """Literal QIMF flags only. Never promote them to the IMSConfig policy.

    Only the documented-by-label SMSoIMS entry in this exact record shape
    is eligible. No URLs, DTD, entities, raw strings, numbers, or addresses.
    """
    if (not isinstance(data,bytes) or not 1<=len(data)<=128*1024 or b'\0' in data
            or b'<QIMF>' not in data or b'<!' in data.replace(b'<!--',b'')):
        return ()
    from xml.parsers import expat
    parser=expat.ParserCreate('UTF-8')
    stack=[]
    blocks=[]
    label=None
    count=0

    def begin(tag,attrs):
        nonlocal label,count
        count+=1
        if count>4096 or len(stack)>=16 or (not stack and tag!='QIMF'):
            raise ValueError
        if len(stack)==1 and tag=='app_field' and attrs.get('id')=='ACCEPT_CONTACT_BASE' and attrs.get('type')=='struct':
            blocks.append([])
            tag='contact'
        elif len(stack)==2 and stack[-1]=='contact':
            if tag!='struct_app_field' or len(blocks[-1])>=48:
                raise ValueError
            blocks[-1].append((label,attrs.get('type'),attrs.get('value')))
        elif len(stack)>2 and stack[1]=='contact':
            raise ValueError
        label=None
        stack.append(tag)

    def end(tag):
        nonlocal label
        label=None
        stack.pop()

    def comment(text):
        nonlocal label
        label=text.strip()

    parser.StartElementHandler=begin
    parser.EndElementHandler=end
    parser.CommentHandler=comment
    try:
        parser.Parse(data,True)
    except (ValueError,expat.ExpatError,LookupError):
        return ()
    found=[b for b in blocks if len(b)>=9 and b[2][1:]==('string','SMSoIMS')]
    if len(found)!=1:
        return ()
    result=[]
    for i,marker,name in ((7,'WLAN','xmlwlan'),(8,'Enabled','xmlsms')):
        block=found[0]
        if (block[i][:2]!=(marker,'bool') or block[i][2] not in ('true','false')
                or sum(1 for title,_,_ in block if title==marker)!=1):
            return ()
        result.append(('+' if block[i][2]=='true' else '-')+name)
    return tuple(result)


# Conditional overrides in an operator's file belong to a subset of SIMs.
# Never try to identify the subscriber or expose any of the matching rules.
_VARIATIONS={
    'Включено':'on','Выключено':'off','4G':'4g','LTE':'lte','По коду сети SIM':'sim',
    'Короткий номер':'short','Номер задан':'number','Задан в файле':'yes',
    'Есть':'yes','До SWB':'swb','Wi-Fi':'wifi','Сотовая сеть':'cell','IMS':'ims',
}


def _sim_variants(settings):
    blocks=[]
    for group in ('MVNOOverrides','AllowedMultimodeSIMs'):
        entries=settings.get(group)
        if not isinstance(entries,dict):
            continue
        if len(entries)>48:
            return ''
        for item in entries.values():
            data=nested(item,'OverrideConfiguration')
            if isinstance(data,dict) and data:
                blocks.append(data)
    if not blocks or len(blocks)>48:
        return ''
    # Only the useful, non-personal portion of a variant. 31 is the
    # published field count. Controlled strings never include selectors.
    values={}
    budget=384
    for block in blocks:
        if len(block)>256:
            return ''
        apns=block.get('apns')
        if isinstance(apns,list):
            budget-=len(apns)
            if budget<0:
                return ''
        for i,(_,value) in enumerate(describe(block)):
            if i>=31 or i in (27,30) or value in ('Нет данных','Не задан','Не указан'):
                continue
            if i in (14,15,16,25):
                value=value.partition(' · ')[0]
                if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._ -]{0,62}',value) or re.search(
                        r'[0-9]{6,}|[0-9a-fA-F]{16}',value):
                    continue
                value=value.strip()
            elif i==28:
                value='short' if value=='Короткий номер' else 'number'
            else:
                value=_VARIATIONS.get(value)
            if value:
                bucket=values.setdefault(i,set())
                bucket.add(value)
    items=[]
    for i,variants in sorted(values.items()):
        if len(variants)<=3:
            items.append(str(i)+'='+','.join(sorted(variants)))
    result=';'.join(items)
    return result if len(result)<=480 else ''


# Sorted stable index into SystemEvidence. Only exact Apple country bundle references.
_HOME_BUNDLES = (
    'Afghanistan','Albania','Algeria','AmericanSamoa','Andorra','Angola','Anguilla','AntiguaAndBarbuda',
    'Argentina','Armenia','Aruba','Australia','Austria','Azerbaijan','Bahrain','Bangladesh',
    'Barbados','Belarus','Belgium','Belize','Benin','Bermuda','Bhutan','Bolivia',
    'BosniaAndHerzegovina','Botswana','Brazil','BritishVirginIslands','Brunei','Bulgaria','BurkinaFaso','Burundi',
    'Cambodia','Cameroon','Canada','CapeVerde','CaymanIslands','CentralAfricanRepublic','Chad','Chile',
    'China','Colombia','Congo','CookIslands','CostaRica','Croatia','Cuba','Curacao',
    'Cyprus','CzechRepublic','DemocraticRepublicOfTheCongo','Denmark','Djibouti','Dominica','DominicanRepublic','Ecuador',
    'Egypt','ElSalvador','EquatorialGuinea','Eritrea','Estonia','Eswatini','FaroeIslands','Fiji',
    'Finland','France','FrenchPolynesia','FrenchWestIndies','Gabon','Georgia','Germany','Ghana',
    'Gibraltar','Greece','Greenland','Grenada','Guatemala','Guinea','GuineaBissau','Guyana',
    'Haiti','Honduras','HongKong','Hungary','Iceland','India','Indonesia','Iran',
    'Iraq','Ireland','IsleOfMan','Israel','Italy','IvoryCoast','Jamaica','Japan',
    'Jersey','Jordan','Kazakhstan','Kenya','Kiribati','Kosovo','Kuwait','Kyrgyzstan',
    'Laos','Latvia','Lebanon','Lesotho','Liberia','Libya','Liechtenstein','Lithuania',
    'Luxembourg','Macau','Macedonia','Madagascar','Malawi','Malaysia','Maldives','Mali',
    'Malta','MarshallIslands','Mauritania','Mauritius','Mexico','Micronesia','Moldova','Monaco',
    'Mongolia','Montenegro','Montserrat','Morocco','Mozambique','Myanmar','Namibia','Nauru',
    'Nepal','Netherlands','NewCaledonia','NewZealand','Nicaragua','Niger','Nigeria','Niue',
    'NorfolkIsland','NorthKorea','Norway','Oman','Pakistan','Palau','PalestinianTerritory','Panama',
    'PapuaNewGuinea','Paraguay','Peru','Philippines','Poland','Portugal','PuertoRico','Qatar',
    'Reunion','Romania','Russia','Rwanda','SaintHelenaAscensionAndTristanDaCunha','SaintKittsAndNevis','SaintLucia','SaintPierreAndMiquelon',
    'SaintVincentAndTheGrenadines','Samoa','SanMarino','SaoTomeAndPrincipe','SaudiArabia','Senegal','Serbia','Seychelles',
    'SierraLeone','Singapore','Slovakia','Slovenia','SolomonIslands','Somalia','SouthAfrica','SouthKorea',
    'SouthSudan','Spain','SriLanka','Sudan','Suriname','Sweden','Switzerland','Syria',
    'Taiwan','Tajikistan','Tanzania','Thailand','TheBahamas','TheComoros','TheFalklandIslands','TheGambia',
    'TimorLeste','Togo','Tokelau','Tonga','TrinidadAndTobago','Tunisia','Turkey','Turkmenistan',
    'TurksAndCaicosIslands','Tuvalu','Uganda','Ukraine','UnitedArabEmirates','UnitedKingdom','UnitedStates','Unknown',
    'Uruguay','Uzbekistan','Vanuatu','Venezuela','Vietnam','WallisAndFutuna','Yeman','Zambia',
    'Zimbabwe',
)
_HOME_IDS = {"com.apple."+name: str(i) for i,name in enumerate(_HOME_BUNDLES)}

def _apn_coverage(settings):
    """Count roles even when different radio technologies use different APNs.

    A summary of all roles needs a complete, bounded list. An individually
    observed role can be reported on its own. Never infer a type-mask from a
    tech-type-mask, an APN's spelling or an editability flag.
    """
    entries = settings.get('apns')
    if not isinstance(entries, list) or not 1 <= len(entries) <= 64:
        return
    regular = options = total = 0
    missing_type = branches = root_without_role = False
    for row in entries:
        if not isinstance(row, dict):
            return
        if 'type-mask' in row:
            if not _uint32(row['type-mask']):
                return
            regular |= row['type-mask']
        elif 'configuration' not in row:
            if not _uint32(row.get('tech-type-mask')):
                return
            missing_type = True
        elif 'apn' in row:
            # Even with well typed children the parent APN may have another role.
            root_without_role = True
        if 'configuration' not in row:
            continue
        variants = row['configuration']
        if not isinstance(variants, list) or not variants or len(variants) > 512-total:
            return
        total += len(variants)
        branches = True
        for variant in variants:
            if not isinstance(variant, dict) or 'configuration' in variant:
                return
            if 'type-mask' in variant:
                if not _uint32(variant['type-mask']):
                    return
                options |= variant['type-mask']
            elif _uint32(variant.get('tech-type-mask')):
                missing_type = True
            else:
                return
    if missing_type:
        yield 'techonly'
    elif branches:
        bits = regular | options
        code = sum(1 << i for i, bit in enumerate((1, 16, 4)) if bits & bit)
        yield 'routes' + str(code)
    if regular & 2:
        yield 'vmrole'
    if options & 2:
        yield 'vmbranch'
    if options & 131072:
        yield 'imsbranch'
    if (not (regular | options) & 2 and not missing_type and not root_without_role and
            ('VoicemailPilotNumber' not in settings or 'com.apple.voicemail.imap' not in settings)):
        yield 'vmclear'


def _call_signals(settings):
    # These are negotiation / signalling options, not service confirmations.
    for token, keys in (
        ('confserial', ('IMSConfig', 'ConferenceCalling', 'SerializeParticipants')),
        ('confdialog', ('IMSConfig', 'ConferenceCalling', 'SendConferenceSubscribeInNewDialog')),
        ('sdpmode', ('IMSConfig', 'Media', 'IncludeSDPModeChangeCapability')),
        ('regstorage', ('SMSSettings', 'SendNackOnSMSStorageFull')),
    ):
        value = nested(settings,*keys)
        if type(value) is bool:
            yield ('+' if value else '-')+token
    pilot=settings.get('VoicemailPilotName')
    if isinstance(pilot,str)and pilot.strip():
        yield 'vmname'


def _catalog_observations(settings):
    """Additional public package facts. No subscriber information, hosts,
    SIM identifiers, service addresses, or arbitrary text leave this parser."""
    home=settings.get("HomeBundleIdentifier")
    if type(home)is str and len(home)<96 and (num:=_HOME_IDS.get(home))is not None:
        yield 'home'+num
    elif home is None:
        # SupportedSIMs belongs to a verified Apple file, never to the phone.
        # Keep only country codes of operator networks. A partial list, an
        # alternate format or a private/test PLMN must not nominate a country.
        public=settings.get("SupportedSIMs")
        if (isinstance(public,list) and 1<=len(public)<=512 and
                all(type(s)is str and re.fullmatch(r'[0-9]{5,6}',s) for s in public)):
            codes=sorted({s[:3]for s in public})
            if len(codes)<=4 and all('200'<=c<='799'for c in codes):
                yield 'market'+''.join(codes)
    if set(settings)=={'SupportedSIMs','DerTriFileName','DerTriFileVersion'}:
        yield 'triinfo'
    # Never infer the Wi-Fi name from a label for cellular service. Retain
    # a status-bar label only when the file contains a single known spelling.
    if not settings.get('CarrierName'):
        images=settings.get('StatusBarImages')
        if isinstance(images,list) and 1<=len(images)<=48:
            labels=[row.get('StatusBarCarrierName') if isinstance(row,dict) else None for row in images]
            if (all(type(s)is str and 0<len(s)<=24 for s in labels)
                    and len(set(labels))==1 and (num:=_LABEL_IDS.get(labels[0]))is not None):
                yield 'barname'+num
    if service_host(settings)==HIDDEN_SERVER:
        raw=nested(settings,'CarrierEntitlements','ServerAddress')
        if type(raw)is str and len(raw)<=2048:
            if '@' in raw:
                yield 'restrictedurl'
            elif any(x.isspace() for x in raw):
                yield 'spaceurl'
    if not settings.get('PhoneNumberRegistrationGatewayAddress'):
        for name,tag in (('GlobalMVNO','multinet'),('RegistrationOptInRequired','regopt')):
            flag=settings.get(name)
            if type(flag)is bool:yield ('+' if flag else '-')+tag
    apns=settings.get('apns')
    if 'apns' not in settings:
        yield 'apnnone'
    elif apns==[]:
        yield 'apnzero'
    if isinstance(apns,list) and len(apns)<=64:
        # Preserve evidence that a selected service role exists in an empty
        # or shared APN entry, without carrying names or credentials.
        masks=[row.get('type-mask')for row in apns if isinstance(row,dict)]
        if any(_uint32(n)and (n&131072)for n in masks):
            yield 'imsrole'
        if len(apns) and len(apns)==len(masks) and all(_uint32(n) for n in masks):
            roles=set(n&21 for n in masks)
            common=sum(1<<j for j,bit in enumerate((1,16,4)) if any(n&bit for n in roles))
            if common!=7:
                yield 'roles'+str(common)
    provision=settings.get('RequiresServiceProvisioning')
    if type(provision)is bool:yield ('+' if provision else '-')+'servicecfg'


def _network_services(settings):
    """Report unambiguous forms and service rules, never their identifiers.

    A shape is compared against a literal in the operator file. Never expand
    placeholders using a SIM, build an address, or contact a service here.
    """
    raw=nested(settings,'IMSConfig','ConferenceCalling','conferenceServer')
    if type(raw)is str and 0<len(raw)<=256 and raw.isascii():
        val=raw.strip().lower()
        factory='mmtel@conf-factory.ims.mnc'
        if val.startswith('sip:'):
            val=val[4:]
        if val.startswith(factory):
            rest=val[len(factory):]
            if rest=='${mnc}.mcc${mcc}.3gppnetwork.org':
                yield 'meetdynamic'
            elif re.fullmatch(r'[0-9]{3}\.mcc[0-9]{3}\.3gppnetwork\.org',rest):
                yield 'meetfixed'
    if 'CarrierEntitlements' in settings:
        # service_host already rejects embedded credentials and unusual URLs.
        domain=service_host(settings)
        if re.fullmatch(r'aes\.mnc[0-9]{3}\.mcc[0-9]{3}\.pub\.3gppnetwork\.org',domain):
            yield 'grantformat'
    for k,tag in (('DataOnlySubscription','onlydata'),
                  ('DataOnlySubscriptionActions','onlyactions'),
                  ('SupportsSimWithNoMsisdn','nomsisdn'),
                  ('UserCanReinitiateActivation','repeatsetup'),
                  ('PrimaryDeviceGetsProvisioningInformation','primarysetup'),
                  ('VVMPasswordChangesSupported','vmpass'),
                  ('SMSUseLocalTZ','smszone')):
        val=settings.get(k)
        if type(val)is bool:
            yield ('+' if val else '-')+tag
    for keys,tag in (
            (('CellularPlanSettings','RequestUrls','GetSubscriptionDetails'),'planquery'),
            (('CellularPlanSettings','DataPlanProfileURL'),'planinfo'),
            (('PushSettings','VVMTopic'),'vmtopic'),
            (('VoicemailPasswordResetPhoneNumber',),'vmreset')):
        val=nested(settings,*keys)
        if type(val)is str and 0<len(val)<=2048 and val.strip():
            yield tag
    for key,tag in (('CellularDataPlanSettings','dataplan'),
                    ('CellularPlanProvisioningSettings','setupplan'),
                    ('RemoteCardProvisioningSettings','esimsetup')):
        val=settings.get(key)
        if isinstance(val,dict) and 0<len(val)<=128:
            yield tag
    # Distinguish an explicit network from a list of alternatives. Retain
    # no PLMN, partial SIM digits, or other subscriber or operator identifiers.
    sims=settings.get("SupportedSIMs")
    if type(sims)is list and 1<=len(sims)<=512 and (
            not raw or 'CarrierEntitlements' not in settings) and all(
            type(s)is str and re.fullmatch(r'[0-9]{5,6}',s) and '200'<=s[:3]<='799'for s in sims):
        yield 'onenetwork' if len(set(sims))==1 else 'severalnetworks'
    plmns=settings.get('SupportedPLMNs')
    if 'CarrierEntitlements' not in settings and type(plmns)is list and 0<len(plmns)<=1024:
        yield 'plmns'


def _extra_observations(settings):
    """Report related facts by name. Never copy a code, server or identifier."""
    for token, keys in (
        ('uims', ('IMSConfig', 'ussdEnabled')),
        ('srvcc', ('IMSConfig', 'Signaling', 'DropRegistrationOnSRVCC')),
        ('voicepref', ('ShowVoiceRoamingSwitch',)),
        ('vmdisk', ('VVMDetachedStorageSupported',)),
        ('vmgreet', ('VVMGreetingChangesSupported',)),
        ('ratlabel', ('ShowRATIndicator',)),
        ('legacy', ('IMSConfig', 'Media', 'SupportAMRNB')),
        ('epdg', ('TechSettings', 'EPDGResolutionFallbackEnabled')),
        ('eps', ('IMSConfig', 'Signaling', 'RequireRegistrationOnEPSFallback')),
        ('mmicenter', ('SMSSettings', 'AllowMMICommandSMSC')),
        ('local', ('SMSSettings', 'OutgoingSMSPrefix', 'RequiresPlusSignForLocalOverride')),
    ):
        value = nested(settings, *keys)
        if type(value) is bool:
            yield ('+' if value else '-') + token
    media = nested(settings, 'IMSConfig', 'Media')
    if isinstance(media, dict):
        for suffix, upper, token in (('WB', 8, 'wide'), ('NB', 7, 'narrow')):
            mode = media.get('PreferredAMR'+suffix+'Mode')
            if type(mode) is int and 0 <= mode <= upper:
                yield token+'m'+str(mode)
            modes = media.get('ModeSetAMR'+suffix)
            if isinstance(modes, str) and 0 < len(modes) <= 64:
                items = [m.strip() for m in modes.split(',')]
                if all(len(m)==1 and '0' <= m <= str(upper) for m in items):
                    yield token+'s'+''.join(sorted(set(items)))
    # Count distinct registrations without keeping their contents. Carrier
    # numbers are not a service contact and must never be shown in diagnostics.
    for field, term in (('PhoneNumberRegistrationGatewayAddress', 'reg'),
                        ('VoicemailPilotNumber', 'mail')):
        raw = settings.get(field)
        if isinstance(raw, (list, tuple)) and 1 < len(raw) <= 12:
            if all(isinstance(item, str) and 1 <= len(item) <= 48 and
                   re.fullmatch(r'\+?[0-9]{1,22}', item) for item in raw):
                yield term+'count'+str(len(set(raw)))
        elif raw == '' and term == 'reg':
            yield 'regblank'
    for family in ('MVNOOverrides','AllowedMultimodeSIMs'):
        entries = settings.get(family)
        if not isinstance(entries, dict) or len(entries)>48:
            continue
        if any(isinstance(v, str) and v.strip() for v in (
                nested(item,'OverrideConfiguration','CarrierEntitlements','ServerAddress')
                for item in entries.values())):
            yield 'simserver'
            break
    if isinstance(settings.get('IMSConfigSecondaryOverlay'),dict):
        name = nested(settings,'IMSConfigSecondaryOverlay','CarrierName')
        if type(name) is str and 0 < len(name) <= 24 and (ident := _LABEL_IDS.get(name)) is not None:
            yield 'altbrand'+ident


# Append only. Public, static MMS settings independently read from Apple.
# MMSC, size, recipients, image dimension, video bitrate, proxy present.
# Identifiers, credentials and arguments are not part of this table.
MMS_CENTERS = (
    ('http://10.0.0.242/servlets/mms', 307200, 0, 0, 0, True),
    ('http://10.1.3.10/was', 102400, 0, 0, 0, True),
    ('http://10.10.111.1', 204800, 0, 0, 0, True),
    ('http://10.10.198.22:80/mmsc/MMS', 307200, 0, 0, 0, True),
    ('http://10.109.6.2/servlets/mms', 614400, 0, 0, 0, True),
    ('http://10.110.22.12:38090', 307200, 0, 0, 0, True),
    ('http://10.128.240.16/servlets/mms', 307200, 0, 0, 0, False),
    ('http://10.128.4.10/wapenc', 307200, 0, 0, 0, True),
    ('http://10.152.10.70:38090', 102400, 0, 0, 0, True),
    ('http://10.252.38.11/servlets/mms', 1048576, 0, 0, 0, True),
    ('http://10.3.3.133:9090/was', 409600, 0, 0, 131072, True),
    ('http://10.30.3.11/servlets/mms', 307200, 10, 0, 0, True),
    ('http://10.6.32.27/servlets/mms', 102400, 20, 0, 133120, True),
    ('http://10.68.1.149', 1048576, 30, 0, 0, True),
    ('http://10.7.13.24:8002', 512000, 0, 0, 0, True),
    ('http://10.70.2.169:8080/servlets/mms', 307200, 0, 0, 0, True),
    ('http://10.71.131.7:38090', 307200, 0, 0, 0, True),
    ('http://10.71.170.30:38090/was', 102400, 0, 0, 0, True),
    ('http://10.81.0.7:8002', 307200, 0, 1024, 0, True),
    ('http://10.81.0.7:8002', 512000, 0, 0, 0, True),
    ('http://10.86.6.11:8080', 307200, 0, 0, 0, True),
    ('http://100.1.201.171:10021/mmsc', 307200, 25, 1024, 131072, True),
    ('http://139.7.24.1/servlets/mms', 307200, 50, 1024, 131072, True),
    ('http://172.16.1.96/servlets/mms', 307200, 0, 0, 0, True),
    ('http://172.16.74.100:10021/mmsc', 307200, 0, 0, 131072, True),
    ('http://172.17.3.7', 614400, 0, 0, 0, True),
    ('http://172.18.29.223:38090/was', 0, 0, 0, 0, True),
    ('http://172.18.83.129:80/', 512000, 0, 0, 0, True),
    ('http://172.24.105.180:8080', 1048576, 0, 0, 0, True),
    ('http://172.24.97.1/mmsc', 307200, 0, 0, 0, True),
    ('http://172.24.97.152:10021/mmsc', 204800, 0, 0, 0, True),
    ('http://172.26.5.132/servlets/mms', 2196608, 10, 0, 0, True),
    ('http://185.110.178.96:38090/was', 307200, 50, 0, 0, True),
    ('http://192.168.0.7:8514', 102400, 0, 0, 0, True),
    ('http://192.168.107.10:19090/was', 1536000, 10, 0, 0, True),
    ('http://192.168.151.3:8002', 307200, 0, 0, 0, True),
    ('http://192.168.181.12:19090/was', 512000, 0, 0, 0, True),
    ('http://192.168.200.95/servlets/mms', 512000, 10, 0, 0, True),
    ('http://192.168.220.15/servlets/mms', 1048576, 0, 1024, 0, False),
    ('http://192.168.58.171:8002', 307200, 20, 0, 0, True),
    ('http://193.251.160.246/servlets/mms', 614400, 0, 0, 0, True),
    ('http://194.150.66.35', 2097152, 0, 0, 0, False),
    ('http://196.202.236.196', 307200, 0, 0, 0, True),
    ('http://200.222.42.204:8002', 307200, 0, 0, 0, True),
    ('http://203.162.21.114/mmsc', 102400, 0, 0, 0, True),
    ('http://217.31.233.18:6001/MM1Servlet', 307200, 0, 1024, 131072, True),
    ('http://action.ooredoo.com', 614400, 25, 0, 131072, True),
    ('http://aliasredirect.net/proxy/koodo/mmsc', 614400, 20, 0, 131072, True),
    ('http://aliasredirect.net/proxy/mb/mmsc', 614400, 20, 0, 131072, True),
    ('http://aliasredirect.net/proxy/mmsc', 614400, 20, 1024, 131072, True),
    ('http://claro/servlets/mms', 1048576, 0, 0, 0, True),
    ('http://gibtelemms:8081', 1048576, 0, 0, 0, True),
    ('http://iesmms.porta.com.ec', 153600, 25, 0, 0, True),
    ('http://imms.orange.sk', 614400, 0, 0, 0, True),
    ('http://lsmmsc.xtra.co.nz', 614400, 0, 0, 0, True),
    ('http://m.iot1.com/bluegrass/mms.php', 1048576, 20, 0, 0, False),
    ('http://media.videotron.com/', 307200, 10, 0, 0, False),
    ('http://metropcs.mmsmvno.com/mms/wapenc', 1048576, 20, 0, 131072, False),
    ('http://mm', 307200, 0, 0, 0, True),
    ('http://mm.mmsmtel.com', 204800, 0, 0, 0, True),
    ('http://mm.myboostmobile.com', 1048576, 25, 0, 15360000, False),
    ('http://mm.sa.zain.com:8002/', 614400, 10, 0, 0, True),
    ('http://mm.vor.mms29701.me', 307200, 0, 0, 0, True),
    ('http://mm/', 2097152, 0, 1024, 0, True),
    ('http://mmc', 307200, 0, 0, 0, True),
    ('http://mmc.digicelfr.com/servlets/mms', 307200, 10, 0, 0, True),
    ('http://mmc.digiceljamaica.com/servlets/mms', 2196608, 10, 0, 0, True),
    ('http://mmc.digiceltt.com/servlets/mms', 307200, 10, 0, 0, True),
    ('http://mmc.xl.net.id/servlets/mms', 307200, 10, 0, 0, False),
    ('http://mms', 307200, 0, 0, 0, True),
    ('http://mms', 307200, 10, 0, 0, True),
    ('http://mms', 307200, 10, 0, 131072, True),
    ('http://mms', 614400, 30, 0, 0, True),
    ('http://mms', 1048576, 0, 0, 0, False),
    ('http://mms', 2097152, 0, 1024, 0, True),
    ('http://mms.1und1-mobilfunk.de', 307200, 50, 1024, 131072, True),
    ('http://mms.2degreesmobile.net.nz:48090', 307200, 10, 0, 0, True),
    ('http://mms.2degreesmobile.net.nz:48090', 307200, 30, 0, 0, True),
    ('http://mms.3.dk', 2097152, 0, 0, 0, True),
    ('http://mms.8ta.com:38090/was', 307200, 0, 0, 0, True),
    ('http://mms.a1.hr/servlets/mms', 307200, 20, 0, 131072, True),
    ('http://mms.altice.com/mmsc/MMS', 1048576, 20, 0, 131072, False),
    ('http://mms.amt.aland.fi', 307200, 0, 0, 0, True),
    ('http://mms.att.com.mx', 614400, 0, 0, 0, True),
    ('http://mms.att.com.mx', 1024000, 0, 0, 0, True),
    ('http://mms.avea.com.tr/servlets/mms', 102400, 10, 0, 0, True),
    ('http://mms.avea.com.tr/servlets/mms', 512000, 10, 0, 0, True),
    ('http://mms.bealiv.com', 2097152, 33, 0, 0, False),
    ('http://mms.bell.ca/mms/wapenc', 1048576, 20, 0, 131072, False),
    ('http://mms.bhmobile.ba/servlets/mms', 614400, 0, 0, 0, True),
    ('http://mms.bouyguestelecom.fr/mms/wapenc', 614400, 0, 0, 0, False),
    ('http://mms.bravadowireless.com', 1048576, 10, 0, 0, False),
    ('http://mms.bravadowireless.com', 1048576, 20, 0, 0, False),
    ('http://mms.cape.net:10021', 3145728, 20, 0, 131072, False),
    ('http://mms.catch.net.tw', 1048576, 30, 0, 0, True),
    ('http://mms.celcom.net.my:80', 512000, 20, 0, 0, True),
    ('http://mms.cellcom.co.il', 1048576, 0, 1024, 0, True),
    ('http://mms.cellcom.com/cellcom/mms.php', 1048576, 25, 0, 0, False),
    ('http://mms.chatrwireless.com', 1048576, 0, 0, 131072, True),
    ('http://mms.claro.com.br', 1048576, 33, 0, 327680, True),
    ('http://mms.cmobile.co.za', 307200, 0, 0, 0, True),
    ('http://mms.coriolis.fr', 307200, 0, 0, 0, True),
    ('http://mms.cvalley.net', 1048576, 25, 0, 0, False),
    ('http://mms.cwwmms.com/cww/mms.php', 1048576, 25, 0, 0, False),
    ('http://mms.dhimobile.com.mv', 307200, 0, 0, 0, True),
    ('http://mms.dialog.lk:3130/mmsc', 3072000, 20, 0, 0, False),
    ('http://mms.digi.com.my/servlets/mms', 307200, 0, 0, 0, True),
    ('http://mms.digicelgroup.com', 1048576, 10, 0, 0, True),
    ('http://mms.digicelgroup.com', 2196608, 10, 0, 0, True),
    ('http://mms.digicelpacific.com:8990', 0, 0, 0, 0, True),
    ('http://mms.du.ae:8002', 307200, 0, 1024, 0, False),
    ('http://mms.ekn.com:80', 1048576, 10, 0, 0, False),
    ('http://mms.ekn.com:80', 1048576, 20, 0, 0, False),
    ('http://mms.elisa.fi', 512000, 20, 1024, 0, True),
    ('http://mms.emome.net:8002', 614400, 10, 0, 0, True),
    ('http://mms.emt.ee/servlets/mms', 2097152, 0, 1024, 0, True),
    ('http://mms.entel.pe', 600000, 10, 0, 131072, True),
    ('http://mms.epic.com.cy/mmsc', 307200, 0, 0, 0, True),
    ('http://mms.ezweb.ne.jp/MMS', 2350000, 20, 0, 0, False),
    ('http://mms.ezweb.ne.jp/mmsc/MMS', 2350000, 200, 0, 0, False),
    ('http://mms.fastweb.it/mms/wapenc', 307200, 0, 0, 0, True),
    ('http://mms.fido.ca', 1048576, 0, 0, 131072, True),
    ('http://mms.free.fr', 614400, 0, 0, 0, False),
    ('http://mms.free.gp', 600000, 50, 0, 0, False),
    ('http://mms.free.re', 614400, 0, 0, 0, False),
    ('http://mms.freedommobile.ca', 1024000, 10, 1024, 0, True),
    ('http://mms.geocell.com.ge/cmmsc/post', 307200, 0, 0, 0, True),
    ('http://mms.gloworld.com/mmsc', 307200, 0, 0, 0, True),
    ('http://mms.gprs.rogers.com', 614400, 0, 0, 131072, True),
    ('http://mms.gprs.rogers.com', 1048576, 0, 0, 131072, True),
    ('http://mms.hk.chinamobile.com/mms', 307200, 0, 0, 0, False),
    ('http://mms.hk.chinamobile.com/mms', 307200, 0, 0, 0, True),
    ('http://mms.hkcsl.com:8080', 307200, 0, 0, 0, True),
    ('http://mms.hotmobile.co.il', 0, 0, 0, 0, False),
    ('http://mms.ic.ptci.mobi/mmsc', 1048576, 30, 0, 0, False),
    ('http://mms.ideasclaro.com.do/mms/wapenc', 307200, 0, 0, 0, True),
    ('http://mms.inland3g.com/inland/mms.php', 1048576, 20, 0, 0, False),
    ('http://mms.ipko.net', 512000, 0, 0, 0, True),
    ('http://mms.itelcel.com/servlets/mms', 1048576, 30, 0, 0, True),
    ('http://mms.ivcel.com/ivc/mms.php/', 1048576, 20, 0, 0, False),
    ('http://mms.jawwal.ps/servlets/mms', 400000, 0, 0, 0, True),
    ('http://mms.jo.zain.com', 307200, 0, 0, 0, True),
    ('http://mms.kcell.kz/post', 307200, 0, 0, 0, True),
    ('http://mms.kktcell.com/cmmsc/post', 300000, 49, 1024, 0, True),
    ('http://mms.korektel.com/mms/wapenc', 512000, 10, 0, 0, True),
    ('http://mms.kyivstar.net', 512000, 0, 0, 0, True),
    ('http://mms.life.com.by/mmsc', 307200, 0, 0, 0, True),
    ('http://mms.life.com.ua/cmmsc/post', 512000, 10, 0, 0, True),
    ('http://mms.lowi.omv.es/servlets/mms', 307200, 10, 1024, 0, True),
    ('http://mms.luckymobile.ca/mms/wapenc', 1048576, 20, 0, 131072, False),
    ('http://mms.magticom.ge', 524288, 0, 0, 0, True),
    ('http://mms.manxpronto.net:8002', 307200, 0, 0, 0, True),
    ('http://mms.mic1.com.lb', 102400, 10, 0, 0, True),
    ('http://mms.mmsaccess.co.nz', 614400, 0, 0, 0, True),
    ('http://mms.mnc340.mcc313.pub.3gppnetwork.org/mmsc', 1048576, 20, 0, 131072, False),
    ('http://mms.mobile.bm', 307200, 10, 0, 0, True),
    ('http://mms.mobilelife.co.th', 300000, 0, 0, 0, True),
    ('http://mms.mobileuc.global/', 1048576, 10, 0, 131072, True),
    ('http://mms.monaco-telecom.mc', 614400, 0, 0, 0, False),
    ('http://mms.movistar.com', 307200, 0, 1024, 0, True),
    ('http://mms.movistar.com.ar', 307200, 0, 0, 131072, True),
    ('http://mms.movistar.com.co', 614400, 10, 0, 131072, True),
    ('http://mms.msg.eng.t-mobile.com/mms/wapenc', 1048576, 20, 0, 131072, False),
    ('http://mms.mtn.ci/mms/wapenc', 307200, 0, 0, 0, True),
    ('http://mms.mtn.co.za/mms/wapenc', 307200, 0, 0, 0, True),
    ('http://mms.mts064.telekom.rs/mms/wapenc', 307200, 0, 0, 0, True),
    ('http://mms.mw.airtel.com:8002', 102400, 0, 0, 0, True),
    ('http://mms.mymeteor.ie', 307200, 0, 0, 0, True),
    ('http://mms.natel.ch:8079', 307200, 0, 0, 0, True),
    ('http://mms.net.sa:8002', 614400, 10, 0, 0, True),
    ('http://mms.ng.airtel.com:8002', 307200, 0, 0, 0, True),
    ('http://mms.ntwls.net/nex-tech/mms.php', 1048576, 25, 0, 0, False),
    ('http://mms.nwn.no', 2097152, 0, 0, 0, True),
    ('http://mms.o2active.cz:8002', 307200, 0, 0, 0, True),
    ('http://mms.o2world.sk:8002', 307200, 0, 0, 0, True),
    ('http://mms.omnitel.net:8002/', 2097152, 0, 1024, 0, True),
    ('http://mms.one.hu/servlets/mms', 307200, 99, 1024, 194560, True),
    ('http://mms.ooredoo.mv', 307200, 10, 0, 0, True),
    ('http://mms.openmobilepr.com:1981/', 1048576, 10, 0, 0, False),
    ('http://mms.orange.cm', 614400, 0, 0, 0, True),
    ('http://mms.orange.es', 1048576, 0, 0, 0, True),
    ('http://mms.orange.fr', 614400, 0, 0, 0, False),
    ('http://mms.orange.lu', 307200, 0, 0, 0, True),
    ('http://mms.orange.pl', 307200, 0, 0, 0, True),
    ('http://mms.orange.re', 614400, 0, 0, 0, True),
    ('http://mms.orange.tn', 307200, 0, 0, 0, True),
    ('http://mms.plusgsm.pl:8002', 307200, 0, 0, 0, True),
    ('http://mms.primetel', 307200, 0, 0, 0, False),
    ('http://mms.ptci.net', 1048576, 10, 0, 0, False),
    ('http://mms.rinawireless.com', 1048576, 25, 0, 0, False),
    ('http://mms.rinawireless.com', 1048576, 32, 0, 0, False),
    ('http://mms.rinawireless.com/', 1048576, 10, 0, 0, False),
    ('http://mms.sasktel.com', 2097152, 30, 0, 131072, True),
    ('http://mms.saunalahti.fi:8002/', 512000, 20, 1024, 0, True),
    ('http://mms.setar.aw/', 409600, 10, 0, 0, True),
    ('http://mms.shaw.ca', 1024000, 10, 1024, 0, True),
    ('http://mms.simi.is/servlets/mms', 1024000, 10, 0, 0, True),
    ('http://mms.singtel.com:10021/mmsc', 307200, 33, 0, 0, False),
    ('http://mms.smartone.com/server', 1024000, 50, 0, 0, True),
    ('http://mms.sprintpcs.com', 1048576, 25, 0, 15360000, False),
    ('http://mms.stc.com.bh:38090', 409600, 0, 0, 0, True),
    ('http://mms.t-mobile.com.mk', 102400, 10, 0, 131072, True),
    ('http://mms.t-mobile.de/servlets/mms', 307200, 10, 0, 131072, True),
    ('http://mms.t-mobile.hr/servlets/mms', 307200, 10, 0, 131072, True),
    ('http://mms.t-mobile.hu/servlets/mms', 307200, 10, 0, 131072, True),
    ('http://mms.talkmobile.co.uk/servlets/mms', 307200, 10, 1024, 0, True),
    ('http://mms.tango.lu', 1048576, 0, 1024, 0, True),
    ('http://mms.tcell.tj', 307200, 10, 0, 0, True),
    ('http://mms.tele.gl/mms/wapenc', 307200, 0, 0, 0, True),
    ('http://mms.telekom.si', 3145728, 0, 0, 0, False),
    ('http://mms.telemach.hr', 307200, 10, 1024, 0, True),
    ('http://mms.telemach.net', 3145728, 10, 2048, 0, False),
    ('http://mms.telenor.dk', 2097152, 0, 1024, 0, True),
    ('http://mms.telia.dk', 2097152, 0, 1024, 0, True),
    ('http://mms.telkomsel.com', 307200, 25, 0, 0, True),
    ('http://mms.three.com.mo:10021/mmsc', 307200, 0, 0, 0, True),
    ('http://mms.three.ie', 307200, 0, 1024, 0, True),
    ('http://mms.thumbcell.com/thumb/mms.php', 1048576, 20, 0, 0, False),
    ('http://mms.tigo.cd', 204800, 0, 0, 0, True),
    ('http://mms.tigomms.co.tz', 102400, 0, 0, 0, True),
    ('http://mms.tim.br', 614400, 10, 0, 131072, True),
    ('http://mms.tim.it/servlets/mms', 614400, 10, 0, 0, True),
    ('http://mms.tnmobile.na:8002', 307200, 0, 0, 0, True),
    ('http://mms.tre.se', 2097152, 0, 0, 0, True),
    ('http://mms.trueh.com:8002/', 307200, 0, 0, 131072, True),
    ('http://mms.trueworld.net:8002/', 307200, 0, 0, 131072, True),
    ('http://mms.turkcell.com.tr/servlets/mms', 512000, 0, 512, 0, True),
    ('http://mms.tz.airtel.com:8002', 614400, 0, 0, 0, True),
    ('http://mms.um.3ireland.ie:10021/mmsc', 307200, 0, 0, 0, True),
    ('http://mms.um.three.co.uk:10021/mmsc', 307200, 0, 0, 0, True),
    ('http://mms.um.three.com.hk:10021/mmsc', 307200, 0, 0, 0, True),
    ('http://mms.umniah.com/', 307200, 0, 0, 0, True),
    ('http://mms.unionwireless.com/', 2097152, 10, 0, 0, False),
    ('http://mms.unitedwireless.com', 1048576, 25, 0, 0, False),
    ('http://mms.viaero.com', 1048576, 20, 0, 131072, True),
    ('http://mms.vibo.net.tw', 307200, 33, 0, 0, True),
    ('http://mms.viettelmobile.com.vn/mms/wapenc', 614400, 0, 0, 131072, True),
    ('http://mms.vinaphone.com.vn', 1024000, 0, 0, 0, True),
    ('http://mms.vipmobile.rs', 307200, 0, 0, 0, False),
    ('http://mms.viyavi.com', 1048576, 0, 0, 0, True),
    ('http://mms.vm.co.mz', 307200, 0, 0, 0, True),
    ('http://mms.vodafone.co.uk/servlets/mms', 307200, 10, 1024, 0, True),
    ('http://mms.vodafone.com.mt/servlets/mms', 307200, 0, 1024, 131072, True),
    ('http://mms.vodafone.gr', 307200, 50, 1024, 131072, True),
    ('http://mms.vodafone.hu/servlets/mms', 307200, 99, 1024, 194560, True),
    ('http://mms.vodafone.it/servlets/mms', 307200, 99, 1024, 194560, True),
    ('http://mms.vodafone.pt/servlets/mms', 614400, 10, 1024, 131072, True),
    ('http://mms.vtext.com/servlets/mms', 1228800, 20, 0, 15360000, False),
    ('http://mms.wana.ma:38090', 307200, 0, 0, 0, True),
    ('http://mms.wap.ctm.net:8002', 307200, 20, 0, 0, True),
    ('http://mms.wataniya.ps/servlets/mms', 409600, 0, 0, 0, True),
    ('http://mms.wcc.net', 614400, 0, 1024, 131072, True),
    ('http://mms.webbingsolutions.com', 1048576, 10, 0, 131072, False),
    ('http://mms.windtre.it', 307200, 0, 0, 0, True),
    ('http://mms.yettel.rs/servlets/mms', 307200, 0, 0, 0, True),
    ('http://mms.zain', 1048576, 25, 0, 0, True),
    ('http://mms.zantel.com', 307200, 0, 0, 0, True),
    ('http://mms.zm.airtel.com:8002', 512000, 0, 0, 0, True),
    ('http://mms/', 307200, 0, 0, 0, True),
    ('http://mms/', 512000, 0, 0, 0, True),
    ('http://mms/', 2097152, 0, 0, 0, True),
    ('http://mms/', 2097152, 0, 1024, 0, True),
    ('http://mms/', 2097152, 20, 1024, 0, True),
    ('http://mms/servlets/mms', 307200, 10, 0, 131072, True),
    ('http://mms/servlets/mms', 512000, 20, 0, 131072, True),
    ('http://mms1', 614400, 50, 0, 0, True),
    ('http://mms1.zsend.com', 1048576, 25, 0, 0, False),
    ('http://mms2.dtac.co.th:8002/', 512000, 33, 0, 0, True),
    ('http://mms2.mymobiletxt.net', 0, 0, 0, 0, False),
    ('http://mms26', 614400, 0, 0, 0, True),
    ('http://mms:8002', 307200, 0, 0, 0, True),
    ('http://mms:8002/mms', 307200, 0, 0, 0, True),
    ('http://mmsc', 307200, 0, 0, 0, True),
    ('http://mmsc', 307200, 20, 0, 0, True),
    ('http://mmsc', 307200, 25, 0, 0, True),
    ('http://mmsc', 512000, 0, 0, 0, True),
    ('http://mmsc', 614400, 0, 0, 0, True),
    ('http://mmsc', 2097152, 0, 1024, 0, True),
    ('http://mmsc-ac.mms.o2.co.uk:10021/mmsc', 2097152, 50, 2048, 0, True),
    ('http://mmsc.A1.net', 307200, 10, 0, 131072, True),
    ('http://mmsc.acsalaska.net', 1048576, 20, 0, 131072, True),
    ('http://mmsc.aiowireless.net', 1048576, 20, 0, 131072, True),
    ('http://mmsc.base.be', 307200, 0, 0, 0, True),
    ('http://mmsc.c.is', 1048576, 0, 0, 0, True),
    ('http://mmsc.com.cd', 4194304, 0, 0, 0, True),
    ('http://mmsc.cosmote.gr:8002', 614400, 10, 0, 131072, True),
    ('http://mmsc.cyta.com.cy', 307200, 0, 0, 0, False),
    ('http://mmsc.dna.fi', 614400, 0, 0, 0, True),
    ('http://mmsc.gci.net', 1048576, 20, 0, 131072, True),
    ('http://mmsc.golantelecom.co.il', 307200, 0, 0, 0, True),
    ('http://mmsc.gprs.cw.com', 1048576, 0, 0, 0, True),
    ('http://mmsc.gprs.safaricom.com', 2097152, 0, 0, 0, True),
    ('http://mmsc.hawkeyeswitch.net/mms/', 1048576, 25, 0, 0, False),
    ('http://mmsc.indosat.com', 0, 10, 0, 0, True),
    ('http://mmsc.itstriangle.mobi', 1048576, 25, 0, 0, False),
    ('http://mmsc.iwireless.dataonair.net:6672', 921600, 10, 0, 0, True),
    ('http://mmsc.ktfwing.com:9082', 1048576, 20, 0, 0, False),
    ('http://mmsc.lmt.lv/mmsc', 307200, 0, 1024, 0, True),
    ('http://mmsc.mediamessaging.co.uk:8002', 307200, 0, 0, 0, False),
    ('http://mmsc.mms.ancelutil.com.uy', 512000, 0, 0, 0, True),
    ('http://mmsc.mobile.att.net', 1048576, 20, 0, 131072, True),
    ('http://mmsc.mobilecore.lla.com', 307200, 20, 0, 131072, True),
    ('http://mmsc.mobistar.be', 307200, 0, 0, 0, True),
    ('http://mmsc.mobitel.lk:8080', 307200, 0, 0, 0, False),
    ('http://mmsc.monternet.com', 307200, 50, 0, 0, True),
    ('http://mmsc.movistar.com.uy', 307200, 0, 0, 131072, True),
    ('http://mmsc.mtel.ba/mms/wapenc', 307200, 0, 0, 0, True),
    ('http://mmsc.myuni.com.cn', 307200, 50, 0, 0, True),
    ('http://mmsc.nova.is', 1024000, 0, 0, 0, True),
    ('http://mmsc.omanmobile.om:10021/mmsc', 614400, 10, 0, 0, True),
    ('http://mmsc.ooredoo.tn', 307200, 0, 0, 0, True),
    ('http://mmsc.optus.com.au:8002/', 500000, 0, 0, 131072, True),
    ('http://mmsc.paradisemobile.com', 307200, 0, 0, 0, True),
    ('http://mmsc.play.pl/mms/wapenc', 307200, 0, 0, 0, False),
    ('http://mmsc.proximus.be/mms', 614400, 0, 0, 0, True),
    ('http://mmsc.sfrcaraibe.fr', 614400, 50, 0, 0, True),
    ('http://mmsc.t-mobile.at/servlets/mms', 307200, 10, 0, 128, True),
    ('http://mmsc.tdc.dk:8002', 614400, 0, 1024, 0, True),
    ('http://mmsc.telcooi.re:9091', 600000, 0, 0, 0, False),
    ('http://mmsc.tele2.ee', 307200, 0, 0, 0, True),
    ('http://mmsc.tele2.lt', 2097152, 0, 0, 0, True),
    ('http://mmsc.tele2.lv', 2097152, 0, 0, 0, True),
    ('http://mmsc.tele2.ru', 1048576, 0, 0, 0, True),
    ('http://mmsc.tele2.se', 2097152, 20, 0, 128, True),
    ('http://mmsc.tele2.se', 2097152, 20, 1024, 128, True),
    ('http://mmsc.telekom.sk', 307200, 10, 0, 131072, False),
    ('http://mmsc.telenet.be', 307200, 0, 0, 0, True),
    ('http://mmsc.telenor.hu', 307200, 0, 0, 0, True),
    ('http://mmsc.telstra.com:8002', 2048000, 99, 0, 131072, True),
    ('http://mmsc.tigo.com.gh', 102400, 0, 0, 0, True),
    ('http://mmsc.truphone.com:1981/mm1', 1048576, 10, 0, 131072, False),
    ('http://mmsc.vipoperator.com.mk', 307200, 10, 0, 0, True),
    ('http://mmsc.vivacom.bg', 300000, 0, 0, 0, True),
    ('http://mmsc.vmobl.com:8088/mms?', 1048576, 25, 0, 15360000, False),
    ('http://mmsc.vnet.mobi', 307200, 10, 0, 0, True),
    ('http://mmsc.vodacom4me.co.za', 2_094_932_409, 0, 0, 0, True),
    ('http://mmsc.vodacom4me.co.za/', 307200, 0, 1024, 131072, True),
    ('http://mmsc.vodafone.is', 1048576, 0, 0, 0, True),
    ('http://mmsc.xploremobile.com', 512000, 10, 1024, 0, False),
    ('http://mmsc/', 307200, 0, 0, 0, True),
    ('http://mmsc/', 307200, 50, 0, 0, True),
    ('http://mmsc1.mms.telekom.ro:8002', 307200, 10, 0, 131072, True),
    ('http://mmsc1.uscc.net/mmsc/MMS', 1048576, 20, 0, 0, False),
    ('http://mmsc1:10021/mmsc/01', 307200, 0, 0, 0, True),
    ('http://mmsc2.mts.net/', 512000, 10, 1024, 0, True),
    ('http://mmsc:10021/mmsc', 307200, 0, 0, 0, True),
    ('http://mmsc:8002', 307200, 0, 0, 0, True),
    ('http://mmscvip/', 2000000, 0, 0, 0, True),
    ('http://mmsg.claropr.com:10021/mmsc', 307200, 0, 0, 0, False),
    ('http://mmslpm', 614400, 50, 0, 0, True),
    ('http://mmss.mobi.eastlink.ca', 1048576, 20, 0, 131072, True),
    ('http://mmss/', 2097152, 0, 1024, 0, True),
    ('http://mmstelenor', 307200, 50, 0, 0, True),
    ('http://mmsu.pelephone.net.il', 1048576, 50, 1024, 0, False),
    ('http://momms.smartone.com/dmog/mo', 1024000, 50, 0, 0, True),
    ('http://natcom.mmsc.com', 307200, 30, 0, 0, True),
    ('http://omammsc.uplus.co.kr:9084', 1048576, 30, 0, 0, False),
    ('http://omms.nate.com:9082/oma_mms', 1048576, 20, 0, 0, True),
    ('http://pic.nemont.mobi:80', 1048576, 20, 0, 131072, False),
    ('http://pix.cspire.com', 1048576, 25, 0, 0, False),
    ('http://pxt.one.nz/pxtsend', 307200, 0, 1024, 131072, True),
    ('http://pxt.vodafone.net.au/pxtsend', 307200, 20, 0, 131072, True),
    ('http://pxt.vodafone.net.nz/pxtsend', 307200, 0, 1024, 131072, True),
    ('http://rmm.adareach.com:8082', 2097152, 0, 0, 0, False),
    ('http://sprboost.mmsmvno.com/mms/wapenc', 1048576, 20, 0, 131072, False),
    ('http://termnat.vivomms.com.br:8088/mms', 307200, 0, 0, 131072, True),
    ('http://tf.mmsmvno.com/mms/wapenc', 1048576, 20, 0, 131072, False),
    ('http://wap.mms.orange.ro:8002', 614400, 0, 0, 0, True),
    ('http://wholesale.mmsmvno.com/mms/wapenc', 1048576, 20, 0, 131072, False),
    ('http://www.comcel.com.co/mms/', 307200, 0, 0, 0, True),
    ('http://www.cvwmms.com/servlets/mms', 2097152, 10, 0, 0, False),
    ('http://www.mtcmobile.com.na', 307200, 0, 0, 0, True),
    ('http://www.ufonemms.com:80/', 307200, 10, 0, 0, True),
    ('http://www.vodafone.ie/mms', 307200, 0, 1024, 131072, True),
    ('mms.brasiltelecom.com.br', 307200, 0, 0, 0, True),
    ('mms.iliad.it', 307200, 0, 0, 0, False),
    ('mms.personal.com', 307200, 0, 0, 0, True),
    ('mmsc.vini.pf/mmsc', 0, 0, 0, 0, True),
    # Distinct tuples in archived releases. Preserve every existing index.
    ('http://10.0.1.88/mms/wapenc', 409600, 10, 0, 0, True),
    ('http://jazztelmms.com/servlets/mms', 307200, 0, 0, 0, True),
    ('http://message.mms.hu/servlets/mms', 307200, 99, 1024, 194560, True),
    ('http://mms.bhmobile.ba/cmmsc/post', 614400, 0, 0, 0, True),
    ('http://mms.ch.upcmobile.com:8080/servlets/mms', 307200, 10, 0, 0, True),
    ('http://mms.claro.com.ar/', 307200, 10, 0, 0, False),
    ('http://mms.claro.com.py', 307200, 10, 0, 0, False),
    ('http://mms.claro.com.uy', 307200, 10, 0, 0, False),
    ('http://mms.media', 2097152, 0, 1024, 0, False),
    ('http://mms.mobi.net', 1048576, 10, 0, 131072, False),
    ('http://mms.movistar.mx', 409600, 0, 0, 0, True),
    ('http://mms.orange.fr', 614400, 0, 0, 0, True),
    ('http://mms.virginmobile.co.uk:8002', 307200, 0, 0, 0, True),
    ('http://mmsc.pt.lu', 307200, 10, 0, 131072, True),
    ('http://mmsc/', 307200, 20, 0, 0, True),
    ('http://mmss.mobi.eastlink.ca', 1048576, 10, 0, 131072, True),
    ('http://relay.mms.telering.at', 300000, 10, 0, 128, True),
)

_MMS_DIGITS = '0123456789abcdefghijklmnopqrstuvwxyz'
_MMS_KEYS = {row: 'Z'+_MMS_DIGITS[i//36]+_MMS_DIGITS[i%36] for i,row in enumerate(MMS_CENTERS)}


def _mms_reference(block):
    """Fixed index or the ordinary presence flag. Never append input data."""
    if not isinstance(block,dict):
        return 'mms'
    center=block.get('MMSC')
    if type(center)is not str or not 1<=len(center)<=95:
        return 'mms'
    nums=tuple(block.get(k,0)for k in ('MaxMessageSize','MaxRecipients','MaxImageDimension','MaxVideoBitrate'))
    if not all(type(v)is int and 0<=v<2**31 for v in nums):
        return 'mms'
    if any(k in block and block[k]==0 for k in ('MaxMessageSize','MaxRecipients','MaxImageDimension','MaxVideoBitrate')):
        return 'mms'
    proxy=block.get('Proxy')
    if 'Proxy'in block and (type(proxy)is not str or len(proxy)>255 or (proxy and not proxy.strip())):
        return 'mms'
    # Some shipped MMS blocks explicitly store the empty string.
    return _MMS_KEYS.get((center,*nums,bool(proxy)),'mms')


# Compare public carrier settings, not the credentials or the state of a line.
# Each reference is the full sorted plist dictionary for one service section,
# identical in all 17 directly read iPhone catalogues. No addresses are exported.
# The shared reference also matched all 37 system examples (including five OTA).
# Unknown combinations stay distinct from a missing section and give no score.
_NETWORK_BASELINES = (
    {
        '3643981192fa08cd74798dc1a450a26e1243bbc8a2763b7293a41df761b084e3': 'm',  # MTS_ru
        '785bd72db03483d7aaec827ed4980b3ebf14ae0f3db3dd9b8514cf650b205477': 'b',  # VimpelCom_ru
        '7abdee69dd7e12a242f798a95fabdc59ebc64fddf87e976e9e852299411b01c2': 'g',  # MegaFon_ru
        'f71374bed40682ba8a18d1e4b0c52e121412c1b85e793ed52e2074db81d6c0a9': 'o',  # OS
    },
    {
        '8ce0c9f6f46f4a44beb11500cfe41c064747ffffb552279d55d073f6809ab991': 'm',  # MTS_ru
        '04f6667e43f0eaffcda1d48c75a0bdad9569eb55f6a61fda784491d395bf66a2': 'b',  # VimpelCom_ru
        '6391aa5325f1f8a9a8d5bbc9a8637003e88eac1f816ca9839c8c4eba6518c287': 'g',  # MegaFon_ru
        '38abbde069de95fdaa5bbfe6eb6ebf64036b61dad0a879e22d98a593dd0ff32e': 'o',  # OS
    },
)


def _connection_facts(tech):
    import hashlib
    import plistlib

    def declared_names(section, child):
        # Display only, no protocol negotiation, scoring or device actions.
        # A declaration may be a scalar or a list. A new or mixed vocabulary
        # must not turn into a partial, apparently complete statement.
        parent = section.get('FirstChild') if child else section
        if not isinstance(parent, dict):
            return 'x'
        groups = parent.get('ChildProposals' if child else 'Proposals')
        if type(groups) is not list or not groups:
            return 'x'
        mask = 0
        for group in groups:
            if not isinstance(group, dict):
                return 'x'
            value = group.get('EncryptionAlgorithm')
            values = value if type(value) is list else [value]
            if not values:
                return 'x'
            for item in values:
                if type(item) is not str or item not in ('AES-128', 'AES-256'):
                    return 'x'
                mask |= 1 if item == 'AES-128' else 2
        return 'xABC'[mask]

    def public_section(value, table, child):
        if not isinstance(value, dict) or not value:
            return '?' if value is not None else '-'
        # This is optional provenance. Reject overlarge or unusual structures
        # before serializing them, including recursive mappings or repeated lists.
        todo = [(value, 0)]
        budget = 8192
        steps = 0
        while todo:
            item, level = todo.pop()
            steps += 1
            if steps > 320 or level > 8:
                return '?'
            if isinstance(item, dict):
                if len(item) > 64 or any(type(k) is not str or len(k) > 128 for k in item):
                    return '?'
                budget -= sum(len(k) for k in item)
                todo.extend((v, level+1) for v in item.values())
            elif type(item) is list:
                if len(item) > 64:
                    return '?'
                todo.extend((v, level+1) for v in item)
            elif type(item) is str:
                budget -= len(item)
            elif type(item) not in (int, bool, float):
                return '?'
            if budget < 0:
                return '?'
        try:
            raw = plistlib.dumps(value, fmt=plistlib.FMT_XML, sort_keys=True)
        except (ValueError, TypeError, RecursionError, OverflowError, UnicodeError):
            return '?'
        ref = table.get(hashlib.sha256(raw).hexdigest())
        return ref or declared_names(value, child)

    pair = ''.join(public_section(tech.get(k), table, k == 'ChildSAs')
                   for k, table in zip(('IKE', 'ChildSAs'), _NETWORK_BASELINES))
    if '?' in pair or any(k in tech and tech[k] is None for k in ('IKE', 'ChildSAs')):
        return 'tech'
    return 'T' + pair


def _network_masks(settings):
    """Keep the per-record tuple. Do not mix the home setting from one APN
    with roaming from a second APN, or use an attach setting for tethering.
    Never collect the APN's name, server, proxy or credentials here.
    """
    fields=('AllowedProtocolMask','AllowedProtocolMaskInDomesticRoaming',
            'AllowedProtocolMaskInRoaming','AllowedProtocolMaskInRoamingUMTS',
            'AllowedProtocolMaskInRoamingLTE')
    rows=set()
    def keep(code,item):
        def number(key):
            if key not in item:return '-'
            value=item[key]
            return str(value)if type(value)is int and 0<=value<=3 else 'x'
        xlat=item.get('enableXLAT464')
        marker=('1'if xlat else '0')if type(xlat)is bool else '-'
        rows.add(code+''.join(number(k)for k in fields)+marker)
    def roles(item,sub):
        declared=mask(item.get('type-mask'))
        for bit,code in ((1,'D'),(16,'T'),(4,'M')):
            if declared&bit:keep(code.lower()if sub else code,item)
    apns=settings.get('apns')
    if isinstance(apns,list)and len(apns)<=64:
        left=128
        for main in apns:
            if not isinstance(main,dict):continue
            roles(main,False)
            options=main.get('configuration')
            if not isinstance(options,list):continue
            if len(options)>left:return ''
            left-=len(options)
            for record in options:
                if isinstance(record,dict):roles(record,True)
    attach=nested(settings,'AttachAPN','3GPP')
    if isinstance(attach,dict):
        keep('A',attach)
    elif isinstance(attach,list) and len(attach)<=64:
        for record in attach:
            if isinstance(record,dict):keep('B',record)
    # A missing tuple is useful only next to a different explicit option.
    # A valid list entry for registration can still be reported as a list.
    known={t[0]for t in rows if t[1:]!='------'or t[0]=='B'}
    codes=sorted(t for t in rows if t[0]in known)
    return ''.join(codes)if len(codes)<=24 else ''


# Closed vocabulary of actual Wi-Fi status suffixes. The full operator name,
# the SIM, and any unrecognized text never enter these extra observations.
_WIFI_SUFFIXES = ('WiFiCall', 'WiFi', 'Wi-Fi', 'WLAN Call', 'WiFi Call', 'VoWiFi', 'WiFi Calling')
_XCAP_FEATURES = ('supported', 'SupportsCW', 'SupportsCLIR', 'SupportsCB')


_MESSAGE_DOMAINS = ('GSM', 'UMTS', 'LTE', 'NR', 'EHRPD')


def _typed_access(tags, settings):
    """Count only declared service masks. Never count the radio mask as a role.

    Each marker replaces one shorter list summary only after its complete
    validation in _catalog_observations or _apn_coverage. A container holding
    configurations is not a typed record unless it has its own type-mask.
    """
    entries = settings.get('apns')
    if not isinstance(entries, list) or not 1 <= len(entries) <= 64:
        return
    added = primary = 0
    for row in entries:
        if not isinstance(row, dict):
            return
        if _uint32(row.get('type-mask')):
            primary += 1
        elif 'apn' in row or 'type-mask' in row or 'configuration' not in row:
            return
        if 'configuration' not in row:
            continue
        options = row['configuration']
        if not isinstance(options, list) or not 1 <= len(options) <= 512 - added:
            return
        if any(not isinstance(v, dict) or 'configuration' in v or
               not _uint32(v.get('type-mask')) for v in options):
            return
        added += len(options)
    # The role code includes all three bits in internet, modem, MMS order.
    # The parser also restores the older keyword for existing clients.
    prefix = 'routes' if added else 'roles'
    for i in range(8 if added else 7):
        old = prefix + str(i)
        if old in tags:
            marker = (f'P{i}{primary:02x}{added:03x}' if added else f'R{i}{primary:02x}')
            tags.remove(old)
            tags.add(marker)
            return


def _explicit_lists(tags, settings):
    """Closed sets only. Do not retain arbitrary keys or appliance identifiers."""
    if 'domains' in tags:
        sms = nested(settings, 'IMSConfig', 'SMS', 'SupportedDomains')
        if (type(sms) is dict and 1 <= len(sms) <= len(_MESSAGE_DOMAINS)
                and all(k in _MESSAGE_DOMAINS and type(v) is bool for k,v in sms.items())):
            tags.remove('domains')
            tags.add('D' + ''.join('1' if sms.get(k) is True else '0' if sms.get(k) is False else '-'
                                   for k in _MESSAGE_DOMAINS))
    if 'clist' in tags and 'amr' in tags:
        audio = nested(settings, 'IMSConfig', 'Media', 'AudioCodecs')
        if type(audio) is dict and len(audio) == 1:
            slot = audio.get('PayloadTypeItem')
            if (type(slot) is dict and len(slot) <= 40 and slot.get('EncodingName') == 'AMR'
                    and not any(isinstance(v, (tuple,list,dict)) for v in slot.values())):
                tags.remove('clist')
                tags.add('C1')
    _typed_access(tags, settings)


def _literal_details(tags, settings):
    """Refine existing markers in place without spending extra trace space.

    XCAP flags are independent of USSD. A bandwidth/rate limit is not a codec
    offer. Do not derive a support verdict from either of these observations.
    """
    suffix = settings.get('WiFiOperatorNameSuffix')
    if 'suffix' in tags and type(suffix) is str and suffix in _WIFI_SUFFIXES:
        tags.remove('suffix')
        tags.add('W' + str(1 + _WIFI_SUFFIXES.index(suffix)))
    if 'stack' in tags:
        xcap = nested(settings, 'IMSConfig', 'XCAP')
        if type(xcap) is dict and type(xcap.get('supported')) is bool:
            tags.remove('stack')
            tags.add('X' + ''.join('1' if xcap.get(k) is True else '0' if xcap.get(k) is False else '-'
                                  for k in _XCAP_FEATURES))
    if nested(settings, 'IMSConfig', 'Media', 'EVSHardBrLimit') == '5.9-24.4':
        for mode, token in (('wb','Lw'), ('swb','Ls')):
            if mode in tags:
                tags.remove(mode)
                tags.add(token)
                break


# Ordered profile-only settings for NetworkNotes. Schema A is immutable.
# The vector distinguishes an explicit false from an unreported option.
_NOTE_SWITCHES = (
    ('RCS', 'EnableRCSByDefault'),
    ('RCS', 'ShowRCSSwitch'),
    ('RCS', 'SupportsE2EE'),
    ('CarrierEntitlements', 'SupportPhysicalSIMtoESIMTransfer'),
    ('CarrierEntitlements', 'SupportsOnDevicePhysicalSIMConvert'),
    ('CarrierEntitlements', 'SupportCrossPlatformSIMTransfer'),
    ('AllowAttachAPNEditing',),
    ('SupportsSIMAPN',),
    ('TearDownTetheringDataContextDuringAuthentication',),
    ('SendTextMMSToShortCodeAsSMS',),
    ('IMSConfig', 'Signaling', 'DropRegistrationOnAirplaneModeToggle'),
    ('IMSConfig', 'Signaling', 'DropRegistrationOnCSFB'),
    ('IMSConfig', 'Signaling', 'ReRegisterOnCellularHandover'),
    ('IMSConfig', 'Signaling', 'KillRegistrationOnHandoverTimeout'),
    ('TechSettings', 'SetHandOverIPv6Prefix'),
    ('IMSConfig', 'Signaling', 'TriggerCSFBOnSDPError'),
    ('IMSConfig', 'Signaling', 'TriggerCSFBOnWaitForRingingTimeout'),
    ('IMSConfig', 'Voice', 'DisableVolteSwitchOnIncompatibleState'),
    ('IMSConfig', 'ConferenceCalling', 'SendReferToPeer'),
    ('IMSConfig', 'ConferenceCalling', 'SendConferenceSubscribeAfterRefers'),
    ('IMSConfig', 'ConferenceCalling', 'TreatAllNotificationsAsPartial'),
    ('AllowSAOnWiFiAssociation',),
    ('TechSettings', 'SuppressSAInOverCellHandover'),
    ('CarrierEntitlements', 'DoNotLinkVoLteSwitchVisibilityToVoPS'),
    ('com.apple.voicemail.imap', 'ClientManagesTrash'),
    ('IMSConfig', 'Media', 'OrderEVSCodecsByCodecID'),
    ('IMSConfig', 'Voice', 'BlockCallsOverCS'),
    ('IMSConfig', 'Voice', 'BlockSilentRedialOverCS'),
    ('IntlDataRoamingSwitch',),
    ('SMSSettings', 'enableSMSReportJunk'),
)
_NOTE_CONTACTS = (
    ('TetheringURL',), ('TetheringPhoneNumber',), ('RCS', 'ProvisioningData', 'ServerURL'),
    ('PushSettings', 'VoWiFiTopic'), ('VoLTECustomerCareWebsite',), ('VoWiFiCustomerCareWebsite',),
)
_MM_LABELS = ('NRPlus', 'NRCA', 'NRUWB', 'NRUC')


def _call_responses(value):
    """Closed list of SIP codes and class patterns in the file, never an address.
    Preserve the unusual literal 4XXX as such rather than correcting it to 4XX.
    """
    if type(value) is not str or len(value) > 240 or not value.isascii():
        return ''
    if value == '':
        return 'e'
    items = [s.strip(' ').upper() for s in value.split(',')]
    if len(items) > 48 or not all(re.fullmatch(r'-?[3-6](?:[0-9]{2}|XX)|4XXX', s) for s in items):
        return ''
    return ','.join(items)


def _fallback_roles(items):
    if type(items) is not list or not 1 <= len(items) <= 64:
        return 0
    roles = 0
    for group in items:
        options = nested(group, 'configuration')
        if type(options) is not list or not 1 <= len(options) <= 64:
            continue
        for record in options:
            mask = nested(record, 'type-mask')
            name = nested(record, 'apn')
            if _uint32(mask) and type(name) is str and 0 < len(name) <= 128 and name.strip():
                roles |= mask & 17
    return roles


def _network_notes(settings):
    """Optional section 9 of field_basis. Never a source of carrier support
    decisions. It reports typed facts only, not the current state of a line.
    """
    flags = ['1' if v is True else '0' if v is False else '-'
             for v in (nested(settings,*path) for path in _NOTE_SWITCHES)]
    for path in _NOTE_CONTACTS:
        v = nested(settings,*path)
        flags.append('1' if type(v) is str and 0 < len(v) <= 2048 and v.strip() and v.isprintable() else '-')
    actions = nested(settings,'CarrierEntitlements','SupportedActions')
    transfer = type(actions) is list and len(actions) <= 128 and any(
        type(item) is str and len(item) == len("TransferSIMService") and item.isascii() and item.lower() == 'transfersimservice'
        for item in actions)
    fallback = _fallback_roles(settings.get('fallback-apns'))
    flags.extend(('1' if transfer else '-', '1' if fallback & 1 else '-', '1' if fallback & 16 else '-'))

    def number(n, high, *, zero=False, form=False):
        if form and type(n) is str and len(n) <= 6 and re.fullmatch('[1-9][0-9]*',n):
            return 's'+n if int(n) <= high else ''
        return str(n) if type(n) is int and (0 if zero else 1) <= n <= high else ''

    bt = settings.get('MaxBluetoothModemConnections')
    vector = type(bt) is list and len(bt) == 1
    cap = number(bt[0] if vector else bt, 255, zero=True)
    label = settings.get('DataIndicatorOverrideForNRMmwave')
    options = [
        ('l' if vector else 'n')+cap if cap else '',
        number(settings.get('SMSSizeInBytesSentAsMMSInstead'),65535),
        number(nested(settings,'IMSConfig','Signaling','RegistrationExpirationSeconds'),86400,form=True),
        number(nested(settings,'IMSConfig','Signaling','UssdResponseTimeoutMilliseconds'),600000),
        number(nested(settings,'IMSConfig','ConferenceCalling','ConferenceWaitForHoldTimeoutMilliseconds'),600000,form=True),
        number(nested(settings,'com.apple.voicemail.imap','MaxGreetingDuration'),3600),
        str(_MM_LABELS.index(label)+1) if type(label) is str and label in _MM_LABELS else '',
        _call_responses(nested(settings,'IMSConfig','Signaling','InviteErrorResponsesToTriggerCSFB')),
    ]
    if all(c == '-' for c in flags) and not any(options):
        return ''
    return 'A'+''.join(flags)+'.'+'.'.join(options)


def field_basis(settings,changes,ims_file=None):
    """A fixed-order key trace, a closed vocabulary of flags and 3 APN roles.

    p = profile, b = matching board, - = absent, ? = unexpected parent.
    No untrusted address, SIM data, configuration dictionary or network key
    is retained. Changing these annotations cannot change a feature value.
    """
    if not isinstance(settings,dict) or not settings:
        return None
    trace=[]
    for i,path in enumerate(_FIELD_KEYS):
        if i==4 and not nested(settings,*path) and _path_kind(settings,_ROAM_ALTERNATE)!='-':
            path=_ROAM_ALTERNATE
        mark=_path_kind(settings,path)
        if mark=='p' and any(_path_kind(obj,path)=='p' for obj in changes):
            mark='b'
        trace.append(mark)
    tags=set()
    for name,path in _RELATED_SWITCHES:
        value=nested(settings,*path)
        if type(value) is bool:
            tags.add(('+' if value else '-')+name)
    # A literal 'none' is not a service name. Neither value tells us whether
    # a separate account dictionary exists or a carrier activated the service.
    service=settings.get('VisualVoicemailServiceName')
    if type(service)is str and 0<len(service)<=128 and service.strip():
        tags.add({'IMAP':'vim','none':'vno'}.get(service,'vvm'))
    for name,path in (('suffix',('WiFiOperatorNameSuffix',)),
                      ('billing',('CarrierEntitlements',)),('conf',('IMSConfig','ConferenceCalling')),
                      ('mms',('MMS',)),('clist',('IMSConfig','Media','AudioCodecs'))):
        data=nested(settings,*path)
        if isinstance(data,(dict,list,str)) and data:
            tags.add(_mms_reference(data) if name=='mms'else name)
    for key,label in (('PreferredTechnology','pref'),('PreferredTechnologyRoaming','away')):
        value=nested(settings,'TechSettingsSecondaryOverlay','iRatPolicies',key)
        if isinstance(value,str) and len(value)<=8 and value.lower() in ('wifi','cellular','ims'):
            tags.add(label+value.lower())
    if nested(settings,'IMSConfig','Media','EVSHardBwLimit')=='nb-wb':
        tags.add('wb')
    if not _apn_rule(settings) and any(k in settings for k in ('APNEditabilityTypemaskNew','APNEditabilityTypemask','AllowEDGEEditing')):
        tags.add('edit')
    tags.update(_ims_service(ims_file))
    for label,name in (('vmssl','UsesSSL'),('vmmwi','UsesMWI')):
        value=nested(settings,'com.apple.voicemail.imap',name)
        if type(value) is bool:tags.add(('+' if value else '-')+label)
    # Some profiles also name specific codecs while omitting EVS.
    codecs=nested(settings,'IMSConfig','Media','AudioCodecs')
    if isinstance(codecs,dict) and len(codecs)<=256:
        for record in codecs.values():
            typ=record.get('EncodingName') if isinstance(record,dict) else None
            if type(typ) is str and len(typ)<=16:
                tag={'amr':'amr','amr-wb':'amrwb','pcma':'pcma','pcmu':'pcmu'}.get(typ.casefold())
                if tag:tags.add(tag)
    if settings.get('VoicemailPilotNumber')=='':
        tags.add('blankvm')
    if settings.get('RoamingVoicemailPilotNumber'):
        kind=address_kind(settings['RoamingVoicemailPilotNumber'])
        if kind!='Нет данных':
            tags.add('vmabroad'+('short' if kind=='Короткий номер' else 'intl' if kind.startswith('Международный') else 'set'))
    if settings.get('OverrideOperatorName'):
        tags.add('networkname')
    for bit,label in ((1,'data'),(16,'share'),(4,'picture')):
        # Only the editing rule is relevant if a name is missing.
        # Plain APN and AttachAPN serve different purposes.
        for key in ('APNEditabilityTypemaskNew','APNEditabilityTypemask'):
            if key in settings:
                value=settings[key]
                if _uint32(value):
                    tags.add(('+' if value&bit else '-')+'edit'+label)
                break
    if isinstance(nested(settings,'AttachAPN','3GPP','apn'),str) and nested(settings,'AttachAPN','3GPP','apn'):
        tags.add('attach')
    if isinstance(nested(settings,'IMSConfig','SMS','SupportedDomains'),dict):
        tags.add('domains')
    if isinstance(nested(settings,'IMSConfig','SMS'),dict):
        tags.add('msg')
    if isinstance(settings.get('IMSConfig'), dict):
        tags.add('stack')
    if isinstance(settings.get('TechSettings'),dict):
        tags.add('tech')
    if isinstance(settings.get('MMS'),dict) and any(k in settings['MMS']for k in ('MaxMessageSize','MaxImageDimension','MaxRecipientCount')):
        tags.add('mmslimits')
    if nested(settings,'CarrierEntitlementsSecondaryOverlay','ServerAddress'):
        tags.add('secondserver')
    if nested(settings,'IMSConfigSecondaryOverlay','ConferenceCalling','conferenceServer'):
        tags.add('secondconf')
    if nested(settings,'TechSettings','AllowHandOverFromDataModeList')==['LTE']:
        tags.add('fromlte')
    if nested(settings,'IMSConfig','Media','EVSHardBwLimit')=='nb-swb':
        tags.add('swb')
    operator=settings.get('CarrierName')
    if type(operator) is str and 0<len(operator)<=24 and (ident:=_LABEL_IDS.get(operator)) is not None:
        tags.add('brand'+ident)
    names=_conditional_points(settings.get('apns'),tags)
    words=','.join(sorted(tags))
    if len(tags)>60 or len(words)>512:return None
    basic='|'.join(('1',''.join(trace),words,*names))
    variants=_sim_variants(settings)
    # Additional diagnostics can consume spare space but never displace a
    # previously available observation, board override or per-SIM variant.
    suffix='|'+variants if variants and len(basic)+len(variants)+1<=1200 else ''
    roles=set(_apn_coverage(settings))
    # New negative findings are low priority. A trace at the size limit
    # must keep every previously representable positive observation.
    survey=roles & {'vmclear'}
    sims=settings.get('SupportedSIMs')
    if ('CarrierEntitlements' not in settings and type(sims)is list and 0<len(sims)<=512 and
            all(type(s)is str and 0<len(s)<=128 and s.strip() for s in sims) and
            not all(re.fullmatch(r'[0-9]{5,6}',s) and '200'<=s[:3]<='799' for s in sims)):
        survey.add('simcriteria')
    for group in (_extra_observations(settings),_catalog_observations(settings),
                  _call_signals(settings),roles-survey,_network_services(settings),survey):
        # Extra context is best-effort. No later group may displace
        # any existing detail. Check limits before copying the whole field.
        fresh=set(group)-tags
        if not fresh:continue
        proposed=tags|fresh
        joined=','.join(sorted(proposed))
        if (len(proposed)>64 or len(joined)>512 or
                len(basic)+len(suffix)+len(joined)-len(words)>1200):
            if len(tags)>=64:continue
            # At the limit retain the home reference and explicit attribution
            # before optional proxies. Skip a signal rather than truncate it.
            for tag in sorted(fresh,key=lambda k:(not k.startswith(('home','market','triinfo')),k)):
                if len(tags)>=64:break
                if len(words)+len(tag)+1>512 or len(basic)+len(suffix)+len(tag)+1>1200:continue
                tags.add(tag)
                words=','.join(sorted(tags))
                basic='|'.join(('1',''.join(trace),words,*names))
            continue
        tags=proposed
        words=joined
        basic='|'.join(('1',''.join(trace),words,*names))
    # Keep the older 'tech' marker for unrecognised shapes. Compress
    # after budget checks, so the new observation cannot replace an older one.
    if 'tech' in tags:
        marker=_connection_facts(settings['TechSettings'])
        if marker!='tech':
            tags.remove('tech')
            tags.add(marker)
    _literal_details(tags, settings)
    _explicit_lists(tags, settings)
    basic='|'.join(('1',''.join(trace),','.join(sorted(tags)),*names))
    # Sections one through seven retain their original meaning. Do not displace
    # a device-specific or conditional setting in a record at the length limit.
    rules=_network_masks(settings)
    previous=basic+suffix
    if rules:
        full=basic+(suffix or '|')+'|'+rules
        if len(full)<=1200:
            previous=full
    notes=_network_notes(settings)
    if notes:
        # Keep optional positions 7 and 8 explicit. Adding details must
        # never drop a known APN, a device condition or an earlier rule.
        full=previous+'|'*(8-previous.count('|'))+notes
        if len(full)<=1200:
            return full
    return previous
