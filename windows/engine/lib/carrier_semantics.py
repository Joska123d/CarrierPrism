"""Effective carrier-bundle semantics and conservative update comparison.

This module reads already-verified bundles only.  It never touches a phone.
The comparison is deliberately conservative: removal or change of a known
functional setting, or any difference under an unknown top-level key, blocks
an update; additive changes are reported but do not block.
"""
from __future__ import annotations
import base64
import datetime as _datetime
import plistlib
import re
from pathlib import Path

IGNORED_PATHS = {
    "CFBundleIdentifier", "CFBundleVersion", "CFBundleName", "CFBundleDisplayName",
    "CarrierName", "SupportedSIMs", "DerPriFileVersion",
}
KNOWN_ROOTS = {
    "apns", "IMSConfig", "TechSettings", "CarrierSettings", "DataMode", "5G", "NR",
    "VoLTE", "VoWiFi", "WiFiCalling", "IMS", "Tethering", "PersonalHotspot",
    "MMS", "APN",
}
SAFE_ADDITION_PREFIXES = (
    "AllowedServicesTypeMaskOnInternet",
    "CarrierEntitlements.",
    "PhoneAccountTransfer.",
    "PushSettings.",
    "apns[",
    "IMSConfig.VoLTE",
)
CRITICAL_TOKENS = (
    "apn", "mms", "ims", "imsconfig", "volte", "vowifi", "wifi", "calling",
    "5g", "nr", "tether", "hotspot", "datamode", "signal", "carrier",
    "techsettings", "ike", "proposal",
)


def _plain(value):
    if isinstance(value, dict):
        return {str(key): _plain(item) for key, item in sorted(value.items(), key=lambda pair: str(pair[0]))}
    if isinstance(value, (list, tuple)):
        return [_plain(item) for item in value]
    if isinstance(value, bytes):
        return {"__bytes__": base64.b64encode(value).decode("ascii")}
    if isinstance(value, _datetime.datetime):
        return {"__datetime__": value.isoformat()}
    if isinstance(value, (str, int, float, bool)) or value is None:
        return value
    return str(value)


def _merge(base, update):
    if isinstance(base, dict) and isinstance(update, dict):
        result = dict(base)
        for key, value in update.items():
            result[key] = _merge(base.get(key), value) if key in base else value
        return result
    return update


def listed_devices(bundle: Path) -> tuple[frozenset[str],bool,bool]:
    """Public board list, exact-list flag and presence of SIM-dependent rules.

    Never merge a subscriber-specific override into the general model list.
    No SIM code or identifier leaves this function.
    """
    from storage_safety import private_bytes
    try:
        raw=private_bytes(Path(bundle)/"supported_devices.plist",1<<20)
    except FileNotFoundError:
        return frozenset(),False,False
    return parse_device_rules(raw)


def parse_device_rules(raw: bytes) -> tuple[frozenset[str],bool,bool]:
    if not isinstance(raw,bytes) or len(raw)>1<<20:
        raise ValueError("Неверный размер списка устройств.")
    try:
        obj=plistlib.loads(raw)
    except Exception as exc:
        raise ValueError("Не удалось прочитать список устройств из профиля.") from exc
    if not isinstance(obj,dict):
        raise ValueError("Неверная структура списка устройств.")
    exact="SupportedDevicesExactMatch" in obj
    values=obj.get("SupportedDevicesExactMatch" if exact else "SupportedDevices",[])
    if isinstance(values,str):
        values=[values]
    if (not isinstance(values,list) or len(values)>4096 or
            any(not isinstance(item,str) or not re.fullmatch(
                r"(?:[a-zA-Z][0-9][a-zA-Z0-9]{0,30}|i(?:Phone|Pad)[0-9]{1,3},[0-9]{1,3})",item) for item in values)):
        raise ValueError("Некорректные модели в списке устройств.")
    return frozenset(values),exact,bool(obj.get("SupportedSIMOverrides"))


def _board_sources(files,hardware):
    board=str(hardware or "").casefold().removesuffix("ap")
    available=sorted(name for name in files if "/" not in name
                     and name.startswith("overrides_") and name.endswith(".plist"))
    matching=[]
    for name in available:
        members=name.removeprefix("overrides_").removesuffix(".plist").split("_")
        if board and any(board==part.casefold().removesuffix("ap") for part in members):
            matching.append(name)
    return available,matching


