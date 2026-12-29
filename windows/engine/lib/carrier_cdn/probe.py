"""Read-only release checks. No file in the catalog grants a signature exception.

Keep evidence in memory only. Verification of a sample never replaces validation of
each individual requested bundle. Errors on a new build leave earlier ones usable.
"""
from copy import deepcopy
from datetime import datetime
from threading import Lock
import json
import http.client
import plistlib
import re
import ssl
import time
import urllib.error
import urllib.request

from . import reference
from .signing_formats import candidate, STANDARD
from .download_retry import check_read, ReadStopped
from .errors import NetworkError
from .http import network_disabled
from .util import board_component, require

_CONTROL = ('ATT_US.bundle','TMobile_US.bundle','Verizon_LTE_US.bundle',
            'MTN_cy.bundle','MTS_ru.bundle','Vodafone_uk.bundle')
_reports = {}
_report_lock = Lock()
_MAX_REPORTS = 12
_RELEASES = 'https://api.github.com/repos/Joska123d/CarrierPrism/releases/'
_PUBLIC = 'https://github.com/Joska123d/CarrierPrism/releases/'
_UPDATE = _RELEASES+'latest'
_last_update = None


def _unique_fields(pairs):
    row=dict(pairs)
    if len(row)!=len(pairs):
        raise ValueError('Ambiguous release metadata')
    return row


def _project_object(row,kind=''):
    key=row.get('id')
    if type(key) is not int or key<=0 or row.get('url')!=_RELEASES+kind+str(key):
        raise ValueError('Unexpected release identity')


def _public_release(value):
    """A stable release is useful to Windows users once the portable ZIP is ready."""
    version = value.get('tag_name')
    if (value.get('prerelease') is not False or value.get('draft') is not False or
            not isinstance(value.get('published_at'),str) or not isinstance(version, str) or
            not isinstance(value.get('assets'),list) or
            not re.fullmatch(r'v(?:0|[1-9][0-9]{0,2})(?:\.(?:0|[1-9][0-9]{0,2})){2}', version)):
        raise ValueError('Unexpected public release')
    _project_object(value)
    if 'html_url' in value and value['html_url'] not in (_PUBLIC+'tag/'+version,_PUBLIC+version):
        raise ValueError('Unexpected project tag')
    date=value['published_at']
    if not re.fullmatch(r'[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?(?:Z|[+-][0-9]{2}:[0-5][0-9])',date) or datetime.fromisoformat(date).tzinfo is None:
        raise ValueError('Expected release date with time zone')
    stem = f'CarrierPrism-{version[1:]}-Portable-Windows-x64'
    matches={}
    for asset in value['assets']:
        if not isinstance(asset,dict) or not isinstance(asset.get('name'),str):
            continue
        token=re.fullmatch(re.escape(stem)+r'(?:-r([1-9][0-9]{0,2}))?\.zip',asset['name'])
        if not token or token[1]=='1':
            continue
        revision=int(token[1] or '1')
        if revision in matches:
            raise ValueError('Ambiguous release asset')
        matches[revision]=asset
    result=dict(state='pending',version=version[1:])
    if not matches:
        return result
    revision=max(matches)
    asset=matches[revision]
    _project_object(asset,'assets/')
    expected=_PUBLIC+'download/'+version+'/'+asset['name']
    if 'browser_download_url' in asset and asset['browser_download_url']!=expected:
        raise ValueError('Unexpected project file')
    size=asset.get('size')
    if asset.get('state')!='uploaded' or type(size) is not int or not 0<size<=2**31:
        return result
    result['state']='ready'
    # A numbered replacement can exist before GitHub exposes the digest.
    # Preserve the notice, without authorizing a ZIP link or a checksum.
    if revision>1:
        result['revision']=revision
    digest=asset.get('digest')
    if isinstance(digest,str) and re.fullmatch(r'sha256:[a-f0-9]{64}',digest):
        result.update(revision=revision,size=size,sha256=digest[7:])
    return result


