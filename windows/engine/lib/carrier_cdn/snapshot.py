"""Read-only, build-time SHA-256 references for previously surveyed Apple images.

Only a resource in the verified executable (or in the source checkout for QA)
is read. Files from Data, metadata responses and report JSON never add trust.
No firmware bytes, installation records or private identifiers are embedded.
"""
from functools import lru_cache
import hashlib
import io
import json
from pathlib import Path
import struct
import sys
from types import MappingProxyType
import zipfile

from .util import board_component
from .errors import IntegrityError
from .snapshot_id import SHA256

FILE = 'AppleCatalogs.zip'


@lru_cache(maxsize=1)
def _load():
    if hasattr(sys, '_MEIPASS'):
        root=Path(sys._MEIPASS)
    else:
        root=Path(__file__).resolve().parents[2]
    file=root/FILE
    if not file.is_file() or file.is_symlink() or not 1<=file.stat().st_size<=32<<20:
        raise IntegrityError('Недоступны встроенные контрольные суммы Apple. Распакуйте приложение заново.')
    raw=file.read_bytes()
    if hashlib.sha256(raw).hexdigest()!=SHA256:
        raise IntegrityError('Изменились встроенные контрольные суммы Apple. Распакуйте приложение заново.')
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        hashes=z.read('hashes.bin')
        names=tuple(json.loads(z.read('names.json')))
        paths=frozenset(z.namelist())
    if not hashes or len(hashes)%32:
        raise IntegrityError('Не удалось прочитать встроенные контрольные суммы.')
    return raw,paths,hashes,names


@lru_cache(maxsize=8)
def catalog(device,build,board):
    """Only the physical target selected in the survey is eligible."""
    raw,paths,hashes,names=_load()
    path='targets/'+device+'_'+board_component(board)+'_'+build+'.bin'
    if path not in paths:
        return None
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        rows=z.read(path)
    return MappingProxyType({names[n]:hashes[k*32:k*32+32] for n,k in struct.iter_unpack('>HI',rows)})


@lru_cache(maxsize=1)
def _source_map():
    raw,paths,_,_=_load()
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        urls=json.loads(z.read('sources.json'))
    return MappingProxyType({k:v for k,v in urls.items() if 'targets/'+k+'.bin' in paths})


def package_source(device,build,board,version):
    """A historical IPSW address, never evidence of freshness or authenticity."""
    from .reference import _official
    if not all(isinstance(s,str) and s and '_' not in s for s in (device,build,board,version)):
        return None
    source=_source_map().get(device+'_'+board_component(board)+'_'+build)
    return source if _official(source,device,build,version) else None


def covers(data):
    """Can an index skip an online survey? Never authorizes an individual row."""
    profiles=data.get('profiles')
    if not isinstance(profiles,dict) or not profiles:
        return False
    expected=catalog(data['device'],data['build'],data['hardware'])
    return expected is not None and expected.keys()==profiles.keys()


def lookup(device,build,board,bundle):
    items=catalog(device,build,board)
    return items.get(bundle) if items else None


def contains(value):
    """Binary search for a full, byte-exact resource set (not just one plist)."""
    table=_load()[2]
    lo,hi=0,len(table)//32
    while lo<hi:
        m=(lo+hi)//2
        item=table[m*32:m*32+32]
        if item==value:
            return True
        if item<value:
            lo=m+1
        else:
            hi=m
    return False
