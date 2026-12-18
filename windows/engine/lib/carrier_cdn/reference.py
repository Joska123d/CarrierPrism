"""Independent Apple originals for a change of CBSignature3 signer.

Two other restore images provide corroboration under a pinned Apple HTTPS
issuer. The target archive is reopened under the same stronger TLS policy.
Only *exact, independently verified target bytes* receive a session witness.
A local profile, cached index, key file, Web site or UI cannot provide a
trusted key. These witnesses are never serialized and never modify iOS.
"""
from __future__ import annotations

import hashlib
import plistlib
import re
import struct
from contextlib import contextmanager

from . import apple_feed
from .discovery import Discovery, valid_ipsw_url, _version_tuple
from .tablets import TABLETS
from .download_retry import check_read, ReadStopped
from .errors import DynamicError, IntegrityError, NetworkError
from .pinned_transport import reference_session
from .util import board_component
from .signing_formats import STANDARD, Layout

# Only hardware identities known to the application. Discovery supplies
# addresses, never additional boards, signing keys or algorithm choices.
# Prefer two different archives on the same platform. A shared multi-device
# archive is counted once even when several products point to it.
_PHONE_BOARDS = (
    ('iPhone18,1','V53AP'), ('iPhone17,2','D94AP'), ('iPhone16,1','D83AP'),
    ('iPhone17,1','D93AP'), ('iPhone14,2','D63AP'), ('iPhone19,3','V64AP'),
    ('iPhone18,2','V54AP'), ('iPhone15,2','D73AP'), ('iPhone16,2','D84AP'),
    ('iPhone13,1','D52gAP'), ('iPhone13,2','D53gAP'), ('iPhone13,3','D53pAP'),
    ('iPhone13,4','D54pAP'), ('iPhone14,3','D64AP'), ('iPhone14,4','D16AP'),
    ('iPhone14,5','D17AP'), ('iPhone14,6','D49AP'), ('iPhone14,7','D27AP'),
    ('iPhone14,8','D28AP'), ('iPhone15,3','D74AP'), ('iPhone15,4','D37AP'),
    ('iPhone15,5','D38AP'), ('iPhone17,3','D47AP'), ('iPhone17,4','D48AP'),
    ('iPhone17,5','V59AP'), ('iPhone18,3','V57AP'), ('iPhone18,4','D23AP'),
    ('iPhone18,5','V159AP'), ('iPhone19,2','V63AP'), ('iPhone19,4','V68AP'),
    ('iPhone19,7','V64sAP'),
)
_TABLET_ORDER=('iPad13,2','iPad17,2','iPad19,2','iPad17,4','iPad11,7')
_PEERS=_PHONE_BOARDS+tuple((device,TABLETS[device][0])
                          for device in dict.fromkeys((*_TABLET_ORDER,*TABLETS)))
_CONTROLS = ('ATT_US.bundle','TMobile_US.bundle','Verizon_LTE_US.bundle')
_witnesses: dict[bytes,tuple[bytes,Layout]] = {}
_sessions: dict[tuple[str,...],dict] = {}


def fingerprint(files):
    """Cover every filename and byte, including localised auxiliary resources."""
    h = hashlib.sha256()
    for path in sorted(files):
        name = path.encode('utf-8')
        h.update(struct.pack('>I',len(name)))
        h.update(name)
        h.update(hashlib.sha256(files[path]).digest())
    return h.digest()


def exact_signer(files):
    record=_witnesses.get(fingerprint(files)) if _witnesses else None
    return record[0] if record else None


def exact_layout(files):
    record=_witnesses.get(fingerprint(files)) if _witnesses else None
    return record[1] if record else STANDARD


def _identity(device, board, version, build):
    return device, board_component(board), version, build


def active(device, board, version, build):
    return _sessions.get(_identity(device, board, version, build))


def _reject():
    raise IntegrityError("Новый ключ не подтверждён независимыми оригиналами Apple.")


def _official(url, product, build, version):
    # The untrusted directory can locate an original, but cannot select its
    # origin, the signed product, the build, or any of the reference filenames.
    return (isinstance(url,str) and valid_ipsw_url(url,product,build)
            and re.fullmatch(r"https://updates\.cdn-apple\.com/[A-Za-z0-9]{4,48}/"
                             r"(?:fullrestores/[0-9]{3}-[0-9]{5}/)?"
                             r"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}/"
                             r"[A-Za-z0-9,_.-]{1,210}_Restore\.ipsw", url)
            and url.endswith(f'_{version}_{build}_Restore.ipsw'))


@contextmanager
def _archive(url, device, hardware, version, build):
    from .ipsw import open_image
    if not _official(url, device, build, version):
        _reject()
    with reference_session() as transport:
        with open_image(url, device, hardware, build, version) as (image, reader):
            if (transport['connections'] < 1 or reader is None or reader.url != url or
                    board_component(image.manifest['hardware']) != board_component(hardware)):
                _reject()
            yield image


def _control_material(image,layout=STANDARD):
    from tools.build_selector_ipcc import signature_material
    groups = []
    commons = set()
    for bundle in _CONTROLS:
        check_read()
        files = image.reference_files(bundle)
        info = plistlib.loads(files['Info.plist'])
        if info.get('CFBundleIdentifier') != 'com.apple.'+bundle.removesuffix('.bundle'):
            _reject()
        material = signature_material(files,layout=layout)
        if not material or material[0][0] != 'common':
            _reject()
        commons.add(material[0][2])
        groups.extend(material)
    if len(commons) != len(_CONTROLS) or not any(g!='common' and not g.startswith('file:') for g,_,_ in groups):
        _reject()
    return groups


