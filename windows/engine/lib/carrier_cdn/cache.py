"""Verified, atomic carrier-bundle cache.

Only original Apple-signed bytes are stored.  Every read re-checks the file
hashes and Apple signatures; a hash beside a mutable file is not trusted on its
own.  The layout includes device, build, hardware board, version and bundle name so board or
build variants cannot silently share an entry.
"""

import hashlib
import json
import os
import re
import shutil
import stat
import tempfile
import uuid
from pathlib import Path

from .errors import DynamicError, IntegrityError, OfflineCacheMiss, SignatureError
from .paths import ensure_private_dir
from storage_safety import local_tree, redirected, check_subtree, json_object, regular_files
from storage_safety import (PROFILE_FILE as MAX_FILE, PROFILE_COUNT as MAX_FILES,
                            PROFILE_TOTAL as MAX_TOTAL, profile_files)
from .util import require, safe_child, sha256_file, board_component, device_component, version_component

def _regular_files(root: Path):
    for path,info in regular_files(root,max_dirs=MAX_FILES,invalid=DynamicError):
        yield path,info.st_size


def _files(root: Path, *, collect: dict[str, bytes] | None = None) -> dict[str, str]:
    root = Path(root)
    require(root.is_dir() and not redirected(root), "Bundle missing")
    result = {}
    for path, info in profile_files(root,invalid=DynamicError,count=MAX_FILES,limit=MAX_TOTAL,per_file=MAX_FILE):
        size=info.st_size
        name = path.relative_to(root)
        if collect is None:
            result[str(name)] = sha256_file(path)
        else:
            with path.open("rb") as stream:
                data = stream.read(size + 1)
            require(len(data) == size, "Bundle changed during verification")
            result[str(name)] = hashlib.sha256(data).hexdigest()
            collect[name.as_posix()] = data
    require(result, "Empty bundle")
    require(len(result) <= MAX_FILES, "Too many bundle files")
    return result


def validate_bundle(path: Path, identifier: str, version: str, *, payload=None) -> dict[str, str]:
    from tools.build_selector_ipcc import inspect_bundle, is_os_junk, read_bundle, verify_apple_signatures

    path = Path(path)
    try:
        if payload is None:
            files, info = read_bundle(path)
        else:
            files, info = inspect_bundle({k: v for k, v in payload.items() if not is_os_junk(k)})
        groups = verify_apple_signatures(files)
    except OSError:
        raise
    except Exception as exc:
        raise SignatureError() from exc
    require(str(info.get("CFBundleIdentifier")) == identifier, "Bundle identifier mismatch")
    require(str(info.get("CFBundleVersion")) == version, "Bundle version mismatch")
    require(isinstance(groups, dict) and "common" in groups, "Missing common Apple signature")
    return groups


