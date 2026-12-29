"""Local storage boundaries shared by the GUI, cache and legacy entry points."""
from __future__ import annotations

import os
from contextlib import contextmanager
from pathlib import Path
import re
import stat
import sys



@contextmanager
def session_mutex(name, timeout_ms=0):
    """The owner is a Windows thread. Always release on the acquiring thread."""
    if os.name!='nt':
        yield 'ok'
        return
    import ctypes
    from ctypes import wintypes as w
    k=ctypes.WinDLL('kernel32',use_last_error=True)
    create=k.CreateMutexW
    create.argtypes=(w.LPVOID,w.BOOL,w.LPCWSTR)
    create.restype=w.HANDLE
    wait=k.WaitForSingleObject
    wait.argtypes=(w.HANDLE,w.DWORD)
    wait.restype=w.DWORD
    release=k.ReleaseMutex
    close=k.CloseHandle
    for func in (release,close):
        func.argtypes=(w.HANDLE,)
        func.restype=w.BOOL
    handle=create(None,False,name)
    if not handle:
        yield 'failed'
        return
    acquired=False
    try:
        outcome=wait(handle,timeout_ms)
        acquired=outcome in (0,0x80)
        yield {0:'ok', 0x80:'abandoned', 0x102:'busy'}.get(outcome, 'failed')
    finally:
        if acquired:
            release(handle)
        close(handle)


def data_lock(root: Path, scope: str, timeout_ms=1500):
    import hashlib
    name = os.path.normcase(os.path.realpath(root))
    # Keep the canonical mutex used by existing installations. Stripping
    # the explicit drive prefix is only for the lock name. Never rewrite a
    # filesystem path or treat a different Windows device as a local drive.
    if os.name=='nt' and name.startswith('\\\\?\\') and re.match(r'[a-z]:\\',name[4:]):
        name=name[4:]
    key = hashlib.sha256(os.fsencode(name)).hexdigest()
    return session_mutex('Local\\CarrierPrism.'+scope+'.'+key, timeout_ms)


def redirected(path: Path) -> bool:
    """Reject links and directory junctions, including dangling links.

    On Windows query the last component once without following it. Keep
    checking each ancestor on each call. No path verdict survives a read.
    """
    if os.name!="nt":
        return path.is_symlink()
    try:
        info=os.lstat(path)
    except (FileNotFoundError,NotADirectoryError):
        return False
    # Name-surrogate reparse tags point to another path. A cloud file
    # attribute without a name surrogate is not by itself a directory link.
    return stat.S_ISLNK(info.st_mode) or bool(getattr(info,"st_reparse_tag",0) & 0x20000000)


def local_tree(path: Path) -> bool:
    path = Path(path).absolute()
    for part in (path, *path.parents):
        if not redirected(part):
            continue
        if (sys.platform == "darwin" and str(part) in ("/var", "/tmp", "/etc")
                and part.resolve() == Path("/private") / part.name):
            continue
        return False
    return True