def _literal_ipad_entry(raw: bytes, hardware: str) -> str | None:
    """Read-only observation, never used to decide eligibility.

    Some exact iPad lists include a bare number with a suffix instead of
    a board. Preserve every complete spelling. Do not repair the short
    item, treat it as a wildcard, or relax parse_device_rules().
    """
    if not isinstance(raw,bytes) or len(raw)>1<<20:
        return None
    board=str(hardware or "").upper().removesuffix("AP")
    if not re.fullmatch(r"J[0-9]{2,4}[A-Z]?",board):
        return None
    try:
        table=plistlib.loads(raw)
    except Exception:
        return None
    if type(table) is not dict or set(table)!={"SupportedDevicesExactMatch"}:
        return None
    values=table["SupportedDevicesExactMatch"]
    if (type(values) is not list or not 2<=len(values)<=4096 or
            not all(type(v) is str and 3<=len(v)<=6 for v in values)):
        return None
    whole={v.upper() for v in values if re.fullmatch(r"[Jj][0-9]{2,4}[a-zA-Z]?",v)}
    short=sum(bool(re.fullmatch(r"[0-9]{3}[a-zA-Z]",v)) for v in values)
    if short!=1 or len(whole)+1!=len(values):
        return None
    return "literal-in" if board in whole else "literal-out"


def device_evidence(files: dict[str,bytes],hardware: str,product: str="") -> dict:
    """UI metadata only, never a compatibility score or permission to write."""
    available,matching=_board_sources(files,hardware)
    result=dict(scope="board" if matching else "other" if available else "common",
                list="none",exact=False,conditions=False)
    if "supported_devices.plist" not in files:
        return result
    try:
        values,exact,conditional=parse_device_rules(files["supported_devices.plist"])
    except ValueError:
        partial=_literal_ipad_entry(files["supported_devices.plist"],hardware)
        if partial and (not product or str(product).startswith("iPad")):
            return dict(result,list=partial,exact=True)
        result["list"]="unknown"
        return result
    board=str(hardware or "").casefold().removesuffix("ap")
    accepted={board,board+"ap",str(product or "").casefold()}
    if not values or not board:
        key="unknown"
    elif any(value.casefold() in accepted for value in values):
        key="listed"
    elif not product and any("," in value for value in values):
        key="unknown"
    else:
        key="outside"
    return dict(result,list=key,exact=exact,conditions=conditional)


def board_parameters(files: dict[str,bytes], hardware: str, *, applied=None) -> dict:
    """One deterministic view, shared by preview, package reader and comparison."""
    def read(name):
        try:
            obj=plistlib.loads(files[name])
        except Exception as exc:
            raise ValueError("Не удалось прочитать параметры профиля.") from exc
        if not isinstance(obj,dict):
            raise ValueError("Неверная структура настроек профиля.")
        return obj
    base=read("carrier.plist")
    for name in _board_sources(files,hardware)[1]:
        update=read(name)
        base=_merge(base,update)
        if applied is not None:
            applied.append(update)
    return base


def read_parameters(bundle: Path) -> dict[str,bytes]:
    """Read only regular, local, bounded parameter files."""
    from storage_safety import PROFILE_COUNT, PROFILE_FILE, PROFILE_TOTAL, private_bytes, local_tree
    import os
    bundle=Path(bundle)
    if not local_tree(bundle):
        raise OSError("Путь к профилю перенаправлен.")
    remaining=PROFILE_TOTAL
    result={}
    with os.scandir(bundle) as entries:
        for entry in entries:
            name=entry.name
            if name not in ("carrier.plist","supported_devices.plist","carrier.ims") and not (
                    name.startswith("overrides_") and name.endswith(".plist")):
                continue
            if len(result)>=PROFILE_COUNT:
                raise ValueError("Слишком много файлов настроек в одном профиле.")
            raw=private_bytes(bundle/name,min(remaining,PROFILE_FILE))
            remaining-=len(raw)
            result[name]=raw
    return result


def effective_settings(bundle: Path, hardware: str) -> dict:
    return _plain(board_parameters(read_parameters(bundle),hardware))


def _flatten(value, prefix="") -> dict[str, object]:
    if isinstance(value, dict):
        result = {}
        for key, item in value.items():
            path = f"{prefix}.{key}" if prefix else str(key)
            if path in IGNORED_PATHS:
                continue
            result.update(_flatten(item, path))
        if not result and prefix:
            # Preserve the distinction between an empty object and an absent key.
            result[prefix] = {"__empty_dict__": True}
        return result
    if isinstance(value, list):
        result = {}
        for index, item in enumerate(value):
            result.update(_flatten(item, f"{prefix}[{index}]"))
        if not result and prefix:
            result[prefix] = {"__empty_list__": True}
        return result
    return {prefix: value}