def _release_failure(status, headers):
    unavailable=dict(state='unavailable',version='')
    if status not in (403,429):return unavailable
    fields=headers or {}
    def seconds(name):
        raw=fields.get(name)
        return int(raw) if isinstance(raw,str) and re.fullmatch('[0-9]{1,11}',raw) else 0
    primary=fields.get('X-RateLimit-Remaining')=='0'
    delay=seconds('Retry-After')
    now=int(time.time())
    if not delay and isinstance(raw:=fields.get('Retry-After'),str) and len(raw)==29:
        # RFC 9110 permits an absolute HTTP date as well as a delay in seconds.
        # Limit the fallback to a canonical UTC response, independent of locale.
        from email.utils import format_datetime, parsedate_to_datetime
        try:
            when=parsedate_to_datetime(raw)
            if when.tzinfo is not None and format_datetime(when,usegmt=True)==raw:
                delay=max(0,int(when.timestamp())-now)
        except (ValueError,TypeError,OverflowError,OSError):
            pass
    if status==403 and not primary and not delay:return unavailable
    reset=seconds('X-RateLimit-Reset') if primary else 0
    # Never carry untrusted headers, response text or account details to WPF.
    wait=max((n for n in (delay,reset-now) if 0<n<=86400),default=60)
    return dict(state='limited',version='',retryAt=now+wait)


def check_app_release(*, fresh=True):
    """Send no model, firmware, logs, tokens or local paths. Never use links from the reply."""
    global _last_update
    if network_disabled():
        return dict(state='offline', version='')
    now = time.monotonic()
    if _last_update:
        checked,previous=_last_update
        if previous.get('state')=='limited':
            if time.time()<previous['retryAt']:return dict(previous)
        elif not fresh and now-checked<3600:return dict(previous)
    try:
        from .http import _NoRedirect, _bounded_response, require_network
        require_network()
        opener = urllib.request.build_opener(_NoRedirect(),
                       urllib.request.HTTPSHandler(context=ssl.create_default_context()))
        req = urllib.request.Request(_UPDATE, headers={'User-Agent':'CarrierPrism',
                                                     'Accept':'application/vnd.github+json'})
        with opener.open(req, timeout=6) as response:
            result = _public_release(json.loads(_bounded_response(response, 192 << 10, 'Release'),
                                                object_pairs_hook=_unique_fields))
    except ReadStopped:
        raise
    except urllib.error.HTTPError as error:
        with error:
            result=_release_failure(error.code,error.headers)
    except (OSError,ValueError,TypeError,AttributeError,RecursionError,KeyError,http.client.HTTPException):
        result = dict(state='unavailable', version='')
    _last_update = (now, dict(result))
    return result


def _version_hint():
    # Inspecting a profile must not start a second, implicit GitHub lookup.
    # Only the program update command owns that request and its schedule.
    saved = _last_update
    if not saved or network_disabled():
        return ''
    checked,info = saved
    if not 0 <= time.monotonic() - checked < 3600:
        return ''
    return info['version'] if info['state'] == 'ready' else ''


def _identity(data):
    return (data['device'],board_component(data['hardware']),str(data['ios']),
            data['build'],data.get('source_url',''))


def _rows(data):
    return {k:(v.get('identifier'),v.get('version'),v.get('bundle',k))
            for k,v in data['profiles'].items()}


def _report_key(data):
    """Never reuse an analysis for an altered directory of the same build."""
    import hashlib
    encoded=json.dumps(_rows(data),ensure_ascii=True,sort_keys=True,separators=(',',':')).encode()
    return _identity(data)+(hashlib.sha256(encoded).digest(),)


