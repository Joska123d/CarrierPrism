"""A small, local, advisory comparison. No network, device or install path."""
import re
from collections import defaultdict
from carrier_cdn.download_retry import check_read, ReadStopped
from carrier_cdn.index import entries, make_profile

MAX_WATCH = 12
_NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9._+-]{0,159}")
_VERSION = re.compile(r"[0-9]{1,9}(?:\.[0-9]{1,9}){0,5}")

def _lookup(data, requested):
    groups = defaultdict(list)
    if data:
        for folder, row in entries(data):
            name = row["identifier"].removeprefix('com.apple.')
            if name.casefold() in requested and _NAME.fullmatch(name):
                groups[name.casefold()].append((folder, row))
    return groups

_SECTIONS = (
    "apns", "AttachAPN", "APNEditabilityTypemask", "AllowedServicesTypeMaskOnInternet",
    "IMSConfig", "SMSSettings", "MMS", "CarrierEntitlements", "PhoneAccountTransfer",
    "PushSettings", "SupportedSIMs", "MaxBluetoothModemConnections", "5GConfig",
    "DataRoaming", "VoicemailPilotNumber", "WiFiCalling", "NRConfig", "CarrierName"
)
def _same(x,y,level=0):
    if level>64:
        raise ValueError("nesting limit")
    if type(x)!=type(y):
        return False
    if isinstance(x,dict):
        return x.keys()==y.keys() and all(_same(x[k],y[k],level+1) for k in x)
    if isinstance(x,list):
        return len(x)==len(y) and all(_same(i,j,level+1) for i,j in zip(x,y))
    return x==y

def _diff(left,right):
    # Only public field ordinals can leave the file reader. Never copy raw settings.
    if len(left)!=1 or len(right)!=1:
        return None
    a,b=left[0],right[0]
    changes=[]
    for key in a.keys()|b.keys():
        try:
            if key in a and key in b and _same(a[key],b[key]):
                continue
        except (ValueError,RecursionError):
            return None
        i=_SECTIONS.index(key) if key in _SECTIONS else len(_SECTIONS)
        if i not in changes:
            changes.append(i)
    return sorted(changes)

def _read(provider, data, leaf, source):
    """Use only the path from an exact, validated catalog."""
    import plistlib
    def capture(payload):
        try:
            root=plistlib.loads(payload["carrier.plist"])
            if isinstance(root,dict):
                source.append(root)
        except (ValueError,TypeError,KeyError,OverflowError,RecursionError,plistlib.InvalidFileException):
            pass
    if not data:
        return {'state':'noCatalog'}
    if not leaf:
        # Without a row the display identifier of an excluded physical bundle is unknown.
        return {'state':'incomplete' if data.get('excluded') else 'absent'}
    if len(leaf)!=1:
        return {'state':'multiple'}
    key, entry = leaf[0]
    v = str(entry['version'])
    if not _VERSION.fullmatch(v) or not any(int(n) for n in v.split('.')):
        return {'state':'unknown'}
    basic = {'version':v}
    try:
        from cs_snapshot import _evidence
        row = make_profile(data,key,entry,None)
        folder = provider.cached_bundle(row['path'],strict=True)
        if folder is None:
            return dict(basic,state='missing')
        check_read()
        stamp = _evidence(folder,row,dict(product=data['device'],hardware=data['hardware']),inspect=capture)
        if not stamp:
            return dict(basic,state='incomplete')
        return dict(basic,state='checked',evidence=stamp)
    except ReadStopped:
        raise
    except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError,OverflowError,IndexError):
        return dict(basic,state='failed')

def focus(provider, current, latest, names):
    if type(names) is not list or not names or len(names)>MAX_WATCH:
        return []
    wanted={}
    for name in names:
        if isinstance(name,str) and _NAME.fullmatch(name):
            wanted.setdefault(name.casefold(),None)
    if not wanted:
        return []
    if current and (current['device']!=latest['device'] or
            current['hardware'].casefold()!=latest['hardware'].casefold()):
        return []
    first,second = _lookup(current,wanted),_lookup(latest,wanted)
    results=[]
    for folded in wanted:
        check_read()
        a,b = first.get(folded,[]),second.get(folded,[])
        labels = {row['identifier'].removeprefix('com.apple.') for _,row in a+b}
        if len(labels)!=1:
            continue
        name=next(iter(labels))
        first_source, second_source=[],[]
        left = _read(provider,current,a,first_source)
        check_read()
        right = _read(provider,latest,b,second_source)
        check_read()
        groups=_diff(first_source,second_source) if left["state"]==right["state"]=="checked" else None
        results.append(dict(name=name,old=left,new=right,sections=groups))
    return results
