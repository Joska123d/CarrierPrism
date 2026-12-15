"""Local storage boundaries shared by the GUI, cache and legacy entry points."""
from __future__ import annotations

import os
from pathlib import Path
import re
import shutil
import stat
import sys


def redirected(path: Path) -> bool:
    """Treat directory junctions like symlinks, including dangling links."""
    return path.is_symlink() or (os.name == "nt" and path.is_junction())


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


def check_subtree(path: Path):
    """Refuse redirects before starting a recursive package deletion."""
    if not local_tree(path):
        raise OSError("Кеш содержит ссылку или перенаправление. Удаление запрещено.")
    todo = [path]
    while todo:
        with os.scandir(todo.pop()) as items:
            for item in items:
                info = item.stat(follow_symlinks=False)
                if (stat.S_ISLNK(info.st_mode) or
                        getattr(info, 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
                    raise OSError("В комплекте есть ссылка. Кеш не удалён.")
                if stat.S_ISDIR(info.st_mode):
                    todo.append(Path(item.path))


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


def receipt(path: Path, limit: int = 4 << 20) -> dict:
    import json
    if not private_file(path) or path.stat().st_size>limit:
        raise OSError("Не удалось проверить файл данных. Проверьте папку восстановления.")
    obj=json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(obj,dict):
        raise ValueError("Неизвестный формат записи")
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
