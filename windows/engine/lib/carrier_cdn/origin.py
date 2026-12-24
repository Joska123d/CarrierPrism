"""Independent identity of an entire Apple package, including display resources.

A signed group and an exact original are distinct claims. Only pinned HTTPS
reads or the read-only, embedded survey can confirm exact bytes. No file in
the writable cache, including a previous diagnostic report, is authoritative.
"""
import contextlib
import hashlib
import threading

from . import reference,snapshot
from .download_retry import check_read
from .errors import IntegrityError
from .util import board_component, require
from .discovery import valid_ota_url
from .pinned_transport import reference_session

class _SessionReferences:
    """Keep live references for the worker lifetime, grouped by the exact target.

    The reverse index answers only a byte-identity question. It cannot grant
    a target match, replace a signature check or supply a verification key.
    """
    def __init__(self):
        self._lock=threading.Lock()
        self._images={}
        self._digests=set()

    def get(self,key):
        with self._lock:
            rows=self._images.get(key[:3])
            return rows.get(key[3]) if rows else None

    def setdefault(self,key,value):
        with self._lock:
            rows=self._images.setdefault(key[:3],{})
            accepted=rows.setdefault(key[3],value)
            self._digests.add(accepted)
            return accepted

    def contains(self,value):
        with self._lock:
            return value in self._digests

    def __len__(self):
        with self._lock:
            return sum(map(len,self._images.values()))

    def clear(self):
        with self._lock:
            self._images.clear()
            self._digests.clear()


_expected=_SessionReferences()


def _key(device,build,board,bundle):
    return device,build,board_component(board),bundle


def _digest(hashes):
    import struct
    digest=hashlib.sha256()
    for path in sorted(hashes):
        name=path.encode('utf-8')
        digest.update(struct.pack('>I',len(name)))
        digest.update(name)
        digest.update(bytes.fromhex(hashes[path]))
    return digest.digest()


def witness(device,build,board,bundle,files):
    key=_key(device,build,board,bundle)
    value=reference.fingerprint(files)
    prior=expected(*key)
    # Keep only results missing from the immutable resource. Concurrent
    # comparisons must both agree with the first observation in this session.
    if prior is None:
        prior=_expected.setdefault(key,value)
    if prior!=value:
        raise IntegrityError('Оригиналы одной сборки не совпали. Проверьте источник пакета повторно.')
    return value


def whole_original(files):
    value=reference.fingerprint(files)
    return _expected.contains(value) or snapshot.contains(value)


def expected(device,build,board,bundle):
    key=_key(device,build,board,bundle)
    return _expected.get(key) or snapshot.lookup(*key)


def check(device,build,board,bundle,hashes):
    value=expected(device,build,board,bundle)
    if not value:
        return False
    actual={p.replace('\\','/'):v for p,v in hashes.items()}
    if len(actual)!=len(hashes) or _digest(actual)!=value:
        raise IntegrityError('На диске другая копия пакета. Содержимое отличается от оригинала Apple.')
    return True


def confirmed(row):
    """The display badge is available only for a consistent dynamic source."""
    if not isinstance(row,dict) or not isinstance(row.get('cdn'),dict):
        return False
    try:
        device,build,board,name,_=_profile_location(row)
    except (ValueError,TypeError):
        return False
    return expected(device,build,board,name) is not None


@contextlib.contextmanager
def apple_image(url,device,hardware,build,version,*,repeat=False):
    """Only original restore images or supported full Apple OTA archives."""
    from .ipsw import open_image
    if valid_ota_url(url):
        # The existing OTA reader already authenticates every profile.
        if repeat:
            from .ota import open_ota
            with reference_session() as state:
                image=open_ota.__wrapped__(url,device,board_component(hardware),build,version)
                require(state['connections']>0,'Нужна новая сверка с Apple.')
                yield image,None
        else:
            with open_image(url,device,hardware,build,version) as opened:
                yield opened
        return
    with reference._archive(url,device,hardware,version,build) as image:
        yield image,image.remote


