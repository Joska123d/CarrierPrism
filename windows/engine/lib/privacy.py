"""Strip phone and authentication data at presentation boundaries, never in plans."""
from __future__ import annotations

import json
import math
import re

HIDDEN = '<скрыто>'
_DIGITS = re.compile(r'\d{10,}')
_HEX = re.compile(r'\b[0-9a-f]{8}-?[0-9a-f]{16}\b|\b[0-9a-f]{40}\b',re.I)
_PHONE = re.compile(r'(?<!\w)(?:\+\d{1,3}|[78])(?:[ ().\u00a0-]*\d){10,14}(?!\d)')
_KEY_NAME = (r'serial(?:[ _-]?number)?|серийный[ ]номер|идентификатор[ ]устройства|'
             r'udid|imsi|iccid|imei2?|eid|msisdn|phonenumber|phone[ _-]?number|номер[ ]телефона|'
             r'(?:device|host|root)?(?:private[ _-]?key|certificate)|escrowbag|'
             r'password|passcode|passphrase|authorization|(?:access[ _-]?|refresh[ _-]?)?token|'
             r'api[ _-]?key|client[ _-]?secret|secret|mac[ _-]?address|(?:wi[ _-]?fi|bluetooth)[ _-]?address|'
             r'(?:device|host|account|user)[ _-]?name|(?:unique[ _-]?)?chip[ _-]?id|'
             r'pair(?:ing)?[ _-]?(?:record|key|data)|hostid|systembuid|unique[ _-]?device[ _-]?id')
_PRIVATE_NAME = re.compile(r'^(?:'+_KEY_NAME+r')$',re.I)
_FIELD = re.compile(r'''(?i)(?<!\w)((?:'''+_KEY_NAME+r''')["']?[ \t]*[:=][ \t]*)(?:["'][^"'\r\n]*["']|(?:bearer[ \t]+|basic[ \t]+)?[^\s,;{}\[\]"']+)''')
_SERIAL = re.compile(r'(?i)(\b(?:серийный номер|serial[ _-]?number|udid|imsi|iccid|imei2?|eid)[ \t]+)[a-z0-9-]{6,}')
_PATH = re.compile(r'(?i)([a-z]:[\\/]+users[\\/]+)[^\\/\r\n"<>]+')
_PEM = re.compile(r'-----BEGIN [^-]*(?:PRIVATE KEY|CERTIFICATE)-----.*?(?:-----END [^-]*(?:PRIVATE KEY|CERTIFICATE)-----|\Z)', re.S)
_URL_AUTH = re.compile(r'(?i)(https?://)[^\s/:@]+:[^\s/@]+@')
_MOBILE = re.compile(r'(?i)(?<!\w)((?:телефон|mobile|phone|тел\.)[ \t]*[:=][ \t]*)(\+?\d[0-9 \u00a0().-]{6,}\d)')
_UUID = re.compile(r'(?i)\b[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}\b')
_PAIR = re.compile(r'(?i)(\bpair(?:ing)?[ _-]?(?:record|data)\b["\x27]?[ \t]*[:=][ \t]*)[\[{].*')


def scrub(text: object) -> str:
    value=str(text)
    if '-----BEGIN ' in value:value=_PEM.sub(HIDDEN,value)
    if '://' in value:value=_URL_AUTH.sub(r'\1'+HIDDEN+'@',value)
    if 'pair' in value.lower():value=_PAIR.sub(r'\1'+HIDDEN,value)
    value=_MOBILE.sub(r'\1'+HIDDEN,value)
    value=_PHONE.sub(HIDDEN,value)
    value=_FIELD.sub(r'\1'+HIDDEN,value)
    value=_SERIAL.sub(r'\1'+HIDDEN,value)
    value=_HEX.sub(HIDDEN,value)
    value=_UUID.sub(HIDDEN,value)
    return _DIGITS.sub(HIDDEN,value)


def export_text(text: object) -> str:
    return _PATH.sub(r'\1<пользователь>',scrub(text))


def _sensitive(key):
    key=str(key).strip()
    if _PRIVATE_NAME.fullmatch(key):return True
    collapsed=re.sub('[ _-]','',key.casefold())
    return bool(_PRIVATE_NAME.fullmatch(collapsed) or
                re.fullmatch(r'(?:imei|imsi|iccid|serial(?:number|no)?|msisdn|phonenumber|simid)\d*',collapsed))


def saved_tail(path,limit=512000):
    """Bound the read, skip a cut-through first line, sanitize earlier formats."""
    from storage_safety import private_file
    if not private_file(path):
        raise OSError('Не удалось проверить расположение журнала.')
    if not path.is_file():
        return 'Сохранённый журнал отсутствует.\n'
    with path.open('rb') as stream:
        size=stream.seek(0,2)
        start=max(0,size-limit)
        stream.seek(start)
        tail=stream.read(limit)
    if start:tail=tail.partition(b'\n')[2]
    cleaned=[]
    for line in tail.decode('utf-8','replace').splitlines():
        if line.lstrip().startswith(('{','[')):
            try:
                entry=json.loads(line)
            except (ValueError,RecursionError):
                if line.lstrip().startswith('{'):
                    cleaned.append('Пропущена повреждённая запись журнала.')
                    continue
            else:
                if isinstance(entry,(dict,list)):
                    line=json.dumps(clean_record(entry),ensure_ascii=False)
        cleaned.append(line)
    return export_text('\n'.join(cleaned)) if cleaned else 'В журнале нет полных записей.\n'


def clean_record(obj,depth=0):
    """Sanitize values before encoding instead of rewriting serialized JSON."""
    if depth>16:return HIDDEN
    if isinstance(obj,dict):
        return {export_text(k): HIDDEN if _sensitive(k) else clean_record(v,depth+1)
                for k,v in obj.items()}
    if isinstance(obj,(list,tuple)):
        return [clean_record(item,depth+1) for item in obj]
    if obj is None or isinstance(obj,bool):return obj
    if isinstance(obj,int) and abs(obj)<10**9:return obj
    if isinstance(obj,float):return obj if math.isfinite(obj) and abs(obj)<10**9 else HIDDEN
    if isinstance(obj,(bytes,bytearray,memoryview)):return HIDDEN
    return export_text(obj)
