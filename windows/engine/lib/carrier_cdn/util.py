import hashlib
import json
import os
import re
import tempfile
from pathlib import Path

from .errors import DynamicError, IntegrityError
from storage_safety import local_tree, redirected, json_document, private_bytes


def require(condition: object, message: str) -> None:
    if not condition:
        raise DynamicError(message)


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


class _PropertyList(dict):
    def __setitem__(self, key, value):
        if not isinstance(key, str) or key in self:
            raise ValueError("Invalid or repeated property")
        super().__setitem__(key, value)


def plist_mapping(data: bytes, limit: int, message: str) -> dict:
    """Read bounded XML or binary metadata without last-write-wins keys."""
    import plistlib
    from xml.parsers.expat import ExpatError
    try:
        if not 0 < len(data) <= limit:
            raise ValueError("Property list length outside limit")
        parsed = plistlib.loads(data, dict_type=_PropertyList)
        if not isinstance(parsed, dict):
            raise ValueError("Not a property list dictionary")
        return parsed
    except (ExpatError, plistlib.InvalidFileException, RecursionError, ValueError,
            TypeError, OverflowError, AttributeError, IndexError, KeyError) as exc:
        raise IntegrityError(message) from exc


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with Path(path).open("rb") as handle:
        # A carrier bundle normally has several very small files. A 1 MiB
        # allocation for every read and EOF check repeatedly faults fresh pages.
        # Keep the byte-for-byte SHA-256 and stream large entries as before.
        for chunk in iter(lambda: handle.read(32 << 10), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _file_id(path):
    # ctime can legitimately change during a rename on some filesystems.
    info = os.stat(path, follow_symlinks=False)
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns


def atomic_write_json(path: Path, value: object, *, mode: int = 0o600, before_replace=None,
                      inspect_staged=None, verify_moved=False) -> None:
    path = Path(path)
    if not local_tree(path):raise OSError('Redirected JSON path')
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    fd, temporary = tempfile.mkstemp(prefix=".tmp-", dir=path.parent)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            json.dump(value, handle, ensure_ascii=False, allow_nan=False, separators=(",", ":"))
            handle.flush()
            os.fsync(handle.fileno())
        os.chmod(temporary, mode)
        if verify_moved:
            staged = _file_id(temporary)
        if inspect_staged is not None:
            inspect_staged(Path(temporary))
        if before_replace is not None:
            before_replace()
        os.replace(temporary, path)
        if verify_moved and _file_id(path) != staged:
            raise OSError("Working file replaced during move")
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def read_json(path: Path, *, max_bytes: int = 32 << 20, recover_rows=False, expected_digest=None) -> object:
    path = Path(path)
    try:
        raw=private_bytes(path,max_bytes)
        if expected_digest is not None:
            require(sha256_bytes(raw)==expected_digest,"Cached release list changed")
        try:
            return json_document(raw)
        except (ValueError,RecursionError,OverflowError):
            if not recover_rows:
                raise
            return json_document(raw,recover_rows=True)
    except (OSError, ValueError, RecursionError, OverflowError) as exc:
        raise IntegrityError("Не удалось прочитать данные каталога. Обновите список через интернет.") from exc


from .tablets import supported_product
_BUILD = re.compile(r"[0-9]{1,4}[A-Z][0-9]{1,8}[a-z]?")
_SYSTEM = re.compile(r"[1-9][0-9]{0,2}(?:\.[0-9]{1,4}){0,3}")


def valid_release(version: object, build: object) -> bool:
    """Same numeric system version and Apple build grammar for UI and disk."""
    return (isinstance(version,str) and isinstance(build,str)
            and _SYSTEM.fullmatch(version) is not None and _BUILD.fullmatch(build) is not None)


_VERSION = re.compile(r"[0-9]{1,6}(?:\.[0-9]{1,6}){0,6}")
_BUNDLE = re.compile(r"[A-Za-z0-9_+-][A-Za-z0-9_.+-]{0,139}\.bundle")
_BOARD = re.compile(r"[A-Za-z][A-Za-z0-9]{1,31}")


def device_component(value: object) -> str:
    text = str(value)
    require(supported_product(text), "Invalid ProductType")
    return text


def build_component(value: object) -> str:
    require(isinstance(value,str) and _BUILD.fullmatch(value), "Invalid BuildVersion")
    return value


def version_component(value: object) -> str:
    require(isinstance(value,str) and _VERSION.fullmatch(value), "Invalid CFBundleVersion")
    return value


def bundle_component(value: object) -> str:
    require(isinstance(value,str) and _BUNDLE.fullmatch(value)
            and '..' not in value and not os.path.isreserved(value), "Invalid bundle name")
    return value


def board_component(value: object) -> str:
    text = str(value or "").strip()
    require(_BOARD.fullmatch(text), "Invalid HardwareModel")
    return text.casefold().removesuffix("ap")


def safe_child(root: Path, *parts: object) -> Path:
    root = Path(root)
    require(local_tree(root), 'Redirected root')
    root = root.resolve()
    candidate = root
    for part in parts:
        text = str(part)
        require(text not in ("", ".", "..") and "/" not in text and "\\" not in text
                and "\x00" not in text, "Unsafe path component")
        require(':' not in text and not text.endswith((' ', '.')) and not getattr(os.path,'isreserved',lambda _p: False)(text), 'Unsafe file name')
        candidate = candidate / text
        require(not redirected(candidate),'Redirected path component')
    candidate = candidate.resolve()
    require(root == candidate or root in candidate.parents, "Path escaped root")
    return candidate
