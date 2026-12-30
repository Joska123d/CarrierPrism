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
_GAP = r' \t().\u00a0\u00ad\u2000-\u200f\u2010-\u2015\u202a-\u202f\u2060\u2066-\u2069\u2212\ufeff（）－／_/-'
_OTHER_NUMERIC = re.compile(r'[^\D0-9]|＋')
_BETWEEN = r'['+_GAP+r']{0,4}'
# Also protect nine-digit national mobile numbers in Belarus. These
# prefixes are used for redaction only, never for carrier identification.
_BY_MOBILE = re.compile(
    r'(?<!\w)(?:(?:\+?375|8'+_BETWEEN+r'0|0)'+_BETWEEN+r')?'
    r'(?:25|29|33|44)(?:'+_BETWEEN+r'[0-9]){7}(?!\w)')
_SURROGATE = re.compile(r'[\ud800-\udfff]')
_PHONE = re.compile(r'(?<!\w)(?:\+\d{1,3}|[78])(?:['+_GAP+r']{0,4}\d){10,14}(?!\d)')
# Some SIM tools print a padding nibble after the card number.
# Mask before telephone numbers to avoid leaving trailing groups visible.
_EQUIPMENT = re.compile(
    r'(?<!\w)(?:89(?:'+_BETWEEN+r'\d){16,20}(?:'+_BETWEEN+r'[Ff])|'
    r'\d(?:'+_BETWEEN+r'\d){13,39})(?!\w)')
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
             r'pair(?:ing)?[ _-]?(?:record|key|data)|hostid|systembuid|unique[ _-]?device[ _-]?id|'
             r'(?:e[ _-]?sim[ _-]?)?(?:activation|confirmation)[ _-]?code|'
             r'sm[ _-]?dp\+?[ _-]?(?:address|server)|matching[ _-]?id|'
             r'(?:session|auth|id|device)[ _-]?token|session[ _-]?id|'
             r'secret[ _-]?key|_auth|credentials?|(?:set[ _-]?)?cookie|nonce|'
             r'x[ _-]?api[ _-]?key|sim[ _-]?identifier|subscriber[ _-]?number|'
             r'(?:udid|еid)[ _-]?[12]?|udid[ ]устройства|номер[ ]sim[ -]?карты|'
             r'пароль|код[ ]активации')
# A field like "ICCID: 89 0123 ..." must be consumed before the
# one-token fallback and any telephone matching. Never span a new line.
_GROUPS = re.compile(
    r'(?i)(?<!\w)('+_SIM_FIELDS+
    r'["\x27]?(?:[ \t]*[:=][ \t]*|[ \t]+))'
    r'\+?[0-9a-f](?:['+_GAP+r']{0,4}[0-9a-f]){5,39}(?!\w)')
_PRIVATE_NAME = re.compile(r'^(?:'+_KEY_NAME+r')$',re.I)
_ASSIGN = re.compile(r'[:=：＝][\s\u200b-\u200f\u2060\ufeff]*')
_KEY_START = re.compile(r'(?<!\w)(?=\w)')
_KEY_PARTS = re.compile(r'[\s._\u00ad\u200b-\u200f\u2060\ufeff-]')
_SLOT = re.compile(r'(?:\[(?:sim)?([12])\]|\((?:sim)?([12])\))\Z')
# A field inside a diagnostic is not necessarily a single whitespace-delimited
# token. Keep known context after it, never a fragment of a display name.
_STATUS = (
    r'·[ \t]*(?=(?:USB|SIM|LTE|iOS|iPadOS|VoLTE|VoWiFi|5G|4G|3G|'
    r'ошибка|проверено|загрузка|готово|\d+ из \d+)\b)')
_CONTEXT = re.compile(_STATUS+r'|[,;][ \t]*(?=["\x27]?(?:'+_KEY_NAME+r')["\x27]?[ \t]*[:=])',re.I)
_DIRECT_LABEL = re.compile(r'(?<!\w)(?:'+_KEY_NAME+r')\Z',re.I)


def _private_left(value,previous,at):
    # Bound both the window and total work over many unrelated separators.
    left=value[max(previous,at-112):at].rstrip(' \t"\'\\\u00a0\u200b\u202f')
    if not left or (not left[-1].isalnum() and left[-1] not in ')]）］'):return False
    if _DIRECT_LABEL.search(left):return True
    if left.isascii() and left.isalnum():return False
    return any(_sensitive(left[m.start():]) for m in _KEY_START.finditer(left))


def _value_end(text,start):
    # A balanced object can contain commas or a string such as " · SIM ".
    # Do not deserialize arbitrary driver payloads. Bound nested scanning.
    if text.startswith(('"',"'","{","["),start):
        stack=[]
        string=''
        escaped=False
        for i in range(start,min(start+8192,len(text))):
            c=text[i]
            if string:
                if escaped:escaped=False
                elif c=='\\':escaped=True
                elif c==string:string=''
            elif c in "\"'":string=c
            elif c in '[{':
                if len(stack)>=64:return len(text)
                stack.append(']' if c=='[' else'}')
            elif c in ']}':
                if not stack or c!=stack.pop():break
            if not stack and not string:
                # A stray apostrophe is not evidence that the whole value has
                # ended. Continue masking until a recognized field or context.
                start=i+1
                break
        else:
            if len(text)-start>8192:return len(text)
        # A truncated field still needs redaction. Resume only at known context.
    end=_CONTEXT.search(text,start)
    if not end:return len(text)
    pos=end.start()
    while pos>start and text[pos-1] in ' \t':pos-=1
    return pos


