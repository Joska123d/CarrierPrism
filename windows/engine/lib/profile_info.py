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


def profile_details(files,board,product=''):
    from carrier_semantics import board_parameters,device_evidence
    values=board_parameters(files,board)
    facts=device_evidence(files,board,product)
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