def _corroborate(first, second,layout=STANDARD):
    # Standard public-key recovery on an independent, TLS-authenticated
    # Apple control. No private-key operation. A candidate is NOT evidence
    # until all other controls and device overrides agree via OpenSSL.
    from ecdsa import NIST384p, NIST521p, VerifyingKey
    from ecdsa.util import sigdecode_der
    from tools.build_selector_ipcc import _verify_group, BundleSignatureError
    if (len(first)<4 or len(second)<4 or
            not {d for g,_,d in first if g!='common' and not g.startswith('file:')} - {d for g,_,d in second if g!='common' and not g.startswith('file:')} or
            not {d for g,_,d in second if g!='common' and not g.startswith('file:')} - {d for g,_,d in first if g!='common' and not g.startswith('file:')}):
        _reject()
    _, sig, digest = first[0]
    points = VerifyingKey.from_public_key_recovery_with_digest(
        sig, digest, curve={384:NIST384p,521:NIST521p}[layout.bits], sigdecode=sigdecode_der)
    accepted = set()
    for point in points:
        key = point.to_string('uncompressed')
        try:
            for _, raw, hashed in first+second:
                _verify_group((key,),raw,hashed)
        except BundleSignatureError:
            continue
        accepted.add(key)
    if len(accepted)!=1:
        _reject()
    return accepted.pop()


def _candidates(directory,target,version,build):
    # Read each cached release directory once even if the build was issued
    # only to a small subset of hardware. Only URL discovery happens here.
    official,_=apple_feed.cached(directory)
    try:
        index=[r for r in directory.load(offline=True) if isinstance(r,dict)
               and r.get('build')==build and _version_tuple(r.get('version'))==_version_tuple(version)]
    except (OSError,ValueError,TypeError):
        index=[]
    tablet=target in TABLETS
    for device,board in sorted(_PEERS,key=lambda item:(item[0] in TABLETS)!=tablet):
        if device==target:
            continue
        row=apple_feed.record(official.get(device),device)
        if not (row and row['build']==build and _version_tuple(row['version'])==_version_tuple(version)):
            matches=directory.records(index,device)
            if len(matches)!=1:
                continue
            row=matches[0]
        urls=row.get('urls') or []
        if len(urls)==1 and _official(urls[0],device,build,version):
            yield device,board,urls[0]


def _reference_key(target, version, build, url,layout=STANDARD):
    discovery = Discovery()
    results = []
    archives = {url}
    attempts = 0
    for device,hw,ref in _candidates(discovery,target,version,build):
        if ref in archives:
            continue
        if attempts>=4:
            break
        attempts += 1
        archives.add(ref)
        check_read(f"Сверяем оригиналы Apple · контрольная прошивка {len(results)+1} из 2…")
        try:
            with _archive(ref,device,hw,version,build) as image:
                controls = _control_material(image,layout)
        except ReadStopped:
            raise
        except (OSError,NetworkError):
            continue
        results.append(controls)
        if len(results)==2:
            return _corroborate(*results,layout=layout)
    _reject()


def compare_originals(device,hardware,version,build,url,*,layout=STANDARD):
    """Never use a user-selected file, path, local key or local payload as a reference."""
    from tools.build_selector_ipcc import (signature_material, _verify_group,
                                           APPLE_24D_P384, APPLE_PRODUCTION_P384)
    cached=active(device,hardware,version,build)
    if cached:
        if cached["layout"]!=layout:_reject()
        return cached
    if not _official(url,device,build,version) or not re.fullmatch(r'[0-9]{2,3}[A-Z][0-9]{1,5}[a-z]?',build):
        _reject()
    if int(re.match(r'[0-9]+',build)[0])<22:
        _reject()
    key=_reference_key(device,version,build,url,layout)
    if layout==STANDARD and (key==APPLE_PRODUCTION_P384 or (key==APPLE_24D_P384 and int(build[:2])>=24)):
        # A known key and failed signatures is damage, not a rotation.
        _reject()
    check_read("Сверяем содержимое с отдельным экземпляром прошивки Apple…")
    pending={}
    with _archive(url,device,hardware,version,build) as image:
        rows=image.index()['profiles']
        if not 3<=len(rows)<=2500:
            _reject()
        for i,(name,meta) in enumerate(sorted(rows.items())):
            if i%20==0:
                check_read(f"Сверяем оригинальные пакеты Apple · {i} из {len(rows)}…")
            files=image.reference_files(name)
            info=plistlib.loads(files['Info.plist'])
            if (info.get('CFBundleIdentifier')!=meta['identifier'] or
                    info.get('CFBundleVersion')!=meta['version']):
                _reject()
            # A future OS may restart carrier version numbering. The exact
            # target bytes, two other official images and all signatures
            # establish a session witness. A version number cannot do so.
            if not re.fullmatch(r'[0-9]{1,6}(?:\.[0-9]{1,6}){0,6}',meta['version']):
                _reject()
            for group,signature,digest in signature_material(files,layout=layout):
                _verify_group((key,),signature,digest)
            pending[fingerprint(files)]=(key,layout)
    check_read()
    if len(pending)!=len(rows):
        _reject()
    # Atomic publication only after every check. A new process must prove
    # the origin again. No persistent or global key for arbitrary other files.
    proof=dict(count=len(rows),issuer=hashlib.sha256(key).hexdigest(),layout=layout)
    _witnesses.update(pending)
    _sessions[_identity(device,hardware,version,build)]=proof
    return proof