def _hide_fields(text):
    chunks=[]
    previous=last=0
    for hit in _ASSIGN.finditer(text):
        if hit.start()<last:continue
        matched=_private_left(text,previous,hit.start())
        previous=hit.end()
        if matched and previous<len(text):
            chunks.extend((text[last:previous],HIDDEN))
            last=previous=_value_end(text,previous)
    if not chunks:return text
    chunks.append(text[last:])
    return ''.join(chunks)

_SERIAL = re.compile(r'(?i)(\b(?:серийный номер|serial[ _-]?(?:number|no)|serial(?![ _-]?(?:number|no)\b)|s/?n|udid|imsi|iccid|imei2?|eid|meid)[ \t]+)[a-z0-9](?:['+_GAP+r']{0,4}[a-z0-9]){5,39}(?!\w)')
# Remove the entire location, even when it includes spaces, escaped
# backslashes or an apostrophe in a user name. Never match Data\Originals.
_SEP = r'(?:[\\/]|%5c|%2f)'
_HOME = r'(?:userprofile|appdata|localappdata|temp|tmp|homepath|onedrive(?:commercial|consumer)?)'
_PATH = re.compile(
    r'(?<!\w)(?:[a-z](?::|%3a)'+_SEP+'|'+_SEP+r'{2}|file:/+|'
    r'/(?:users|home|(?:private/)?var/(?:mobile|containers|folders))/|'
    r'(?:~|\$HOME|\$env:'+_HOME+r'|(?:%homedrive%)?%(?:25)?'+_HOME+r'%(?:25)?)'+_SEP+r')'
    r'[^"\r\n»·]*(?:(?!'+_STATUS+r')·[^"\r\n»·]*)*',re.I)
_WEB = re.compile(r'(?i)\bhttps?://[^\s"\r\n»·]+')
_PEM = re.compile(r'-----BEGIN [^-]*(?:PRIVATE KEY|CERTIFICATE)-----.*?(?:-----END [^-]*(?:PRIVATE KEY|CERTIFICATE)-----|\Z)', re.S)
_URL_AUTH = re.compile(r'(?i)(https?://)[^\s/:@]+:[^\s/@]+@')
_MOBILE = re.compile(r'(?i)(?<!\w)((?:телефон|номер[ ]телефона|mobile|phone(?:[ _-]?number)?|тел\.)[ \t]*[:=][ \t]*)(\+?\d[0-9'+_GAP+r']{6,}\d)')
_UUID = re.compile(r'(?i)\b[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}\b')
_PAIR = re.compile(r'(?i)(\bpair(?:ing)?[ _-]?(?:record|data)\b["\x27]?[ \t]*[:=][ \t]*)[\[{].*')
# Errors can contain a value without its field name, including the text of
# an activation QR. Never include the identifier, activation server or code.
_BARE_SECRET = re.compile(
    r"(?<![a-z0-9])(?:"
    r"(?:gh[pousr]_|github_pat_|sk-(?:proj-)?|xox[baprs]-)[a-z0-9_-]{12,}"
    r"|(?:Bearer|Basic)[ \t]+[a-z0-9+/_~.-]{8,}=*"
    r"|eyJ[a-z0-9_-]{4,}\.eyJ[a-z0-9_-]{4,}\.[a-z0-9_-]{6,}=*"
    r"|LPA:[0-9]+\$[^\s'\x22,;\]})·»]+)", re.I)


def scrub(text: object) -> str:
    value=_SURROGATE.sub("\ufffd",str(text))
    if not value.isascii():
        value=_OTHER_NUMERIC.sub(lambda m:'+' if m[0]=='＋' else str(unicodedata.decimal(m[0])),value)
    if '-----BEGIN ' in value:value=_PEM.sub(HIDDEN,value)
    if any(sign in value for sign in ':=：＝'):value=_hide_fields(value)
    if len(value)>=10:value=_BARE_SECRET.sub(HIDDEN,value)
    if '://' in value:value=_URL_AUTH.sub(r'\1'+HIDDEN+'@',value)
    if 'pair' in value.lower():value=_PAIR.sub(r'\1'+HIDDEN,value)
    value=_SERIAL.sub(r'\1'+HIDDEN,value)
    value=_GROUPS.sub(r'\1'+HIDDEN,value)
    value=_MOBILE.sub(r'\1'+HIDDEN,value)
    value=_EQUIPMENT.sub(HIDDEN,value)
    value=_PHONE.sub(HIDDEN,value)
    value=_BY_MOBILE.sub(HIDDEN,value)
    value=_LOCAL_MOBILE.sub(HIDDEN,value)
    if '@' in value:value=_EMAIL.sub(HIDDEN,value)
    value=_MAC.sub(HIDDEN,value)
    value=_HEX.sub(HIDDEN,value)
    value=_UUID.sub(HIDDEN,value)
    return _DIGITS.sub(HIDDEN,value)