def _remember(key,result):
    # One report can carry an entire list of partial failures. Never share
    # mutable diagnostics with either the caller or another screen.
    entry=time.monotonic(),deepcopy(result)
    with _report_lock:
        _reports.pop(key,None)
        _reports[key]=entry
        while len(_reports)>_MAX_REPORTS:
            del _reports[next(iter(_reports))]


def _lookup(key):
    with _report_lock:
        found=_reports.pop(key,None)
        if found is not None:
            _reports[key]=found
    return found


def _status(state,checked=0,groups=0,matched=0):
    return dict(state=state,checked=checked,groups=groups,matched=matched,
                release=_version_hint() if state in ('format','unconfirmed') else '')


def _verify_identity(files,meta):
    info=plistlib.loads(files['Info.plist'])
    require(info['CFBundleIdentifier']==meta['identifier'] and
            info['CFBundleVersion']==meta['version'],'Профиль не соответствует каталогу Apple.')


def _new_format(files):
    """Distinguish a future format marker from a missing or corrupted signature."""
    try:
        sig=plistlib.loads(files['signatures/common.plist'])
        return isinstance(sig,dict) and 'CBSignature3' not in sig and any(
            re.fullmatch(r'CBSignature(?:[4-9]|[1-9][0-9]{1,2})',key)
            and isinstance(value,bytes) and 32<=len(value)<=8192 for key,value in sig.items())
    except (ValueError,KeyError,TypeError,plistlib.InvalidFileException,OverflowError):
        return False


def _unfamiliar_envelope(files):
    """Describe absence of the known envelope without trusting its replacement.

    If Apple replaces the whole scheme, users can still re-read and compare
    the exact originals. A known damaged signature stays an error. This
    classifier has no path to signing keys, the install cache or USB.
    """
    raw=files.get('signatures/common.plist')
    if raw is None:
        # Even a new scheme with no "signatures/" folder can be compared
        # independently with the original. Never call it a verified signature.
        return 'no-known-envelope'
    if not isinstance(raw,bytes) or not 32<=len(raw)<=1<<20:
        return None
    try:
        doc=plistlib.loads(raw)
    except (TypeError,ValueError,plistlib.InvalidFileException,OverflowError,RecursionError):
        return None if raw.startswith((b'bplist',b'<?xml',b'<plist')) else 'binary'
    if not isinstance(doc,dict) or not doc:
        return None
    if 'CBSignature3' in doc:
        # A future envelope may keep the slot but replace the actual scheme.
        # This is a label for archive-only handling, never an authorization.
        sig=doc['CBSignature3']
        if (isinstance(sig,bytes) and (len(sig) in (64,96,132) or 160<=len(sig)<=8192)
                and not sig.startswith(b'\x30')):
            return ('opaque-signature',len(sig))
        return None
    if _new_format(files):
        return None
    if set(doc).issubset({'CBSignature','CBSignature1','CBSignature2'}):
        return None
    return tuple(sorted(doc)) if len(doc)<=32 else None