def regular_files(path: Path, *, max_dirs=None, invalid=OSError, folders=None):
    """Report read errors. A skipped directory could make a package look complete."""
    todo = [path]
    directories = 0
    while todo:
        current=todo.pop()
        if redirected(current):
            raise invalid("Папка пакета перенаправлена.")
        with os.scandir(current) as items:
            for item in items:
                info = item.stat(follow_symlinks=False)
                if (stat.S_ISLNK(info.st_mode) or
                        getattr(info, 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
                    raise invalid("В пакете есть ссылка или перенаправление.")
                if stat.S_ISDIR(info.st_mode):
                    directories+=1
                    if max_dirs is not None and directories>max_dirs:
                        raise invalid("Слишком много папок в пакете.")
                    if folders is not None:folders.append(Path(item.path))
                    todo.append(Path(item.path))
                elif stat.S_ISREG(info.st_mode):
                    yield Path(item.path),info
                else:
                    raise invalid("Неизвестный тип файла в пакете.")


# Same limits as a profile copied out of an Apple firmware image. These
# limits are for one profile, not an entire firmware catalogue.
PROFILE_FILE = 8 << 20
PROFILE_TOTAL = 16 << 20
PROFILE_COUNT = 4096
PROFILE_DEPTH = 16


def profile_files(root: Path, *, invalid=OSError, count=PROFILE_COUNT, limit=PROFILE_TOTAL, per_file=PROFILE_FILE, folders=None):
    root=Path(root)
    if not local_tree(root):
        raise invalid("Путь к профилю перенаправлен.")
    total=0
    for i,(path,info) in enumerate(regular_files(root,max_dirs=count,invalid=invalid,folders=folders),1):
        # Windows DirEntry.stat reports zero for st_nlink. Request the
        # non-cached file information only when it was not supplied.
        if not info.st_nlink:
            info=path.stat(follow_symlinks=False)
        if info.st_nlink!=1 or not stat.S_ISREG(info.st_mode):
            raise invalid("Файл профиля имеет несколько имён. Используйте обычную копию.")
        if len(path.relative_to(root).parts)>PROFILE_DEPTH:
            raise invalid("Неверная вложенность файлов профиля.")
        total+=info.st_size
        if not 0<=info.st_size<=per_file or i>count or total>limit:
            raise invalid("Превышен допустимый размер или состав профиля.")
        yield path,info


def check_subtree(path: Path):
    """Refuse redirects before starting a recursive package deletion."""
    if not local_tree(path):
        raise OSError("Кеш содержит ссылку или перенаправление. Удаление запрещено.")
    for _ in regular_files(path):
        pass


def private_file(path: Path) -> bool:
    """A missing file is writable. An existing one must have a single name."""
    if not local_tree(path):
        return False
    try:
        info=path.stat(follow_symlinks=False)
    except FileNotFoundError:
        return True
    except OSError:
        return False
    return stat.S_ISREG(info.st_mode) and info.st_nlink==1


def json_document(raw: bytes, *, recover_rows=False) -> object:
    """Keep the same meaning on input and on UTF-8 serialization."""
    import json
    import math

    def unique(pairs):
        record={}
        for key,value in pairs:
            if key in record:
                if recover_rows:
                    return invalid
                raise ValueError("Повторяющееся поле в записи")
            record[key]=value
        return record

    def number(token):
        value=float(token)
        if not math.isfinite(value):
            if recover_rows:
                return invalid
            raise ValueError("Недопустимое число")
        return value

    invalid=object()

    def bounded(container,depth=0):
        # Recent decoders can return documents deeper than the application
        # can compare or save. Bound recursion separately from the byte limit.
        if depth>=128:
            raise ValueError("Слишком много уровней вложенности")
        for item in container.values() if type(container) is dict else container:
            if type(item) is list or type(item) is dict:
                bounded(item,depth+1)

    parsed=json.loads(raw.decode("utf-8"), object_pairs_hook=unique,
                      parse_float=number, parse_constant=number)
    if recover_rows:
        # Last resort for an OLD firmware directory only. Never for a bundle
        # index, a downloaded response, settings or a recovery record.
        if not isinstance(parsed,list):
            raise ValueError("Ожидался список выпусков")
        kept=[]
        for row in parsed:
            if not isinstance(row,dict):
                continue
            try:
                bounded(row,1)
                json.dumps(row,ensure_ascii=False,allow_nan=False).encode("utf-8")
            except (TypeError,ValueError,RecursionError,OverflowError):
                continue
            kept.append(row)
        return kept
    if isinstance(parsed,(dict,list)):
        bounded(parsed)
    if b'\\ud' in raw or b'\\uD' in raw:
        # Refuse isolated UTF-16 halves, including escaped object keys.
        json.dumps(parsed,ensure_ascii=False,allow_nan=False).encode("utf-8")
    return parsed


def json_object(raw: bytes) -> dict:
    """Parse one UTF-8 object. Duplicate keys at any depth are ambiguous."""
    parsed=json_document(raw)
    if not isinstance(parsed,dict):
        raise ValueError("Неизвестный формат записи")
    return parsed


def _file_stamp(info) -> tuple[int,int,int,int]:
    if not stat.S_ISREG(info.st_mode) or info.st_nlink!=1:
        raise OSError("Неверный тип файла данных.")
    return info.st_size,info.st_mtime_ns,info.st_dev,info.st_ino


def private_stamp(path: Path) -> tuple[int,int,int,int]:
    """Local identity is transient. Never persist it in a portable record."""
    if not local_tree(path):
        raise OSError("Не удалось проверить файл данных. Проверьте папку восстановления.")
    return _file_stamp(path.stat(follow_symlinks=False))


def private_bytes(path: Path, limit: int) -> bytes:
    expected=private_stamp(path)
    size=expected[0]
    if not 0<=size<=limit:
        raise OSError("Неверный размер файла данных.")
    changed="Файл данных изменился во время чтения."
    try:
        with path.open("rb") as handle:
            if _file_stamp(os.fstat(handle.fileno()))!=expected:
                raise OSError(changed)
            raw=handle.read(size+1)
            if len(raw)!=size or _file_stamp(os.fstat(handle.fileno()))!=expected:
                raise OSError(changed)
        if private_stamp(path)!=expected:
            raise OSError(changed)
    except FileNotFoundError as exc:
        # A disappearing receipt must not be interpreted as a first run.
        raise OSError(changed) from exc
    return raw


RECEIPT_LIMIT = 4 << 20


def receipt_bytes(value: dict) -> bytes:
    """Validate with the actual reader before replacing the last readable file."""
    import json
    try:
        raw=(json.dumps(value,ensure_ascii=False,allow_nan=False,indent=2,sort_keys=True)+'\n').encode('utf-8')
        if len(raw)<=RECEIPT_LIMIT and json_object(raw)==value:
            return raw
    except (ValueError,TypeError,RecursionError):
        pass
    raise OSError("Не удалось подготовить запись для восстановления. Исходные данные сохранены.")


def receipt(path: Path, limit: int = RECEIPT_LIMIT) -> dict:
    import json
    obj=json_object(private_bytes(path, limit))
    # Reject isolated surrogate code units before attempting a later rewrite.
    json.dumps(obj,ensure_ascii=False,allow_nan=False).encode("utf-8")
    return obj


def recovery_generation(record: dict | None) -> str:
    """Transient snapshot of the active receipt. Absence is an explicit value."""
    import hashlib
    import json
    raw=json.dumps(record,sort_keys=True,allow_nan=False,separators=(',',':')).encode('utf-8')
    return hashlib.sha256(raw).hexdigest()


def archive_path(root: Path, relative: object) -> Path:
    """Only our own versioned subdirectories may participate in a repair."""
    if not isinstance(relative,str) or not re.fullmatch(
            r"archive/(?:[0-9]+(?:\.[0-9]+)*|previous)(?:-[0-9a-f]{12})?",relative):
        raise OSError("Повреждена запись о резервной копии. Архив оставлен без изменений.")
    candidate=root/relative
    if not local_tree(candidate):
        raise OSError("Каталог резервных копий перенаправлен.")
    return candidate


def entry_exists(path: Path) -> bool:
    """Only an absent name is missing. Do not recover through a read error."""
    try:
        path.lstat()
    except FileNotFoundError:
        return False
    return True


def finish_save(root: Path, folder: str, checksum, validate_header):
    """Resume a local publish after a power cut. Does not interact with USB."""
    if folder not in ('bundle','pending'):
        raise ValueError('Unknown generation')
    stage=root/('.ready-'+folder)
    if redirected(stage):
        raise OSError("Каталог сохранения перенаправлен.")
    if not entry_exists(stage):
        return
    if not local_tree(stage) or not stage.is_dir():
        raise OSError("Не удалось проверить каталог сохранения.")
    final=root/folder
    metadata=root/('metadata.json' if folder=='bundle' else 'pending-metadata.json')
    payload=stage/'data'
    info=stage/'record.json'
    # Recovery always moves data first and its record second. An orphaned
    # final record must never acquire a newly staged payload, even if equal.
    # The profile checksum already validates every file with size/count limits.
    sibling=root/('.ready-bundle' if folder=='pending' else '.ready-pending')
    conflict="Конфликт копий восстановления. Файлы сохранены для проверки."

    def observe():
        if (not local_tree(stage) or not local_tree(final) or not private_file(metadata)
                or redirected(payload) or not private_file(info)
                or entry_exists(sibling) or entry_exists(root/'commit-journal.json')
                or any(p.name not in ('data','record.json') for p in stage.iterdir())):
            raise OSError(conflict)
        staged_data=entry_exists(payload)
        staged_record=entry_exists(info)
        if (staged_data and not staged_record or staged_data==entry_exists(final)
                or staged_record==entry_exists(metadata)):
            raise OSError(conflict)
        owner=(payload if staged_data else final).lstat()
        return (staged_data,staged_record,(owner.st_dev,owner.st_ino),
                private_bytes(info if staged_record else metadata,RECEIPT_LIMIT))

    observed=observe()
    staged_data,staged_record,_,raw=observed
    source=payload if staged_data else final
    details=json_object(raw)
    if (details.get('selector_sha256')!=root.name
            or details.get('bundle')!='recovery/'+root.name+'/'+folder
            or not validate_header(details)
            or not source.is_dir() or details.get('digest')!=checksum(source)):
        raise OSError("Не удалось подтвердить содержимое резервной копии.")
    # A slow checksum can span a sync or a second local transaction.
    # An equal parsed dictionary (e.g. True versus 1) is insufficient.
    if observe()!=observed:
        raise OSError(conflict)
    if source==payload:
        payload.rename(final)
    if staged_record:
        info.rename(metadata)
    stage.rmdir()


def standard_cache_location():
    return not any(os.environ.get(key) for key in ('CARRIER_CDN_CACHE_ROOT','CARRIER_CDN_METADATA_ROOT',
                   'CARRIER_CDN_INDEX_ROOT','CARRIER_CDN_BUNDLE_ROOT'))


def _owned_paths(root, entry):
    """Derive membership only. A receipt can never supply an installable profile or a path to delete."""
    from carrier_cdn.util import bundle_component
    model,build,board,version,leaf=entry.relative_to(root).parts
    try:
        name=bundle_component(leaf.removesuffix('.entry'))
        raw=private_bytes(entry/'metadata.json',8<<20)
        data=json_object(raw)
        files=data.get('files')
        expected={'device':model,'build':build,'hardware':board,'version':version,'bundle':name}
        if (type(data.get('format')) is not int or data['format']!=1
                or not all(data.get(k)==v for k,v in expected.items())
                or not isinstance(files,dict) or not 1<=len(files)<=PROFILE_COUNT):
            raise ValueError()
        allowed={'metadata.json'}
        folders={name}
        for key,digest in files.items():
            path=Path(key)
            if (not key or len(key)>1024 or path.anchor or '..' in path.parts
                    or len(path.parts)>PROFILE_DEPTH or not isinstance(digest,str)
                    or not re.fullmatch('[a-f0-9]{64}',digest)):
                raise ValueError()
            local=Path(name)/path
            allowed.add(str(local))
            folders.update(str(x) for x in local.parents if x.parts)
        return allowed,folders,raw
    except (OSError,ValueError,TypeError,RecursionError) as exc:
        raise OSError('Не удалось определить состав пакета. Проверьте кеш или скачайте пакет заново.') from exc


def _entry_identity(root, entry):
    import hashlib
    # The caller only enumerates <model>/<build>/<board>/<version>/*.bundle.entry.
    if (not local_tree(entry) or len(entry.relative_to(root).parts)!=5
            or not entry.resolve(strict=True).is_relative_to(root.resolve(strict=True))):
        raise OSError('Расположение пакетов изменилось. Обновите хранилище.')
    allowed,folders,metadata=_owned_paths(root,entry)
    count=0
    size=0
    signature=[]
    pending=[entry]
    while pending:
        branch=pending.pop()
        if not local_tree(branch):
            raise OSError('Перенаправление внутри кеша.')
        with os.scandir(branch) as items:
            for item in items:
                info=item.stat(follow_symlinks=False)
                if (stat.S_ISLNK(info.st_mode) or
                        getattr(info,"st_file_attributes",0)&stat.FILE_ATTRIBUTE_REPARSE_POINT):
                    raise OSError("Перенаправление внутри пакета.")
                count+=1
                if count>8200:
                    raise OSError("Непредвиденное количество файлов в пакете.")
                path=Path(item.path)
                relative=str(path.relative_to(entry))
                content=b''
                if stat.S_ISDIR(info.st_mode):
                    # Several Apple bundles include empty localization folders.
                    # Anything inside is still checked against the exact manifest.
                    localizations=(branch.parent==entry and branch.name==entry.name.removesuffix('.entry')
                                   and re.fullmatch(r'[A-Za-z]{2,3}(?:[-_][A-Za-z0-9]{2,4}){0,2}\.lproj',item.name))
                    if relative not in folders and not localizations:
                        raise OSError('В пакете есть посторонняя папка. Удаление остановлено.')
                    pending.append(path)
                    # Windows enumeration can briefly retain the previous
                    # modification time of a directory after a sharing failure.
                    current=path.stat(follow_symlinks=False)
                    marker=(current.st_dev,current.st_ino)
                elif stat.S_ISREG(info.st_mode):
                    if relative not in allowed:
                        raise OSError('В пакете есть посторонние файлы. Удаление остановлено.')
                    size+=info.st_size
                    if info.st_size>PROFILE_FILE or size>PROFILE_TOTAL+len(metadata):
                        raise OSError('Неожиданный размер пакета. Проверьте кеш.')
                    with path.open('rb') as handle:
                        actual=os.fstat(handle.fileno())
                        if actual.st_nlink!=1 or actual.st_size!=info.st_size or not stat.S_ISREG(actual.st_mode):
                            raise OSError('Файл недоступен или имеет несколько имён.')
                        raw=handle.read(info.st_size+1)
                    if len(raw)!=info.st_size or (relative=='metadata.json' and raw!=metadata):
                        raise OSError('Состав кеша изменился. Проверьте его заново.')
                    content=hashlib.sha256(raw).digest()
                    marker=(actual.st_dev,actual.st_ino,actual.st_mtime_ns)
                else:
                    raise OSError("Неизвестный тип файла в пакете.")
                signature.append((relative,info.st_size,marker,content))
    owner=entry.stat(follow_symlinks=False)
    return size,(owner.st_dev,owner.st_ino),tuple(sorted(signature))


def cache_selection(root, models, selected=None):
    """Snapshot only known package entries. Never clear a model/board tree."""
    from carrier_cdn.tablets import supported_product
    from carrier_cdn.util import board_component
    root=Path(root).absolute()
    if not local_tree(root) or root==root.parent or root==Path.home():
        raise OSError("Небезопасный путь кеша.")
    result={}
    if not root.is_dir():
        return result
    for model,hardware in sorted(models):
        if not supported_product(model):
            continue
        model_dir=root/model
        if selected is not None and Path(selected).parent.parent!=model_dir:
            continue
        if not local_tree(model_dir):
            raise OSError("Путь к папке модели перенаправлен.")
        if not model_dir.is_dir():
            continue
        for build in model_dir.iterdir():
            if not re.fullmatch(r'[0-9]+[A-Z][0-9]+[a-z]?',build.name):
                continue
            folder=build/board_component(hardware)
            if selected is not None and folder!=Path(selected):
                continue
            if not local_tree(folder):
                raise OSError("Путь к папке сборки перенаправлен.")
            if not folder.is_dir():
                continue
            for version in folder.iterdir():
                if not re.fullmatch(r'[0-9]+(?:\.[0-9]+)*',version.name):
                    continue
                if not local_tree(version):
                    raise OSError("Путь к версии перенаправлен.")
                if not version.is_dir():
                    continue
                for entry in version.iterdir():
                    if not entry.name.endswith('.bundle.entry'):
                        continue
                    if not local_tree(entry) or not entry.is_dir():
                        raise OSError("Не удалось однозначно определить папку пакета.")
                    result[entry]=_entry_identity(root,entry)
    return result


DOWNLOAD_NOTICE="Повторная загрузка зависит от доступности файлов у Apple. Если нужна именно эта версия, сохраните копию до удаления."


def selection_summary(entries, *, profiles=False):
    size=sum(item[0] for item in entries.values())
    amount=(f"{size/1e6:.1f} МБ" if size>=1e6 else
            f"{size/1e3:.1f} КБ" if size>=1e3 else f"{size} Б")
    if profiles:
        n=len(entries)
        end=0 if 11<=n%100<=14 else n%10
        noun="профиль" if end==1 else "профиля" if 2<=end<=4 else "профилей"
        return f"{n} {noun} · {amount.replace('.',',')}"
    return f"Папок пакетов — {len(entries)} · объём файлов {amount.replace('.',',')}\n{DOWNLOAD_NOTICE}"


def remove_selection(root, models, approved, selected=None):
    """Reject stale consent. Do not remove sibling files, indexes or ZIPs."""
    root=Path(root).absolute()
    if approved!=cache_selection(root,models,selected):
        raise OSError('Состав кеша изменился. Обновите хранилище и повторите.')
    return _remove_checked(root,approved)


def profile_selection(root, board, entries):
    """Snapshot only the explicit, locally verified catalog entries of one build."""
    root=Path(root).absolute()
    board=Path(board).absolute()
    if (not local_tree(root) or not local_tree(board) or not board.is_relative_to(root)
            or len(board.relative_to(root).parts)!=3 or not board.is_dir()):
        raise OSError('Папка сборки недоступна. Проверьте кеш.')
    result={}
    for entry in entries:
        if (entry.parent.parent!=board or not re.fullmatch(r'[0-9]+(?:\.[0-9]+)*',entry.parent.name)
                or not entry.name.endswith('.bundle.entry') or not local_tree(entry)
                or not entry.is_dir() or entry in result):
            raise OSError('Не удалось однозначно определить скачанный профиль.')
        result[entry]=_entry_identity(root,entry)
    if not result:
        raise OSError('Выберите скачанные профили.')
    return result


def remove_profiles(root, board, approved):
    """Recheck the whole batch before the first removal and each entry before use."""
    root=Path(root).absolute()
    if profile_selection(root,board,approved)!=approved:
        raise OSError('Выбранные файлы изменились. Проверьте кеш и повторите.')
    return _remove_checked(root,approved)


def _remove_recorded(entry,stamp):
    """Unlink only files seen in the confirmation. Empty directories last.

    A concurrent creator must never extend the approved set. Preserve the
    receipt on interruption so that the cache can recognize a partial entry.
    """
    import hashlib
    ordered=sorted(stamp[2],key=lambda item:(item[0]=='metadata.json',-len(Path(item[0]).parts)))
    for relative,size,marker,digest in ordered:
        path=entry/relative
        if not path.is_relative_to(entry) or '..' in Path(relative).parts:
            raise OSError('Неожиданный путь внутри пакета.')
        item=path.stat(follow_symlinks=False)
        if marker[:2]!=(item.st_dev,item.st_ino):
            raise OSError('Запись в кеше изменилась после подтверждения.')
        if digest:
            if relative=='metadata.json' and any(item!=path for item in entry.iterdir()):
                raise OSError('Состав папки изменился.')
            raw=private_bytes(path,PROFILE_FILE)
            if len(raw)!=size or hashlib.sha256(raw).digest()!=digest or item.st_mtime_ns!=marker[2]:
                raise OSError('Файл изменился после подтверждения.')
            path.unlink()
        else:
            if not local_tree(path):
                raise OSError('Перенаправление внутри кеша.')
            path.rmdir()
    owner=entry.stat(follow_symlinks=False)
    if not local_tree(entry) or stamp[1]!=(owner.st_dev,owner.st_ino):
        raise OSError('Перенаправление папки пакета.')
    entry.rmdir()


def cancellation_stamp(entry):
    """Capture only the pending files just approved for cancellation."""
    import hashlib
    info=entry.stat(follow_symlinks=False)
    evidence=[]
    folders=[]
    total=0
    for f,meta in profile_files(entry,folders=folders):
        digest=hashlib.sha256(private_bytes(f,PROFILE_FILE)).digest()
        marker=meta.st_dev,meta.st_ino,meta.st_mtime_ns
        evidence.append((str(f.relative_to(entry)),meta.st_size,marker,digest))
        total+=meta.st_size
    for f in folders:
        meta=f.stat(follow_symlinks=False)
        evidence.append((str(f.relative_to(entry)),0,(meta.st_dev,meta.st_ino),b''))
    stamp=total,(info.st_dev,info.st_ino),tuple(evidence)
    _check_removal_access({entry:stamp})
    return stamp


def remove_cancelled(entry,stamp):
    if not re.fullmatch(r'\.cancel-[0-9a-f]{64}',entry.name) or not local_tree(entry):
        raise OSError('Не удалось проверить отменённую копию.')
    info=entry.stat(follow_symlinks=False)
    if (info.st_dev,info.st_ino)!=stamp[1]:
        raise OSError('Папка отменённой копии изменилась.')
    _remove_recorded(entry,stamp)


def replaced_entry_stamp(root,entry,files):
    """Only retire known files of a damaged package after verified replacement."""
    try:
        stamp=_entry_identity(Path(root).absolute(),entry)
        name=entry.name.removesuffix('.entry')
        expected={str(Path(name)/rel) for rel in files}
        if any(digest and rel!='metadata.json' and rel not in expected
               for rel,_,_,digest in stamp[2]):
            return None
        return stamp
    except (OSError,ValueError):
        return None


def retire_replaced_entry(destination,previous,stamp):
    if (stamp is None or previous.parent!=destination.parent
            or not re.fullmatch(r'\.previous-[a-f0-9]{32}',previous.name)):
        return False
    try:
        if not local_tree(previous):
            return False
        info=previous.stat(follow_symlinks=False)
        if (info.st_dev,info.st_ino)!=stamp[1]:
            return False
        _remove_recorded(previous,stamp)
        return True
    except OSError:
        return False


def _check_removal_access(approved):
    """Best-effort preflight. Never modify attributes or force a handle closed."""
    if os.name!='nt':
        return
    import ctypes
    from ctypes import wintypes as w
    lib=ctypes.WinDLL('kernel32',use_last_error=True)
    open_existing=lib.CreateFileW
    open_existing.argtypes=(w.LPCWSTR,w.DWORD,w.DWORD,w.LPVOID,w.DWORD,w.DWORD,w.HANDLE)
    open_existing.restype=w.HANDLE
    close=lib.CloseHandle
    close.argtypes=(w.HANDLE,)
    close.restype=w.BOOL
    delete_access,share_all,existing=0x10000,7,3
    no_redirect=0x00200000
    invalid=w.HANDLE(-1).value
    for entry,stamp in approved.items():
        for relative,_,_,digest in stamp[2]:
            if not digest:
                continue
            path=entry/relative
            if not path.is_relative_to(entry) or '..' in Path(relative).parts or not local_tree(path):
                raise OSError('Расположение файла изменилось.')
            if path.stat(follow_symlinks=False).st_file_attributes & stat.FILE_ATTRIBUTE_READONLY:
                raise OSError('Один из файлов доступен только для чтения.')
            # Ask for DELETE permission only. No disposition or delete-on-close.
            handle=open_existing(str(path),delete_access,share_all,None,existing,no_redirect,None)
            if handle==invalid or not handle:
                raise OSError('Файл занят или у программы нет права на удаление.')
            if not close(handle):
                raise OSError('Не удалось закончить проверку доступа к файлу.')


class ManualStateError(OSError):
    """Local download policy unavailable. Explicit transfers remain possible."""


# Keep the original format. Older releases already fail closed if they
# encounter more entries than their reader supports.
_MANUAL_LIMIT=65536
_MANUAL_BYTES=3<<20


def _manual_token(device,build,board,bundle):
    import hashlib
    data="\0".join((device,build,board,bundle)).casefold().encode("utf-8")
    return hashlib.sha256(data).hexdigest()[:32]


def automatic_allowed(exclusions,cdn):
    return _manual_token(cdn["device"],cdn["build"],cdn["hardware"],cdn["bundle"]) not in exclusions


def _manual_history(root):
    path=Path(root)/"metadata"/"manual-only.json"
    try:
        data=json_object(private_bytes(path,_MANUAL_BYTES))
        rows=data.get("excluded")
        if (set(data)!={"format","excluded"} or type(data["format"]) is not int or data["format"]!=1
                or not isinstance(rows,list) or len(rows)>_MANUAL_LIMIT or
                not all(isinstance(s,str) and re.fullmatch("[0-9a-f]{32}",s) for s in rows)):
            raise ValueError()
        return rows
    except FileNotFoundError:
        return []
    except (OSError,ValueError,RecursionError) as exc:
        raise ManualStateError("Не удалось прочитать исключения автозагрузки.") from exc


def manual_only(root):
    rows=_manual_history(root)
    if len(rows)>=_MANUAL_LIMIT:
        raise ManualStateError("Достигнут предел исключений автозагрузки. Скачивайте профили вручную.")
    return set(rows)


def remember_manual(root,removed):
    # Only a one-way tag for public firmware and package names. Never retain
    # an absolute path, user name, device session or SIM data here.
    from carrier_cdn.util import atomic_write_json
    tokens=[]
    for path in removed:
        device,build,board,_,entry=path.relative_to(root).parts
        tokens.append(_manual_token(device,build,board,entry.removesuffix(".entry")))
    if not tokens:return
    dest=Path(root)/"metadata"/"manual-only.json"
    with data_lock(root,"AutoPackages") as lock:
        if lock not in ("ok","abandoned"):
            raise ManualStateError("Список автозагрузки занят.")
        # A backup program need not share our mutex. Re-read just before
        # replacement and merge independent choices. If the file keeps
        # moving or can't be read, preserve it and report the conflict.
        class Moved(Exception):pass
        previous=[]
        for _ in range(3):
            old=_manual_history(root)
            # A saturated list disables *all* automatic transfers. Never
            # evict a prior choice to silently enable automatic downloads.
            if len(old)>=_MANUAL_LIMIT:return
            keep=list(dict.fromkeys([*old,*previous,*tokens]))[:_MANUAL_LIMIT]
            if keep==old:return
            def unchanged():
                if _manual_history(root)!=old:raise Moved()
            try:
                atomic_write_json(dest,dict(format=1,excluded=keep),before_replace=unchanged)
                return
            except Moved:
                previous=keep
        raise ManualStateError("Список исключений автозагрузки изменяется в другой программе.")


class RemovalInterrupted(OSError):
    """Public outcome built only from counts, never private I/O errors."""


def _remove_checked(root,approved):
    _check_removal_access(approved)
    removed=[]
    try:
        for entry,stamp in approved.items():
            if _entry_identity(root,entry)!=stamp:
                raise OSError('Файлы изменились.')
            _remove_recorded(entry,stamp)
            removed.append(entry)
    except OSError as exc:
        raise RemovalInterrupted(
            f'Полностью удалено с ПК · {len(removed)} из {len(approved)}. '
            'Очистка прервана. Проверьте кеш и закройте программы, занявшие файлы.') from exc
    finally:
        # Never require additional free space to delete a large cache.
        if removed:
            try:remember_manual(root,removed)
            except (ValueError,OSError) as exc:
                raise ManualStateError(
                    f'Полностью удалено с ПК · {len(removed)} из {len(approved)}. '
                    'Не удалось сохранить исключения. Проверьте кеш и отключите автозагрузку в настройках.') from exc
    return len(removed)