def _same_value(old, new) -> bool:
    # plist distinguishes booleans, integers and floats even where Python's
    # equality does not (True == 1).  A type change is functional.
    return type(old) is type(new) and old == new


def _additive_mask(path: str, old, new) -> bool:
    # APN type-mask bits are capability flags: adding a bit is not a
    # regression; removing any previously present bit remains blocking.
    return (path.endswith("type-mask") and isinstance(old, int) and isinstance(new, int)
            and not isinstance(old, bool) and not isinstance(new, bool)
            and (new & old) == old)


def _critical(path: str) -> bool:
    lowered = path.casefold()
    return any(token in lowered for token in CRITICAL_TOKENS)


def _known_root(path: str) -> bool:
    root = path.split(".", 1)[0].split("[", 1)[0]
    return root in KNOWN_ROOTS


def compare_effective(current: dict, candidate: dict) -> dict[str, list[str]]:
    """Return concrete changes and blockers.

    A critical/functional value may be added, but its removal or modification
    blocks.  A difference under an unknown top-level key blocks because its
    functional meaning cannot be established.  Non-critical differences are
    reported to the user and do not block.
    """
    left, right = _flatten(_plain(current)), _flatten(_plain(candidate))
    changes: list[str] = []
    blockers: list[str] = []
    for path in sorted(set(left) | set(right)):
        if path in left and path in right and _same_value(left[path], right[path]):
            continue
        if path not in right and isinstance(left.get(path), dict) and (
                "__empty_dict__" in left[path] or "__empty_list__" in left[path]):
            # An empty container may become a populated container of the SAME
            # type only.  [] -> {} or {} -> [] is a structural change and must
            # keep blocking.
            child_prefix = path + ("[" if "__empty_list__" in left[path] else ".")
            if any(other.startswith(child_prefix) for other in right):
                continue
        if path not in left:
            change = f"добавлено: {path} = {right[path]!r}"
            changes.append(change)
            # Only explicitly classified metadata/additive APN entries are
            # safe.  Any other new functional path remains a blocker.
            if any(path.startswith(prefix) for prefix in SAFE_ADDITION_PREFIXES):
                continue
            if not _known_root(path):
                blockers.append(f"неизвестное функциональное изменение: {change}")
            else:
                blockers.append(f"неклассифицированное функциональное добавление: {change}")
            continue
        if path not in right:
            change = f"удалено: {path} (было {left[path]!r})"
        else:
            change = f"изменено: {path}: {left[path]!r} → {right[path]!r}"
        changes.append(change)
        if path in right and _additive_mask(path, left[path], right[path]):
            continue
        if _critical(path) or not _known_root(path):
            blockers.append(("регрессия: " if _critical(path) else "неизвестное функциональное изменение: ") + change)
    return {"changes": changes, "blockers": blockers}


def compare_bundles(current: Path, candidate: Path, hardware: str) -> dict[str, list[str]]:
    """Compare two verified bundle directories with effective board overrides."""
    return compare_effective(effective_settings(current, hardware),
                             effective_settings(candidate, hardware))


def bundle_digest(bundle: Path) -> str:
    """Keep the original path order and byte format of saved recovery digests."""
    import hashlib
    import os
    import stat
    from storage_safety import profile_files
    bundle=Path(bundle)
    changed="Состав резервной копии изменился во время проверки."

    def identity(info):
        if not stat.S_ISREG(info.st_mode) or info.st_nlink!=1:
            raise OSError(changed)
        # Never persist platform-specific identity in the recovery receipt.
        return (info.st_size,info.st_mtime_ns,info.st_dev,info.st_ino)

    def snapshot():
        files={}
        for path,info in profile_files(bundle):
            if path in files:
                raise OSError("Неверный список файлов резервной копии.")
            files[path]=identity(info)
        if not files:
            raise OSError("Папка пакета пуста.")
        return files

    files=snapshot()
    digest=hashlib.sha256()
    for path in sorted(files):
        digest.update(path.relative_to(bundle).as_posix().encode())
        digest.update(b"\0")
        remaining=files[path][0]
        with path.open('rb') as stream:
            if identity(os.fstat(stream.fileno()))!=files[path]:
                raise OSError(changed)
            while remaining:
                data=stream.read(min(128<<10,remaining))
                if not data:
                    raise OSError(changed)
                digest.update(data)
                remaining-=len(data)
            if stream.read(1) or identity(os.fstat(stream.fileno()))!=files[path]:
                raise OSError(changed)
    if snapshot()!=files:
        raise OSError(changed)
    return digest.hexdigest()