def _probe(image,data,samples,authenticated):
    from tools.build_selector_ipcc import (verify_apple_signatures, signature_material,
                                           UnrecognizedSigner, SignatureFormatError)
    from cryptography.hazmat.primitives.asymmetric.utils import decode_dss_signature
    identity=_identity(data)
    if not hasattr(image,'reference_files'):
        # OTA directories validate each entry before exposing a catalog.
        if data['profiles'] and all(row.get('apple_signatures_verified') is True
                                    for row in data['profiles'].values()):
            return _status('ota',len(data['profiles']))
        return _status('pending')
    names=[name for name in _CONTROL if name in data['profiles']][:3]
    if len(names)<3:
        # Discovery can proceed if a carrier is renamed. Rotation still
        # requires the independent, predefined controls in reference.py.
        names.extend(n for n in sorted(data['profiles']) if n not in names)
        names=names[:3]
    if not names:
        return _status('pending')
    unknown=changed=groups=0
    controls=[]
    for name in names:
        check_read('Проверяем подписи Apple · '+name.removesuffix('.bundle')+'…')
        files=image.reference_files(name)
        samples.append((name,files))
        _verify_identity(files,data['profiles'][name])
        if authenticated:
            from .origin import witness
            witness(data['device'],data['build'],data['hardware'],name,files)
        controls.append(files)
    if authenticated and len(controls)>=3:
        envelopes={_unfamiliar_envelope(files) for files in controls}
        if len(envelopes)==1 and None not in envelopes:
            return _status('format')
        if all(_new_format(files) for files in controls) and candidate(controls) is None:
            return _status('format')
    for files in controls:
        try:
            groups+=len(verify_apple_signatures(files))
        except SignatureFormatError:
            if not _new_format(files):
                return _status('invalid')
            changed+=1
        except UnrecognizedSigner:
            # Truncation or malformed DER is not evidence of key rotation.
            for _,sig,_ in signature_material(files):
                r,s=decode_dss_signature(sig)
                require(0<r.bit_length()<=384 and 0<s.bit_length()<=384,
                        'Повреждена контрольная подпись.')
            unknown+=1
    layout=STANDARD
    if changed==len(names):
        layout=candidate(controls)
        if layout is None or layout==STANDARD:
            return _status('format')
    if not unknown and not changed:
        proof=reference.active(*identity[:4])
        state=('adapted' if proof['layout']!=STANDARD else 'rotated') if proof else 'ready'
        return _status(state,len(names),groups,
                       proof['count'] if proof else 0)
    if unknown!=len(names) and changed!=len(names):
        return _status('invalid')
    check_read('Проверяем, изменился ли ключ Apple для этой сборки…')
    try:
        proof=reference.compare_originals(*identity,layout=layout)
    except ReadStopped:
        raise
    except (NetworkError, OSError):
        return _status('pending')
    except (ValueError,TypeError,KeyError,ImportError):
        return _status('unconfirmed')
    # Reverify the original samples, not merely the new reference copies.
    require(all(reference.exact_signer(files) for files in controls),
            'Оригиналы Apple не совпадают с полученными файлами.')
    groups=sum(len(verify_apple_signatures(f)) for f in controls)
    return _status('adapted' if layout!=STANDARD else 'rotated',len(names),groups,proof['count'])


def _catalog(image,data,result,samples):
    """Analyze the actual bytes of every physical profile, even without a known
    signature format. No aliases, drafts or bytes from the local cache.
    """
    import hashlib
    from . import origin,catalog_facts,index
    from tools.build_selector_ipcc import verify_apple_signatures, BuildError
    rows=data['profiles']
    require(0<len(rows)<=2500,'Неожиданный размер каталога Apple.')
    sampled=dict(samples)
    checked=groups=0
    failed=[]
    facts={}
    # Distinct states for (1) source identity and (2) Apple verification.
    # A full-catalog hash is for diagnostics. Never load one as a trust root.
    full=hashlib.sha256()
    for i,(name,meta) in enumerate(sorted(rows.items())):
        check_read(f'Проверяем профили Apple · {i} из {len(rows)}…' if i%40==0 else None)
        files=sampled.get(name) or (image._tree[name] if result['state']=='ota' else image.reference_files(name))
        _verify_identity(files,meta)
        value=origin.witness(data['device'],data['build'],data['hardware'],name,files)
        full.update(name.encode('utf-8')+b'\0'+value)
        try:
            verified=verify_apple_signatures(files)
        except (BuildError,ValueError,TypeError):
            failed.append(name)
        else:
            checked+=1
            groups+=len(verified)
            if result['state'] in ('ready','ota','adapted','rotated'):
                index.record_device_scope(meta,files)
                catalog_facts.collect(facts,name,meta,files,data['hardware'],value,data['device'])
    check_read()
    if facts and result['state'] in ('ready','adapted','rotated'):
        system=catalog_facts.read_layers(image,data)
        if system:
            for _,_,_,(_,_,evidence) in facts.values():
                evidence['systemBasis']=system
    check_read()
    catalog_facts.publish(data,facts)
    result.update(total=len(rows),verified=checked,allGroups=groups,fingerprint=full.hexdigest())
    # No per-profile declaration on disk can authorize use. When an
    # individual profile is selected, verification is repeated independently.
    if failed:
        result['unverified']=[str(rows[k]['identifier']).removeprefix('com.apple.') for k in failed]
        result['unverifiedBundles']=failed
        data['recheck']=True
    if not checked and result['state']=='ready':
        result['state']='invalid'


