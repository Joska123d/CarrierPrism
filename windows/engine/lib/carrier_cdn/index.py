"""Metadata-only dynamic carrier index.

This module never reads or downloads a full carrier bundle.  It ranks index
rows from their override groups and optional supported-device metadata, which
is the same distinction the embedded catalog uses: common settings, exact
board overrides, or overrides for another board.
"""

import hashlib
import re
from pathlib import Path
from typing import Iterable

from tools.read_phone_carrier_state import home_plmn, virtual_network, profile_name, profile_version

from .tablets import supported_product, TABLETS
from .errors import IndexError
from .util import board_component, build_component, bundle_component, require, valid_release

FORMAT = 1
EXACT = 400
COMMON = 300
ADVISORY_MISS = 150
OTHER_BOARD = 50


def exact_score(value: object) -> bool:
    """The recommendation and update paths require an explicit board match."""
    return type(value) is int and value == EXACT


def supported_score(value: object, *, tablet=False) -> bool:
    """Only explicit compatibility results can qualify a candidate."""
    return type(value) is int and (value in (EXACT, COMMON) or
                                   (not tablet and value == ADVISORY_MISS))


def record_device_scope(meta: dict, files: dict[str, bytes]) -> None:
    """Persist only public hardware names, never conditional SIM metadata."""
    from carrier_semantics import parse_device_rules
    meta.pop('device_scope_error', None)
    meta.pop('supported_devices', None)
    if 'supported_devices.plist' in files:
        try:
            meta['supported_devices'] = sorted(parse_device_rules(files['supported_devices.plist'])[0])
        except ValueError:
            meta['device_scope_error'] = True
    elif needs_device_list(meta):
        # If the directory advertises the list, a missing member is not
        # evidence that this is a universal bundle.
        meta['device_scope_error'] = True


def needs_device_list(meta: dict) -> bool:
    """Older directories record only the file name, not the board list."""
    names = meta.get('files')
    return (isinstance(names, list) and 'supported_devices.plist' in names and
            'supported_devices' not in meta and not meta.get('device_scope_error'))


def has_legacy_scopes(data: dict) -> bool:
    return any(needs_device_list(item) for item in data.get('profiles', {}).values())


def tablet_files_match(files: dict[str, bytes], target: dict) -> bool:
    """Check board scope in the final, separately authenticated payload."""
    product = target.get('product')
    hardware = target.get('hardware')
    if (not isinstance(product, str) or product not in TABLETS or
            not isinstance(hardware, str) or hardware.casefold() != TABLETS[product][0].casefold()
            or not files.get('carrier.plist')):
        return False
    groups = []
    for name in files:
        if '/' not in name and name.startswith('overrides_') and name.endswith('.plist'):
            parts = name.removeprefix('overrides_').removesuffix('.plist').split('_')
            if not all(parts):
                return False
            groups.append(parts)
    metadata = dict(override_groups=groups)
    record_device_scope(metadata, files)
    score, _ = compatibility(metadata, target)
    return supported_score(score, tablet=True)


def _as_version(value: object) -> tuple[int, ...]:
    text = profile_version(value)
    if not text:
        return ()
    return tuple(int(part) for part in text.split("."))


def _groups(row: dict) -> list[tuple[str, ...]]:
    value = row.get("override_groups")
    if not isinstance(value, list):
        return []
    result = []
    for group in value:
        if isinstance(group, (list, tuple)):
            boards = tuple(str(item).casefold().removesuffix("ap") for item in group)
        else:
            boards = tuple(part.casefold().removesuffix("ap") for part in str(group).split("_"))
        boards = tuple(item for item in boards if item)
        if boards:
            result.append(boards)
    return result


def _supported(row: dict) -> set[str]:
    value = row.get("supported_devices")
    if not isinstance(value, list):
        return set()
    return {str(item).casefold() for item in value if isinstance(item, str)}


def compatibility(row: dict, overview: dict | None) -> tuple[int, str]:
    """Return (score, human-readable reason) without touching a bundle."""
    if not overview:
        return 100, "плата устройства не определена"
    if row.get('device_scope_error'):
        return OTHER_BOARD, "не удалось прочитать список совместимых устройств"
    hardware = overview.get("hardware", "")
    product = str(overview.get("product", ""))
    if not isinstance(hardware,str) or not re.fullmatch(r"[a-zA-Z][0-9][A-Za-z0-9]{0,30}",hardware):
        return OTHER_BOARD, "плата устройства не определена"
    board = board_component(hardware)
    groups = _groups(row)
    supported = _supported(row)
    if any(board in group for group in groups):
        return EXACT, f"точные настройки {board.upper()}"
    if groups:
        return OTHER_BOARD, "отдельные настройки есть только для других плат"
    if needs_device_list(row):
        if product.startswith('iPad'):
            return OTHER_BOARD, "обновите каталог или скачайте пакет для проверки модели iPad"
        return COMMON, "общие настройки, список моделей ещё не проверен"
    if supported and not supported.intersection({board,board+"ap",product.casefold()}):
        return ADVISORY_MISS, "общий профиль, плата не перечислена в справочном списке Apple"
    if supported:
        return COMMON, "общие настройки, устройство есть в списке Apple"
    return COMMON, "универсальные общие настройки"


