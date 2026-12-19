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


def mask(item):
    try:
        n = int(item)
        return n if 0 <= n < 2**32 else 0
    except (ValueError,TypeError,OverflowError):
        return 0


def apn_policy(settings):
    override = settings.get('AllowEDGEEditing')
    types = settings.get('APNEditabilityTypemaskNew', settings.get('APNEditabilityTypemask'))
    if types is None:
        return (override is True,override is True)
    bits = mask(types)
    return (bool(bits & 1), bool(bits & 16))


def audio_evs(obj):
    if isinstance(obj,dict):
        if str(obj.get('EncodingName','')).upper() == 'EVS':
            return True
        return any(audio_evs(v) for v in obj.values())
    if isinstance(obj,(list,tuple)):
        return any(audio_evs(v) for v in obj)
    return False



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


def extras(s, ims):
    def configured(value):
        return 'Есть' if isinstance(value,(str,dict,list)) and value else 'Нет данных'
    mms_apn = None
    if isinstance(s.get('apns'),list):
        mms_apn = next((item.get('apn') for item in s['apns']
                        if isinstance(item,dict) and mask(item.get('type-mask')) & 4
                        and isinstance(item.get('apn'),str) and item['apn'].strip()),None)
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
        ('APN для MMS',label_text(mms_apn)),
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
    internet, tether = '',''
    entries = s.get('apns')
    if isinstance(entries,list):
        for item in entries:
            if not isinstance(item,dict):
                continue
            bits = mask(item.get('type-mask'))
            name = str(item.get('apn') or '')[:50]
            if bits&1 and not internet:internet=name
            if bits&16 and not tether:tether=name
    edit_rule=any(k in s for k in ('APNEditabilityTypemaskNew','APNEditabilityTypemask','AllowEDGEEditing'))
    def point(name,editable):
        if not name:return 'Нет данных'
        return name+(' · редактируется' if editable else (' · фиксирован' if edit_rule else ' · нет флага правки'))
    data_edit,share_edit = apn_policy(s)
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
        ('APN интернета',point(internet,data_edit)),
        ('Режим модема',point(tether,share_edit)),
        *extras(s, ims),
        (SERVICE_FIELD, service_host(s)),
    )
