"""Strip phone and authentication data at presentation boundaries, never in plans."""
from __future__ import annotations

import json
import math
import re

HIDDEN = '<скрыто>'
_DIGITS = re.compile(r'\d{10,}')
_HEX = re.compile(r'\b[0-9a-f]{8}-?[0-9a-f]{16}\b|\b[0-9a-f]{32}\b|\b[0-9a-f]{40}\b',re.I)
# Windows and iOS can insert narrow no-break spaces and non-breaking
# hyphens when displaying numbers. Match within a line only.
_GAP = r' \t().\u00a0\u2000-\u200d\u2010-\u2015\u202f\u2060-'
_SURROGATE = re.compile(r'[\ud800-\udfff]')
_PHONE = re.compile(r'(?<!\w)(?:\+\d{1,3}|[78])(?:['+_GAP+r']{0,4}\d){10,14}(?!\d)')
_SIM_NUMBER = re.compile(r'(?<!\w)89(?:['+_GAP+r']{0,4}\d){16,20}(?!\w)')
_LOCAL_MOBILE = re.compile(r'(?<!\w)9(?:['+_GAP+r']{0,4}\d){9}(?!\w)')
_MAC = re.compile(r'(?i)(?<!\w)[a-f0-9]{2}([:-])(?:[a-f0-9]{2}\1){4}[a-f0-9]{2}(?!\w)')
_EMAIL = re.compile(r'(?i)(?<![\w.+%-])[\w.+%-]{1,128}@[\w.-]{1,253}\.[a-z]{2,63}\b')
_KEY_NAME = (r'serial(?:[ _-]?(?:number|no))?|s/?n|серийный[ ]номер|идентификатор[ ]устройства|'
             r'udid|(?:imsi|iccid|imei|meid|eid|msisdn)(?:[ _-]?[12])?|sim[ _-]?id|phonenumber|phone[ _-]?number|номер[ ]телефона|'
             r'(?:device|host|root)?(?:private[ _-]?key|certificate)|escrowbag|'
             r'password|passcode|passphrase|authorization|(?:access[ _-]?|refresh[ _-]?)?token|'
             r'api[ _-]?key|client[ _-]?secret|secret|mac[ _-]?address|(?:wi[ _-]?fi|bluetooth)[ _-]?address|'
             r'(?:device|host|account|user)[ _-]?name|(?:unique[ _-]?)?chip[ _-]?id|'
             r'(?:apple|device)[ _-]?id|e[ _-]?mail|(?:wi[ _-]?fi[ _-]?)?ssid|'
             r'pair(?:ing)?[ _-]?(?:record|key|data)|hostid|systembuid|unique[ _-]?device[ _-]?id')
# A field like "ICCID: 89 0123 ..." must be consumed before the
# one-token fallback and any telephone matching. Never span a new line.
_GROUPS = re.compile(
    r'(?i)(?<!\w)((?:imsi|iccid|imei|meid|eid|msisdn|sim[ _-]?id)(?:[ _-]?[12])?'
    r'["\x27]?(?:[ \t]*[:=][ \t]*|[ \t]+))'
    r'\+?[0-9a-f](?:['+_GAP+r']{0,4}[0-9a-f]){5,39}(?!\w)')
_PRIVATE_NAME = re.compile(r'^(?:'+_KEY_NAME+r')$',re.I)
_FIELD = re.compile(r'''(?i)(?<!\w)((?:'''+_KEY_NAME+r''')["']?[ \t]*[:=][ \t]*)(?:["'][^"'\r\n]*["']|(?:bearer[ \t]+|basic[ \t]+)?[^\s,;{}\[\]"']+)''')
_SERIAL = re.compile(r'(?i)(\b(?:серийный номер|serial[ _-]?(?:number|no)|serial(?![ _-]?(?:number|no)\b)|s/?n|udid|imsi|iccid|imei2?|eid|meid)[ \t]+)[a-z0-9-]{6,}')
_PATH = re.compile(r'(?i)([a-z]:[\\/]+users[\\/]+)[^\\/\r\n"<>]+')
_PEM = re.compile(r'-----BEGIN [^-]*(?:PRIVATE KEY|CERTIFICATE)-----.*?(?:-----END [^-]*(?:PRIVATE KEY|CERTIFICATE)-----|\Z)', re.S)
_URL_AUTH = re.compile(r'(?i)(https?://)[^\s/:@]+:[^\s/@]+@')
_MOBILE = re.compile(r'(?i)(?<!\w)((?:телефон|номер[ ]телефона|mobile|phone(?:[ _-]?number)?|тел\.)[ \t]*[:=][ \t]*)(\+?\d[0-9'+_GAP+r']{6,}\d)')
_UUID = re.compile(r'(?i)\b[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}\b')
_PAIR = re.compile(r'(?i)(\bpair(?:ing)?[ _-]?(?:record|data)\b["\x27]?[ \t]*[:=][ \t]*)[\[{].*')


def scrub(text: object) -> str:
    value=_SURROGATE.sub("\ufffd",str(text))
    if '-----BEGIN ' in value:value=_PEM.sub(HIDDEN,value)
    if '://' in value:value=_URL_AUTH.sub(r'\1'+HIDDEN+'@',value)
    if 'pair' in value.lower():value=_PAIR.sub(r'\1'+HIDDEN,value)
    value=_GROUPS.sub(r'\1'+HIDDEN,value)
    value=_MOBILE.sub(r'\1'+HIDDEN,value)
    value=_SIM_NUMBER.sub(HIDDEN,value)
    value=_PHONE.sub(HIDDEN,value)
    value=_LOCAL_MOBILE.sub(HIDDEN,value)
    if '@' in value:value=_EMAIL.sub(HIDDEN,value)
    value=_MAC.sub(HIDDEN,value)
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
    # JSONL uses LF or CRLF. U+0085 and U+2028 are legal within JSON strings.
    for line in tail.decode('utf-8','replace').split('\n'):
        if not line:continue
        line=line.removesuffix('\r')
        if line.lstrip().startswith(('{','[')):
            try:
                entry=json.loads(line)
            except (ValueError,RecursionError):
                cleaned.append('Пропущена повреждённая запись журнала.')
                continue
            else:
                if isinstance(entry,(dict,list)):
                    # Redact values BEFORE encoding. Redacting the serialized
                    # form again strips quotes from JSON fields and silently
                    # drops diagnostic events in safe_log().
                    cleaned.append(json.dumps(clean_record(entry),ensure_ascii=False))
                    continue
        cleaned.append(export_text(line))
    return '\n'.join(cleaned) if cleaned else 'В журнале нет полных записей.\n'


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
