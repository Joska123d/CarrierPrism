"""Strip phone and authentication data at presentation boundaries, never in plans."""
from __future__ import annotations

import json
import math
import re
import unicodedata

HIDDEN = '<скрыто>'
_DIGITS = re.compile(r'\d{10,}')
_HEX = re.compile(r'\b[0-9a-f]{8}-?[0-9a-f]{16}\b|\b[0-9a-f]{32}\b|\b[0-9a-f]{40}\b',re.I)
# Windows and iOS can insert narrow no-break spaces and non-breaking
# hyphens when displaying numbers. Match within a line only.
_GAP = r' \t().\u00a0\u00ad\u2000-\u200f\u2010-\u2015\u202a-\u202f\u2060\u2066-\u2069\u2212\ufeff（）－-'
_OTHER_NUMERIC = re.compile(r'[^\D0-9]|＋')
_BETWEEN = r'['+_GAP+r']{0,4}'
# Also protect nine-digit national mobile numbers in Belarus. These
# prefixes are used for redaction only, never for carrier identification.
_BY_MOBILE = re.compile(
    r'(?<!\w)(?:(?:\+?375|8'+_BETWEEN+r'0|0)'+_BETWEEN+r')?'
    r'(?:25|29|33|44)(?:'+_BETWEEN+r'[0-9]){7}(?!\w)')
_SURROGATE = re.compile(r'[\ud800-\udfff]')
_PHONE = re.compile(r'(?<!\w)(?:\+\d{1,3}|[78])(?:['+_GAP+r']{0,4}\d){10,14}(?!\d)')
_SIM_NUMBER = re.compile(r'(?<!\w)89(?:['+_GAP+r']{0,4}\d){16,20}(?!\w)')
_LOCAL_MOBILE = re.compile(r'(?<!\w)9(?:['+_GAP+r']{0,4}\d){9}(?!\w)')
_MAC = re.compile(r'(?i)(?<!\w)[a-f0-9]{2}([:-])(?:[a-f0-9]{2}\1){4}[a-f0-9]{2}(?!\w)')
_EMAIL = re.compile(r'(?i)(?<![\w.+%-])[\w.+%-]{1,128}@[\w.-]{1,253}\.[a-z]{2,63}\b')
_SIM_FIELDS = (r'(?:imsi|iccid|imei|meid|eid|msisdn|sim[ _-]?id|'
               r'(?:international)?mobile(?:subscriber|equipment)identity|'
               r'integratedcircuitcard(?:identity|identifier)|mobileequipmentidentifier|'
               r'embeddedidentitydocument|simcardidentifier|subscriberid|'
               r'(?:mobile|carrieruser|sim)phonenumber)(?:[ _-]?[12])?')
_KEY_NAME = (_SIM_FIELDS+r'|(?:device|mlb|baseband)?serial(?:[ _-]?(?:number|no))?|s/?n|'
             r'серийный[ ]?номер|идентификатор[ ]?устройства|мобильный[ ]?номер|'
             r'udid|uniquedeviceiddata|wifimacaddress|phone[ _-]?number|номер[ ]?телефона|'
             r'(?:device|host|root)?(?:private[ _-]?key|certificate)|escrowbag|'
             r'password|passcode|passphrase|authorization|(?:access[ _-]?|refresh[ _-]?)?token|'
             r'api[ _-]?key|client[ _-]?secret|secret|mac[ _-]?address|(?:wi[ _-]?fi|bluetooth)[ _-]?address|'
             r'(?:device|host|account|user)[ _-]?name|(?:unique[ _-]?)?chip[ _-]?id|'
             r'(?:apple|device)[ _-]?id|e[ _-]?mail|(?:wi[ _-]?fi[ _-]?)?ssid|'
             r'pair(?:ing)?[ _-]?(?:record|key|data)|hostid|systembuid|unique[ _-]?device[ _-]?id')