_ALIAS_TABLES = ("aliases", "resolved_aliases", "numeric_aliases", "unresolved_aliases")


def _raw_alias(aliases: dict, profiles: dict, key: str) -> str | None:
    # Same bound as the IPSW and OTA readers. Never follow a filesystem path.
    for _ in range(16):
        if key in profiles:
            return key
        value = aliases.get(key)
        if not isinstance(value, str) or not 0 < len(value) <= 1024:
            break
        key = value.rsplit("/", 1)[-1]
    return None


def _alias_for(data: dict, code: str) -> str | None:
    """Resolve one network. Never choose between contradictory alias tables."""
    profiles = data.get("profiles")
    if not isinstance(profiles, dict) or any(
            name in data and not isinstance(data[name], dict) for name in _ALIAS_TABLES):
        return None
    if code in data.get("unresolved_aliases", {}):
        return None
    result = None
    for name in _ALIAS_TABLES[:3]:
        source = data.get(name)
        if not source or code not in source:
            continue
        target = _raw_alias(source, profiles, code) if name == "aliases" else source[code]
        if not isinstance(target, str) or not target.endswith(".bundle") or (result and target != result):
            return None
        result = target
    row = profiles.get(result) if result else None
    if not isinstance(row, dict) or row.get("bundle", result) != result:
        return None
    return result


def load_index(path: Path, *, header_only=False) -> dict:
    from .util import read_json

    data = read_json(Path(path), max_bytes=16 << 20)
    return validate_index(data,header_only=header_only)


def parse_index(raw: bytes) -> dict:
    """Parse the same bounded byte sequence used to validate an in-memory hit."""
    from storage_safety import json_document
    from .errors import IntegrityError
    try:
        data = json_document(raw)
    except (ValueError, RecursionError, OverflowError) as exc:
        raise IntegrityError("Не удалось прочитать данные каталога. Обновите список через интернет.") from exc
    return validate_index(data)


def validate_index(data, *, header_only=False):
    if (not isinstance(data, dict) or type(data.get("format")) is not int
            or data.get("format") != FORMAT):
        raise IndexError("Unsupported dynamic index format")
    require(supported_product(data.get("device")), "Invalid index device")
    build_component(data.get('build'))
    hardware=data.get('hardware')
    require(isinstance(hardware,str) and re.fullmatch(r'[a-z][0-9][a-z0-9]{0,30}',hardware)
            and board_component(hardware)==hardware, "Invalid index hardware")
    require(type(data.get("ios")) in (str,int,float)
            and valid_release(str(data["ios"]),data.get("build")), "Invalid index iOS")
    profiles = data.get("profiles")
    require(isinstance(profiles, dict) and profiles, "Empty dynamic index")
    require(len(profiles) <= 5000, "Dynamic index is too large")
    # CBMessage.loctable can now be checked against the exact Apple bytes.
    # Its presence alone never grants an exception to signature checking.
    if "channel" in data:
        require(data["channel"] in ("stable", "beta", "rc"), "Invalid dynamic channel")
    if 'catalogReview' in data:
        require(type(data['catalogReview']) is int and data['catalogReview'] in (0,1),"Invalid review")
    if 'recheck' in data:
        require(type(data['recheck']) is bool,"Invalid recheck")
    excluded=data.get("excluded",{})
    require(isinstance(excluded,dict) and len(excluded)<=5000, "Invalid exclusion list")
    if excluded:
        known={k.casefold() for k in profiles if isinstance(k,str)}
        for folder,reason in excluded.items():
            bundle_component(folder)
            require(folder.casefold() not in known and isinstance(reason,str) and 0<len(reason)<=128,
                    "Conflicting or malformed catalog exclusion")
            known.add(folder.casefold())
    # A legacy header may supply an OS menu item, never a package selection.
    if not header_only:
        require(len({k.casefold() for k in profiles if isinstance(k,str)})==len(profiles),
                "Ambiguous bundle directory")
        for name,row in profiles.items():
            bundle_component(name)
            require(isinstance(row,dict) and row.get('bundle',name)==name
                    and profile_name(row.get('identifier')) and profile_version(row.get('version')),
                    "Invalid profile identity")
            for label in ('name','public_name'):
                if label in row:
                    require(isinstance(row[label],str) and len(row[label])<=512,"Invalid profile label")
    return data