def assess(image,data,*,authenticated=False):
    """Never suppress cancellation or drop the whole catalog due to a failed sample."""
    samples=[]
    from tools.build_selector_ipcc import BuildError
    try:
        try:
            result=_probe(image,data,samples,authenticated)
        except BuildError:
            # One malformed control must not hide the rest of the report.
            # Nothing receives trust on this branch.
            result=_status('invalid')
        if authenticated or (result['state']=='ota' and hasattr(image,'_tree')):
            _catalog(image,data,result,samples)
    except ReadStopped:
        raise
    except (NetworkError,OSError):
        result=_status('pending')
    except Exception:
        result=_status('invalid')
    check_read()
    if samples:
        try:
            from .signing_review import describe
            result['analysis']=describe(data,samples,result)
        except (OSError,ValueError,KeyError,AttributeError,TypeError,OverflowError,RecursionError):
            # Diagnostics must not change any decision in either direction.
            pass
    if authenticated or result['state']=='ota':
        # A migration hint, never a signer or evidence that files are genuine.
        data['catalogReview']=1
    _remember(_report_key(data),result)
    # A disk hint may cause a new *online* check. It cannot provide a signer.
    if result['state'] in ('rotated','adapted','format','unconfirmed','invalid','pending'):
        data['recheck']=True
    return result


def report(data):
    if data:
        found=_lookup(_report_key(data))
        if found:
            return deepcopy(found[1])
    return _status('pending')


def refresh(data, *, offline=False, force=False, publish=None):
    """Check a catalog cached by an older version, with fresh Apple bytes."""
    from .origin import apple_image
    from .discovery import Discovery,valid_ota_url
    identity=_identity(data)
    report_key=_report_key(data)
    found=_lookup(report_key)
    if offline or network_disabled() or (found and ((found[1]['state'] in ('ready','ota','rotated','adapted') and not force)
                   or (not force and time.monotonic()-found[0]<180)
                   or (force and time.monotonic()-found[0]<2))):
        return deepcopy(found[1]) if found else _status('pending')
    device,hardware,version,build,url=identity
    if not url or not (reference._official(url,device,build,version) or valid_ota_url(url)):
        return _status('pending')
    try:
        check_read('Получаем контрольные профили Apple…')
        record=Discovery().find(device,build,version,offline=True)
        require(record.get('urls')==[url],'Нужно заново получить каталог этой версии.')
        with apple_image(url,device,hardware+'AP',build,version,repeat=True) as (image,reader):
            fresh=image.index()
            require(_identity(fresh)==identity,'Сборка отличается от сохранённой.')
            # Reconcile a legacy catalog only by adding independently observed
            # rows. An existing row may not change owner, version or name.
            before,after=_rows(data),_rows(fresh)
            require(before==after or (publish is not None and before and
                    all(after.get(k)==fields for k,fields in before.items())),
                    'Получите каталог этой сборки повторно.')
            result=assess(image,fresh,authenticated=reader is not None)
            if (publish is not None and fresh.get('catalogReview')==1
                    and result['state'] not in ('invalid','pending')):
                check_read()
                fresh['channel']=record.get('channel','stable')
                publish(fresh)
            return result
    except ReadStopped:
        raise
    except Exception:
        result=_status('pending')
        _remember(report_key,result)
        return result