# A field like "ICCID: 89 0123 ..." must be consumed before the
# one-token fallback and any telephone matching. Never span a new line.
_GROUPS = re.compile(
    r'(?i)(?<!\w)('+_SIM_FIELDS+
    r'["\x27]?(?:[ \t]*[:=][ \t]*|[ \t]+))'
    r'\+?[0-9a-f](?:['+_GAP+r']{0,4}[0-9a-f]){5,39}(?!\w)')
_PRIVATE_NAME = re.compile(r'^(?:'+_KEY_NAME+r')$',re.I)
_FIELD = re.compile(r'''(?i)(?<!\w)((?:'''+_KEY_NAME+r''')["']?[ \t]*[:=][ \t]*)(?:["'][^"'\r\n]*["']|(?:bearer[ \t]+|basic[ \t]+)?[^\s,;{}\[\]"']+)''')
_SERIAL = re.compile(r'(?i)(\b(?:серийный номер|serial[ _-]?(?:number|no)|serial(?![ _-]?(?:number|no)\b)|s/?n|udid|imsi|iccid|imei2?|eid|meid)[ \t]+)[a-z0-9-]{6,}')
# Remove the entire location, even when it includes spaces, escaped
# backslashes or an apostrophe in a user name. Never match Data\Originals.
_PATH = re.compile(
    r'(?i)(?<!\w)(?:[a-z]:[\\/]|\\\\|//|file://|/(?:users|home)/|'
    r'%(?:userprofile|appdata|localappdata|temp|tmp)%[\\/])[^"\r\n»·]*')
_WEB = re.compile(r'(?i)\bhttps?://[^\s"\r\n»·]+')
_PEM = re.compile(r'-----BEGIN [^-]*(?:PRIVATE KEY|CERTIFICATE)-----.*?(?:-----END [^-]*(?:PRIVATE KEY|CERTIFICATE)-----|\Z)', re.S)
_URL_AUTH = re.compile(r'(?i)(https?://)[^\s/:@]+:[^\s/@]+@')
_MOBILE = re.compile(r'(?i)(?<!\w)((?:телефон|номер[ ]телефона|mobile|phone(?:[ _-]?number)?|тел\.)[ \t]*[:=][ \t]*)(\+?\d[0-9'+_GAP+r']{6,}\d)')
_UUID = re.compile(r'(?i)\b[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}\b')
_PAIR = re.compile(r'(?i)(\bpair(?:ing)?[ _-]?(?:record|data)\b["\x27]?[ \t]*[:=][ \t]*)[\[{].*')


def scrub(text: object) -> str:
    value=_SURROGATE.sub("\ufffd",str(text))
    if not value.isascii():
        value=_OTHER_NUMERIC.sub(lambda m:'+' if m[0]=='＋' else str(unicodedata.decimal(m[0])),value)
    if '-----BEGIN ' in value:value=_PEM.sub(HIDDEN,value)
    if '://' in value:value=_URL_AUTH.sub(r'\1'+HIDDEN+'@',value)
    if 'pair' in value.lower():value=_PAIR.sub(r'\1'+HIDDEN,value)
    value=_GROUPS.sub(r'\1'+HIDDEN,value)
    value=_MOBILE.sub(r'\1'+HIDDEN,value)
    value=_SIM_NUMBER.sub(HIDDEN,value)
    value=_PHONE.sub(HIDDEN,value)
    value=_BY_MOBILE.sub(HIDDEN,value)
    value=_LOCAL_MOBILE.sub(HIDDEN,value)
    if '@' in value:value=_EMAIL.sub(HIDDEN,value)
    value=_MAC.sub(HIDDEN,value)
    value=_FIELD.sub(r'\1'+HIDDEN,value)
    value=_SERIAL.sub(r'\1'+HIDDEN,value)
    value=_HEX.sub(HIDDEN,value)
    value=_UUID.sub(HIDDEN,value)
    return _DIGITS.sub(HIDDEN,value)


def export_text(text: object) -> str:
    value=str(text)
    if '://' in value:value=_WEB.sub(HIDDEN,value)
    if '/' in value or '\\' in value:
        value=_PATH.sub(lambda m:HIDDEN+(' ' if m[0][-1].isspace() else ''),value)
    return scrub(value)