def entries(data: dict) -> Iterable[tuple[str, dict]]:
    profiles = data["profiles"]
    for name in sorted(profiles, key=str.casefold):
        row = profiles[name]
        if not isinstance(row, dict):
            continue
        bundle = str(row.get("bundle") or name)
        if not bundle.endswith(".bundle") or bundle.startswith("._"):
            continue
        if bundle!=name or not profile_name(row.get("identifier")):
            continue
        if not profile_version(row.get("version")):
            continue
        yield bundle, row


def _virtual_path(data: dict, bundle: str, version: str) -> str:
    return f"cdn/{data['device']}/{data['build']}/{board_component(data['hardware'])}/{version}/{bundle}"


def _selection_key(relative: str) -> str:
    return "cdn-" + hashlib.sha256(relative.encode()).hexdigest()[:12]


def selected_row(row: dict, requested=None) -> bool:
    """Return whether this is an indexed row. Reject mixed display/origin data."""
    origin = row.get("cdn")
    key = row.get("key")
    # Raw fetch descriptors do not have a list selection. They still go
    # through the ordinary cache, identity and signature validators.
    indexed = (isinstance(origin, dict) and "index_path" in origin
               or isinstance(key, str) and key.startswith("cdn-")
               or isinstance(requested, str) and requested.count("/") == 5)
    if not indexed:
        return False
    message = "Строка не соответствует выбранному пакету. Откройте каталог заново."
    require(isinstance(origin, dict) and all(isinstance(origin.get(k), str) and origin[k]
            for k in ("device", "hardware", "build", "index_ios", "bundle", "version")), message)
    path = _virtual_path(origin, origin["bundle"], origin["version"])
    require(row.get("path") == path and (requested is None or requested == path)
            and key == _selection_key(path) and profile_name(row.get("identifier"))
            and row.get("version") == origin["version"] and row.get("ios") == origin["index_ios"]
            and row.get("build") == origin["build"], message)
    return True


def make_profile(data: dict, bundle: str, row: dict, overview: dict | None) -> dict:
    version = str(row["version"])
    identifier = str(row["identifier"])
    name = str(row.get("name") or bundle.removesuffix(".bundle"))
    public = row.get("public_name")
    suffix = f" · {public}" if isinstance(public, str) and public and public.casefold() not in name.casefold() else ""
    score, reason = compatibility(row, overview)
    relative = _virtual_path(data, bundle, version)
    files = row.get("files") if isinstance(row.get("files"), list) else []
    return {
        "key": _selection_key(relative),
        "path": relative,
        "identifier": identifier,
        "version": version,
        "label": f"{name} {version}{suffix}",
        "legacy": False,
        "ios": str(data.get("ios", "")),
        "primary_release": True,
        "source_priority": 50,
        "compatibility_score": score,
        "compatibility": reason,
        "has_modem": any(str(item).endswith(".der.pri") for item in files),
        "channel": str(data.get("channel", "stable")),
        "build": str(data.get("build", "")),
        "cdn": {
            "device": data["device"],
            "build": data["build"],
            "version": version,
            "bundle": bundle,
            "index_ios": str(data.get("ios", "")),
            "hardware": board_component(data["hardware"]),
        },
    }


def profile_rows(data: dict, overview: dict | None) -> list[dict]:
    return [make_profile(data, bundle, row, overview) for bundle, row in entries(data)]


def native_bundle(data: dict, line: dict) -> str | None:
    if line.get("conflict"):
        return None
    code = home_plmn(line.get("mcc"), line.get("mnc"))
    if not code:
        return None
    special = virtual_network(line, code)
    if special and any(isinstance(data.get(name), dict) and special.key in data[name]
                       for name in _ALIAS_TABLES):
        # Older images sometimes contain only the host. A present but
        # conflicting MVNO mapping is not equivalent to an absent one.
        return special.bundle if _alias_for(data, special.key) == special.bundle else None
    return _alias_for(data, code)


def native_profile(data: dict, line: dict, overview: dict | None = None) -> dict | None:
    bundle = native_bundle(data, line)
    if bundle is None:
        return None
    row = data["profiles"].get(bundle)
    if not isinstance(row, dict):
        return None
    return make_profile(data, bundle, row, overview or line)


def native_version(data: dict, identifier: str) -> str | None:
    """A baseline is local to one identity. Directory order is irrelevant."""
    if not profile_name(identifier):
        return None
    version = None
    for folder, row in data["profiles"].items():
        if not isinstance(row, dict) or row.get("identifier") != identifier:
            continue
        current = row.get("version")
        if (row.get("bundle", folder) != folder or not folder.endswith(".bundle")
                or folder.startswith("._") or not _as_version(current)):
            raise IndexError("В каталоге повреждены сведения об исходном профиле. Обновите каталог.")
        if version is not None and current != version:
            # Returning None here could permit an unrelated offline fallback.
            raise IndexError("У исходного профиля несколько версий в одной сборке. "
                             "Проверьте модель и обновите каталог перед повтором.")
        version = current
    return version