def _read_record(path: Path) -> dict:
    # Take the same bounded input for inventory, recovery and direct reads.
    # A size check followed by read_text() alone would allow unbounded growth.
    info = path.stat(follow_symlinks=False)
    if stat.S_ISLNK(info.st_mode) or getattr(info,"st_file_attributes",0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
        raise ValueError("Redirected cache record")
    if not stat.S_ISREG(info.st_mode) or info.st_size > 8 << 20:
        raise ValueError("Invalid cache record size or type")
    with path.open('rb') as handle:
        raw = handle.read(info.st_size + 1)
    if len(raw) != info.st_size:
        raise ValueError("Cache record changed during read")
    parsed = json_object(raw)
    # Older records may omit either field. A URL is a historical note only,
    # never used to open a connection, to judge provenance or to authorize a
    # rollback. Never silently reinterpret a declared future record as v1.
    version = parsed.get("format", 1)
    if type(version) is not int or version != 1:
        raise ValueError("Unsupported bundle record format")
    if parsed.get("source_url") is not None and not isinstance(parsed["source_url"], str):
        raise ValueError("Invalid bundle record source field")
    # Format 1 contains scalars, the file digest mapping and a group list.
    # The JSON decoder's recursion threshold varies with the Python runtime.
    for value in parsed.values():
        members = value.values() if isinstance(value, dict) else value if isinstance(value, list) else ()
        if any(isinstance(item, (list, dict)) for item in members):
            raise ValueError("Nested cache record")
    return parsed


def _recovery_records(base: Path, board: str, version: str) -> list[Path]:
    """Globbing silently skips unreadable directories, which would let an
    update mistake an incomplete search for permission to try older firmware.
    List only the exact device, board and version; do not follow redirects.
    """
    def directory(path):
        try:
            info = path.stat(follow_symlinks=False)
        except FileNotFoundError:
            return False
        if stat.S_ISLNK(info.st_mode) or redirected(path):
            raise IntegrityError("Redirected recovery directory")
        if not stat.S_ISDIR(info.st_mode):
            raise IntegrityError("Invalid recovery directory")
        return True

    found = []
    try:
        if not directory(base):
            return found
        for build in base.iterdir():
            if redirected(build):
                raise IntegrityError("Redirected build directory")
            if not stat.S_ISDIR(build.stat(follow_symlinks=False).st_mode):
                continue
            folder = build / board / version
            if not directory(build / board) or not directory(folder):
                continue
            for entry in folder.iterdir():
                if os.path.normcase(entry.suffix) == ".entry":
                    found.append(entry / "metadata.json")
    except OSError as exc:
        raise IntegrityError("Не удалось прочитать все каталоги для отката. Проверьте доступ к кешу.") from exc
    return found


def inspect_entry(entry: Path, device: str, build: str, board: str, version: str) -> tuple[bool, int | None]:
    identifier,size=inspect_record(entry,device,build,board,version)
    return identifier is not None,size


def inspect_record(entry: Path, device: str, build: str, board: str, version: str) -> tuple[str | None, int | None]:
    """Inventory only. Compare names to the receipt; never certify a signature
    or imply that deleting this entry would free the logical size on disk.
    """
    from tools.read_phone_carrier_state import profile_name
    bundle=entry.name.removesuffix('.entry')
    record=entry/'metadata.json'
    base=entry/bundle
    required={"carrier.plist","Info.plist",str(Path("signatures")/"common.plist")}
    files=set()
    size=0
    payload=0
    complete=True
    try:
        for i,(path,length) in enumerate(_regular_files(entry)):
            if i>MAX_FILES:
                return None,None
            size+=length
            if path==record:
                continue
            if length>MAX_FILE:
                complete=False
                continue
            try:
                name=str(path.relative_to(base))
            except ValueError:
                complete=False
                continue
            payload+=length
            if name in required and length==0:
                complete=False
            files.add(name)
        if not complete or not required<=files or payload>MAX_TOTAL:
            return None,size
    except (OSError,ValueError):
        return None,None
    try:
        data=_read_record(record)
        identity={"device":device,"build":build,"hardware":board,"version":version,"bundle":bundle}
        complete=(all(data.get(k)==v for k,v in identity.items()) and isinstance(data.get("files"),dict)
                  and files==data["files"].keys() and all(
                      type(digest) is str and re.fullmatch('[0-9a-f]{64}',digest)
                      for digest in data['files'].values()))
        if complete and (identifier:=profile_name(data.get('identifier'))):
            return identifier,size
    except (OSError,ValueError,RecursionError):
        pass
    return None,size


class BundleCache:
    def __init__(self, root: Path):
        require(local_tree(Path(root)), 'Redirected cache directory')
        self.root = ensure_private_dir(Path(root))

    def entry_dir(self, device: str, build: str, version: str, bundle: str, *, hardware: str) -> Path:
        return safe_child(self.root, device, build, board_component(hardware), version, bundle + ".entry")

    def entry(self, device: str, build: str, version: str, bundle: str, *, hardware: str) -> Path:
        # Validate all components in one walk. No cached ancestor verdict
        # can survive a volume change between two package lookups.
        return safe_child(self.root, device, build, board_component(hardware), version, bundle + ".entry", bundle)

    def metadata_path(self, device: str, build: str, version: str, bundle: str, *, hardware: str) -> Path:
        return safe_child(self.entry_dir(device, build, version, bundle, hardware=hardware), "metadata.json")

    def invalidate(self, device: str, build: str, version: str, bundle: str, *, hardware: str) -> bool:
        """Remove a damaged entry so an online fetch can repair it."""
        from storage_safety import profile_selection,remove_profiles
        target = self.entry_dir(device, build, version, bundle, hardware=hardware)
        if not target.exists() or redirected(target):
            return False
        if not target.is_dir():
            return False
        board=target.parent.parent
        try:
            listing=profile_selection(self.root,board,[target])
            remove_profiles(self.root,board,listing)
        except OSError:
            return False
        return True

    def find_identities(self, identifier: str, version: str, *,
                        device: str | None = None, hardware: str | None = None) -> list[Path]:
        """Return verified carrier identities, optionally within one exact device/board.

        UPDATE must not compare packages from other boards. A damaged matching
        scoped entry is an explicit error, not evidence that the version is absent.
        The unscoped legacy inventory keeps its existing behavior.
        """
        scoped = device is not None or hardware is not None
        if scoped and (not device or not hardware):
            raise IntegrityError("Exact device and board are required for scoped cache lookup")
        board = board_component(hardware) if scoped else None
        entry_name = identifier.removeprefix("com.apple.") + ".bundle.entry"
        if scoped:
            device = device_component(device)
            version = version_component(version)
            base = safe_child(self.root, device)
            metadata_paths = _recovery_records(base, board, version)
        else:
            metadata_paths = self.root.rglob("metadata.json")
        matches = []
        for metadata in sorted(metadata_paths):
            # Only an entry for THIS carrier can prove or contradict the
            # package's presence. Another carrier's damaged entry inside the
            # same version scope says nothing about this identity.
            matching_entry = scoped and os.path.normcase(metadata.parent.name) == os.path.normcase(entry_name)
            try:
                if not local_tree(metadata.parent):
                    raise OSError("Redirected cache directory")
                record = _read_record(metadata)
            except (OSError, ValueError, RecursionError) as exc:
                if matching_entry:
                    raise IntegrityError("Invalid metadata for the matching recovery package") from exc
                continue
            if (not isinstance(record, dict)
                    or record.get("identifier") != identifier
                    or record.get("version") != version):
                # A damaged entry for this exact carrier must fail closed: an
                # empty or mislabelled record is not evidence that the package
                # is absent.
                if matching_entry:
                    raise IntegrityError("Damaged metadata for the matching recovery package")
                continue
            fields = ("device", "build", "hardware", "bundle")
            if not all(isinstance(record.get(field), str) for field in fields):
                if matching_entry:
                    raise IntegrityError("Incomplete metadata for the matching recovery package")
                continue
            if scoped and (record["device"] != device or record["hardware"] != board
                           or metadata != self.metadata_path(device, record["build"], version,
                                                            record["bundle"], hardware=board)):
                raise IntegrityError("Recovery cache identity mismatch")
            try:
                matches.append(self.get(record["device"], record["build"], version,
                                        record["bundle"], identifier,
                                        hardware=record["hardware"]))
            except (DynamicError, OSError):
                if scoped:
                    raise
                continue
        return matches

    def find_identity(self, identifier: str, version: str) -> Path | None:
        """Find exactly one verified package by carrier identity."""
        matches = self.find_identities(identifier, version)
        return matches[0] if len(matches) == 1 else None

    def get(self, device: str, build: str, version: str, bundle: str, identifier: str, *,
            hardware: str, display: dict[str, bytes] | None = None) -> Path:
        target = self.entry(device, build, version, bundle, hardware=hardware)
        entry = target.parent
        if not entry.is_dir():
            if entry.exists():raise IntegrityError('Invalid cache entry')
            raise OfflineCacheMiss('Bundle is not cached')
        metadata = entry / 'metadata.json'
        if not target.is_dir() or not metadata.is_file():
            raise IntegrityError('Incomplete cache entry')
        try:
            record = _read_record(metadata)
        except (OSError,ValueError,RecursionError) as exc:
            raise IntegrityError("Invalid cache metadata") from exc
        if not isinstance(record, dict) or not isinstance(record.get("files"), dict):
            raise IntegrityError("Invalid cache metadata")
        expected = {
            "device": device, "build": build, "hardware": board_component(hardware), "version": version,
            "bundle": bundle, "identifier": identifier,
        }
        for key, value in expected.items():
            if record.get(key) != value:
                raise IntegrityError("Cache identity mismatch: " + key)
        # Hash and validate exactly one bounded snapshot. Reuse never extends
        # across cache lookups or to the device write operation.
        payload = {}
        try:
            hashes = _files(target, collect=payload)
        except DynamicError as exc:
            raise IntegrityError("Cached file hash mismatch") from exc
        if hashes != record.get("files"):
            raise IntegrityError("Cached file hash mismatch")
        from .origin import check
        check(device,build,hardware,bundle,hashes)
        validate_bundle(target, identifier, version, payload=payload)
        if display is not None:
            # Only top-level settings are needed for merging board overrides.
            visible = {k: v for k, v in payload.items() if k in ('carrier.plist','supported_devices.plist','carrier.ims')
                       or ('/' not in k and k.startswith('overrides_') and k.endswith('.plist'))}
            if sum(map(len, visible.values())) <= (256 << 10):
                display.update(visible)
        return target

    def put(self, source: Path, device: str, build: str, version: str,
            bundle: str, identifier: str, source_url: str, *, hardware: str) -> Path:
        source = Path(source)
        require(not redirected(source) and source.is_dir(), "Source bundle missing")
        groups = validate_bundle(source, identifier, version)
        expected = _files(source)
        from .origin import check
        check(device,build,hardware,bundle,expected)
        destination = self.entry_dir(device, build, version, bundle, hardware=hardware)
        if destination.exists():
            try:
                return self.get(device, build, version, bundle, identifier, hardware=hardware)
            except (DynamicError, IntegrityError, OfflineCacheMiss):
                # Keep the existing directory until the new data and metadata
                # have both been validated on the destination volume.
                check_subtree(destination)
        destination.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
        with tempfile.TemporaryDirectory(prefix=".stage-", dir=destination.parent) as staging:
            stage = Path(staging) / (bundle + ".entry")
            stage.mkdir(mode=0o700)
            copied = stage / bundle
            shutil.copytree(source, copied, symlinks=False)
            require(_files(copied) == expected, "Copy hash mismatch")
            validate_bundle(copied, identifier, version)
            record = {
                "format": 1,
                "device": device,
                "build": build,
                "hardware": board_component(hardware),
                "version": version,
                "bundle": bundle,
                "identifier": identifier,
                "source_url": source_url,
                "signature_groups": sorted(groups),
                "files": expected,
            }
            (stage / "metadata.json").write_text(
                json.dumps(record, ensure_ascii=False, indent=2), encoding="utf-8"
            )
            previous = None
            old_stamp = None
            if destination.exists():
                # Never replace a sound entry published while we were copying.
                try:
                    return self.get(device, build, version, bundle, identifier, hardware=hardware)
                except (DynamicError, IntegrityError, OfflineCacheMiss):
                    check_subtree(destination)
                from storage_safety import replaced_entry_stamp
                old_stamp=replaced_entry_stamp(self.root,destination,expected)
                previous = destination.parent / (".previous-" + uuid.uuid4().hex)
                destination.rename(previous)
            published = False
            try:
                stage.rename(destination)
                published = True
                result = self.get(device, build, version, bundle, identifier, hardware=hardware)
            except BaseException:
                # Preserve the old directory even if the OS refuses recovery.
                # It is deliberately outside TemporaryDirectory and is never
                # a valid lookup target while named .previous-*.
                if published:
                    check_subtree(destination)
                    destination.rename(stage)
                if previous is not None and not destination.exists():
                    previous.rename(destination)
                raise
            if previous is not None:
                from storage_safety import retire_replaced_entry
                if not retire_replaced_entry(destination,previous,old_stamp):
                    from .download_retry import preserved_copy_notice
                    preserved_copy_notice()
            return result
