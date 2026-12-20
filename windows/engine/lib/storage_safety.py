"""Local storage boundaries shared by the GUI, cache and legacy entry points."""
from __future__ import annotations

import os
from pathlib import Path
import re
import shutil
import stat
import sys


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


def regular_files(path: Path, *, max_dirs=None, invalid=OSError):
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
                    todo.append(Path(item.path))
                elif stat.S_ISREG(info.st_mode):
                    yield Path(item.path),info
                else:
                    raise invalid("Неизвестный тип файла в пакете.")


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


def json_object(raw: bytes) -> dict:
    """Parse one UTF-8 object. Duplicate keys at any depth are ambiguous."""
    import json
    import math

    def unique(pairs):
        record={}
        for key,value in pairs:
            if key in record:
                raise ValueError("Повторяющееся поле в записи")
            record[key]=value
        return record

    def number(token):
        value=float(token)
        if not math.isfinite(value):
            raise ValueError("Недопустимое число")
        return value

    parsed=json.loads(raw.decode("utf-8"), object_pairs_hook=unique,
                      parse_float=number, parse_constant=number)
    if not isinstance(parsed,dict):
        raise ValueError("Неизвестный формат записи")
    return parsed


def receipt(path: Path, limit: int = 4 << 20) -> dict:
    import json
    if not private_file(path):
        raise OSError("Не удалось проверить файл данных. Проверьте папку восстановления.")
    with path.open("rb") as handle:
        info=os.fstat(handle.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_nlink!=1 or info.st_size>limit:
            raise OSError("Неверный тип или размер файла данных.")
        raw=handle.read(info.st_size+1)
        if len(raw)!=info.st_size:
            raise OSError("Файл данных изменился во время чтения.")
    obj=json_object(raw)
    # Reject isolated surrogate code units before attempting a later rewrite.
    json.dumps(obj,ensure_ascii=False,allow_nan=False).encode("utf-8")
    return obj


def archive_path(root: Path, relative: object) -> Path:
    """Only our own versioned subdirectories may participate in a repair."""
    if not isinstance(relative,str) or not re.fullmatch(
            r"archive/(?:[0-9]+(?:\.[0-9]+)*|previous)(?:-[0-9a-f]{12})?",relative):
        raise OSError("Повреждена запись о резервной копии. Архив оставлен без изменений.")
    candidate=root/relative
    if not local_tree(candidate):
        raise OSError("Каталог резервных копий перенаправлен.")
    return candidate


def finish_save(root: Path, folder: str, checksum):
    """Resume a local publish after a power cut. Does not interact with USB."""
    if folder not in ('bundle','pending'):
        raise ValueError('Unknown generation')
    stage=root/('.ready-'+folder)
    if redirected(stage):
        raise OSError("Каталог сохранения перенаправлен.")
    if not stage.exists():
        return
    check_subtree(stage)
    final=root/folder
    metadata=root/('metadata.json' if folder=='bundle' else 'pending-metadata.json')
    payload=stage/'data'
    info=stage/'record.json'
    if (not local_tree(final) or not private_file(metadata)
            or any(p.name not in ('data','record.json') for p in stage.iterdir())
            or payload.exists()==final.exists() or info.exists()==metadata.exists()):
        raise OSError("Конфликт копий восстановления. Файлы сохранены для проверки.")
    source=payload if payload.is_dir() else final
    details=receipt(info if info.exists() else metadata)
    if (details.get('selector_sha256')!=root.name
            or details.get('bundle')!='recovery/'+root.name+'/'+folder
            or not source.is_dir() or details.get('digest')!=checksum(source)):
        raise OSError("Не удалось подтвердить содержимое резервной копии.")
    if source==payload:
        payload.rename(final)
    if info.exists():
        info.rename(metadata)
    stage.rmdir()


def package_folders(root: Path) -> list[Path]:
    """The Windows CDN root also owns indexes and update metadata. Keep both."""
    root = Path(root)
    if not local_tree(root):
        raise OSError("Путь к кешу перенаправлен. Удаление запрещено.")
    if not root.exists():
        return []
    found = []
    from carrier_cdn.tablets import supported_product
    for path in sorted(root.iterdir()):
        if not supported_product(path.name):
            continue
        if redirected(path):
            raise OSError("Каталог модели перенаправлен. Кеш не удалён.")
        if path.is_dir():
            check_subtree(path)
            found.append(path)
    return found


def discard_cache(root: Path, data_root: Path) -> int:
    """Differentiate the legacy dedicated cache from the shared Windows CDN.

    The caller obtains both roots from the platform, never from a UI value.
    Shared folders always use the stricter device-only removal below.
    """
    root=Path(root).absolute()
    data=Path(data_root).absolute()
    if not local_tree(root) or not local_tree(data) or root==root.parent or root==Path.home():
        raise OSError("Небезопасный путь кеша.")
    protected={'indexes','metadata','recovery','baselines','logs','gui-settings.json','device.lock'}
    if not root.exists():return 0
    if (root.is_relative_to(data) or data.is_relative_to(root)
            or any(p.name.casefold() in protected for p in root.iterdir())):
        return discard_packages(root)
    check_subtree(root)
    count=0
    for item in list(root.iterdir()):
        if not local_tree(item) or item.parent!=root:raise OSError("Путь к кешу изменился.")
        if item.is_dir():shutil.rmtree(item)
        elif item.is_file():item.unlink()
        else:raise OSError("Неизвестный объект в кеше.")
        count+=1
    return count


def discard_packages(root: Path) -> int:
    folders = package_folders(root)
    removed = 0
    try:
        for folder in folders:
            if folder.parent != root or not local_tree(folder):
                raise OSError("Путь к кешу изменился.")
            shutil.rmtree(folder)
            removed += 1
    except OSError as exc:
        raise OSError(f"Очистка прервана. Полностью удалено каталогов моделей — {removed}. "
                      "Обновите список кеша и проверьте свободное место и права доступа.") from exc
    return removed


def _entry_identity(root, entry):
    # The caller only enumerates <model>/<build>/<board>/<version>/*.bundle.entry.
    if (not local_tree(entry) or len(entry.relative_to(root).parts)!=5
            or not entry.resolve(strict=True).is_relative_to(root.resolve(strict=True))):
        raise OSError('Расположение пакетов изменилось. Обновите хранилище.')
    allowed={entry.name.removesuffix('.entry'),'metadata.json'}
    if any(item.name not in allowed for item in entry.iterdir()):
        raise OSError('В папке пакета есть посторонние файлы. Удаление остановлено.')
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
                if stat.S_ISDIR(info.st_mode):
                    pending.append(path)
                elif stat.S_ISREG(info.st_mode):
                    size+=info.st_size
                else:
                    raise OSError("Неизвестный тип файла в пакете.")
                signature.append((str(path.relative_to(entry)),info.st_size,info.st_mtime_ns))
    return size,entry.stat(follow_symlinks=False).st_mtime_ns,tuple(sorted(signature))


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


def selection_summary(entries):
    size=sum(item[0] for item in entries.values())
    amount=(f"{size/1e6:.1f} МБ" if size>=1e6 else
            f"{size/1e3:.1f} КБ" if size>=1e3 else f"{size} Б")
    return f"Папок пакетов — {len(entries)} · объём файлов {amount.replace('.',',')}"


def remove_selection(root, models, approved, selected=None):
    """Reject stale consent. Do not remove sibling files, indexes or ZIPs."""
    root=Path(root).absolute()
    if approved!=cache_selection(root,models,selected):
        raise OSError('Состав кеша изменился. Обновите хранилище и повторите.')
    removed=0
    try:
        for entry,stamp in approved.items():
            if _entry_identity(root,entry)!=stamp:
                raise OSError('Файлы изменились.')
            shutil.rmtree(entry)
            removed+=1
    except OSError as exc:
        raise OSError(f'Очистка прервана. Удалено папок пакетов — {removed}. Обновите хранилище.') from exc
    return removed