def _sensitive(key):
    key=str(key).strip()
    if _PRIVATE_NAME.fullmatch(key):return True
    # Normalize only the field selector, never the displayed text, package
    # identifiers, or the source record used to verify a device.
    collapsed=re.sub(r'[\s._\u200b-\u200f\u2060\ufeff-]','',unicodedata.normalize("NFKC",key).casefold())
    return bool(_PRIVATE_NAME.fullmatch(collapsed) or
                re.fullmatch(r'(?:imei|imsi|iccid|serial(?:number|no)?|msisdn|phonenumber|simid)\d*',collapsed))


def _log_fields(pairs):
    fields={}
    for key,value in pairs:
        if key in fields:raise ValueError("Повтор поля журнала")
        fields[key]=value
    return fields


def _log_number(token):
    value=float(token)
    if not math.isfinite(value):raise ValueError("Неверное число в журнале")
    return value


def _tail_lines(path,limit):
    """Bound the read and skip a cut-through first line. Private input only."""
    from storage_safety import private_file
    if not private_file(path):
        raise OSError('Не удалось проверить расположение журнала.')
    if not path.is_file():return None
    if limit<=0:return []
    limit=min(limit,512000)
    with path.open('rb') as stream:
        size=stream.seek(0,2)
        start=max(0,size-limit)
        stream.seek(max(0,start-1))
        partial=start>0 and stream.read(1)!=b'\n'
        tail=stream.read(limit)
    if partial:tail=tail.partition(b'\n')[2]
    elif start==0:tail=tail.removeprefix(b'\xef\xbb\xbf')
    # JSONL uses LF or CRLF. U+0085 and U+2028 are legal within JSON strings.
    return tail.decode('utf-8','replace').split('\n')


def _log_entry(line):
    return json.loads(line,object_pairs_hook=_log_fields,parse_float=_log_number,parse_constant=_log_number)


def saved_tail(path,limit=512000):
    """Sanitized representation of older log formats."""
    lines=_tail_lines(path,limit)
    if lines is None:return 'Сохранённый журнал отсутствует.\n'
    cleaned=[]
    for line in lines:
        if not line:continue
        line=line.removesuffix('\r')
        if line.lstrip().startswith(('{','[')):
            try:
                # Legacy logs can contain single escaped surrogates, which
                # clean_record repairs. Do not lose the rest of that event.
                entry=_log_entry(line)
            except (ValueError,RecursionError):
                cleaned.append('Пропущена повреждённая запись журнала.')
                continue
            else:
                if isinstance(entry,(dict,list)):
                    # Redact values BEFORE encoding to preserve valid JSON.
                    cleaned.append(json.dumps(clean_record(entry),ensure_ascii=False))
                    continue
        cleaned.append(export_text(line))
    return '\n'.join(cleaned) if cleaned else 'В журнале нет полных записей.\n'


def journal_rows(path):
    """Map only three display fields. Never expose the raw log dictionary."""
    result=[]
    for line in reversed(_tail_lines(path,512000) or []):
        if not line.lstrip().startswith('{'):continue
        try:item=_log_entry(line)
        except (ValueError,RecursionError):continue
        if not isinstance(item,dict):continue
        event=item.get('event')
        error=item.get('error')
        msg=item.get('message')
        if not isinstance(msg,str) or not msg.strip():msg=error
        if not isinstance(msg,str) or not msg.strip():continue
        stamp=item.get('time')
        if not isinstance(stamp,str) or not re.fullmatch(
                r'(?:[0-9]{4}-[0-9]{2}-[0-9]{2}[T ])?[0-9]{2}:[0-9]{2}:[0-9]{2}'
                r'(?:\.[0-9]{1,6})?(?:Z|[+-][0-9]{2}:[0-9]{2})?',stamp):
            stamp=''
        failed=bool(error) or isinstance(event,str) and 'error' in event.lower()
        result.append(dict(time=stamp,text=export_text(msg)[:1800],kind='error' if failed else 'info'))
        if len(result)==900:break
    result.reverse()
    return result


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