def compare(provider,t,row):
    """A user-initiated read never replaces, repairs or deletes a local package."""
    from .discovery import Discovery
    from .cache import _files
    from .probe import _verify_identity
    from tools.build_selector_ipcc import verify_apple_signatures,BuildError
    from storage_safety import local_tree
    require(not provider.offline and provider.bundle_root is None,'Для сравнения нужен доступ к Apple.')
    device,build,hardware,version=(t[k] for k in ('product','build','hardware','version'))
    cdn=row['cdn']
    bundle=cdn['bundle']
    stored=provider.index_for(device,build,hardware)
    provider._check_index(stored,device,build,hardware,version)
    record=Discovery().find(device,build,version,offline=True)
    require(record.get('urls')==[stored['source_url']],'Обновите каталог этой сборки.')
    directory=provider.cache.entry(device,build,row['version'],bundle,hardware=hardware)
    require(local_tree(directory) and directory.is_dir(),'Выберите скачанный пакет.')
    check_read('Заново получаем оригинал из прошивки Apple…')
    with apple_image(stored['source_url'],device,hardware,build,version,repeat=True) as (image,_):
        raw=image._tree[bundle] if valid_ota_url(stored['source_url']) else image.reference_files(bundle)
        _verify_identity(raw,stored['profiles'][bundle])
    check_read()
    value=witness(device,build,hardware,bundle,raw)
    hashes=_files(directory)
    source={name:hashlib.sha256(data).hexdigest() for name,data in raw.items()}
    disk={name.replace('\\','/'):digest for name,digest in hashes.items()}
    modified=sum(source.get(k)!=disk.get(k) for k in source.keys()|disk.keys())
    try:
        signed=bool(verify_apple_signatures(raw))
    except (BuildError,ValueError,TypeError):
        signed=False
    check_read()
    return dict(same=modified==0 and len(disk)==len(hashes),signed=signed,changed=modified,
                count=len(raw),fingerprint=value.hex())


def _profile_location(profile):
    from .util import bundle_component,device_component,build_component,version_component
    cdn=profile.get('cdn')
    path=str(profile.get('path',''))
    parts=path.split('/')
    require(len(parts)==6 and parts[0]=='cdn','Проверьте источник выбранного профиля.')
    _,product,number,hardware,revision,item=parts
    device=device_component(product)
    build=build_component(number)
    board=board_component(hardware)
    version=version_component(revision)
    name=bundle_component(item)
    require(profile.get('version')==version,'Версия выбранного профиля изменилась.')
    if isinstance(cdn,dict):
        require((cdn.get('device'),cdn.get('build'),board_component(cdn.get('hardware')),
                 cdn.get('bundle'),cdn.get('version'))==(device,build,board,name,version),
                'Профиль не соответствует выбранной сборке.')
        require(profile.get('build',build)==build and profile.get('ios',cdn.get('index_ios'))==cdn.get('index_ios'),
                'Версия системы в карточке не совпадает с источником пакета.')
    return device,build,board,name,version


def for_preparation(profile):
    """Match a dynamic selection to the exact original for that model/build.

    A previous successful download alone does not provide byte-level evidence
    after a restart. Missing references are rebuilt from Apple before preparing
    a new operation. Local recovery snapshots use their own immutable digest.
    """
    from .integration import provider
    cdn=profile.get('cdn')
    if not isinstance(cdn,dict) and not str(profile.get('path','')).startswith('cdn/'):
        return None
    device,build,board,name,version=_profile_location(profile)
    p=provider()
    data=p.index_for(device,build,board)
    require(data,'Заново откройте каталог для этого устройства.')
    p._check_index(data,device,build,board,cdn.get('index_ios','') if isinstance(cdn,dict) else '')
    row=data['profiles'].get(name)
    require(isinstance(row,dict) and row.get('identifier')==profile.get('identifier')
            and row.get('version')==version and row.get('bundle',name)==name,
            'Выбранный пакет изменился. Обновите каталог.')
    value=expected(device,build,board,name)
    if value is None:
        check_read('Проверяем все файлы профиля по оригиналу Apple…')
        state=p.assess_release(data)
        require(state.get('state') in ('ready','ota','adapted','rotated'),
                'Не удалось подтвердить оригинал этой сборки. Проверьте доступ к Apple и повторите.')
        value=expected(device,build,board,name)
    require(value is not None,'Для сверки этого профиля нужно подключение к Apple.')
    return value