def export_text(text: object) -> str:
    value=str(text)
    if '://' in value:value=_WEB.sub(HIDDEN,value)
    if '/' in value or '\\' in value or '%' in value:
        value=_PATH.sub(lambda m:HIDDEN+(' ' if m[0][-1].isspace() else ''),value)
    return scrub(value)


def _sensitive(key):
    key=str(key).strip()
    if _PRIVATE_NAME.fullmatch(key):return True
    # Normalize only the field selector, never the displayed text, package
    # identifiers, or the source record used to verify a device.
    collapsed=_KEY_PARTS.sub('',unicodedata.normalize('NFKC',key).casefold())
    collapsed=_SLOT.sub(lambda m:m[1] or m[2],collapsed)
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


def _tail_lines(path,limit,consume=None):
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
    if consume is not None:
        consume(len(tail))
    if partial:tail=tail.partition(b'\n')[2]
    elif start==0:tail=tail.removeprefix(b'\xef\xbb\xbf')
    # JSONL uses LF or CRLF. U+0085 and U+2028 are legal within JSON strings.
    return tail.decode('utf-8','replace').split('\n')


def _log_entry(line):
    return json.loads(line,object_pairs_hook=_log_fields,parse_float=_log_number,parse_constant=_log_number)


# Log-only bound. Never trim a secret in half or truncate the preview used
# for a live operation. Keep every other diagnostic and its severity.
_ARCHIVE_LIMIT = 16384
_OVERSIZE = 'Текст события слишком длинный. Подробности скрыты.'


def _log_text(value):
    return _OVERSIZE if isinstance(value,str) and len(value)>_ARCHIVE_LIMIT else export_text(value)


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
        cleaned.append(_log_text(line))
    return '\n'.join(cleaned) if cleaned else 'В журнале нет полных записей.\n'


def journal_history(current):
    """Newest 31 dated files combined under the original per-view budgets."""
    import os
    from datetime import date
    from heapq import nlargest
    from storage_safety import local_tree
    def day_of(path):
        match=re.fullmatch(r'carrierselector-([0-9]{4}-[0-9]{2}-[0-9]{2})\.log',path.name)
        if match:
            try:return date.fromisoformat(match[1])
            except ValueError:pass
        return None
    today=day_of(current)
    if today is None or current.parent.name!='logs':
        return journal_rows(current)
    if not local_tree(current.parent):
        raise OSError('Не удалось проверить папку журнала.')
    def previous():
        try:
            with os.scandir(current.parent) as entries:
                for entry in entries:
                    day=day_of(entry)
                    if day and day<today:yield day,current.parent/entry.name
        except FileNotFoundError:
            return
    left=512000
    def consume(size):
        nonlocal left
        left-=size
    groups=[]
    count=0
    def available():
        yield today,current
        yield from nlargest(30,previous())
    for day,path in available():
        try:
            group=journal_rows(path,limit=left,maximum=900-count,consume=consume)
        except OSError:
            # A bad older file must not discard verified newer rows.
            if path==current:raise
            continue
        if day!=today:
            for r in group:
                if re.fullmatch(r'[0-9]{2}:[0-9]{2}:[0-9]{2}',r['time']):
                    r['time']=day.isoformat()+'T'+r['time']
        groups.append(group)
        count+=len(group)
        if count>=900 or left<=0:
            break
    return [row for group in reversed(groups) for row in group]


def journal_rows(path,*,limit=512000,maximum=900,consume=None):
    """Map only three display fields. Never expose the raw log dictionary."""
    result=[]
    for line in reversed(_tail_lines(path,limit,consume) or []):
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
        result.append(dict(time=stamp,text=_log_text(msg)[:1800],kind='error' if failed else 'info'))
        if len(result)==maximum:break
    result.reverse()
    return result


def clean_record(obj,depth=0):
    """Sanitize values before encoding instead of rewriting serialized JSON."""
    if depth>16:return HIDDEN
    if isinstance(obj,dict):
        result={}
        for k,v in obj.items():
            if isinstance(k,str) and len(k)>_ARCHIVE_LIMIT:
                result[HIDDEN]=HIDDEN
                continue
            result[_log_text(k)]=HIDDEN if _sensitive(k) else clean_record(v,depth+1)
        return result
    if isinstance(obj,(list,tuple)):
        return [clean_record(item,depth+1) for item in obj]
    if obj is None or isinstance(obj,bool):return obj
    if isinstance(obj,int) and abs(obj)<10**9:return obj
    if isinstance(obj,float):return obj if math.isfinite(obj) and abs(obj)<10**9 else HIDDEN
    if isinstance(obj,(bytes,bytearray,memoryview)):return HIDDEN
    return _log_text(obj)
