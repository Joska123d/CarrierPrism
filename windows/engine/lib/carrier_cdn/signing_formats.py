"""Conservative analysis of Apple signature envelopes.

Only pre-defined strong algorithms and full coverage of the existing canonical
file groups are considered. No heuristic alone can authorize an algorithm or
a package. A new envelope requires two additional independent Apple images,
the exact target original, and successful cryptographic verification.
"""
from __future__ import annotations

import hashlib
import plistlib
import re
from typing import NamedTuple

from .errors import IntegrityError

_NEXT=re.compile(r'CBSignature(?:[4-9]|[1-9][0-9]{1,2})')


class Layout(NamedTuple):
    field: str
    encoding: str
    bits: int

    @property
    def label(self):
        return f'{self.field} · ECDSA P-{self.bits} · SHA-{384 if self.bits==384 else 512} · {self.encoding}'

    def digest(self):
        if self.bits==384:
            return hashlib.sha384()
        if self.bits==521:
            return hashlib.sha512()
        raise IntegrityError('Неподдерживаемый тип подписи.')

    def signature(self, doc):
        """Decode a previously selected layout. Never skip or retry a failed v3 signature."""
        from cryptography.hazmat.primitives.asymmetric.utils import encode_dss_signature
        if not isinstance(doc,dict):
            raise IntegrityError('Неверные данные подписи.')
        value=doc.get(self.field)
        if not isinstance(value,bytes) or not value:
            raise IntegrityError('Нет данных подписи.')
        if self==STANDARD:
            return value
        if self!=detect(doc):
            raise IntegrityError('Группы имеют разный формат подписей.')
        if self.encoding=='P1363':
            n=len(value)//2
            return encode_dss_signature(int.from_bytes(value[:n],'big'),int.from_bytes(value[n:],'big'))
        return value


STANDARD=Layout('CBSignature3','DER',384)


def detect(doc):
    from cryptography.hazmat.primitives.asymmetric.utils import decode_dss_signature
    if not isinstance(doc,dict):
        return None
    if 'CBSignature3' in doc:
        # Even if a newer field is present we must not fall through after a
        # corrupted known signature. The standard path remains mandatory.
        return STANDARD
    names=[k for k in doc if _NEXT.fullmatch(k)]
    if len(names)!=1:
        return None
    value=doc[names[0]]
    if not isinstance(value,bytes):
        return None
    if len(value) in (96,132):
        n=len(value)//2
        a,b=int.from_bytes(value[:n],'big'),int.from_bytes(value[n:],'big')
        bits=384 if n==48 else 521
        encoding='P1363'
    elif 97<=len(value)<=141:
        try:
            a,b=decode_dss_signature(value)
        except ValueError:
            return None
        bits=384 if max(a.bit_length(),b.bit_length())<=384 else 521
        encoding='DER'
    else:
        return None
    if not (0<a.bit_length()<=bits and 0<b.bit_length()<=bits):
        return None
    return Layout(names[0],encoding,bits)


def candidate(controls):
    """There must be exactly one layout across all common and board records."""
    found=set()
    for files in controls:
        if 'signatures/common.plist' not in files:
            return None
        for path,raw in files.items():
            if path.startswith('signatures/'):
                try:
                    found.add(detect(plistlib.loads(raw)))
                except (TypeError,ValueError,plistlib.InvalidFileException,OverflowError):
                    return None
    return next(iter(found)) if len(found)==1 else None
