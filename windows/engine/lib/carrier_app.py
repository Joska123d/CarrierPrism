#!/usr/bin/env python3
"""Interactive per-line iPhone carrier profile installer."""

from __future__ import annotations

import argparse
import asyncio
import contextlib
import functools
from datetime import datetime, timezone
import hashlib
import json
import logging
import os
from pathlib import Path
import platform
import plistlib
import re
import shutil
import sys
import tempfile
import threading
import traceback
import time
import unicodedata
import uuid
import warnings
import zipfile
from storage_safety import (local_tree, redirected, check_subtree, private_file, private_bytes,
                            finish_save, archive_path, receipt as read_private_receipt)


# Two third-party diagnostics that say nothing about this program's work.
#
# urllib3 v2 warns when the interpreter is built against LibreSSL: that is the
# Apple Command Line Tools python3.9 that a local build uses (releases built by
# CI run on python.org 3.14 with OpenSSL 3 and never show it).  requests and
# urllib3 are pulled in by pymobiledevice3.utils.download_file(), the IPSW
# downloader; this program never calls it and makes no HTTPS request at all.
# Only that one message from the urllib3 module is dropped, and only as a
# warning: LibreSSL stays an unsupported urllib3 backend, and SSL errors from
# the lockdown path keep their own type and message.
#
# asyncio logs "returning true from eof_received() has no effect when using ssl"
# when a stream protocol created before a start_tls() upgrade returns True
# (asyncio/streams.py keeps _over_ssl False in that case).  asyncio itself only
# notes that the value is ignored; pymobiledevice3 triggers it when it upgrades
# a lockdown socket to TLS.
_URLLIB3_OPENSSL_WARNING = (r"urllib3 v2 only supports OpenSSL 1\.1\.1\+, "
                           r"currently the 'ssl' module is compiled with .*")
_ASYNCIO_SSL_EOF_MESSAGE = "returning true from eof_received() has no effect when using ssl"


class _DropKnownAsyncioNoise(logging.Filter):
    """Hide one informational asyncio record; every other record passes through."""

    def filter(self, record: logging.LogRecord) -> bool:
        if record.levelno != logging.WARNING or record.exc_info is not None:
            return True
        return record.getMessage() != _ASYNCIO_SSL_EOF_MESSAGE


def quiet_third_party_warnings() -> None:
    """Apply the two filters above; safe to call more than once."""
    warnings.filterwarnings("ignore", message=_URLLIB3_OPENSSL_WARNING,
                            category=Warning, module=r"urllib3$")
    asyncio_logger = logging.getLogger("asyncio")
    if not any(isinstance(item, _DropKnownAsyncioNoise) for item in asyncio_logger.filters):
        asyncio_logger.addFilter(_DropKnownAsyncioNoise())


quiet_third_party_warnings()

from pymobiledevice3 import exceptions as pmd3_exceptions
from pymobiledevice3.exceptions import ConnectionTerminatedError, PyMobileDevice3Exception

from tools.build_selector_ipcc import (
    BuildError, build_reset_payload, build_selection, make_private_dir, normalized_selector,
    read_bundle, verify_apple_signatures,
)
from tools.install_prepared_pair import (
    InstallRejectedError, InstallResultUnknownError, PreTransferConnectionError,
    RestartRefusedError, RestartResultUnknownError, check_state, inspect_package, load_manifest, package_entry_for, restart_once,
    safe_state, send_once, version_tuple, write_receipt,
)
from tools.read_phone_carrier_state import (
    DeviceAbsent, close_device, device_identity, home_plmn, network_key, profile_name, profile_version,
    read_states, virtual_network,
)
import device_reconnect as reconnect

def _cdn_integration():
    """Lazy adapter: importing the dynamic provider is not required for legacy tests."""
    try:
        from carrier_cdn import integration
    except ImportError:  # pragma: no cover - defensive import for partial installs
        return None
    return integration


PROFILE_PAGE = 15
UPSTREAM_VERSION = "7.0.1"
APP_VERSION = "8.10.0"
MIN_SUPPORTED_IOS = (18, 0)

# Waiting limits (seconds).  Module-level so the offline test-suite can shorten them.
POLL_INTERVAL = 3

class RecheckUnavailable(OSError):
    """A recheck could not read the phone; the state is not known to be wrong.

    Distinct from BuildError so the ROLLBACK unlock wait keeps waiting for its
    full budget instead of treating a transient USB outage as proof failure.
    """


class LostStateReading(OSError):
    """A state read died on its own; the phone is not known to be unchanged.

    Deliberately not a CancelledError: a cancelled operation must stay
    cancelled, while a read that broke because its socket vanished is worth
    another attempt.
    """


# A reboot drops the USB link in the middle of a state read.  Inside the read
# pymobiledevice3 raises CancelledError from its own cleanup, so the polls never
# await read_states() directly: _read_states_once() keeps that apart from the
# operation being cancelled and reports it as LostStateReading (a POLL_ERRORS
# member).  CancelledError itself is not in POLL_ERRORS on purpose.
POLL_ERRORS = (BuildError, OSError, RuntimeError, asyncio.TimeoutError,
               PyMobileDevice3Exception)
RECONNECT_TIMEOUT = 60
AFTER_SEND_TIMEOUT = 90
VERIFY_TIMEOUT = 120
REBOOT_DOWN_TIMEOUT = 60   # the phone must leave USB this soon after the restart command

PHASE_RU = {
    "checked": "проверка пройдена, нет отметки об отправке",
    "installed": "пакеты отправлены, перезагрузка не выполнена",
    "partially_installed": "отправлена только часть пакетов",
    "sent_unconfirmed": "отправка началась, нет ответа устройства",
    "send_failed": "ошибка во время отправки",
    "awaiting_manual_restart": "ожидалась ручная перезагрузка",
    "restart_requested": "перезагрузка запрошена",
    "unconfirmed_after_restart": "после перезагрузки профиль не подтвердился",
    "partially_verified": "после перезагрузки подтверждена только часть профилей",
    "restart_not_observed": "перезагрузка не обнаружена",
    "verified": "профили подтверждены при прошлой проверке",
    "verified_binding_not_saved": "устройство ответило, данные на ПК сохранены не полностью",
    "rejected": "устройство отклонило пакет",
    "not_sent_connection_failed": "передачу не удалось начать",
}

APN_HELP_RU = """Справка: APN и MMS операторов России и Беларуси
=============================================

Путь на iPhone:
  Настройки → Сотовая связь → нужная линия → Сотовая сеть передачи данных.

Раздел виден только тогда, когда активный операторский пакет разрешает ручную
правку APN. Если раздела нет, iOS не применит ручные значения: выберите пакет,
разрешающий правку, либо используйте автоматические настройки оператора.
Поля IMS/VoLTE/Wi-Fi Calling вручную не заполняются — их задаёт пакет.

МТС
  Сотовые данные / LTE / Режим модема: internet.mts.ru · пользователь mts · пароль mts
  MMS: APN mms.mts.ru · пользователь mts · пароль mts
       MMSC http://mmsc · прокси 192.168.192.192:8080 · размер 512000

МегаФон
  Сотовые данные / LTE / Режим модема: internet · имя и пароль пустые
  MMS: APN mms · пользователь mms · пароль mms
       MMSC http://mmsc:8002 · прокси 10.10.10.10:8080 · размер 307200

Yota
  Сотовые данные / LTE / Режим модема: internet.yota · имя и пароль пустые
  MMS: APN mms.yota · имя и пароль пустые
       MMSC http://mmsc:8002 · прокси 10.10.10.10:8080 · размер 307200

Билайн
  Сотовые данные / LTE / Режим модема: internet.beeline.ru
  Пользователь: beeline · пароль: beeline
  MMS: APN mms.beeline.ru · пользователь beeline · пароль beeline
       MMSC http://mms/ · прокси 192.168.94.23:8080 · размер 512000

T2 / Tele2
  Сотовые данные / LTE / Режим модема: internet.tele2.ru · имя и пароль пустые
  MMS: APN mms.tele2.ru · имя и пароль пустые
       MMSC http://mmsc.tele2.ru · прокси 193.12.40.65:8080 · размер 1048576

СберМобайл
  Сотовые данные / LTE / Режим модема: sberbank · имя и пароль пустые
  MMS: оставить автоматические значения оператора.

Ростелеком Мобайл
  Сотовые данные / LTE / Режим модема: internet.rtk.ru · имя и пароль пустые
  MMS: оставить автоматические значения оператора.

Т-Банк Мобайл
  Сотовые данные / LTE / Режим модема: tt · имя и пароль пустые
  MMS: оставить автоматические значения оператора.

ВТБ Мобайл
  Сотовые данные / LTE / Режим модема: vtb · имя и пароль пустые
  MMS: оставить автоматические значения оператора.

Газпромбанк Мобайл
  Сотовые данные / LTE / Режим модема: gpb · имя и пароль пустые
  MMS: оставить автоматические значения оператора.

Беларусь — МТС BY
  Сотовые данные / LTE / Режим модема: mts · пользователь mts · пароль mts
  MMS: APN mts · пользователь mts · пароль mts
       MMSC http://mmsc · прокси 192.168.192.168:8080 · размер 614400

Беларусь — A1
  Сотовые данные / LTE / Режим модема: internet · имя и пароль пустые
  MMS: APN mms · имя и пароль пустые
       MMSC http://mmsc · прокси 10.200.15.15:8080 · размер 307200

Беларусь — life:)
  Сотовые данные / LTE / Режим модема: internet.life.com.by · имя и пароль пустые
  MMS: APN mms.life.com.by · имя и пароль пустые
       MMSC http://mms.life.com.by/mmsc · прокси 10.10.10.20:8080 · размер 307200

Важно:
  • вводите значения латиницей, без пробелов до и после;
  • после изменения перезагрузите iPhone или включите и выключите авиарежим;
  • ручные APN хранятся отдельно для SIM и могут сохраниться после смены пакета;
  • «Сбросить настройки» внизу страницы возвращает значения активного пакета;
  • для региональных операторов и других MVNO используйте значения их поддержки:
    единых настроек для всех виртуальных операторов не существует.

Основные значения МТС, МегаФона, Yota, Билайна, T2, СберМобайла и операторов
Беларуси (МТС BY, A1, life:)) прочитаны из встроенных Apple carrier bundles. Остальные APN сверены с официальными
справочными страницами соответствующих операторов.
"""


def resource_root() -> Path:
    return Path(getattr(sys, "_MEIPASS", Path(__file__).resolve().parent))


def profiles_root() -> Path:
    if getattr(sys, "_carrier_home", None):
        return Path(sys._carrier_home)/"Profiles"
    return resource_root() / "embedded_catalog"


def state_root() -> Path:
    if getattr(sys, "_carrier_home", None):
        root=Path(sys._carrier_home)
        if not local_tree(root):raise OSError("Путь к папке Data перенаправлен.")
        make_private_dir(root)
        return root
    if os.name == "nt":
        base = Path(os.environ.get("LOCALAPPDATA") or Path.home())
    elif sys.platform == "darwin":
        base = Path.home() / "Library" / "Application Support"
    else:
        base = Path(os.environ.get("XDG_STATE_HOME") or Path.home() / ".local" / "state")
    root = base / "CarrierSelector"
    if not local_tree(root):raise OSError("Путь к данным программы перенаправлен.")
    make_private_dir(root)
    try:
        os.chmod(root, 0o700)
    except OSError:
        pass
    return root


from privacy import clean_record, export_text, scrub


def _app_bundle(path: Path) -> Path | None:
    """The macOS `.app` bundle that contains *path*, if any.

    Logs must never be written inside a signed bundle: `CarrierSelector.app` is
    sealed by its signature, and any new file there breaks the seal and may be
    unwritable.  For a frozen macOS build the program folder is therefore the
    directory next to the bundle, not `Contents/MacOS`.
    """
    for parent in path.parents:
        if parent.suffix == ".app":
            return parent
    return None


def _inside_app_bundle(path: Path) -> bool:
    """True when *path* (after resolving links) lands inside our own bundle."""
    if not getattr(sys, "frozen", False) or sys.platform != "darwin":
        return False
    bundle = _app_bundle(Path(sys.executable).resolve())
    if bundle is None:
        return False
    try:
        resolved = path.resolve()
    except OSError:
        resolved = path
    return resolved == bundle or bundle in resolved.parents


def program_root() -> Path:
    """The folder the user unpacked: next to the CarrierSelector binary
    (macOS/Linux), next to CarrierSelector.cmd (Windows) or start.py (Python).

    On macOS a frozen build lives inside `CarrierSelector.app`, so the program
    folder is the one beside the bundle.  Windows and Linux keep the executable
    folder; a plain Python run keeps the source folder.
    """
    if getattr(sys, "frozen", False):
        if getattr(sys, "_carrier_home", None):
            return state_root()
        executable = Path(sys.executable).resolve()
        if sys.platform == "darwin":
            bundle = _app_bundle(executable)
            if bundle is not None:
                return bundle.parent
        return executable.parent
    here = Path(__file__).resolve().parent
    if here.name == "app" and (here.parent / "CarrierSelector.cmd").is_file():
        return here.parent
    return here


_LOG_DIRS: dict[str, Path] = {}
_LOG_UNUSABLE: set[str] = set()


def _writable_dir(path: Path) -> bool:
    try:
        path.mkdir(parents=True, exist_ok=True)
        probe = path / f".probe-{os.getpid()}"
        probe.write_text("", encoding="utf-8")
        probe.unlink()
        return True
    except OSError:
        return False


def _appendable(path: Path) -> bool:
    """The daily file itself must accept a record: mode 0400 loses writes."""
    try:
        with path.open("a", encoding="utf-8"):
            return True
    except OSError:
        return False


def _log_name() -> str:
    return f"carrierselector-{datetime.now():%Y-%m-%d}.log"


class LogUnavailable(RuntimeError):
    """Neither the program folder nor the data folder can hold the log."""


def _safe_log_file(path: Path) -> bool:
    """Today's file must not resolve into our own signed bundle."""
    return private_file(path) and not _inside_app_bundle(path)


def _usable_log_dir(path: Path) -> bool:
    """Directory may be used: outside the bundle, writable, file appends."""
    if not local_tree(path) or _inside_app_bundle(path):
        return False
    if not _writable_dir(path):
        return False
    if not _safe_log_file(path / _log_name()):
        return False
    return _appendable(path / _log_name())


def log_dir() -> Path:
    """macOS uses Library/Logs; other platforms retain the legacy location.

    The system data folder is used only when the program folder cannot serve the
    log: a read-only image, a protected folder, a directory or today's file that
    refuses writes, or a `logs` or daily file link that resolves into the signed
    bundle.  When both places are unusable, `LogUnavailable` is raised so the
    caller reports an honest state instead of a path that would not be written.
    The decision is cached so one run cannot scatter its log between two folders.
    """
    if sys.platform == "darwin":
        preferred = Path.home() / "Library" / "Logs" / "CarrierSelector"
        key = str(preferred / _log_name())
        if any(p.is_symlink() for p in (preferred, preferred / _log_name())):
            raise LogUnavailable("Небезопасный путь ~/Library/Logs/CarrierSelector")
        if key not in _LOG_DIRS:
            if not _usable_log_dir(preferred):
                raise LogUnavailable("Нет доступа к ~/Library/Logs/CarrierSelector")
            _LOG_DIRS[key] = preferred
        return _LOG_DIRS[key]
    preferred = program_root() / "logs"
    key = str(preferred)
    cached = _LOG_DIRS.get(key)
    if cached is not None:
        return cached
    if key not in _LOG_UNUSABLE and _usable_log_dir(preferred):
        _LOG_DIRS[key] = preferred.resolve()
        return _LOG_DIRS[key]
    _LOG_UNUSABLE.add(key)
    fallback = state_root() / "logs"
    if not _usable_log_dir(fallback):
        raise LogUnavailable(
            "ни каталог программы, ни папка служебных данных не принимают запись")
    _LOG_DIRS[key] = fallback.resolve()
    return _LOG_DIRS[key]


def log_path() -> Path:
    return log_dir() / _log_name()


def log_location() -> str:
    """Absolute path of the working log; an honest note when none can be used."""
    try:
        return str(log_path())
    except Exception as exc:
        reason = str(exc) or "нет доступа"
        return f"недоступен ({reason})"


def _forget_log_dir() -> None:
    """Mark the program folder unusable so the next attempt uses the fallback."""
    if sys.platform == "darwin":
        _LOG_DIRS.pop(str(Path.home() / "Library" / "Logs" / "CarrierSelector" / _log_name()), None)
        return
    key = str(program_root() / "logs")
    _LOG_UNUSABLE.add(key)
    _LOG_DIRS.pop(key, None)


def _reset_log_dirs() -> None:
    """Drop cached decisions (tests and diagnostics only)."""
    _LOG_DIRS.clear()
    _LOG_UNUSABLE.clear()


_LOG_LOCK = threading.Lock()


def log(event: str, **fields: object) -> None:
    """Append one sanitized diagnostic line; logging must never break the app.

    If the chosen file refuses the write (for example today's log was made
    read-only after the decision was cached), one retry uses the fallback folder
    instead of silently losing the record.
    """
    try:
        record = {"time": datetime.now(timezone.utc).isoformat(timespec="seconds"),
                  "version": APP_VERSION, "event": event}
        record.update(fields)
        line = json.dumps(clean_record(record), ensure_ascii=False, allow_nan=False) + "\n"
    except Exception:
        return
    for attempt in (0, 1):
        try:
            # Один писатель на процесс: на Windows параллельные append из
            # потоков теряли записи, а журнал обязан быть полным.
            with _LOG_LOCK:
                path = log_path()
                if not _safe_log_file(path):
                    # Today's file was replaced by a link into the bundle: never write there.
                    _forget_log_dir()
                    continue
                make_private_dir(path.parent)
                with path.open("a", encoding="utf-8") as handle:
                    handle.write(line)
            return
        except Exception:
            if attempt:
                return
            _forget_log_dir()


def log_overview(overview: dict[str, object]) -> None:
    log("phone", product=overview.get("product"), hardware=overview.get("hardware"),
        ios=overview.get("version"), build=overview.get("build"),
        lines=[{
            "slot": line.get("slot"), "mcc": line.get("mcc"), "mnc": line.get("mnc"),
            "bundle": line.get("bundle_identifier"), "bundle_version": line.get("bundle_version"),
            "has_imsi": bool(line.get("imsi")), "has_iccid": bool(line.get("iccid")),
            "conflict": bool(line.get("conflict")),
        } for line in overview.get("lines", []) if isinstance(line, dict)])


def _exception_is(exc: BaseException, *names: str) -> bool:
    classes = tuple(cls for cls in (getattr(pmd3_exceptions, name, None) for name in names) if cls)
    return bool(classes) and isinstance(exc, classes)


def explain_error(exc: BaseException) -> str:
    """Turn library exceptions into an actionable Russian message."""
    from carrier_cdn.errors import SIGNATURE_GUIDANCE, SignatureError, DynamicError, IntegrityError, OfflineCacheMiss
    from tools.build_selector_ipcc import BundleSignatureError
    if isinstance(exc, (BundleSignatureError, SignatureError)):
        return SIGNATURE_GUIDANCE
    if isinstance(exc, DynamicError):
        message=str(exc).strip()
        if (re.match('[А-ЯЁа-яё]',message) and len(message)<=500 and
                message.isprintable() and '://' not in message and ':\\' not in message):
            return export_text(message)
        if isinstance(exc,OfflineCacheMiss):
            return "Пакет отсутствует в кеше. Подключитесь к интернету и скачайте его для своей сборки."
        if isinstance(exc,IntegrityError):
            return "Не удалось подтвердить целостность пакета. Сверьте его с Apple и загрузите заново."
        return "Не удалось проверить данные сборки. Выберите свою модель и получите каталог повторно."
    if _exception_is(exc, "PasswordRequiredError", "PasscodeRequiredError"):
        return "Устройство заблокировано. Разблокируйте его, не отключая кабель, и повторите."
    if _exception_is(exc, "PairingDialogResponsePendingError"):
        return ("на экране устройства появился запрос «Доверять этому компьютеру?». "
                "Нажмите «Доверять», введите код-пароль и повторите.")
    if _exception_is(exc, "UserDeniedPairingError"):
        return ("На устройстве выбрано «Не доверять». Автоматическое чтение остановлено. "
                "Можно продолжить без USB. Для новой попытки подключите устройство заново.")
    if _exception_is(exc, "NotPairedError", "NotTrustedError", "InvalidHostIDError", "FatalPairingError", "PairingError"):
        return ("Не удалось подтвердить доверие к компьютеру. Для повторной попытки переподключите кабель "
                "и проверьте запрос на разблокированном устройстве.")
    if _exception_is(exc, "ConnectionFailedToUsbmuxdError"):
        if os.name == "nt":
            return ("не запущена служба Apple Mobile Device Service. Установите приложение "
                    "Apple Devices или iTunes и перезагрузите Windows.")
        if sys.platform == "darwin":
            return "служба usbmuxd macOS недоступна. Переподключите iPhone или перезагрузите Mac."
        return ("служба usbmuxd не запущена. Установите и запустите её: "
                "sudo systemctl start usbmuxd")
    if isinstance(exc, (asyncio.TimeoutError, ConnectionTerminatedError)) or _exception_is(
            exc, "DeviceNotFoundError", "ConnectionFailedError", "MuxException"):
        return ("Устройство не ответило вовремя. Проверьте кабель, разблокируйте устройство "
                "и повторите действие.")
    if isinstance(exc, PermissionError):
        return 'Нет доступа к файлу. Проверьте права на папку данных и закройте другие программы, которые используют этот файл.'
    if isinstance(exc, OSError) and (exc.errno==28 or getattr(exc,'winerror',None)==112):
        return 'На диске недостаточно места. Освободите место и проверьте журнал перед повторной попыткой.'
    if isinstance(exc, (BuildError, RuntimeError)):
        return export_text(exc)
    return export_text(f"{type(exc).__name__}: {exc}")


def load_catalog() -> dict[str, object]:
    path = profiles_root() / "catalog.json"
    catalog = json.loads(path.read_text(encoding="utf-8"))
    if catalog.get("format") != 1:
        raise BuildError("повреждён встроенный каталог")
    return catalog


def matching_family(catalog: dict[str, object], overview: dict[str, object]) -> dict[str, object] | None:
    # Products and boards are parallel lists, not independent sets. A board
    # alone cannot select a sibling's catalog or a donor for a future model.
    from carrier_cdn.tablets import PHONE_BOARDS
    product = str(overview.get("product", ""))
    board = str(overview.get("hardware", "")).casefold()
    if not board or PHONE_BOARDS.get(product, "").casefold() != board:
        return None
    matches = []
    for family in catalog["families"]:
        products, boards = family.get("products"), family.get("hardwares")
        if not isinstance(products, list) or not isinstance(boards, list) or len(products) != len(boards):
            continue
        for model, hardware in zip(products, boards, strict=True):
            if product == model and board == str(hardware).casefold():
                matches.append(family)
    return matches[0] if len(matches) == 1 else None

def catalog_profiles(family: dict[str, object] | None) -> list[dict[str, object]]:
    if not family or not family.get("catalog_root"):
        return []
    return [dict(row) for row in _catalog_root_profiles(str(family["catalog_root"]), str(family.get("name", "")))]


@functools.lru_cache(maxsize=None)
def _catalog_root_profiles(root_name: str, family_name: str) -> tuple[dict[str, object], ...]:
    family = {"name": family_name or root_name, "catalog_root": root_name}
    root = bundle_path(root_name)
    if not root.is_dir():
        raise BuildError(f"отсутствует полный каталог {family['name']}")
    rows = []
    for directory in sorted(root.glob("*.bundle"), key=lambda path: path.name.casefold()):
        # System fallback/metadata bundles are not selectable operator profiles.
        # "._Name.bundle" AppleDouble files appear after copying through macOS.
        if (directory.stem in {"Default", "DefaultBCAM", "OtherKnown"}
                or directory.name.startswith("._") or not directory.is_dir()):
            continue
        try:
            info = plistlib.loads((directory / "Info.plist").read_bytes())
            carrier = plistlib.loads((directory / "carrier.plist").read_bytes())
        except (OSError, plistlib.InvalidFileException) as exc:
            raise BuildError(f"повреждён профиль {directory.name}") from exc
        identifier = info.get("CFBundleIdentifier")
        version = info.get("CFBundleVersion")
        if (not (directory / "carrier.plist").is_file()
                or not isinstance(identifier, str) or not identifier.startswith("com.apple.")
                or not isinstance(version, str)):
            raise BuildError(f"некорректный профиль {directory.name}")
        name = str(info.get("CFBundleName") or directory.stem)
        public_name = carrier.get("CarrierName") if isinstance(carrier, dict) else None
        suffix = (
            f" · {public_name}" if isinstance(public_name, str)
            and public_name.casefold() not in name.casefold() else ""
        )
        relative = f"{root_name}/{directory.name}"
        key_hash = hashlib.sha256(relative.encode()).hexdigest()[:12]
        rows.append({
            "key": f"catalog-{key_hash}", "path": relative,
            "identifier": identifier, "version": version,
            "label": f"{name} {version}{suffix}", "legacy": False,
        })
    return tuple(rows)


def board_short(hardware: object) -> str:
    return re.sub(r"AP$", "", str(hardware or ""), flags=re.IGNORECASE)


def _bundle_boards(directory: Path) -> tuple[frozenset[str], tuple[tuple[str, ...], ...]]:
    """(advisory supported-device list, board groups of every override file) of a bundle."""
    if not local_tree(directory) or not directory.is_dir():
        raise BuildError("Папка профиля недоступна.")
    groups=[]
    try:
        with os.scandir(directory) as entries:
            for item in entries:
                if not item.name.startswith("overrides_") or not item.name.endswith(".plist"):
                    continue
                if len(groups)>=4096 or not item.is_file(follow_symlinks=False) or not private_file(Path(item.path)):
                    raise BuildError("Не удалось проверить файлы настроек платы.")
                groups.append(tuple(item.name.removeprefix("overrides_").removesuffix(".plist").split("_")))
    except OSError as exc:
        raise BuildError("Не удалось проверить папку профиля.") from exc
    return frozenset(_supported_devices(directory)), tuple(groups)


def _supported_devices(directory: Path) -> set[str]:
    from carrier_semantics import listed_devices
    try:
        return set(listed_devices(directory)[0])
    except (OSError, ValueError) as exc:
        raise BuildError("Повреждён или недоступен список устройств профиля.") from exc


def profile_compatibility(directory: Path, overview: dict[str, object] | None) -> tuple[int, str]:
    """Use one precedence rule for both the catalog preview and local files."""
    from carrier_cdn.index import compatibility
    if not overview:
        return compatibility({},overview)
    supported,groups = _bundle_boards(directory)
    return compatibility(dict(supported_devices=list(supported),override_groups=list(groups)),overview)


def catalog_roots(catalog: dict[str, object]) -> list[str]:
    """Every full Apple set in the catalog: each family's main root plus older extra roots."""
    roots: list[str] = []
    for item in catalog["families"]:
        for root in [item.get("catalog_root", "")] + list(item.get("extra_roots", [])):
            if root and str(root) not in roots:
                roots.append(str(root))
    return roots


def _all_profile_sources(
    catalog: dict[str, object], family: dict[str, object] | None,
) -> list[dict[str, object]]:
    rows: list[dict[str, object]] = []
    preferred_root = str(family.get("catalog_root", "")) if family else ""
    if family:
        rows.extend(dict(item, source_priority=30) for item in family.get("donors", []))
    for item in catalog["families"]:
        priority = 20 if item is family else 10
        rows.extend(dict(donor, source_priority=priority) for donor in item.get("donors", []))
    seen_roots: set[str] = set()
    own_extra = [str(root) for root in family.get("extra_roots", [])] if family else []
    roots = ([preferred_root] if preferred_root else []) + own_extra
    roots.extend(catalog_roots(catalog))
    for root in roots:
        if not root or root in seen_roots:
            continue
        seen_roots.add(root)
        synthetic = {"name": root, "catalog_root": root}
        priority = 20 if root == preferred_root else 15 if root in own_extra else 10
        try:
            rows.extend(dict(row, source_priority=priority) for row in catalog_profiles(synthetic))
        except BuildError:
            # A lean 7.0 build has no embedded full sets; the dynamic provider
            # supplies those rows instead.
            continue
    original = dict(catalog["revert"])
    original.update(key="mts73-common", legacy=False, source_priority=5)
    rows.append(original)
    return rows


def _root_release(catalog: dict[str, object], root: object) -> tuple[int, ...]:
    """iOS release of a catalog root, using the longest matching prefix."""
    name = str(root or "")
    for prefix, release in sorted(catalog.get("root_ios", {}).items(),
                                  key=lambda item: len(item[0]), reverse=True):
        if name.startswith(prefix):
            return _ios_tuple(release)
    return ()


def _release_label(release: tuple[int, ...]) -> str:
    return ".".join(str(part) for part in release)


def catalog_release_for(catalog: dict[str, object], phone_ios: tuple[int, ...]) -> tuple[int, ...]:
    """Newest known catalog release that is not newer than the phone's iOS."""
    if not phone_ios:
        return ()
    known = sorted({_ios_tuple(value) for value in catalog.get("root_ios", {}).values()})
    eligible = [release for release in known if release and release <= phone_ios]
    return eligible[-1] if eligible else ()


def profile_source_ios(catalog: dict[str, object], row: dict[str, object]) -> str:
    if row.get("ios"):
        return str(row["ios"])
    path = str(row.get("path", ""))
    root_name = path.split("/")[0] if "/" in path else ""
    return _release_label(_root_release(catalog, root_name))


def profiles_for(
    catalog: dict[str, object], family: dict[str, object] | None,
    overview: dict[str, object] | None = None,
) -> list[dict[str, object]]:
    """Return the global signed catalog, preferring the best variant for this board."""
    return profile_inventory(catalog, family, overview)[0]


def profile_inventory(catalog, family, overview=None, *, strict=False):
    """Derive offered variants and raw Apple rows from one directory read.

    An explicit download request must propagate the original failure. A
    device read may still display the embedded donors after a network error.
    """
    phone_ios = _ios_tuple(overview.get("version")) if overview else ()
    release = catalog_release_for(catalog, phone_ios) if phone_ios else ()
    if phone_ios and not release:
        # Older than every known catalog set: keep only clearly older rows.
        release = phone_ios
    unique: dict[tuple[str, str], dict[str, object]] = {}
    def rank(row):
        # A current image made exclusively for a different board must not
        # displace the compatible copy of the same bundle and version.
        score = row.get("compatibility_score")
        return (is_suitable(row), bool(row.get("primary_release")),
                score if type(score) is int else 0, int(row.get("source_priority", 0)))

    def consider(row):
        identity = (str(row["identifier"]), str(row["version"]))
        current = unique.get(identity)
        if current is None or rank(row) > rank(current):
            unique[identity] = row

    # The static donors and recommendations were collected for iPhones.
    # Use only an iPad-specific index on a tablet, never a phone fallback.
    tablet = overview and str(overview.get("product", "")).startswith("iPad")
    for source in (() if tablet else _all_profile_sources(catalog, family)):
        row = dict(source)
        source_ios = profile_source_ios(catalog, row)
        row["ios"] = source_ios
        # Static rows are only proven for the catalog's declared target build;
        # an exact dynamic index is required on every other build.
        row_release = _ios_tuple(source_ios)
        if phone_ios:
            if not row_release or row_release > release:
                continue
            # Keep the established rule: 26.x catalog sets never outrank a
            # phone on 27.x. Explicit older donors remain available as tested
            # variants.
            if (row_release[0] < 27 <= release[0]
                    and not source.get("ios")):
                continue
        row["primary_release"] = bool(release and row_release == release)
        try:
            directory = bundle_path(str(row["path"]))
        except BuildError:
            continue
        if not (directory / "Info.plist").is_file():
            continue
        if not row.get("version"):
            try:
                info = plistlib.loads((directory / "Info.plist").read_bytes())
                row["version"] = str(info["CFBundleVersion"])
            except (OSError, KeyError, plistlib.InvalidFileException) as exc:
                raise BuildError(f"повреждён профиль {row['label']}") from exc
        score, compatibility = profile_compatibility(directory, overview)
        row["compatibility_score"] = score
        row["compatibility"] = compatibility
        consider(row)
    dynamic = []
    cdn = _cdn_integration()
    if strict and cdn is not None and cdn.enabled() and overview:
        dynamic = cdn.provider().profiles(overview)
    elif cdn is not None:
        dynamic = cdn.dynamic_profiles(catalog, overview)
        if not dynamic and cdn.last_error() is not None:
            log("dynamic_catalog_error", error=str(cdn.last_error()))
    for row in dynamic:
        consider(row)
    return sorted(unique.values(), key=lambda row: str(row["label"]).casefold()), dynamic


# Compatibility scores from profile_compatibility():
#   400 exact settings for this board, 300 universal (no board overrides),
#   150 common profile whose advisory device list omits the board (MTS/Beeline/
#       MegaFon; physically confirmed to apply), 50 settings only for OTHER
#   boards (e.g. Vodafone_ro 73.0 built for iPhone 15 offered to iPhone 17).
#   The unsuitable score is the LOWEST on purpose: when two variants of the same
#   bundle/version exist, a suitable one must always win the de-duplication.
UNSUITABLE_SCORE = 50


def is_suitable(profile: dict[str, object]) -> bool:
    from carrier_cdn.index import supported_score
    return supported_score(profile.get("compatibility_score"))


def _offer_rank(profile: dict[str, object]) -> tuple[int, int, tuple[int, ...], int]:
    primary = 1 if profile.get("primary_release") else 0
    try:
        version = version_tuple(profile.get("version"))
    except BuildError:
        version = ()
    curated = 0 if str(profile.get("key", "")).startswith("catalog-") else 1
    return primary, int(profile.get("compatibility_score", 0)), version, curated


def offered_profiles(profiles: list[dict[str, object]]) -> list[dict[str, object]]:
    """Per operator: the newest suitable version (the one the current iOS
    firmware ships, e.g. 73.x for iOS 27.2.1), plus an older curated (tested)
    variant when there is one.  Unsuitable variants are hidden."""
    best: dict[str, dict[str, object]] = {}
    tested: dict[tuple[str, str], dict[str, object]] = {}
    for profile in profiles:
        if not is_suitable(profile):
            continue
        identifier = str(profile.get("identifier", ""))
        if identifier not in best or _offer_rank(profile) > _offer_rank(best[identifier]):
            best[identifier] = profile
        if not str(profile.get("key", "")).startswith("catalog-"):
            tested.setdefault((identifier, str(profile.get("version", ""))), profile)
    rows = list(best.values())
    for (identifier, version), profile in tested.items():
        if str(best[identifier].get("version", "")) != version:
            rows.append(profile)
    return sorted(rows, key=_offer_sort_key)


def _offer_sort_key(row: dict[str, object]) -> tuple[str, tuple[int, ...], str]:
    """Operators by name; within one operator the newest version first
    (Telia_dk 73.0, 68.0, 62.0), so the list reads top-down from new to old."""
    name = str(row.get("identifier", "")).removeprefix("com.apple.").casefold()
    try:
        version = tuple(-part for part in version_tuple(row.get("version")))
    except BuildError:
        version = ()
    return name, version, str(row.get("key", ""))


BINDING_FILE = "bindings"
BINDING_PENDING = "pending"    # we started a send; the outcome is not confirmed
BINDING_BOUND = "bound"        # our package was accepted by iOS
BINDING_UNBOUND = "unbound"    # the iPhone log confirmed the binding was deleted
# Квитанция проверки: наблюдённый iPhone профиль этой SIM, записанный ДО
# публикации bound. Если публикация не удалась, порог проверки не теряется.
VERIFIED_SUFFIX = ".verified.json"
VERIFIED_PHASE = "verified_binding_pending"


def binding_path(state: dict[str, object]) -> Path:
    return state_root() / BINDING_FILE / f"{selector_digest(state)}.json"


def evidence_path(state: dict[str, object]) -> Path:
    """Квитанция проверки этой SIM: отдельный файл, а не поле статуса."""
    return state_root() / BINDING_FILE / f"{selector_digest(state)}{VERIFIED_SUFFIX}"


# Блокировка устройства живёт в tools/device_lock.py: её использует и это
# приложение, и отдельные инструменты, которые тоже меняют телефон.
from tools.device_lock import (  # noqa: E402  (после определения BuildError)
    DEVICE_LOCK_FILE, DeviceBusyError, _lock_exclusive, _unlock,
    busy_message as _device_busy_message, device_lock_path, device_operation_lock,
    lock_held as device_lock_held, serialized_device_operation,
)


class BindingRecordError(BuildError):
    """A binding record for this SIM exists but cannot be used.

    Absence of a record is a known state and keeps the rule of 6.5.1.  An
    unreadable, unparsable or inconsistent record is a DIFFERENT state: the
    authoritative ledger of this SIM can no longer answer whether a package of
    ours is bound, so a lower version must not be allowed on a guess.
    """


def _evidence_unreadable_message(reason: str) -> str:
    return (f"Файл проверки профиля этой SIM {reason}. "
            "Проверьте доступ к Data и сохраните её копию. "
            "До выяснения результата предыдущей установки не меняйте профиль. "
            "Чтобы обратиться за помощью, в журнале нажмите «Скопировать сводку».")


def _binding_unreadable_message(reason: str) -> str:
    return (f"Файл состояния привязки этой SIM {reason}. "
            "Проверьте доступ к папке Data и сохраните её копию. "
            "Оставьте записи на месте. Для обращения за помощью "
            "в журнале нажмите «Скопировать сводку».")


def _binding_json(path, message):
    try:
        return read_private_receipt(path)
    except FileNotFoundError:
        return None
    except OSError:
        raise BindingRecordError(message("не читается")) from None
    except (ValueError,RecursionError):
        raise BindingRecordError(message("повреждён")) from None


def load_binding(state: dict[str, object]) -> dict[str, object] | None:
    """Binding state of THIS SIM, or None when no record exists.

    Kept apart from the immutable original-profile record: the baseline answers
    "what to return to" for menu item 7, the binding answers "is a user package
    bound to the SIM now".  Mixing them made a return rewrite the rollback data.

    An existing record that cannot be read raises ``BindingRecordError``
    instead of returning None: ``None`` means "this SIM was never seen by 6.5.2"
    and opens the legacy permissive path, which an unreadable file must not do.
    The selector digest is part of the file name, so a record carrying another
    digest is corruption, not information about a different SIM.
    """
    data = _binding_json(binding_path(state),_binding_unreadable_message)
    if data is None:
        return None
    if data.get("selector_sha256") != selector_digest(state):
        raise BindingRecordError(_binding_unreadable_message("не соответствует этой SIM"))
    # Older receipts can lack a schema or attempt. An explicitly malformed
    # value must never have the same meaning as a missing legacy field.
    if (type(data.get("format",1)) is not int or data.get("format",1)!=1 or
            ("attempt" in data and (not isinstance(data["attempt"],str) or not data["attempt"].strip())) or
            ("reason" in data and not isinstance(data["reason"],str)) or
            ("device_proof" in data and (not isinstance(data["device_proof"],str)
                or not re.fullmatch('[a-f0-9]{64}',data["device_proof"]))) or
            any(key in data and not _identity_ok(data[key]) for key in ("identity","live_before"))):
        raise BindingRecordError(_binding_unreadable_message("повреждён"))
    if data.get("status") not in (BINDING_PENDING, BINDING_BOUND, BINDING_UNBOUND):
        raise BindingRecordError(_binding_unreadable_message("содержит неизвестное состояние"))
    return data


def _write_binding_record(state: dict[str, object], record: dict[str, object]) -> bool:
    path = binding_path(state)
    if not private_file(path):
        return False
    try:
        make_private_dir(path.parent)
        write_receipt(path, record)
    except OSError:
        return False
    return True


def clear_binding(state: dict[str, object]) -> None:
    with contextlib.suppress(OSError):
        path=binding_path(state)
        if private_file(path):
            path.unlink(missing_ok=True)


def _new_attempt() -> str:
    """Идентификатор попытки: случайный, поэтому не повторяется никогда.

    Счётчик, сброшенный в 1 после подтверждённого сброса, мог бы совпасть со
    старой квитанцией проверки, удаление которой не удалось. Случайный токен
    такой возможности не даёт, а монотонность проверять не нужно.
    """
    return uuid.uuid4().hex


def _identity_ok(value: object) -> bool:
    """Apply the same rules to a saved observation and to a live USB reply."""
    return bool(isinstance(value, dict) and profile_name(value.get("bundle_identifier"))
                and profile_version(value.get("bundle_version")))


def _send_failure_message(after_send: bool, action: str) -> str:
    """Разный текст: до отправки телефон цел, после — уже изменён."""
    if not after_send:
        return f"{action}; установка не начата, телефон не изменён"
    return (
        f"{action}. Профиль на устройстве уже изменён. Не отправляйте пакет повторно. "
        "Проверьте свободное место и доступ к папке Data. Снова прочитайте устройство "
        "по USB через пункт 4. До проверки записей не устанавливайте более старые версии."
    )


def save_binding(state: dict[str, object], status: str, identity: dict[str, object] | None = None,
                 live_before: dict[str, object] | None = None, reason: str = "",
                 required: bool = False, attempt: str | None = None,
                 after_send: bool = False, device: dict[str, object] | None = None,
                 *, snapshot: dict | None = None) -> bool:
    """Publish the binding state of this SIM.

    ``identity`` is the package we sent (declared, then the observed profile
    once iOS confirms it); ``live_before`` is the profile that was active when
    the send started, so an unknown outcome protects both versions.

    ``attempt`` links every record of one installation attempt.  A new value is
    generated for ``pending``/``unbound`` records (so an old verified receipt
    can never match a later attempt), and ``bound`` inherits the attempt of the
    record it completes.

    ``required=True`` is for a record the caller cannot continue without: the
    write is re-read and compared field by field (selector, status, attempt,
    identity, live_before), because a matching status alone would not prove
    that the intended attempt and profile were persisted.  ``after_send`` keeps
    the message truthful: after the phone was changed it must never say that
    nothing was sent.
    """
    digest = selector_digest(state)
    if attempt is None:
        if status == BINDING_BOUND:
            try:
                attempt = str((load_binding(state) or {}).get("attempt") or "") or _new_attempt()
            except BindingRecordError:
                attempt = _new_attempt()  # an unreadable predecessor cannot link
        else:
            attempt = _new_attempt()
    record: dict[str, object] = {"format": 1, "selector_sha256": digest,
                                 "status": status, "changed_utc": _now(),
                                 "attempt": attempt}
    if identity is not None:
        record["identity"] = _identity(identity)
    if live_before is not None:
        record["live_before"] = _identity(live_before)
    # Link the record to one physical iPhone (UDID/model/board hash only).
    # A RESET record must never authorize a skip on another phone.
    proof = device_proof(device) if isinstance(device, dict) else ""
    if proof:
        record["device_proof"] = proof
    if reason:
        record["reason"] = reason
    if not _write_binding_record(state, record):
        if required:
            raise BuildError(_send_failure_message(
                after_send, "не удалось сохранить состояние привязки SIM в папке состояния"))
        log("binding", status=status, reason=f"{reason} (не сохранено)")
        return False
    if required:
        try:
            stored = load_binding(state) or {}
        except BindingRecordError:
            stored = {}  # the record we just wrote is unreadable: not a success
        # Older records may lack fields, but a write we just issued has a
        # known shape. A different reason or extra proof changes its meaning.
        if stored != record:
            raise BuildError(_send_failure_message(
                after_send,
                "запись состояния привязки SIM не подтвердилась после сохранения"))
        if snapshot is not None:
            snapshot.update(stored)
    log("binding", status=status, reason=reason,
        identity=f"{record.get('identity', {}).get('bundle_identifier', '')} "
                 f"{record.get('identity', {}).get('bundle_version', '')}".strip())
    return True


def load_verified_evidence(state: dict[str, object]) -> dict[str, object] | None:
    """Квитанция наблюдения этой SIM или None, если её ещё нет.

    Отсутствие файла — известное состояние: проверка ещё не подтверждала
    профиль. Существующий, но нечитаемый или неполный файл — другое состояние:
    в нём записан наблюдённый профиль, который защищает от более старой версии,
    поэтому он не может молча превратиться в «квитанции нет».
    """
    data = _binding_json(evidence_path(state),_evidence_unreadable_message)
    if data is None:
        return None
    valid = (type(data.get("format")) is int and data["format"]==1
             and data.get("selector_sha256") == selector_digest(state)
             and isinstance(data.get("attempt"), str) and bool(data["attempt"].strip())
             and str(data.get("phase")) == VERIFIED_PHASE
             and _identity_ok(data.get("observed")))
    if not valid:
        raise BindingRecordError(_evidence_unreadable_message("не соответствует этой SIM"))
    return data


def record_verified_evidence(state: dict[str, object], observed: dict[str, object],
                             attempt: str | None = None, *, snapshot: dict | None = None) -> str:
    """Записывает наблюдённый профиль этой SIM ДО публикации bound.

    Возвращает идентификатор попытки, к которой привязана квитанция. Только
    этот путь создаёт квитанцию: она означает, что iPhone действительно
    показал профиль после перезагрузки, а не что живой профиль совпал с
    объявленным. Сбой записи — честная ошибка после отправки: телефон уже
    изменён, и следующий запуск не сможет опереться на не сохранённое
    наблюдение.
    """
    if not _identity_ok(observed):
        raise BuildError("наблюдённый профиль SIM не содержит идентификатор и версию")
    if attempt is None:
        attempt = str((load_binding(state) or {}).get("attempt") or "")
    if not attempt:
        raise BuildError("для наблюдённого профиля SIM нет записи попытки установки")
    path = evidence_path(state)
    if not private_file(path):
        raise BuildError(_evidence_unreadable_message("недоступен для записи"))
    record = {"format": 1, "selector_sha256": selector_digest(state),
              "attempt": attempt, "observed": _identity(observed),
              "phase": VERIFIED_PHASE, "observed_utc": _now()}
    try:
        make_private_dir(path.parent)
        write_receipt(path, record)
    except OSError:
        raise BuildError(_send_failure_message(
            True,"Не удалось сохранить результат проверки этой SIM")) from None
    try:
        stored = load_verified_evidence(state) or {}
    except BindingRecordError:
        stored = {}
    if stored != record:
        raise BuildError(_send_failure_message(
            True,"Сохранённые данные проверки этой SIM не совпадают с полученными"))
    if snapshot is not None:
        snapshot.update(stored)
    log("binding", status="verified-evidence", reason="install-verified",
        identity=f"{record['observed']['bundle_identifier']} "
                 f"{record['observed']['bundle_version']}")
    return attempt


def discard_verified_evidence(state: dict[str, object], *, expected=None) -> None:
    """Квитанция израсходована: bound сохранён или привязка подтверждённо снята."""
    with contextlib.suppress(OSError,BindingRecordError):
        path=evidence_path(state)
        if private_file(path) and (expected is None or load_verified_evidence(state)==expected):
            path.unlink(missing_ok=True)


def _verified_threshold(previous: dict[str, object] | None,
                        state: dict[str, object] | None) -> dict[str, object] | None:
    """The observation the previous attempt itself recorded, if it still matches.

    A receipt belongs to one attempt, and a new pending record replaces that
    attempt token.  Carrying the observation forward is therefore a different
    thing from accepting a stale receipt: the receipt is read here, while the
    old token is still current, and only its version is copied into the new
    record's ``live_before``.  Without this a new uncertain attempt would launder
    the higher threshold the previous attempt had already proven (pending 73 +
    verified 74 -> new pending 73 -> a lower request would be allowed).
    """
    if not previous or state is None:
        return None
    attempt = str(previous.get("attempt") or "")
    if not attempt:
        return None
    evidence = load_verified_evidence(state)
    if evidence is None or str(evidence.get("attempt") or "") != attempt:
        return None
    observed = evidence.get("observed")
    return observed if _identity_ok(observed) else None


def _protected_predecessor(previous: dict[str, object] | None,
                           live: dict[str, object] | None,
                           state: dict[str, object] | None = None) -> dict[str, object] | None:
    """The highest package the previous record and the fresh reading justify.

    Only a recorded package counts, never the live profile of an unknown or
    unbound SIM: that profile is the built-in one, and treating its version as
    a package would block the very installation the program exists to perform.
    When the previous record is ``bound``, the live profile is included as well:
    the SIM is known to carry a package, so an uncertain send must not lower the
    threshold below what it already protected (recorded 73.0, live 74.0 stays
    74.0).  A ``pending`` predecessor is carried forward together with the
    profile its own attempt verified, if that receipt still matches.
    """
    if not previous:
        return None
    status = str(previous.get("status"))
    if status not in (BINDING_BOUND, BINDING_PENDING):
        return None
    candidates = [row for row in (previous.get("identity"), previous.get("live_before"))
                  if isinstance(row, dict) and str(row.get("bundle_version", ""))]
    if status == BINDING_BOUND and isinstance(live, dict) and str(live.get("bundle_version", "")):
        candidates.append(live)
    if status == BINDING_PENDING:
        verified = _verified_threshold(previous, state)
        if verified is not None:
            candidates.append(verified)
    if not candidates:
        return None
    ordered = []
    for row in candidates:
        try:
            ordered.append((version_tuple(row.get("bundle_version")), row))
        except BuildError:
            continue  # an unreadable candidate must not erase a valid one
    return max(ordered, key=lambda pair: pair[0])[1] if ordered else candidates[0]


def restore_binding(state: dict[str, object], previous: dict[str, object] | None, *, attempt: str,
                    expected: dict | None = None) -> bool:
    """Undo only our own pending write after the transfer provably did not start."""
    try:
        current=load_binding(state)
        if current==previous:
            return True
        if (attempt and current and (expected is None or current==expected) and current.get("attempt")==attempt and
                current.get("status")==BINDING_PENDING):
            if previous is None:
                clear_binding(state)
            elif previous.get("selector_sha256")==selector_digest(state):
                _write_binding_record(state,previous)
            if load_binding(state)==previous:
                return True
    except (OSError, BindingRecordError):
        pass
    # Do not let an inaccessible file hide the first error or prevent cleanup
    # of another SIM. Never discard newer, confirmed or unreadable records.
    with contextlib.suppress(Exception):
        print(f"{slot_label(state.get('slot'))} · отправка не началась. Не удалось подтвердить "
              "прежнее состояние привязки. Сохраните папку Data и перечитайте устройство по USB.")
    return False


def _binding_steps(state: dict[str, object]) -> str:
    read="Сначала перечитайте устройство по USB через пункт 4. Само чтение ограничение не снимает. "
    product=str(state.get("product") or "")
    if product.startswith("iPhone"):
        return (read+"Если хотите снять привязку, проверьте выбранную SIM и условия "
                "сброса через пункт 3. Система заново выберет профиль. "
                "Для продолжения нужен подтверждённый результат.")
    if product.startswith("iPad"):
        return (read+"Сброс привязки на iPad недоступен. Сохраните папку Data. "
                "Для обращения за помощью в журнале нажмите «Скопировать сводку».")
    return read+"Проверьте модель и сохраните папку Data. В журнале доступна сводка для обращения за помощью."


def unresolved_attempt_message(state: dict[str, object], label: object,
                               binding: dict[str, object]) -> str:
    """Отказ отправлять новый пакет, пока исход прошлой попытки не решён."""
    if str(binding.get("reason", "")).startswith("reset"):
        return (
            f"На {slot_label(state.get('slot'))} не подтверждён результат прошлого сброса. "
            f"Неизвестно, удалён ли пакет. Новая отправка {label} не начата. "+_binding_steps(state)
        )
    identity = binding.get("identity") if isinstance(binding.get("identity"), dict) else {}
    sent = (f"{carrier_name(identity)} {identity.get('bundle_version')}".strip()
            if identity else "пакет")
    current = carrier_name(state) + " " + str(state.get("bundle_version") or "")
    return (
        f"На {slot_label(state.get('slot'))} не подтверждена прошлая установка {sent}. "
        f"Сейчас виден {current.strip()}. Даже если название совпадает, привязка не подтверждена. "
        f"Новая отправка {label} не начата. Повтор может удалить привязку. "+_binding_steps(state)
    )


def unresolved_binding(state: dict[str, object]) -> dict[str, object] | None:
    """The pending record that still blocks a package send, or None.

    Durable verified evidence is one of the permitted resolutions: it means the
    actual verification path saw our package on the phone, so the outcome of
    that attempt is known and only its threshold is carried on.  Everything else
    that is pending stays unresolved — equality of the live profile with the
    declared identity proves nothing about origin.
    """
    binding = load_binding(state)
    if binding is None or str(binding.get("status")) != BINDING_PENDING:
        return None
    if _verified_threshold(binding, state) is not None:
        return None
    return binding


def has_unresolved_attempt(state: dict[str, object]) -> bool:
    """Read-only predicate for callers that need the state without a message."""
    return unresolved_binding(state) is not None


def refuse_unresolved_attempt(state: dict[str, object], label: object) -> None:
    """Durable unresolved intent blocks every new package send, without exceptions.

    A ``pending`` record is the durable trace of an attempt whose outcome was
    never proven: the send may have reached the iPhone, and no receipt or
    ``bound`` record resolves it.  Equality of the live profile with the
    declared identity is not proof of origin, so it cannot clear this state,
    and the RETRY confirmation (the same payload) must not either.  Only the
    permitted resolutions clear it: durable verified evidence, a verified
    ``bound`` record, a provable no-send restoration of the predecessor, or a
    confirmed RESET that records ``unbound``.  An unreadable record or receipt
    stays fail-closed through ``BindingRecordError``.
    """
    binding = unresolved_binding(state)
    if binding is None:
        return
    raise BuildError(unresolved_attempt_message(state, label, binding))


def binding_verdict(state: dict[str, object]) -> tuple[str, dict[str, object]]:
    """What the recorded binding state says about a lower version.

    Answers, never a guess:
      ("allow", {}) — the iPhone log confirmed the deletion of this SIM's
        package; nothing was sent afterwards, so the SIM runs its own profile;
      ("unknown", {}) — no record for this SIM: the caller keeps the rule of
        6.5.1 unchanged;
      ("guard", info) — a package of ours may be active (``pending``: a send
        started and its outcome is unknown) or is known to be installed.  The
        guard protects the HIGHEST version it can justify: the sent package,
        the profile that was live before the send and the live profile now.
        Metadata that no longer matches is not proof of removal — only a
        confirmed reset is.

    An existing but unreadable record raises ``BindingRecordError``: the caller
    must refuse rather than fall back to the permissive legacy rule.
    """
    binding = load_binding(state)
    if binding is None:
        return "unknown", {}
    status = str(binding.get("status"))
    if status == BINDING_UNBOUND:
        return "allow", {}
    sent = binding.get("identity") if isinstance(binding.get("identity"), dict) else None
    live_before = binding.get("live_before") if isinstance(binding.get("live_before"), dict) else None
    live = {"bundle_identifier": str(state.get("bundle_identifier", "")),
            "bundle_version": str(state.get("bundle_version", ""))}
    known: list[dict[str, object]] = [row for row in (sent, live_before) if isinstance(row, dict)]
    if status == BINDING_PENDING:
        # Публикация bound могла не сохраниться, хотя iPhone уже показал
        # профиль. Квитанция этой же попытки — единственное доказательство
        # такого наблюдения, поэтому её порог участвует в проверке. Никакого
        # вывода о происхождении профиля из равенства здесь нет: квитанцию
        # пишет только проверка после перезагрузки.
        evidence = load_verified_evidence(state)
        attempt = str(binding.get("attempt") or "")
        if evidence is not None and attempt and str(evidence.get("attempt") or "") == attempt:
            observed = evidence.get("observed")
            if _identity_ok(observed):
                known.append(observed)
    if status == BINDING_BOUND:
        # A confirmed package plus a live profile that no longer matches it:
        # the difference may be drift or another package, so the higher of the
        # two is protected.  For "pending" the live profile is not added: the
        # only versions we know to be packages are the recorded ones, and an
        # unconfirmed send must not turn the built-in profile into a package.
        known.append(live)
    versions = [str(row["bundle_version"]) for row in known if str(row.get("bundle_version", ""))]
    matches_live = bool(sent) and str(sent.get("bundle_identifier")) == live["bundle_identifier"] \
        and str(sent.get("bundle_version")) == live["bundle_version"]
    return "guard", {"status": status, "identity": sent, "live": live,
                     "versions": versions, "matches_live": matches_live}


def refuse_downgrade_over_own_package(state: dict[str, object], identifier: object,
                                      version: object, label: object) -> None:
    """iOS keeps one user carrier bundle per SIM.  If a user package is active
    and a LOWER version arrives for the same SIM, CommCenter deletes the new
    package and falls back to the built-in profile (iOS log on iPhone 15 Pro /
    27.0.1: "Versions in the plist files (73.0, 68.0) ... kNoChange" followed by
    "Deleting Bundle").  Refuse before sending and explain the working order.

    The binding record is authoritative when it exists.  Without it the rule of
    6.5.1 is kept unchanged: a live profile whose name differs from the saved
    original is treated as somebody's package (safe side).  A confirmed return
    (menu item 3) records "unbound", so a return no longer blocks a lower
    version, and the immutable original profile is never rewritten here.
    """
    verdict, info = binding_verdict(state)
    if verdict == "allow":
        return
    if verdict == "unknown":
        original = load_baseline(state)
        if original is None:
            return  # 6.5.1 behaviour: nothing is known about this SIM
        if str(state.get("bundle_identifier", "")) == str(original.get("bundle_identifier")):
            return  # the SIM's own (built-in) carrier is active: any version is accepted
        try:
            lower = version_tuple(version) < version_tuple(state.get("bundle_version"))
        except BuildError:
            return
        if not lower:
            return
        raise BuildError(_downgrade_message(state,{"live":state,"matches_live":True},label))
    protected = []
    for value in info.get("versions") or []:
        try:
            protected.append(version_tuple(value))
        except BuildError:
            continue  # one unreadable candidate must not erase a valid one
    try:
        wanted = version_tuple(version)
    except BuildError:
        raise BuildError(
            f"версия {label} не читается, поэтому сравнить её с уже установленным "
            "пакетом нельзя; установка не начата, телефон не изменён"
        ) from None
    if not protected:
        raise BuildError(_unverifiable_binding_message(state, label))
    if wanted < max(protected):
        raise BuildError(_downgrade_message(state, info, label))


def _unverifiable_binding_message(state: dict[str, object], label: object) -> str:
    """The ledger knows a package exists, but no version of it can be read."""
    return (
        f"На {slot_label(state.get('slot'))} не удалось прочитать версию ранее отправленного "
        f"пакета. Сравнить её с {label} нельзя. Установка не начата. "+_binding_steps(state)
    )


def _downgrade_message(state: dict[str, object], info: dict[str, object], label: object) -> str:
    """Explain a refusal that comes from the binding record, without guessing."""
    slot = slot_label(state.get("slot"))
    live = info.get("live") if isinstance(info.get("live"), dict) else {}
    identity = info.get("identity") if isinstance(info.get("identity"), dict) else {}
    live_name, live_version = carrier_name(state), str(live.get("bundle_version", ""))
    if info.get("matches_live"):
        return (
            f"На {slot} сейчас активен {live_name} {live_version}. У {label} более старая версия. "
            "Система может отклонить её и выбрать встроенный профиль. "
            "Пакет не отправлен. "+_binding_steps(state)
        )
    recorded_name = str(identity.get("bundle_identifier", "")).removeprefix("com.apple.")
    return (
        f"На {slot} ранее отправляли {recorded_name} {identity.get('bundle_version', '')}. "
        f"Сейчас виден {live_name} {live_version}. Привязка не подтверждена. "
        f"Более старая версия {label} не отправлена. "+_binding_steps(state)
    )


def require_model(overview: dict[str, object], *, read_only: bool = False) -> None:
    from carrier_cdn.tablets import PHONE_BOARDS, TABLETS
    product = str(overview.get("product", ""))
    if product.startswith("iPad"):
        if product not in TABLETS:
            raise BuildError("Нужен поддерживаемый iPad Wi-Fi + Cellular с iPadOS 18 или новее. Модели без модема не поддерживаются.")
        if str(overview.get("hardware", "")).casefold() != TABLETS[product][0].casefold():
            raise BuildError("Плата не соответствует модели iPad. Подбор пакетов остановлен.")
        if _full_ios_tuple(overview.get("version")) < (18, 0):
            raise BuildError("Для этого iPad нужна iPadOS 18 или новее.")
    elif product in PHONE_BOARDS:
        if str(overview.get("hardware", "")).casefold() != PHONE_BOARDS[product].casefold():
            raise BuildError("Плата не соответствует модели iPhone. Переподключите устройство и обновите данные.")
    elif not read_only or not re.fullmatch(r"iPhone[0-9]{1,3},[0-9]{1,3}", product):
        raise BuildError("Для этой модели пока нет проверенных данных о плате. Подбор и запись профилей недоступны.")
    if not str(overview.get("hardware", "")).strip() or not product.strip():
        raise BuildError("Устройство не сообщило модель и плату. Установка недоступна.")


def require_suitable(profile: dict[str, object], phone: dict[str, object]) -> None:
    """Mandatory gate: never send a package without settings for this iPhone's board."""
    require_model(phone)
    require_profile_installable(profile, phone)
    if not profile.get("path"):
        if str(phone.get("product", "")).startswith("iPad"):
            raise BuildError("Для iPad нужен исходный файл профиля своей версии iPadOS.")
        return  # a rollback package prepared earlier for this same SIM
    score, _ = profile_compatibility(bundle_path(str(profile["path"])), phone)
    from carrier_cdn.index import supported_score
    if not supported_score(score, tablet=str(phone.get("product", "")).startswith("iPad")):
        raise BuildError(
            f"Для «{profile.get('label')}» не подтверждена совместимость с вашим устройством. "
            "Выберите профиль с настройками для своей модели."
        )


def normalized_search(value: object) -> str:
    text = unicodedata.normalize("NFKD", str(value)).casefold()
    text = "".join(character if character.isalnum() else " " for character in text)
    return " ".join(text.split())


def profile_matches_query(profile: dict[str, object], query: str) -> bool:
    wanted = normalized_search(query).split()
    haystack = normalized_search(
        f"{profile.get('label', '')} {profile.get('identifier', '')}"
    )
    return all(token in haystack for token in wanted)


def bundle_path(relative: str) -> Path:
    if str(relative).startswith("cdn/"):
        cdn = _cdn_integration()
        if cdn is None:
            raise BuildError("динамический провайдер недоступен")
        try:
            return cdn.dynamic_bundle(str(relative))
        except Exception as exc:
            raise BuildError(f"не удалось получить оригинальный пакет: {exc}") from exc
    if str(relative).startswith("recovery/"):
        root = (state_root() / "recovery").resolve()
        source=state_root()/relative
        if not local_tree(source):
            raise BuildError("путь восстановления перенаправлен")
        path = source.resolve()
        if root not in path.parents:
            raise BuildError("недопустимый путь пакета восстановления")
        return path
    location=profiles_root()/relative
    if not local_tree(location):
        raise BuildError("путь встроенного профиля перенаправлен")
    path = location.resolve()
    root = profiles_root().resolve()
    if root not in path.parents:
        raise BuildError("недопустимый путь встроенного пакета")
    return path


def audit_entry(entry: dict[str, object]) -> str:
    files, info = read_bundle(bundle_path(str(entry["path"])))
    if info.get("CFBundleIdentifier") != entry["identifier"]:
        raise BuildError("имя встроенного профиля не совпадает")
    verify_apple_signatures(files)
    return str(info["CFBundleVersion"])


def selector_digest(state: dict[str, object]) -> str:
    value = normalized_selector(str(state.get("imsi", "")), str(state.get("iccid", "")))
    return hashlib.sha256(value.encode("utf-8")).hexdigest()


def device_proof(state: dict[str, object]) -> str:
    """Stable hash linking a durable record to one physical iPhone.

    Version 2 recovery receipts store the proof instead of the UDID. Older
    receipts may contain the original identity. Version/build are excluded so
    a confirmed RESET stays valid after an iOS upgrade on the same phone.
    """
    fields = device_identity(state, stable=True)
    if not fields:
        return ""
    material = "\0".join(fields)
    return hashlib.sha256(material.encode("utf-8")).hexdigest()


def baseline_path(state: dict[str, object]) -> Path:
    path=state_root()/"baselines"/f"{selector_digest(state)}.json"
    if not private_file(path):
        raise BuildError("не удалось проверить сохранённые сведения о SIM")
    return path


def valid_original_identity(value: object) -> bool:
    return _identity_ok(value)


def _receipt_pairs(receipt: dict) -> list:
    """Three parallel arrays must describe the same one or two original lines."""
    before,desired=receipt.get('before'),receipt.get('desired')
    if isinstance(before,dict):
        before=[before]
    if isinstance(desired,dict):
        desired=[desired]
    if not isinstance(before,list) or not isinstance(desired,list) or len(before)!=len(desired) or len(before) not in (1,2):
        return []
    ids=[None]*len(before)
    if 'selector_hashes' in receipt:
        ids=receipt['selector_hashes']
        if (not isinstance(ids,list) or len(ids)!=len(before)
                or not all(isinstance(item,str) and re.fullmatch('[0-9a-f]{64}',item) for item in ids)
                or len(set(ids))!=len(ids)):
            return []
    seen=set()
    pairs=[]
    for old,new,digest in zip(before,desired,ids,strict=True):
        if not _identity_ok(old) or not _identity_ok(new):
            return []
        slots=[item['slot'] for item in (old,new) if 'slot' in item]
        if slots:
            if any(slot not in ('kOne','kTwo') for slot in slots) or len(set(slots))!=1 or slots[0] in seen:
                return []
            seen.add(slots[0])
        pairs.append((old,new,digest))
    return pairs


def _legacy_manifests(root: Path):
    """Support old preparation folders, never use a downloaded file as history."""
    excluded={'cdn','profiles','originals','logs','bindings','recovery','baselines','indexes','metadata'}
    for folder,dirs,files in os.walk(root,followlinks=False):
        current=Path(folder)
        dirs[:]=[name for name in dirs if not (current==root and name.casefold() in excluded)
                 and not redirected(current/name)]
        for name in files:
            if name.casefold()=='manifest.json':
                yield current/name


def _legacy_evidence(root: Path,digest: str):
    evidence: dict[tuple[str, str], list[tuple[float, dict[str, object]]]] = {}
    for manifest_path in _legacy_manifests(root):
        try:
            manifest = read_private_receipt(manifest_path)
            changed=manifest_path.stat().st_mtime
        except (OSError, ValueError, RecursionError):
            continue
        if manifest.get("selector_sha256") != digest:
            continue
        prepared = manifest.get("prepared_from")
        prepared = prepared if isinstance(prepared, dict) else {}
        if not isinstance(manifest.get("packages"),list):
            continue
        for package in manifest["packages"]:
            if not isinstance(package, dict) or package.get("role") != "forward":
                continue
            key = (str(package.get("bundle_identifier", "")), str(package.get("bundle_version", "")))
            evidence.setdefault(key, []).append((changed, prepared))
    return evidence


def recover_legacy_baseline(state: dict[str, object], *, exact_only: bool = False) -> dict[str, object] | None:
    """A direct SIM match never needs an expensive preparation-folder walk."""
    digest = selector_digest(state)
    root=state_root()
    evidence=None

    found: list[dict[str, object]] = []
    receipt_paths = list(root.glob("*-install-result.json"))
    receipt_paths.extend(root.glob("*-switch-result.json"))
    loaded = []
    for path in set(receipt_paths):
        try:
            receipt = read_private_receipt(path)
        except (OSError, ValueError, RecursionError):
            continue
        if isinstance(receipt, dict):
            loaded.append((_receipt_started(path, receipt), path, receipt))
    # Versions of this SIM's carrier that an earlier recorded operation itself
    # installed. Their later "before" rows describe OUR donor package, not the
    # original native profile, and must never become the baseline.
    installed: set[tuple[str, str]] = set()
    # Oldest attempt first: its "before" is the SIM's original profile.  Sorting
    # by file mtime was wrong because a receipt is rewritten during its attempt.
    for started, path, receipt in sorted(loaded, key=lambda item: (item[0], item[1].name)):
        if "restore" in str(receipt.get("operation", "")).casefold():
            # A restore receipt can itself have been produced from an already
            # corrupted baseline, so it must never redefine the original.
            continue
        # Match the saved selector, independent of today's slot order.
        desired_seen: set[tuple[str, str]] = set()
        for before,desired,recorded_digest in _receipt_pairs(receipt):
            exact = recorded_digest == digest
            if recorded_digest is not None and not exact:
                continue
            if exact_only and not exact:
                continue
            if not exact:
                if evidence is None:
                    evidence=_legacy_evidence(root,digest)
                target = (str(desired.get("bundle_identifier", "")), str(desired.get("bundle_version", "")))
                matches = evidence.get(target, [])
                exact = any(
                    stamp <= started + 120 and started - stamp <= 86400
                    and str(prepared.get("product", before.get("product", ""))) == str(before.get("product", ""))
                    and str(prepared.get("hardware", before.get("hardware", ""))) == str(before.get("hardware", ""))
                    and (not desired.get("slot") or str(desired.get("slot")) == str(state.get("slot", "")))
                    and (not prepared.get("slot") or str(prepared.get("slot")) == str(state.get("slot", "")))
                    and str(before.get("product", "")) == str(state.get("product", ""))
                    and str(before.get("hardware", "")) == str(state.get("hardware", ""))
                    for stamp, prepared in matches
                )
            if not exact:
                continue
            wanted = (str(desired.get("bundle_identifier", "")), str(desired.get("bundle_version", "")))
            if all(wanted):
                desired_seen.add(wanted)
            identifier = before.get("bundle_identifier")
            version = before.get("bundle_version")
            candidate = {"bundle_identifier": identifier, "bundle_version": version}
            if (valid_original_identity(candidate)
                    and (str(identifier), str(version)) not in installed):
                found.append(candidate)
        # Only identities installed by strictly earlier receipts count as ours,
        # so a receipt that re-installs the same native version keeps its row.
        installed |= desired_seen
    if not found:
        return None
    # The oldest receipt names the SIM's own carrier.  Among the versions we
    # did not install ourselves (so they are native evidence), take the newest:
    # the built-in profile only gets NEWER, while a "before" can be older after
    # a return to an older version.
    first = found[0]
    same = [item for item in found if item["bundle_identifier"] == first["bundle_identifier"]]
    return max(same, key=lambda item: _version_key(item["bundle_version"]))


def _version_key(value: object) -> tuple[int, ...]:
    try:
        return version_tuple(value)
    except BuildError:
        return ()


def _ios_tuple(value: object) -> tuple[int, ...]:
    return _full_ios_tuple(value)[:2]


def _roots_for_device(catalog: dict[str, object],
                      family: dict[str, object] | None) -> list[str]:
    """Family roots first, then every global catalog root, without duplicates."""
    roots: list[str] = []
    seen: set[str] = set()
    preferred = ([str(family.get("catalog_root", ""))] + [str(root) for root in family.get("extra_roots", [])]
                 if family else [])
    for root in preferred + catalog_roots(catalog):
        if root and root not in seen:
            roots.append(root)
            seen.add(root)
    return roots


def native_firmware_version(state: dict[str, object], identifier: str) -> str | None:
    """Version of the carrier's built-in profile for the iOS version this phone runs.

    Every catalog set carries its iOS release. The newest set not newer than the
    phone's iOS wins; family roots are checked before global full sets. The
    dynamic index is authoritative for an exact build when it is available.
    """
    cdn = _cdn_integration()
    if cdn is not None:
        dynamic = cdn.dynamic_native_version(state, identifier)
        if dynamic:
            return dynamic
    try:
        catalog = load_catalog()
    except (OSError, ValueError, BuildError):
        return None
    phone_ios = _ios_tuple(state.get("version"))
    family = matching_family(catalog, state)
    if not phone_ios or not family:
        return None
    release = catalog_release_for(catalog, phone_ios)
    if not release:
        return None
    best: tuple[tuple[tuple[int, ...], tuple[int, ...]], str] | None = None
    for root in _roots_for_device(catalog, family):
        ios = _root_release(catalog, root)
        if not ios or ios > release:
            continue
        try:
            rows = _catalog_root_profiles(str(root), str(family.get("name", "")))
        except BuildError:
            continue
        versions = [str(row["version"]) for row in rows if row["identifier"] == identifier]
        if not versions:
            continue
        version = max(versions, key=version_tuple)
        key = (ios, version_tuple(version))
        if best is None or key > best[0]:
            best = (key, version)
    return best[1] if best else None


def recover_private_state_baseline(state: dict[str, object]) -> dict[str, object] | None:
    """Recover pre-install state saved while preparing this exact SIM package."""
    digest = selector_digest(state)
    path = state_root() / f"phone-state-{digest[:16]}.json"
    try:
        saved = read_private_receipt(path)
        if selector_digest(saved) != digest:
            return None
    except (OSError, ValueError, RecursionError, BuildError):
        return None
    identifier = saved.get("bundle_identifier")
    version = saved.get("bundle_version")
    candidate = {"bundle_identifier": identifier, "bundle_version": version}
    if valid_original_identity(candidate):
        return candidate
    return None


def _baseline_record(state: dict[str, object]) -> dict[str, object] | None:
    path = baseline_path(state)
    try:
        data = read_private_receipt(path)
    except FileNotFoundError:
        return None
    except (OSError,ValueError,RecursionError) as exc:
        raise BuildError("файл исходной привязки повреждён или недоступен. "
                         "Сохранённые данные оставлены без изменений") from exc
    # Only an absent receipt represents a clean start. A damaged or
    # mismatched receipt must never be replaced with a donor by UPDATE.
    schema=data.get("format",1)
    if type(schema) is not int or schema!=1:
        raise BuildError("Неизвестный формат исходной привязки. Сохранённые данные оставлены без изменений.")
    if data.get("selector_sha256") != selector_digest(state):
        raise BuildError("сохранённая исходная привязка относится к другой SIM. "
                         "Сохранённые данные оставлены без изменений")
    original = data.get("original")
    if not valid_original_identity(original):
        raise BuildError("в сохранённой привязке нет корректного исходного профиля. "
                         "Сохранённые данные оставлены без изменений")
    return data


def load_baseline(state: dict[str, object]) -> dict[str, object] | None:
    record=_baseline_record(state)
    return record["original"] if record is not None else None


def _archive_baseline(path: Path, previous: dict) -> None:
    """Keep local evidence and its original pointer, never activate it automatically."""
    data=json.dumps(previous,ensure_ascii=True,sort_keys=True,separators=(",",":")).encode()
    backup=path.parent/"history"/path.stem/(hashlib.sha256(data).hexdigest()+".json")
    if not private_file(backup):
        raise BuildError("Не удалось проверить путь к истории исходных профилей.")
    make_private_dir(backup.parent)
    if not backup.exists():
        write_receipt(backup,previous)
    if read_private_receipt(backup)!=previous:
        raise BuildError("Не удалось сохранить прежнюю запись. Исходная привязка не изменена.")


def _identity(value: dict[str, object]) -> dict[str, object]:
    return {"bundle_identifier": str(value["bundle_identifier"]), "bundle_version": str(value["bundle_version"])}


def remember_baseline(
    state: dict[str, object], *, allow_current: bool = True,
    allow_legacy_prompt: bool = True,
) -> dict[str, object] | None:
    previous = _baseline_record(state)
    existing = previous["original"] if previous is not None else None
    exact_receipt = recover_legacy_baseline(state, exact_only=True)
    if not existing and not exact_receipt:
        legacy = recover_legacy_baseline(state)
        if legacy:
            if not allow_legacy_prompt:
                return None
            print("Найдена старая запись исходного профиля без точной привязки к SIM:",
                  f"{legacy['bundle_identifier']} {legacy['bundle_version']}.")
            print("Используйте её только если уверены, что запись относится к этой SIM.")
            try:
                approved = input("Использовать старую запись? Введите YES: ").strip() == "YES"
            except EOFError:
                approved = False
            if not approved:
                return None
            exact_receipt = legacy
    # Exact-selector receipts repair baselines written by builds that matched
    # receipts only by kOne/kTwo and could therefore cross two different phones.
    original = exact_receipt or existing or recover_private_state_baseline(state)
    if original is None and allow_current:
        candidate = safe_state(state)
        original = candidate if valid_original_identity(candidate) else None
    if original is None:
        return None
    # Only the carrier identity matters.  Older builds stored a whole state
    # snapshot here; comparing snapshots made every run rewrite the record (and
    # drop its prepared rollback package) although the original was unchanged.
    original = _identity(original)
    # Only the built-in profile of the running iOS may raise a saved original.
    # The profile active right now may be a donor package with the same
    # identifier and a higher version; copying it here would replace the
    # original native baseline with a donor. A historical baseline is allowed
    # to stay older after an iOS upgrade: UPDATE/ROLLBACK prepare a separate,
    # verified recovery bundle and never require the old native package.
    identifier = str(original["bundle_identifier"])
    evidence = [existing]
    native = native_firmware_version(state, identifier)
    if native:
        evidence.append({"bundle_identifier": identifier, "bundle_version": native})
    for candidate in evidence:
        if (valid_original_identity(candidate) and candidate["bundle_identifier"] == identifier
                and _version_key(candidate["bundle_version"]) > _version_key(original["bundle_version"])):
            original = {"bundle_identifier": identifier, "bundle_version": str(candidate["bundle_version"])}
    if _baseline_record(state)!=previous:
        raise BuildError("Исходная запись изменилась во время проверки. Прочитайте устройство заново.")
    if existing and _identity(existing) == original:
        return existing  # unchanged: keep the stored record and its rollback package
    if existing:
        log("baseline_updated", old=f"{existing.get('bundle_identifier')} {existing.get('bundle_version')}",
            new=f"{original['bundle_identifier']} {original['bundle_version']}")
    path = baseline_path(state)
    make_private_dir(path.parent)
    if previous is not None:
        _archive_baseline(path,previous)
        if _baseline_record(state)!=previous:
            raise BuildError("Запись изменилась во время архивирования. Прочитайте устройство заново.")
    write_receipt(path, {
        "format": 1, "selector_sha256": selector_digest(state),
        "recorded_utc": datetime.now(timezone.utc).isoformat(),
        "original": original, "identifiers_recorded": False,
    })
    return original


def recovery_dir(state: dict[str, object]) -> Path:
    return state_root() / "recovery" / selector_digest(state)


def _recovery_header(record: dict) -> bool:
    """Validate metadata before moving any recovery files, including on resume."""
    fmt=record.get('format',1)
    if (type(fmt) is not int or fmt not in (1,2) or recovery_owner(record)[0]=='damaged'
            or not profile_name(record.get('identifier')) or not profile_version(record.get('version'))
            or not isinstance(record.get('digest'),str) or not re.fullmatch('[a-f0-9]{64}',record['digest'])
            or record.get('selector',record.get('selector_sha256'))!=record.get('selector_sha256')):
        return False
    for key in ('source','target'):
        if key not in record:
            continue
        item=record[key]
        if not isinstance(item,dict) or not profile_name(item.get('identifier')) or not profile_version(item.get('version')):
            return False
        if key=='source' and any(item[k]!=record[k] for k in ('identifier','version')):
            return False
        if key=='target' and (fmt==2 or 'digest' in item):
            if not isinstance(item.get('digest'),str) or not re.fullmatch('[a-f0-9]{64}',item['digest']):
                return False
    return True


def _same_recovery_context(saved: dict, requested: dict) -> bool:
    """Compare two valid records without changing ownership on a retry."""
    def owner(record):
        device=record.get('device')
        if device is None:return None
        if 'proof' in device:return device['proof']
        return device_proof(device)
    if owner(saved)!=owner(requested):return False
    old=saved.get('target')
    new=requested.get('target')
    # Older plans recorded the destination ID and version but no digest.
    # Never discard a digest that is already on file.
    if old is not None and new is not None and saved.get('format',1)==1 and 'digest' not in old:
        return all(old[k]==new[k] for k in ('identifier','version'))
    return old==new


def save_recovery_bundle(state: dict[str, object], source: Path,
                         identifier: str, version: str, *, pending: bool = False,
                         metadata: dict[str, object] | None = None) -> str:
    """Store an exact bundle outside the cache.

    A normal update writes a pending generation; the active generation remains
    intact until the update is confirmed. Rollback reads only the active
    generation.  Metadata includes digest/device/selector/origin/target.
    """
    source = Path(source)
    if not source.is_dir() or not local_tree(source):
        raise BuildError('пакет восстановления отсутствует или является ссылкой')
    root = recovery_dir(state)
    _recover_recovery_commit(root)
    folder = 'pending' if pending else 'bundle'
    target = root / folder
    metadata_path = root / ('pending-metadata.json' if pending else 'metadata.json')
    from carrier_semantics import bundle_digest
    digest = bundle_digest(source)
    record = dict(metadata or {})
    # Convert at the persistence boundary so callers keep their validated
    # live identity for the final preflight. Never write an incomplete owner.
    has_device='device' in record
    if has_device:
        proof=device_proof(record['device'])
        if not proof:
            raise BuildError('Не удалось подтвердить устройство для возврата.')
        record['device']={'proof':proof}
    record.update({
        'format': 2 if has_device else 1, 'selector_sha256': selector_digest(state),
        'identifier': identifier, 'version': version, 'digest': digest,
        'bundle': target.relative_to(state_root()).as_posix(),
    })
    if not _recovery_header(record):
        raise BuildError('Проверьте сведения о профиле и устройстве для возврата.')
    if not private_file(metadata_path) or not local_tree(target):
        raise BuildError('путь резервной копии перенаправлен')
    if target.exists() or metadata_path.exists():
        try:
            saved = read_private_receipt(metadata_path)
        except (OSError,ValueError,RecursionError):
            saved = {}
        if (_recovery_header(saved) and saved.get('identifier') == identifier and saved.get('version') == version
                and saved.get('digest') == digest and saved.get('bundle') == record['bundle']
                and saved.get('selector_sha256') == record['selector_sha256']
                and _same_recovery_context(saved,record)
                and target.is_dir() and bundle_digest(target)==digest):
            return record['bundle']
        raise BuildError('Сохранённая копия отличается от ожидаемой. Сначала проверьте восстановление.')
    make_private_dir(root)
    # Publish only a complete generation. The old one remains usable on
    # ENOSPC, USB loss, or a failure before the ready directory is renamed.
    with tempfile.TemporaryDirectory(prefix='.copy-',dir=root) as work:
        ready=Path(work)/'verified'
        ready.mkdir()
        payload=ready/'data'
        shutil.copytree(source,payload,symlinks=False)
        if bundle_digest(payload)!=digest:
            raise BuildError('Копия пакета восстановления не прошла проверку.')
        write_receipt(ready/'record.json',record)
        ready.rename(root/('.ready-'+folder))
    finish_save(root,folder,bundle_digest,_recovery_header)
    return record['bundle']


def _recovery_journal(root: Path) -> Path:
    return root / 'commit-journal.json'


def _promotion_stamp(record: dict) -> str:
    # The only change allowed during promotion is the verified bundle path.
    raw=json.dumps(dict(record,bundle=''),sort_keys=True,ensure_ascii=False,allow_nan=False)
    return hashlib.sha256(raw.encode('utf-8')).hexdigest()


def _write_recovery_journal(root: Path, state: str, archive: Path | None, intent=None) -> None:
    record = {'format': 1 if intent is None else 2, 'state': state,
              'archive': archive.relative_to(root).as_posix() if archive is not None else None}
    if intent is not None:
        record['intent']=intent
    write_receipt(_recovery_journal(root), record)


def _recovery_record(root: Path, folder: str) -> dict | None:
    name = 'metadata.json' if folder=='bundle' else 'pending-metadata.json'
    try:
        record = read_private_receipt(root/name)
    except FileNotFoundError:
        return None
    except (ValueError, RecursionError) as exc:
        raise BuildError('Повреждены сведения о резервной копии. Файлы сохранены.') from exc
    if (record.get('selector_sha256') != root.name or
            record.get('bundle') != (root/folder).relative_to(state_root()).as_posix() or
            not _recovery_header(record)):
        raise BuildError('Не удалось подтвердить принадлежность резервной копии. Файлы сохранены.')
    return record


def _matches_copy(record: dict | None, folder: Path) -> bool:
    from carrier_semantics import bundle_digest
    return (record is not None and folder.is_dir() and
            record['digest'] == bundle_digest(folder))


def _cancel_path(root: Path, record: dict) -> Path:
    return root/('.cancel-'+_promotion_stamp(record))


def _resume_cancel(root: Path) -> None:
    pending=root/'pending'
    if pending.exists() or redirected(pending) or not (root/'pending-metadata.json').exists():
        return
    try:
        record=_recovery_record(root,'pending')
    except (BuildError,OSError):
        return  # The normal reader reports damaged/missing metadata.
    if not record:return
    held=_cancel_path(root,record)
    if local_tree(held) and _matches_copy(record,held):
        held.rename(pending)


def _recover_recovery_commit(root: Path) -> bool:
    """Finish an interrupted publish, or put both versions back. Never guess.

    The pending record is written before the first move and unlinked only
    after the new active record is durable. Identical bytes can belong to
    different releases, so a digest alone cannot establish that commit.
    """
    from carrier_semantics import bundle_digest
    if not local_tree(root):
        raise BuildError("Каталог восстановления перенаправлен.")
    journal = _recovery_journal(root)
    if not private_file(journal):
        raise BuildError("Проверьте доступ к журналу восстановления.")
    # A save must finish before the next save or the first journal entry.
    # Never merge files from overlapping transactions on a shared Data copy.
    staging=[]
    for folder in ('bundle','pending'):
        stage=root/('.ready-'+folder)
        if redirected(stage):
            raise BuildError("Каталог сохранения перенаправлен.")
        if stage.exists():staging.append(folder)
    if staging:
        if len(staging)>1 or journal.exists():
            raise BuildError("Обнаружены пересекающиеся операции восстановления. Обе копии сохранены.")
        finish_save(root,staging[0],bundle_digest,_recovery_header)
    try:
        record=read_private_receipt(journal)
    except FileNotFoundError:
        _resume_cancel(root)
        return False
    except (ValueError,RecursionError) as exc:
        raise BuildError("Журнал восстановления повреждён. Исходные данные сохранены.") from exc
    state = record.get('state')
    revision=record.get('format')
    keys={'format','state','archive'}
    if revision==2:keys.add('intent')
    if (type(revision) is not int or revision not in (1,2) or set(record)!=keys or state not in
            ('archiving','pending-moved','metadata-pending','metadata-written')):
        raise BuildError("Неизвестный этап восстановления. Данные оставлены без изменений.")
    target, pending = root/'bundle', root/'pending'
    archive = archive_path(root,record['archive']) if record.get('archive') is not None else None
    error = 'Не удалось однозначно определить версию резервной копии. Журнал и файлы сохранены.'
    if any(redirected(d) or d.exists() and not d.is_dir() for d in (target,pending,archive) if d is not None):
        raise BuildError(error)
    active = _recovery_record(root,'bundle')
    draft = _recovery_record(root,'pending')
    archived = archive is not None and archive.is_dir()
    intent=record.get('intent')
    if revision==2:
        current=active if draft is None else draft
        if (not current or not isinstance(intent,dict) or set(intent)!={'draft','previous'}
                or intent['draft']!=_promotion_stamp(current)):
            raise BuildError(error)
        if archive is None:
            if intent['previous'] is not None:raise BuildError(error)
        else:
            if not archived and not active:raise BuildError(error)
            # Before an archive move or after undoing it, the old files are
            # still in target. Their digest is checked below against active.
            previous=(dict(digest=bundle_digest(archive),version=archive.name.split('-')[0])
                      if archived else dict(digest=active['digest'],version=active['version']))
            if intent['previous']!=previous or archive.name.split('-')[0]!=previous['version']:
                raise BuildError(error)
    if not pending.is_dir() and state in ('metadata-pending','metadata-written'):
        # The metadata write was atomic. When both records still exist the
        # only legitimate change is the location of the promoted bundle.
        # A missing draft is legitimate only after durably recording completion.
        promoted = ((state=='metadata-written') if draft is None else
                    active is not None and active==dict(draft,bundle=active['bundle']))
        if (active and promoted
                and (archive is None or archived) and _matches_copy(active,target)):
            if state!='metadata-written':
                _write_recovery_journal(root,'metadata-written',archive,intent)
            (root/'pending-metadata.json').unlink(missing_ok=True)
            journal.unlink()
            return True
    if state=='metadata-written' or (state=='archiving' and (not pending.is_dir() or archive is None)):
        raise BuildError(error)

    # No commit. Validate both generations in their current positions before
    # the first rename. This is also safe to repeat after either repair move.
    moved = not pending.is_dir()
    if not _matches_copy(draft,target if moved else pending):
        raise BuildError(error)
    if archive is None:
        if active is not None or not moved and target.exists():
            raise BuildError(error)
    elif archived:
        if not moved and target.exists() or not _matches_copy(active,archive):
            raise BuildError(error)
    elif moved or not _matches_copy(active,target):
        raise BuildError(error)
    if moved:
        target.rename(pending)
    if archived:
        archive.rename(target)
    journal.unlink()
    return False


def commit_recovery_bundle(state: dict[str, object], *, expected: dict | None = None) -> None:
    """Promote a pending recovery point only after a confirmed update.

    A journal makes the two renames recoverable after a process crash; every
    loader repairs an interrupted commit before trusting either generation.
    """
    root = recovery_dir(state)
    _recover_recovery_commit(root)
    pending = root / 'pending'
    pending_meta = root / 'pending-metadata.json'
    target = root / 'bundle'
    metadata = root / 'metadata.json'
    if not pending.is_dir() or not pending_meta.is_file():
        raise BuildError('нет подготовленной pending-точки восстановления')
    saved = _recovery_record(root,'pending')
    if expected is not None and (not saved or dict(saved,path=saved['bundle'])!=expected):
        raise BuildError('Состав копии для возврата изменился. Обе версии сохранены для проверки.')
    if not _matches_copy(saved,pending):
        raise BuildError('Подготовленная точка восстановления повреждена.')
    archive: Path | None = None
    old = _recovery_record(root,'bundle')
    if old is not None or target.exists():
        if not _matches_copy(old,target):
            raise BuildError('Текущая резервная копия повреждена. Сохранены обе версии.')
        archive=archive_path(root,'archive/'+str(old.get('version','previous')))
        make_private_dir(archive.parent)
        # Repeated changes at the same version must not delete an earlier copy.
        if archive.exists():
            archive=archive_path(root,'archive/'+archive.name+'-'+uuid.uuid4().hex[:12])
            if archive.exists():raise BuildError('Не удалось создать отдельную резервную копию.')
    intent=dict(draft=_promotion_stamp(saved),
                previous=dict(digest=old['digest'],version=old['version']) if old else None)
    try:
        if archive is not None:
            _write_recovery_journal(root, 'archiving', archive,intent)
            target.rename(archive)
        _write_recovery_journal(root, 'pending-moved', archive,intent)
        pending.rename(target)
        _write_recovery_journal(root, 'metadata-pending', archive,intent)
        write_receipt(metadata, dict(saved, bundle=target.relative_to(state_root()).as_posix()))
        _write_recovery_journal(root, 'metadata-written', archive,intent)
    except BaseException:
        if _recover_recovery_commit(root):
            return
        raise
    pending_meta.unlink(missing_ok=True)
    _recovery_journal(root).unlink(missing_ok=True)


def discard_recovery_pending(state: dict[str, object], *, expected: dict) -> None:
    """A cancelled preparation never owns a replacement, even for the same SIM."""
    from storage_safety import cancellation_stamp,remove_cancelled
    root = recovery_dir(state)
    status,saved,_=pending_recovery_bundle_state(state)
    if status=='absent':
        return
    if status!='valid' or not expected or saved!=expected:
        raise BuildError("Копия для возврата изменилась. Данные оставлены для проверки.")
    pending = root / 'pending'
    if redirected(pending):raise BuildError("Каталог восстановления перенаправлен.")
    stamp=cancellation_stamp(pending)
    record=_recovery_record(root,'pending')
    if not record or dict(record,path=record['bundle'])!=expected or not _matches_copy(record,pending):
        raise BuildError("Состав копии для возврата изменился. Данные сохранены.")
    held=_cancel_path(root,record)
    if redirected(held) or held.exists():
        raise BuildError("Каталог отменённой операции уже занят. Данные сохранены.")
    # Detach the complete generation before touching its contents. A crash
    # before metadata removal restores the entire draft. After that point,
    # even a busy file cannot make the active recovery look incomplete.
    pending.rename(held)
    if _recovery_record(root,'pending')!=record or not _matches_copy(record,held):
        raise BuildError("Копия изменилась во время отмены. Файлы сохранены.")
    (root / 'pending-metadata.json').unlink()
    remove_cancelled(held,stamp)




def recovery_owner(record: dict[str, object]) -> tuple[str, dict[str, object], str]:
    """Classify the recovery record's device field.

    'legacy'  — the field is absent (recovery saved by an older build); it is
                compatible and stays allowed.
    'valid'   — a verified shape of either a v1 identity or a v2 proof.
    'damaged' — the field exists but cannot be trusted (not a dict, or a key
                is missing/empty); such a record is blocked with the reason.
    """
    fmt=record.get('format',1)
    if type(fmt) is not int or fmt not in (1,2):
        return 'damaged', {}, 'неизвестный формат записи устройства'
    if fmt==2:
        device=record.get('device')
        if (isinstance(device,dict) and set(device)=={'proof'} and isinstance(device['proof'],str)
                and re.fullmatch('[a-f0-9]{64}',device['proof'])):
            return 'valid',device,''
        return 'damaged', {}, 'нет полного подтверждения устройства'
    if 'device' not in record:
        return 'legacy', {}, ''
    device = record.get('device')
    if not isinstance(device, dict):
        return 'damaged', {}, 'поле device имеет неверный формат'
    if 'proof' in device or not device_identity(device, stable=True):
        return 'damaged', {}, 'сведения об устройстве повреждены или неполны'
    return 'valid', device, ''


def _recovery_bundle_state(state: dict[str, object], *, pending: bool):
    """Return (status, record, reason) for one recovery generation.

    ``status`` is 'absent' (nothing was ever stored), 'valid' (every mandatory
    check passed) or 'damaged' with a concrete user-facing reason. A damaged
    generation must never be treated as absent: falling back to an older
    generation would offer the wrong package after an interrupted UPDATE.
    """
    root = recovery_dir(state)
    _recover_recovery_commit(root)
    metadata = root / ('pending-metadata.json' if pending else 'metadata.json')
    target = root / ('pending' if pending else 'bundle')
    relative = target.relative_to(state_root()).as_posix()
    # A dangling symlink is not "nothing stored": it must stay visible as damage.
    if not private_file(metadata) or redirected(target):
        return 'damaged', None, 'пакет восстановления или метаданные являются ссылкой'
    if not metadata.exists() and not target.exists():
        return 'absent', None, ''
    try:
        saved = read_private_receipt(metadata)
    except FileNotFoundError:
        return 'damaged', None, 'нет файла метаданных'
    except OSError:
        return 'damaged', None, 'метаданные не читаются'
    except UnicodeDecodeError:
        return 'damaged', None, 'метаданные не читаются'
    except (ValueError,RecursionError):
        return 'damaged', None, 'метаданные повреждены'
    if not isinstance(saved, dict):
        return 'damaged', None, 'метаданные имеют неверный формат'
    if saved.get('selector_sha256') != selector_digest(state):
        return 'damaged', None, 'запись относится к другой SIM'
    owner_state, _owner, owner_reason = recovery_owner(saved)
    if owner_state == 'damaged':
        return 'damaged', None, 'метаданные устройства восстановления повреждены: ' + owner_reason
    if not _recovery_header(saved):
        return 'damaged', None, 'не удалось подтвердить сведения о профиле восстановления'
    if saved.get('bundle') != relative or not target.is_dir() or redirected(target):
        return 'damaged', None, 'пакет восстановления отсутствует или является ссылкой'
    from carrier_semantics import bundle_digest
    try:
        current = bundle_digest(target)
    except Exception:
        return 'damaged', None, 'пакет восстановления не читается'
    if saved.get('digest') != current:
        return 'damaged', None, 'контрольная сумма пакета не совпадает'
    return 'valid', dict(saved, path=saved['bundle']), ''


def recovery_bundle_state(state: dict[str, object]):
    return _recovery_bundle_state(state, pending=False)


def pending_recovery_bundle_state(state: dict[str, object]):
    return _recovery_bundle_state(state, pending=True)


def load_pending_recovery_bundle(state: dict[str, object]) -> dict[str, object] | None:
    return pending_recovery_bundle_state(state)[1]


def load_recovery_bundle(state: dict[str, object]) -> dict[str, object] | None:
    return recovery_bundle_state(state)[1]


def _saved_package_path(root: Path, relative: object, digest: str) -> Path:
    if not isinstance(relative,str):
        raise BuildError("Неверная ссылка на пакет возврата.")
    parts=relative.split('/')
    if (len(parts)!=3 or parts[0] not in CACHE_NAMES or parts[2]!=digest[:16]
            or not re.fullmatch(r"[a-z0-9_-]{1,240}",parts[1])):
        raise BuildError("Пакет возврата не найден в папке подготовки этой SIM.")
    candidate=root/relative
    if not local_tree(candidate) or not candidate.is_dir():
        raise BuildError("Папка подготовленного пакета возврата недоступна.")
    return candidate


def save_rollback_package(
    state: dict[str, object], original: dict[str, object],
    profile: dict[str, object], package_dir: Path,
) -> None:
    """Attach an immutable prepared rollback package to this SIM baseline."""
    path = baseline_path(state)
    data = _baseline_record(state)
    if not data or data.get("original") != original:
        raise BuildError("исходный профиль SIM изменился во время подготовки")
    root = state_root().absolute()
    prepared = package_dir.absolute()
    if not prepared.is_relative_to(root):
        raise BuildError("обратный пакет находится вне защищённого каталога")
    _saved_package_path(root,prepared.relative_to(root).as_posix(),selector_digest(state))
    data["rollback"] = {
        "package": prepared.relative_to(root).as_posix(),
        "bundle_identifier": str(profile["identifier"]),
        "bundle_version": str(profile["version"]),
        "label": str(profile["label"]),
        "channel": str(profile.get("channel", "stable")),
        "catalog_build": str(profile.get("catalog_build", "") or ""),
    }
    write_receipt(path, data)


class _PreparedReturn:
    """Private, per-plan evidence. Only a fresh install has this return path.

    The user can leave a confirmation open, remove a drive or move Data.
    Never rebuild a missing baseline from a live (possibly donor) profile.
    """
    def __init__(self, state, original, donor, directory):
        from carrier_cdn.origin import for_preparation
        self.receipt = _baseline_record(state)
        if not self.receipt or self.receipt.get("original") != original:
            raise BuildError("Исходный профиль изменился при подготовке возврата.")
        self.directory = directory.absolute()
        self.manifest = load_manifest(directory)
        self.reference = for_preparation(donor)
        self.tablet_source = donor if str(state.get("product", "")).startswith("iPad") else None
        info = package_entry_for(self.manifest, "forward")
        for field, name in (("bundle_identifier","identifier"), ("bundle_version","version")):
            if (info.get(field) != donor.get(name) or info.get(field) != self.receipt["rollback"].get(field)
                    or (self.tablet_source and info[field] != original.get(field))):
                raise BuildError("Подготовленный возврат не совпадает с исходным профилем.")

    def available(self, state):
        receipt = _baseline_record(state)
        if not receipt or receipt != self.receipt:
            return False
        path = _saved_package_path(state_root(),receipt["rollback"]["package"],selector_digest(state))
        if path.absolute() != self.directory or load_manifest(path) != self.manifest:
            return False
        check_state(state,self.manifest,"forward")
        _require_manifest_target(self.manifest,state,required=True)
        inspect_package(path,"forward",self.manifest,original=self.reference,target=state)
        if self.tablet_source:
            # A tablet may not use a historical IPCC by itself. Restore needs
            # the signed bundle as well as a matching catalog on this PC.
            from carrier_cdn.integration import provider
            from carrier_cdn.origin import confirmed
            donor = self.tablet_source
            require_profile_installable(donor,state)
            if not self.reference or not confirmed(donor):
                return False
            cdn = donor["cdn"]
            p = provider()
            catalog = p.index_for(cdn["device"],cdn["build"],cdn["hardware"])
            if not catalog or catalog.get("ios") != state.get("version"):
                return False
            row = catalog["profiles"].get(cdn["bundle"])
            if (not row or row.get("identifier") != donor["identifier"]
                    or row.get("version") != donor["version"]
                    or p.cached_bundle(donor["path"],strict=True) is None):
                return False
        return _baseline_record(state) == self.receipt


def _require_return(rows):
    for row in rows:
        guard = row["profile"].get("_return_point")
        detail = f"{slot_label(row['state'].get('slot'))} · не удалось подтвердить пакет для возврата. " \
                 "Проверьте папку Data и заново прочитайте устройство."
        cause = None
        try:
            if isinstance(guard,_PreparedReturn) and guard.available(row["state"]):
                continue
        except (OSError,ValueError,TypeError,KeyError,RecursionError) as exc:
            cause = exc
        reconnect.return_unavailable(row["state"].get("slot"))
        raise BuildError(detail) from cause


def cached_rollback_package(
    state: dict[str, object], original: dict[str, object],
) -> tuple[dict[str, object], Path] | None:
    data = _baseline_record(state)
    if not data or data.get("original") != original:
        return None
    rollback = data.get("rollback")
    if not isinstance(rollback, dict) or not isinstance(rollback.get("package"), str):
        return None
    if not valid_original_identity(rollback):
        return None
    try:
        package_dir = _saved_package_path(state_root(),rollback["package"],selector_digest(state))
        manifest = load_manifest(package_dir)
        check_state(state, manifest, "forward")
        _require_manifest_target(manifest,state,required=True)
        channel=manifest.get("channel","stable")
        if (channel not in ("stable","beta","rc") or rollback.get("channel",channel)!=channel
                or any(tag and tag!=state["build"] for tag in
                       (manifest.get("catalog_build"),rollback.get("catalog_build")))):
            return None
        inspect_package(package_dir, "forward", manifest)
        entry = package_entry_for(manifest, "forward")
        if (str(entry.get("bundle_identifier")) != str(rollback.get("bundle_identifier"))
                or str(entry.get("bundle_version")) != str(rollback.get("bundle_version"))):
            return None
        # The baseline is the authority: the cached package must BE the saved
        # original carrier, not merely match its own attachment metadata.  The
        # version may be newer (the catalog offers a later build of the same
        # carrier), never older: iOS refuses a lower version of the same
        # carrier over a user package.
        if str(rollback.get("bundle_identifier")) != str(original.get("bundle_identifier")):
            return None
        original_key = _version_key(original.get("bundle_version"))
        if not original_key:  # версию исходного профиля сравнить нельзя
            return None
        if _version_key(rollback.get("bundle_version")) < original_key:
            return None
    except (BuildError, OSError, ValueError):
        return None
    name=rollback["bundle_identifier"].removeprefix("com.apple.")
    profile = {
        "key": "cached-rollback",
        "path": "",
        "identifier": str(rollback.get("bundle_identifier", "")),
        "version": str(rollback.get("bundle_version", "")),
        "label": f"{name} {rollback['bundle_version']}",
        "legacy": False,
        "channel": channel,
        # Old baseline records did not persist the catalog marker.  The
        # prepared manifest's build is still an exact provenance claim; use it
        # rather than treating a legacy cached fallback as build-agnostic.
        "catalog_build": str(state.get("build","")),
        "compatibility": "заранее подготовленный обратный пакет",
    }
    return profile, package_dir


def exact_profile(profiles: list[dict[str, object]], original: dict[str, object]) -> dict[str, object] | None:
    identifier = str(original.get("bundle_identifier", ""))
    version = str(original.get("bundle_version", ""))
    matches = [
        profile for profile in profiles
        if str(profile.get("identifier")) == identifier
        and str(profile.get("version") or audit_entry(profile)) == version
    ]
    # Returning to the SIM's own original carrier must stay possible, so an
    # other-board variant is only a last resort, never a reason to refuse.
    return next((p for p in matches if is_suitable(p)), matches[0] if matches else None)


def compatible_original_profile(
    profiles: list[dict[str, object]], original: dict[str, object],
) -> dict[str, object] | None:
    """Choose the newest signed same-carrier bundle not newer than baseline."""
    identifier = str(original.get("bundle_identifier", ""))
    target = version_tuple(original.get("bundle_version"))
    candidates = []
    for profile in profiles:
        if str(profile.get("identifier")) != identifier:
            continue
        actual = version_tuple(profile.get("version") or audit_entry(profile))
        if actual <= target:
            candidates.append((is_suitable(profile), actual, profile))
    # Suitable board variants first, then the newest version not above the original.
    return max(candidates, key=lambda item: (item[0], item[1]))[2] if candidates else None


CACHE_NAMES = ("packages",) + tuple(f"packages-{n}" for n in range(2, 10))


def _cache_writable(root: Path) -> bool:
    try:
        if not local_tree(root):return False
        make_private_dir(root)
        probe = root / f".probe-{os.getpid()}"
        probe.mkdir()
        probe.rmdir()
        return True
    except OSError as exc:
        log("package_cache_unwritable", folder=root.name, error=f"{type(exc).__name__}: {exc}")
        return False


def package_cache_roots():
    """Folders for prepared packages, in order of preference.

    A cache folder this user can no longer write to (for example created
    earlier from an elevated window on Windows) must not block installs:
    the next name inside the same private folder is used instead.
    """
    base = state_root()
    for name in CACHE_NAMES:
        root = base / name
        if _cache_writable(root):
            yield root


def prepare_package(entry: dict[str, object], state: dict[str, object]) -> Path:
    from carrier_cdn.origin import for_preparation
    original = for_preparation(entry)
    expected_digest = str(entry.get("package_digest") or "")
    if not expected_digest:
        return _prepare_approved(entry,state,original,None,"")
    from carrier_semantics import bundle_digest
    source = bundle_path(str(entry.get("path", "")))
    # Own the entire lifetime, including failed copies and invalid inputs.
    with tempfile.TemporaryDirectory(prefix="cs-rollback-") as snapshot:
        donor = Path(snapshot) / "donor"
        if bundle_digest(source)!=expected_digest:
            raise BuildError("Состав профиля изменился. Обновите сведения об устройстве.")
        shutil.copytree(source, donor, symlinks=False)
        if bundle_digest(donor) != expected_digest:
            raise BuildError("пакет восстановления изменился после проверки. Установка не начата")
        return _prepare_approved(entry,state,original,donor,expected_digest)


def _prepare_approved(entry, state, original, donor_override, expected_digest) -> Path:
    dynamic = isinstance(entry.get("cdn"), dict)
    started = time.perf_counter()
    if dynamic:
        label = str(entry.get("label", entry.get("identifier", "пакет")))
        integration = _cdn_integration()
        try:
            cached = integration.cached_bundle(str(entry.get("path", ""))) if integration else None
        except Exception:
            cached = None
        print(("  Пакет " + label + (": проверяю локальный кеш…" if cached else
               ": скачиваю оригинальный пакет с Apple CDN…")), flush=True)
    digest = selector_digest(state)
    key = re.sub(r"[^a-z0-9-]", "-", str(entry["key"]).lower())
    profile_material = "\0".join(str(entry.get(name, "")) for name in (
        "path", "identifier", "version", "build", "channel", "content_update",
        "package_digest",
    ))
    legacy_hash = hashlib.sha256(profile_material.encode()).hexdigest()[:12]
    # A signed profile may occur in multiple OS builds. IPCCs are scoped to
    # both the profile and the exact device target, independently of SIM slot.
    target_material="\0".join(str(state.get(name,"")) for name in ("product","hardware","version","build"))
    profile_hash=hashlib.sha256((profile_material+"\0"+target_material).encode()).hexdigest()[:12]
    denied: PermissionError | None = None
    for root in package_cache_roots():
        output = root / f"{key}-{profile_hash}" / digest[:16]
        old = root / f"{key}-{legacy_hash}" / digest[:16]
        if not output.exists() and local_tree(old) and old.is_dir():
            try:
                cached_manifest=load_manifest(old)
                _require_manifest_target(cached_manifest,state,required=True)
                output=old
            except (BuildError,OSError,ValueError):
                pass
        try:
            prepared = _prepare_package_at(output, entry, state, key, digest,
                                           donor_override=donor_override,
                                           expected_digest=expected_digest,
                                           original=original)
        except PermissionError as exc:
            log("package_cache_denied", folder=root.name, error=f"{type(exc).__name__}: {exc}")
            denied = exc
            continue
        if root.name != CACHE_NAMES[0]:
            log("package_cache_fallback", folder=root.name)
        bundle_settings.cache_clear()
        if dynamic:
            try:
                size = sum(path.stat().st_size for path in prepared.rglob("*") if path.is_file())
                print(f"  Пакет готов: {entry.get('label', entry.get('identifier', ''))} "
                      f"({size} байт, {time.perf_counter() - started:.1f} с)", flush=True)
            except OSError:
                print(f"  Пакет готов: {entry.get('label', entry.get('identifier', ''))}", flush=True)
        return prepared
    if denied is not None:
        raise denied
    raise BuildError("Нет доступа к папке пакетов. Закройте другие копии программы и проверьте "
                     "свободное место и разрешение на запись. Сохраните папку Data для возврата.")


def _read_recovery_mark(path: Path) -> bytes | None:
    if not private_file(path):
        raise PermissionError("Небезопасный путь к метке резервной копии.")
    try:
        raw=private_bytes(path, 66)
    except FileNotFoundError:
        return None
    except OSError as exc:
        raise PermissionError("Не удалось прочитать метку резервной копии.") from exc
    if not re.fullmatch(rb"[0-9a-f]{64}(?:\r?\n)?",raw):
        raise PermissionError("На месте метки резервной копии обнаружен другой файл.")
    return raw


def _write_recovery_mark(path: Path, value: str, prior: bytes | None) -> None:
    if not local_tree(path.parent):
        raise PermissionError("Папка метки резервной копии перенаправлена.")
    temp=None
    try:
        with tempfile.NamedTemporaryFile(dir=path.parent,suffix=".tmp",delete=False) as handle:
            temp=Path(handle.name)
            handle.write(value.encode('ascii')+b'\n')
            handle.flush()
            os.fsync(handle.fileno())
        if _read_recovery_mark(path)!=prior:
            raise PermissionError("Метка резервной копии изменилась во время подготовки.")
        os.replace(temp,path)
        temp=None
    finally:
        if temp is not None and private_file(temp):
            temp.unlink(missing_ok=True)


def _prepare_package_at(output: Path, entry: dict[str, object], state: dict[str, object],
                        key: str, digest: str, *, donor_override: Path | None = None,
                        expected_digest: str = "",original: bytes | None = None) -> Path:
    if not re.fullmatch(r"[a-z0-9-]+",key):
        raise BuildError("Некорректное имя пакета.")
    if not local_tree(output):
        raise PermissionError("Путь к папке подготовки перенаправлен.")
    if expected_digest and not re.fullmatch(r"[a-f0-9]{64}",expected_digest):
        raise BuildError("Неверная контрольная сумма резервной копии.")
    sidecar = output.parent / (output.name + ".digest")
    mark=_read_recovery_mark(sidecar) if expected_digest else None
    if output.exists():
        try:
            manifest = load_manifest(output)
            _require_manifest_target(manifest,state,required=True)
            inspect_package(output, "forward", manifest, original=original, target=state)
            if sha_selector(manifest) != digest:
                raise BuildError("кэшированный пакет подготовлен для другой SIM")
            prepared = package_entry_for(manifest, "forward")
            if (str(prepared.get("bundle_identifier")) != str(entry.get("identifier"))
                    or str(prepared.get("bundle_version")) != str(entry.get("version"))):
                raise BuildError("кэшированный пакет не совпадает с выбранным профилем")
            if expected_digest and (mark or b'').rstrip(b'\r\n')!=expected_digest.encode('ascii'):
                raise BuildError("Сохранённый пакет не совпадает с проверенной резервной копией.")
            return output
        except PermissionError:
            raise
        except (BuildError, OSError, ValueError, KeyError, zipfile.BadZipFile) as exc:
            # A failed check is not permission to erase a previous recovery
            # point or other files. Try another of the standard cache roots.
            log("cache_rebuild", reason=type(exc).__name__)
            raise PermissionError("Не удалось проверить сохранённый пакет. "
                                  "Исходная папка оставлена без изменений.") from exc
    # SIM identifiers stay in memory: v5.6 no longer writes phone-state files.
    args = argparse.Namespace(
        donor=(donor_override or bundle_path(str(entry["path"]))), donor_identifier=str(entry["identifier"]),
        donor_slug=key, legacy_donor=bool(entry.get("legacy")),
        donor_channel=str(entry.get("channel", "stable")),
        catalog_build=str(entry.get("catalog_build", "") or ""),
        static_only=bool(entry.get("static_only", False)),
        state=dict(state), state_json=None, output=output,
    )
    make_private_dir(output.parent)
    staging=output.with_name("."+uuid.uuid4().hex[:16])
    if not local_tree(staging) or staging.exists():
        raise PermissionError("Каталог подготовки недоступен.")
    args.output=staging
    try:
        if build_selection(args) != 0:
            raise BuildError("Не удалось подготовить профиль.")
        if original is not None:
            inspect_package(staging,"forward",load_manifest(staging),original=original,target=state)
        if not local_tree(staging) or not local_tree(output) or output.exists():
            raise PermissionError("Папка подготовки изменилась.")
        if expected_digest:
            _write_recovery_mark(sidecar,expected_digest,mark)
        staging.rename(output)
    except Exception:
        # Clean only our own known files, never a pre-existing directory.
        if local_tree(staging) and staging.is_dir():
            for name in (key+".ipcc","manifest.json"):
                if private_file(staging/name):
                    (staging/name).unlink(missing_ok=True)
            try:staging.rmdir()
            except OSError:pass
        raise
    return output


def sha_selector(manifest: dict[str, object]) -> str:
    return str(manifest.get("selector_sha256", ""))


def slot_label(slot: object, index: int | None = None) -> str:
    text = str(slot or "")
    return {"kOne": "SIM 1", "kTwo": "SIM 2"}.get(text, text or (f"SIM {index}" if index else "SIM"))


def carrier_name(line: dict[str, object]) -> str:
    return str(line.get("bundle_identifier", "?")).removeprefix("com.apple.")


def line_label(line: dict[str, object], index: int | None = None) -> str:
    plmn = str(line.get("mcc", "")) + str(line.get("mnc", ""))
    current = f"{carrier_name(line)} {line.get('bundle_version', '')}".strip()
    return f"{slot_label(line.get('slot'), index)} · {plmn or 'оператор не определён'} · сейчас {current}"


def valid_line(line: dict[str, object]) -> bool:
    # Conflicting observations must never be treated as an installable SIM.
    if line.get("conflict") is True:
        return False
    try:
        normalized_selector(str(line.get("imsi", "")), str(line.get("iccid", "")))
        return True
    except BuildError:
        return False


def line_status(line: dict[str, object]) -> str:
    if line.get("conflict"):
        if line.get("conflict_reason") == "duplicate":
            return "Одна SIM видна в двух слотах. Переподключите устройство и обновите данные."
        if line.get("conflict_reason") == "metadata":
            return "Нет точных данных об операторе или профиле. Дождитесь регистрации в сети и обновите данные."
        if line.get("conflict_reason") == "plmn_mismatch":
            return "Данные SIM и код оператора не совпадают. Дождитесь регистрации в сети и обновите данные."
        return "Данные SIM противоречат друг другу. Проверьте активные линии и обновите данные."
    missing = []
    if not str(line.get("imsi", "")).strip():
        missing.append("IMSI")
    if not str(line.get("iccid", "")).strip():
        missing.append("ICCID")
    if missing:
        return "недоступно, устройство не сообщило " + " и ".join(missing)
    try:
        normalized_selector(str(line.get("imsi", "")), str(line.get("iccid", "")))
    except BuildError:
        return "недоступно, устройство сообщило неполные данные SIM"
    return "готова"


def show_phone(overview: dict[str, object], catalog: dict[str, object]) -> tuple[dict[str, object] | None, list[dict[str, object]]]:
    family = matching_family(catalog, overview)
    from carrier_cdn.os_labels import os_title
    print(f"{overview.get('product')} · {os_title(overview.get('product'), overview.get('build'), overview.get('version'))}")
    if not family:
        print("ВНИМАНИЕ: для этой модели нет точного встроенного варианта; выбранный профиль может не примениться.")
    lines = list(overview.get("lines", []))
    if not lines:
        print("iPhone не сообщил активных SIM-линий.")
    else:
        print("SIM-линии:")
        for index, line in enumerate(lines, 1):
            print(f"  {index}. {line_label(line, index)} · {line_status(line)}")
    return family, lines


def choose_lines(lines: list[dict[str, object]], *, reset: bool = False) -> list[dict[str, object]] | None:
    usable = [line for line in lines if valid_line(line)]
    if not usable:
        raise BuildError("данные SIM пока недоступны; телефон не изменён")
    if len(usable) == 1:
        print(f"\nВыбрана единственная доступная линия: {line_label(usable[0])}")
        return usable
    print("\nДля каких SIM вернуть профиль, встроенный в iOS?" if reset
          else "\nНа какие SIM установить профили?")
    options: list[list[dict[str, object]]] = []
    if len(usable) > 1:
        options.append(usable)
        print("  1. Все доступные SIM" if reset
              else "  1. Все доступные SIM — профиль выбирается отдельно для каждой")
    for line in usable:
        options.append([line])
        print(f"  {len(options)}. Только {line_label(line)} · другую SIM не трогать")
    raw = input("Номер или Q для отмены: ").strip()
    if raw.casefold() == "q" or not raw:
        return None
    if raw.isdigit() and 1 <= int(raw) <= len(options):
        return options[int(raw) - 1]
    raise BuildError("неизвестный выбор SIM; телефон не изменён")


def is_active_row(row: dict[str, object], line: dict[str, object]) -> bool:
    """«активен» only for the exact version on the SIM (v6.2: before, both
    Telia_dk 68.0 and 73.0 were marked active when 68.0 was installed)."""
    if str(row.get("identifier")) != str(line.get("bundle_identifier")):
        return False
    active_version = str(line.get("bundle_version") or "")
    return not active_version or str(row.get("version")) == active_version


def is_mts_russia(line: dict[str, object]) -> bool:
    return operator_name(line) == "МТС"


def mts_telia_hint(offered: list[dict[str, object]], line: dict[str, object], query: str) -> str:
    """MTS (250-01) accepts Wi-Fi calling only with AES-128/SHA2-256/DH14 or
    AES-256/SHA1/DH14.  Telia_dk has that only up to 68.0 (iPhone 12-17, 16e,
    17e, Air; not iPhone 18 / Duo).  Searching for Telia on another model must
    not end with a profile that cannot give MTS Wi-Fi calling."""
    if "telia" not in query.casefold() or not is_mts_russia(line):
        return ""
    if any(str(row.get("identifier")) == "com.apple.Telia_dk"
           and str(row.get("version")) in {"68.0", "62.0"} for row in offered):
        return ""
    text = ("  Telia_dk 68.0 для этой модели нет. В Telia_dk 69–73 другие шифры звонков по Wi-Fi —"
            " шлюз МТС их не принимает.")
    alternatives = []
    for name in ("Vodafone_tr", "Vodafone_ro"):
        rows = sorted((row for row in offered if str(row.get("identifier")) == f"com.apple.{name}"),
                      key=_offer_sort_key)
        if rows:
            alternatives.append(f"{name} {rows[0].get('version')}")
    if alternatives:
        text += ("\n  Для звонков по Wi-Fi на МТС подойдёт " + " или ".join(alternatives)
                 + " (имя от сети, но конференции в них идут через сервер Турции или Румынии).")
    return text


# Operators by MCC/MNC of the SIM (the same codes the phone reports for a line).
OPERATORS = {
    ("250", "01"): "МТС", ("250", "99"): "Билайн", ("250", "02"): "МегаФон",
    ("250", "20"): "T2", ("250", "11"): "Yota", ("250", "50"): "СберМобайл",
    ("250", "62"): "Т-Банк Мобайл",
    ("257", "02"): "МТС BY", ("257", "01"): "A1", ("257", "04"): "life:)",
}

# Profiles that suit each operator (results of device tests, firmware analysis
# and forum reports, November 2026).  version None = the newest offered version.
# They head the profile list with a short note; there is no "main"/"backup"
# label on purpose — the user picks by the notes.
RECOMMENDED: dict[str, tuple[tuple[str, str | None, str], ...]] = {
    "МТС": (
        ("Vodafone_tr", None,
         "имя от сети, SMS по Wi-Fi, USSD через IMS, Wi-Fi-звонки и в роуминге; конференции через Турцию"),
        ("Telia_dk", "68.0",
         "конференции через МТС; надпись «Norlys», SMS в авиарежиме не работают, нет роуминга"),
        ("Telia_dk", "62.0", "как 68.0, но надпись «TELIA»"),
        ("Vodafone_ro", None,
         "имя от сети, SMS по Wi-Fi; конференции через Румынию, нет роуминга и USSD через IMS"),
    ),
    # Ufone_pk is gone on purpose: Preconditions=None without
    # RequirePreconditionsWhenMandatory breaks incoming VoLTE calls on Beeline
    # (SIP logs, 2026-11-18).  Every Beeline entry below rang on a real call.
    "Билайн": (
        ("Ncell_np", None, "HD-голос EVS, SMS и USSD через IMS, конференции через Билайн; APN «web» не правится"),
        ("MobiCom_mn", None, "как Ncell_np: HD-голос EVS, SMS и USSD через IMS; APN «internet» не правится"),
        ("MTN_cy", None, "HD-голос EVS, правка APN; SMS и USSD не через IMS, нет переключателя VoLTE"),
        ("Vodafone_hu", None, "HD-голос EVS, правка APN; конференции через Венгрию"),
    ),
    "МегаФон": (
        ("MTN_cy", None, "HD-голос EVS, правка APN; много отзывов"),
        ("Ncell_np", None, "HD-голос EVS, USSD через IMS; APN «web» не правится"),
    ),
    "T2": (("MTN_cy", None, "5G и VoLTE, правка APN"),),
    "Yota": (("MTN_cy", None, "сеть МегаФона: HD-голос EVS, правка APN"),),
    "МТС BY": (("Telia_dk", None, "5G, VoLTE и HD-голос EVS, конференции через МТС BY"),),
    "life:)": (("MTS_ua", None, "5G; VoLTE у life официально не запущен"),),
}


def operator_name(line: dict[str, object]) -> str | None:
    if line.get("conflict"):
        return None
    code = home_plmn(line.get("mcc"), line.get("mnc"))
    special = virtual_network(line, code)
    return special.operator if special else OPERATORS.get((code[:3], code[3:]))


def recommended_rows(offered: list[dict[str, object]],
                     line: dict[str, object]) -> list[tuple[dict[str, object], str]]:
    """(row, note) for the SIM's operator; only profiles that are offered for
    this iPhone (with settings for its board)."""
    result: list[tuple[dict[str, object], str]] = []
    if str(line.get("product", "")).startswith("iPad"):
        return []  # Phone radio experience is not a tablet recommendation.
    for name, version, note in RECOMMENDED.get(operator_name(line) or "", ()):
        identifier = f"com.apple.{name}"
        # Only variants with this board's modem file (.der.pri): those are the
        # ones checked with 5G on real phones.  E.g. Ufone_pk on iPhone 16e/17e/
        # Air/18 has a board override without the modem file — still offered,
        # but not recommended until 5G is confirmed there.
        rows = [row for row in offered if str(row.get("identifier")) == identifier
                and (version is None or str(row.get("version")) == version)
                and int(row.get("compatibility_score", 0)) >= 400
                and (name in WITHOUT_MODEM_FILE or has_modem_file(row, line))]
        if not rows:
            continue
        rows.sort(key=_offer_sort_key)
        chosen = rows[0]
        if all(chosen is not item for item, _ in result):
            result.append((chosen, note))
    return result


# Recommended although no board has a modem file: MTS_ua gives 5G on life:)
# and MegaFon by user reports.
WITHOUT_MODEM_FILE = {"MTS_ua"}


# IKE proposals the MTS ePDG (213.87.142.77) accepts: probed IKE_SA_INIT on
# 2026-11-17 — everything else (iOS defaults, AES-256/SHA2, GCM, other DH
# groups or PRF) gets NO_PROPOSAL_CHOSEN.  (encryption, integrity, PRF, DH)
MTS_IKE_PROPOSALS = {("AES-128", "SHA2-256", "SHA2-256", 14), ("AES-256", "SHA1-96", "SHA1-160", 14)}


# Reuse one row across SIMs and nearby recommendations, not every parsed
# plist in an entire catalogue. Rendering boundaries clear this LRU as well.
@functools.lru_cache(maxsize=16)
def profile_snapshot(path: str, board: str) -> tuple[dict,dict | None]:
    """Profile settings for one board according to the same rules as the comparison."""
    if str(path).startswith("cdn/"):
        cdn = _cdn_integration()
        if cdn is None:
            return {},None
        cached = cdn.cached_bundle(str(path))
        if cached is None:
            # Listing/recommendation rendering must never download a full
            # package.  The package is materialized only by prepare_package.
            return {},None
        directory = cached
        from carrier_cdn.provider import displayed_plists
        payload = displayed_plists(str(path), directory)
    else:
        directory = bundle_path(path)
        payload = None
    from carrier_semantics import read_parameters
    from profile_info import profile_details
    try:
        if payload is None:
            payload=read_parameters(directory)
        product=str(path).split("/",2)[1] if str(path).startswith("cdn/") else ""
        return profile_details(payload,board,product)
    except (OSError,ValueError,RecursionError):
        return {},None


def bundle_settings(path: str,board: str) -> dict:
    return profile_snapshot(path,board)[0]


# Existing readers clear this at observation boundaries.
bundle_settings.cache_clear=profile_snapshot.cache_clear


def _get(document: object, *path: str) -> object:
    for key in path:
        if not isinstance(document, dict):
            return None
        document = document.get(key)
    return document


def mts_wifi_calling(profile: dict[str, object], line: dict[str, object]) -> bool:
    """True when the profile can give Wi-Fi calling on MTS: one of the two IKE
    proposals the MTS gateway accepts, the gateway address built from the SIM
    (or not set) and Wi-Fi calling not switched off without MTS permission."""
    if not profile.get("path"):
        return False
    settings = bundle_settings(str(profile["path"]), board_short(line.get("hardware")))
    ike = _get(settings, "TechSettings", "IKE")
    if not isinstance(ike, dict):
        return False

    def values(value: object) -> list[object]:
        return list(value) if isinstance(value, (list, tuple)) else [value]

    # A proposal may list several algorithms per field; any combination counts.
    matches = any(
        (encryption, integrity, prf, group) in MTS_IKE_PROPOSALS
        for item in (ike.get("Proposals") or []) if isinstance(item, dict)
        for encryption in values(item.get("EncryptionAlgorithm"))
        for integrity in values(item.get("IntegrityAlgorithm"))
        for prf in values(item.get("PRFAlgorithm"))
        for group in values(item.get("DHGroup"))
    )
    address = str(ike.get("RemoteAddress") or "")
    allowed = _get(settings, "IMSConfig", "EnableWiFiCallingWithoutEntitlement") is not False
    return matches and (not address or "$" in address) and allowed


def has_modem_file(profile: dict[str, object], line: dict[str, object]) -> bool:
    """The board override names a modem settings file (DerPriFileName)."""
    if "has_modem" in profile:
        return bool(profile.get("has_modem"))
    if not profile.get("path"):
        return False
    return bool(bundle_settings(str(profile["path"]), board_short(line.get("hardware"))).get("DerPriFileName"))


def apn_editable(profile: dict[str, object], line: dict[str, object]) -> tuple[bool, str]:
    """Legacy query. Return a name only for a unique public data APN."""
    if not profile.get("path"):
        return False, ""
    settings = bundle_settings(str(profile["path"]), board_short(line.get("hardware")))
    from profile_info import apn_points, apn_policy
    points = apn_points(settings)[1]
    return apn_policy(settings)[0], points[0] if len(points)==1 else ""


def breaks_beeline_incoming(profile: dict[str, object], line: dict[str, object]) -> bool:
    """True when the profile sets IMS Signaling Preconditions to 'None' without
    defining RequirePreconditionsWhenMandatory. On Beeline (250-99), incoming
    calls fail with BYE cause 127 because iPhone answers 183 Require: precondition
    without preconditions in SDP (tested on real iPhone 17 Pro Max, 2026-11-18)."""
    if not profile.get("path"):
        return False
    settings = bundle_settings(str(profile["path"]), board_short(line.get("hardware")))
    sig = _get(settings, "IMSConfig", "Signaling")
    if not isinstance(sig, dict):
        return False
    return sig.get("Preconditions") == "None" and "RequirePreconditionsWhenMandatory" not in sig


def profile_warnings(row: dict[str, object], line: dict[str, object]) -> list[str]:
    """Warnings for a chosen profile, reusable by the GUI preflight."""
    access=[]
    if row.get("path"):
        from profile_info import apn_notices
        access=apn_notices(bundle_settings(str(row["path"]),board_short(line.get("hardware"))))
    if str(line.get("product", "")).startswith("iPad"):
        return ["Поддержка iPad Cellular экспериментальная. Проверьте сотовые данные и режим модема. Голосовые услуги iPhone на планшет не переносятся.",*access]
    warnings = []
    if (is_mts_russia(line) and str(row.get("identifier")) != "com.apple.MTS_ru"
            and not mts_wifi_calling(row, line)):
        warnings.append(
            f"Есть риск, что с {row['label']} звонков по Wi-Fi на МТС не будет. "
            "В настройках не найдено известное приложению сочетание параметров для этой сети. "
            "Проверьте доступность услуги у оператора."
        )
    if operator_name(line) == "Билайн" and breaks_beeline_incoming(row, line):
        warnings.append(
            "Известны случаи, когда с такими настройками входящие звонки на Билайне не проходят. Выберите профиль с пометкой ★."
        )
    warnings.extend(access)
    return warnings


def choice_warnings(row: dict[str, object], line: dict[str, object]) -> None:
    warnings = profile_warnings(row, line)
    for text in warnings:
        print("\n  ⚠ " + text)
    if warnings:
        print("  Отменить можно на следующем шаге: не вводите INSTALL.")


def choose_profile(profiles: list[dict[str, object]], line: dict[str, object]) -> dict[str, object] | None:
    offered = offered_profiles(profiles)
    board = board_short(line.get("hardware")) or "?"
    operator = operator_name(line)
    recommended = recommended_rows(offered, line)
    notes_for = {id(row): note for row, note in recommended}
    recommended_only = [row for row, _ in recommended]
    full_catalog = False
    mts = is_mts_russia(line)
    query, page = "", 0
    while True:
        ordered = (offered if full_catalog else recommended_only)
        rows = [row for row in ordered if profile_matches_query(row, query)]
        pages = max(1, (len(rows) + PROFILE_PAGE - 1) // PROFILE_PAGE)
        page = min(page, pages - 1)
        shown = rows[page * PROFILE_PAGE:(page + 1) * PROFILE_PAGE]
        print(f"\n" + ("Рекомендуемые пакеты" if not full_catalog else "Все доступные пакеты")
              + f" для {line_label(line)}")
        print(f"Только версии с настройками для этого iPhone (плата {board}); "
              f"совместимых пакетов: {len(offered)}.")
        if not full_catalog:
            print(f"Показаны только рекомендации для {operator}. "
                  "Полный каталог открывается отдельной командой A."
                  if recommended else
                  "Для этой линии нет рекомендованных пакетов; введите A для полного каталога.")
        if mts:
            print("Wi-Fi-звонки на МТС дают только профили с пометкой «Wi-Fi-звонки на МТС».")
        print(f"Поиск: {query or 'все'} · найдено {len(rows)} · страница {page + 1}/{pages}")
        for index, row in enumerate(shown, 1):
            notes = []
            if id(row) in notes_for:
                notes.append(f"★ {notes_for[id(row)]}")
            if is_active_row(row, line):
                notes.append("активен")
            if any(str(other["identifier"]) == str(row["identifier"])
                   and _offer_rank(other) > _offer_rank(row) for other in offered):
                notes.append("проверенная старая версия" if row.get("tested", True) else "старая версия")
            elif row.get("legacy"):
                notes.append("старая версия")
            if mts and mts_wifi_calling(row, line):
                notes.append("Wi-Fi-звонки на МТС")
            if row.get("compatibility"):
                notes.append(str(row["compatibility"]))
            suffix = " · " + ", ".join(notes) if notes else ""
            print(f"  {index:2}. {row['label']}{suffix}")
        if not rows and query:
            hidden = [row for row in profiles if profile_matches_query(row, query)]
            if hidden:
                print(f"  Для этого iPhone подходящих версий нет. Есть {len(hidden)} для других моделей "
                      f"iPhone — на плату {board} они не рассчитаны, и программа их не устанавливает.")
        hint = mts_telia_hint(offered, line, query)
        if hint:
            print(hint)
        print("Команды: номер · N/P страницы · текст или /текст — поиск · C очистить · "
              + ("A — весь каталог" if not full_catalog else "R — только рекомендации")
              + " · Q отмена")
        raw = input("Пакет или поиск: ").strip()
        if raw.casefold() == "q":
            return None
        if raw.casefold() == "a" and not full_catalog:
            full_catalog, query, page = True, "", 0
        elif raw.casefold() == "r" and full_catalog:
            full_catalog, query, page = False, "", 0
        elif raw.casefold() == "n":
            page = min(page + 1, pages - 1)
        elif raw.casefold() == "p":
            page = max(page - 1, 0)
        elif raw.casefold() == "c":
            query, page = "", 0
        elif raw.startswith("/"):
            query, page = raw[1:].strip(), 0
        elif raw.isdigit() and 1 <= int(raw) <= len(shown):
            choice_warnings(shown[int(raw) - 1], line)
            return shown[int(raw) - 1]
        elif raw.isdigit() and shown:
            print(f"Нет пакета с номером {raw} на этой странице (1–{len(shown)}). "
                  "Чтобы искать цифры, введите /" + raw)
        elif raw:
            query, page = raw, 0
        else:
            print("Неверный выбор.")


def _expected_serials(items: list[dict[str, object]]) -> set[str]:
    return {str(item["state"].get("udid")) for item in items if item["state"].get("udid")}


def _is_active(line: dict[str, object] | None, desired: dict[str, object], *,
               exact: bool = False) -> bool:
    if not line or line.get("bundle_identifier") != desired["bundle_identifier"]:
        return False
    try:
        current = version_tuple(line.get("bundle_version"))
        wanted = version_tuple(desired["bundle_version"])
        return current == wanted if exact else current >= wanted
    except BuildError:
        return False


def _swallow_task_result(task: "asyncio.Future[object]") -> None:
    """Read the outcome so a task we had to abandon cannot log a warning."""
    with contextlib.suppress(BaseException):
        task.exception()


async def _read_states_once(timeout: float = 25) -> dict[str, object]:
    """Read the phone state without confusing a broken read with a real stop.

    pymobiledevice3 raises CancelledError from its own socket cleanup when the
    USB link disappears while a read is in flight.  Awaited directly (and
    especially inside asyncio.wait_for) that looks exactly like the operation
    being cancelled and would abort the whole run with a traceback during the
    reboot after a send.  The read therefore runs as a child task: cancellation
    aimed at this operation escapes from asyncio.wait itself and is re-raised
    untouched, while a read that cancelled itself is reported as
    LostStateReading and retried by the caller like any other poll error.
    """
    task = asyncio.ensure_future(read_states())
    task.add_done_callback(_swallow_task_result)
    try:
        done, _ = await asyncio.wait({task}, timeout=timeout)
    except BaseException:
        task.cancel()
        raise
    if not done:
        # cancel() plus the done-callback is the whole cleanup: awaiting the child
        # here would be an await point where a cancellation of this operation can
        # be swallowed, turning a real stop into a timeout.
        task.cancel()
        raise asyncio.TimeoutError("чтение состояния iPhone не завершилось")
    if task.cancelled():
        raise LostStateReading("чтение состояния iPhone прервалось при обрыве связи")
    return task.result()


async def _read_states_waiting(timeout: float = 25) -> dict[str, object]:
    """Read a full snapshot, waiting out a brief USB disappearance.

    Applying the previous carrier package, or a transient usbmux hiccup, can
    remove the phone for a few polls.  send_once already waits the same
    bounded time; the final pre-send snapshot must not turn that into an
    immediate refusal.
    """
    loop = asyncio.get_running_loop()
    deadline = loop.time() + RECONNECT_TIMEOUT
    last_error: BaseException | None = None
    while (remaining := deadline - loop.time()) > 0:
        if reconnect.pairing_stopped():
            raise BuildError("Доверие отклонено. Повторное чтение USB остановлено.")
        try:
            return await _read_states_once(min(timeout, remaining))
        except (DeviceAbsent, OSError, asyncio.TimeoutError, PyMobileDevice3Exception) as exc:
            if reconnect.trust_declined(exc):
                raise BuildError(explain_error(exc)) from exc
            last_error = exc
        await asyncio.sleep(min(POLL_INTERVAL, max(0, deadline - loop.time())))
    raise BuildError("Не удалось повторно прочитать устройство по USB. Проверьте подключение.") from last_error


async def _observe_restart(items, *, reset=False):
    """Start the cancellable phase only once the last USB command has returned.

    Polling cannot submit a package. All receipt changes and any subsequent
    rollback stage stay on the operation thread after successful verification.
    """
    serials = _expected_serials(items)
    if len(serials) != 1 or any(not item["state"].get("udid") for item in items):
        raise reconnect.WaitEnded("identity")
    with reconnect.observation_window():
        rebooted = await reconnect.observe(
            lambda: wait_for_reboot(serials), REBOOT_DOWN_TIMEOUT, "down")
        log("restart", result="observed" if rebooted else "not_observed")
        if rebooted:
            print("Устройство перезагружается. После включения разблокируйте его кодом.")
        else:
            print("Отключение по USB не замечено. Проверяю текущее состояние устройства.")
        limit = VERIFY_TIMEOUT if rebooted else POLL_INTERVAL * 3
        read_result = wait_for_reset if reset else wait_for_plan
        async def same_device():
            with reconnect.only_device(next(iter(serials))):
                return await read_result(items, timeout=limit)

        matched, seen = await reconnect.observe(
            same_device, limit, "boot" if rebooted else "uncertain")
    return rebooted, matched, seen


def _same_after_restart(overview, items):
    # An expected SIM alone cannot authorize a different device or OS.
    for item in items:
        original = item["state"]
        for field in ("udid", "product", "hardware", "version", "build"):
            if original.get(field) and original[field] != overview.get(field):
                return False
    return True


def _restart_line(overview, digest, original=None):
    # Never merge stale polls or choose arbitrarily between duplicate SIM rows.
    rows = []
    for line in overview.get("lines", []):
        if not isinstance(line, dict):
            continue
        try:
            if selector_digest(line) == digest:
                rows.append(line)
        except BuildError:
            continue
    if len(rows) != 1 or not valid_line(rows[0]):
        return None
    line = rows[0]
    slot = line.get("slot")
    if slot not in ("kOne", "kTwo") or sum(
            isinstance(row, dict) and row.get("slot") == slot
            for row in overview.get("lines", [])) != 1:
        return None
    if original and any(original.get(k) and original[k] != line.get(k) for k in ("slot", "mcc", "mnc")):
        return None
    if original and network_key(original) != network_key(line):
        return None
    return line


def _confirmed_package(line, entry):
    """Receipt for an installation, never a version-order or downgrade test.

    The legacy sort key intentionally discards suffixes and trailing zeroes.
    It is not proof of the particular version named in a signed package.
    """
    version = str(entry.get("bundle_version") or "")
    return bool(line and entry.get("bundle_identifier") and
                line.get("bundle_identifier") == entry.get("bundle_identifier") and
                re.fullmatch(r"[0-9]{1,6}(?:\.[0-9]{1,6}){0,6}", version) and
                version_tuple(version) != (0,) and
                str(line.get("bundle_version") or "") == version)


async def wait_for_plan(
    items: list[dict[str, object]], timeout: float | None = None,
) -> tuple[dict[str, dict[str, object]], dict[str, dict[str, object]]]:
    """Poll after the restart.  Returns (verified, last_seen) keyed by selector hash."""
    loop = asyncio.get_running_loop()
    deadline = loop.time() + (VERIFY_TIMEOUT if timeout is None else timeout)
    verified: dict[str, dict[str, object]] = {}
    last_seen: dict[str, dict[str, object]] = {}
    while loop.time() < deadline:
        await asyncio.sleep(min(POLL_INTERVAL, max(0, deadline - loop.time())))
        remaining = deadline - loop.time()
        if remaining <= 0:
            break
        try:
            overview = await _read_states_once(min(25, remaining))
        except POLL_ERRORS as exc:
            reconnect.poll_error(exc)
            continue
        if loop.time() > deadline:
            break
        if not _same_after_restart(overview, items):
            reconnect.progress("other")
            continue  # another phone is attached; keep waiting for ours
        verified = {}
        mismatches = []
        for item in items:
            key = str(item["manifest"]["selector_sha256"])
            line = _restart_line(overview, key, item["state"])
            if line is not None and not _state_matches_manifest(line, item["manifest"]):
                line = None
            if line is not None:
                last_seen[key] = line
                entry = item["entry"]
                if _confirmed_package(line, entry):
                    verified[key] = line  # type: ignore[assignment]
                elif line.get("bundle_identifier") == entry.get("bundle_identifier"):
                    mismatches.append((line.get("slot"), entry.get("bundle_version"), line.get("bundle_version")))
        reconnect.progress("version" if mismatches else "lines", mismatches)
        if len(verified) == len(items):
            break
    return verified, last_seen


async def wait_for_reboot(serials: set[str], timeout: float | None = None) -> bool:
    """True once the phone has left usbmux, i.e. the restart really started.

    Verifying before that could read the pre-reboot state and report success
    that iOS later discards during the reboot.
    """
    from pymobiledevice3.usbmux import list_devices

    loop = asyncio.get_running_loop()
    deadline = loop.time() + (REBOOT_DOWN_TIMEOUT if timeout is None else timeout)
    while loop.time() < deadline:
        try:
            devices = await asyncio.wait_for(list_devices(), max(0.001, min(10, deadline - loop.time())))
        except (OSError, asyncio.TimeoutError, PyMobileDevice3Exception):
            reconnect.progress("retry")
            # A failed query says nothing about whether the phone disconnected.
            await asyncio.sleep(min(1.0, POLL_INTERVAL, max(0, deadline - loop.time())))
            continue
        present = [
            device for device in devices if getattr(device, "connection_type", "") == "USB"
            and (not serials or str(getattr(device, "serial", "")) in serials)
        ]
        if not present:
            return loop.time() <= deadline
        await asyncio.sleep(min(1.0, POLL_INTERVAL, max(0, deadline - loop.time())))
    return False


async def wait_for_selected_lines(items: list[dict[str, object]], timeout: float | None = None) -> bool:
    return await _wait_selected(items, timeout, reset=False)


async def wait_for_selected_lines_by_digest(items: list[dict[str, object]],
                                            timeout: float | None = None) -> bool:
    return await _wait_selected(items, timeout, reset=True)


async def _wait_selected(items, timeout, *, reset):
    """Wait for one complete snapshot between transfers. Never resend here."""
    owners = {device_identity(item['state']) for item in items}
    if len(owners) != 1 or () in owners:
        return False
    expected = owners.pop()
    loop = asyncio.get_running_loop()
    deadline = loop.time() + (RECONNECT_TIMEOUT if timeout is None else timeout)
    while (remaining := deadline - loop.time()) > 0:
        if remaining <= POLL_INTERVAL:
            return False
        await asyncio.sleep(POLL_INTERVAL)
        if (remaining := deadline - loop.time()) <= 0:
            return False
        try:
            with reconnect.only_device(expected[0]):
                overview = await _read_states_once(min(25, remaining))
        except POLL_ERRORS as exc:
            if reconnect.trust_declined(exc) or reconnect.error_state(exc) in ('other','multiple'):
                return False
            continue
        if device_identity(overview) != expected:
            return False
        for item in items:
            digest = item["digest"] if reset else item["manifest"]["selector_sha256"]
            line = _restart_line(overview, digest, item["state"])
            if line is None or (not reset and not _state_matches_manifest(line, item["manifest"])):
                break
        else:
            return True
    return False


def _state_matches_manifest(state: dict[str, object], manifest: dict[str, object]) -> bool:
    try:
        check_state(state, manifest, "forward")
        return True
    except BuildError:
        return False


def _now() -> str:
    return datetime.now(timezone.utc).isoformat()


def _short_profile(line: dict[str, object] | None) -> str:
    if not line:
        return "линия не найдена"
    return f"{carrier_name(line)} {line.get('bundle_version', '')}".strip()


def _receipt_started(path: Path, receipt: dict[str, object]) -> float:
    try:
        created=datetime.fromisoformat(str(receipt.get("started_utc", "")))
        return (created if created.tzinfo else created.replace(tzinfo=timezone.utc)).timestamp()
    except (OSError, OverflowError, TypeError, ValueError):
        try:
            return path.stat().st_mtime
        except OSError:
            return 0.0


def _reserve_receipt(batch_key: str, *, switch_folder: Path | None = None) -> Path:
    """Keep the original file name, but never overwrite an earlier attempt."""
    root = state_root() if switch_folder is None else switch_folder
    tag = "install" if switch_folder is None else "switch"
    stamp=datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S")
    for i in range(4):
        suffix="" if i==0 else f"-{stamp}-{uuid.uuid4().hex[:12]}"
        path=root/f"{batch_key}{suffix}-{tag}-result.json"
        if not private_file(path):
            raise BuildError("Проверьте путь к записи об установке.")
        try:
            with path.open('xb'):
                pass
        except FileExistsError:
            continue
        return path
    raise BuildError("Не удалось создать новую запись об установке.")


def _release_marker(path: Path,expected: bytes) -> bool:
    """A marker that changed while the user was answering must be preserved."""
    try:
        if private_bytes(path,4096)!=expected:
            return False
        path.unlink()
        return True
    except OSError:
        return False


def _reserve_marker(path: Path) -> bytes:
    if not private_file(path):
        raise BuildError("Путь к файлу предыдущей попытки недоступен.")
    token=("CarrierPrism "+uuid.uuid4().hex+"\n").encode("ascii")
    with path.open('xb') as handle:
        try:
            handle.write(token)
            handle.flush()
            os.fsync(handle.fileno())
        except BaseException:
            handle.close()
            _release_marker(path,token)
            raise
    return token


def latest_receipt(batch_key: str) -> dict[str, object]:
    newest: tuple[float, dict[str, object]] = (-1.0, {})
    for path in state_root().glob(f"{batch_key}-*install-result.json"):
        try:
            receipt = read_private_receipt(path)
        except (OSError, ValueError, RecursionError):
            continue
        if isinstance(receipt, dict):
            newest = max(newest, (_receipt_started(path, receipt), receipt), key=lambda item: item[0])
    return newest[1]


def confirm_retry(previous: dict[str, object], items: list[dict[str, object]]) -> bool:
    """A marker alone does not establish whether the last transfer succeeded."""
    phase = previous.get("phase")
    stage = PHASE_RU.get(phase) if isinstance(phase, str) else None
    raw = previous.get("started_utc")
    when = ""
    if isinstance(raw, str) and len(raw) <= 48:
        with contextlib.suppress(ValueError, OverflowError):
            stamp = datetime.fromisoformat(raw)
            if stamp.tzinfo is None:
                stamp = stamp.replace(tzinfo=timezone.utc)
            when = stamp.astimezone(timezone.utc).strftime(" (%Y-%m-%d %H:%M UTC)")
    print(f"\nВНИМАНИЕ · Такой план уже запускали{when}.")
    print("Последняя запись · " + (stage or "этап неизвестен") + ".")
    print("Сейчас на устройстве")
    for item in items:
        print(f"    {slot_label(item['state'].get('slot'))}: {_short_profile(item['state'])}"
              f" (нужен {item['profile']['label']})")
    print("Пакет уже мог примениться. Если есть сомнения, ответьте Q и сначала "
          "перечитайте устройство по USB через пункт 4. Сверьте каждую SIM.")
    if os.environ.get("CARRIER_TUI") == "1":
        # Textual has no blocking stdin prompt.  Refuse the unsafe retry and
        # surface the explanation in the TUI instead of hanging a worker.
        log("retry_prompt", phase=phase, accepted=False, mode="tui")
        return False
    answer = input("Для повторной отправки введите RETRY (или Q): ").strip()
    log("retry_prompt", phase=phase, accepted=answer == "RETRY")
    return answer == "RETRY"


ROLLBACK_UNLOCK_TIMEOUT = 180


async def _dispatch(payload: bytes, serial: str | None, *, not_after: float | None = None) -> None:
    if reconnect.pairing_stopped():
        raise BuildError("Доверие отклонено. Отправка остановлена.")
    # Sticky across all lines and recovery stages. From here on even a lost
    # response must never be reported as proof that no transfer was attempted.
    reconnect.mark_transfer()
    await send_once(payload, expected_serial=serial, not_after=not_after)


async def _send_recovery_wait_unlock(payload: bytes, expected_serial: str | None,
                                     recheck, timeout: float | None = None) -> None:
    """Retry only a proven password refusal BEFORE transfer, never an IPCC send.

    send_once distinguishes pre-transfer service-open failures from uncertain
    transfer results. Re-read the same phone/SIM/profile before each retry.
    """
    loop = asyncio.get_running_loop()
    deadline = loop.time() + (ROLLBACK_UNLOCK_TIMEOUT if timeout is None else timeout)

    def expired() -> BuildError:
        return BuildError('Время ожидания истекло. Пакет восстановления не отправлен. '
                          'Проверьте подключение, разблокируйте устройство и заново выберите откат.')

    while True:
        if loop.time() >= deadline:
            raise expired()
        try:
            await _dispatch(payload, expected_serial, not_after=deadline)
            return
        except PreTransferConnectionError as exc:
            if not _exception_is(exc.__cause__, 'PasswordRequiredError', 'PasscodeRequiredError'):
                raise
            # Wait for the owner. A retry is allowed only after a SUCCESSFUL
            # device/SIM/profile recheck; a transient read failure keeps
            # waiting (the 180-second budget stays authoritative), and a proof
            # failure ends the wait without any send.
            while True:
                if loop.time() >= deadline:
                    raise expired() from exc
                print('Разблокируйте iPhone для продолжения восстановления; пакет ещё не отправлен.')
                await asyncio.sleep(min(POLL_INTERVAL, max(0, deadline - loop.time())))
                if loop.time() >= deadline:
                    raise expired() from exc
                remaining = deadline - loop.time()
                if remaining <= 0:
                    raise expired() from exc
                try:
                    # One recheck may retry a lost USB link for a minute; it
                    # must never run past the unlock budget.
                    await asyncio.wait_for(recheck(), timeout=remaining)
                except asyncio.TimeoutError as check_error:
                    # TimeoutError is an OSError subclass: catch it before
                    # POLL_ERRORS so the deadline ends the wait.
                    raise expired() from check_error
                except BuildError:
                    # Device/SIM/profile proof failed: never retry on change.
                    raise
                except RecheckUnavailable:
                    continue
                except POLL_ERRORS:
                    continue
                # The recheck itself may have used the remaining budget: a
                # send after the 180-second deadline is never allowed.
                if loop.time() >= deadline:
                    raise expired() from exc
                break


def require_pending(rows) -> None:
    """The operation that published the pending receipt is still its owner."""
    for row in rows:
        if (not row.get("pending_record") or load_binding(row["state"]) != row["pending_record"]
                or load_verified_evidence(row["state"]) != row["check_record"]):
            raise BuildError(f"{slot_label(row['state'].get('slot'))} · запись привязки изменилась. "
                             "Прочитайте устройство заново и проверьте выбранные SIM.")


def stage_observation(row, state):
    """Persist the USB observation before confirming this attempt's binding."""
    require_pending([row])
    observed={}
    record_verified_evidence(state,state,attempt=row["binding_attempt"],snapshot=observed)
    row["check_record"]=observed


def publish_observation(row, state, owner, *, staged):
    """Fail closed if another attempt took over during the USB wait."""
    require_pending([row])
    written={}
    save_binding(state, BINDING_BOUND, identity=state, reason="install-verified",
                 required=True, after_send=True, device=owner,attempt=row["binding_attempt"],
                 snapshot=written)
    if not written or load_binding(state)!=written or load_verified_evidence(state)!=row["check_record"]:
        raise BuildError("Данные подтверждения изменились. Сохраните папку Data и проверьте устройство по USB.")
    if staged:
        discard_verified_evidence(state,expected=row["check_record"])


async def execute_plan(
    plan: list[tuple[dict[str, object], dict[str, object], Path]],
    *, remember_original: bool = True, operation: str = "multi-line-carrier-install",
    preserve_baseline: bool = False, attempts: dict[str,str] | None = None,
) -> int:
    fresh = await _read_states_waiting(25)
    targets = {line.get("slot"): (str(profile.get("identifier", "")).removeprefix("com.apple."),
                                  str(profile.get("version", ""))) for line, profile, _ in plan}
    reconnect.check_selection(fresh, (row.get("slot") for row, _, _ in plan), targets)
    log_overview(fresh)
    require_supported_ios(fresh)
    items = []
    for original, profile, package_dir in plan:
        _require_same_device(original, fresh)
        manifest = load_manifest(package_dir)
        matches = [
            line for line in fresh.get("lines", [])
            if _state_matches_manifest(line, manifest)
        ]
        if len(matches) != 1:
            raise BuildError(
                f"{slot_label(original.get('slot'))} не найдена по точному селектору SIM; "
                "установка не выполнялась"
            )
        state = matches[0]
        if _restart_line(fresh, manifest.get("selector_sha256"), original) is not state:
            raise BuildError("состав SIM изменился после подтверждения. Обновите данные устройства")
        if any(state.get(k) != original.get(k) for k in ('bundle_identifier','bundle_version','mcc','mnc')):
            if operation == 'update-bindings':
                raise BuildError("текущий профиль SIM изменился после подтверждения UPDATE; телефон не изменён")
            raise BuildError("текущий профиль SIM изменился после подтверждения. Пакет не отправлен")
        _require_manifest_target(manifest, state, required=True)
        if remember_original:
            # Installation (not a return to the original): re-check the package
            # against the iPhone that is connected right now.
            require_suitable(profile, state)
        else:
            # Restore also writes a package; the channel/static-build policy
            # must not be bypassed by the restore path.
            require_profile_installable(profile, state)
        from carrier_cdn.origin import for_preparation
        entry = package_entry_for(manifest, "forward")
        if (entry.get("bundle_identifier") != profile.get("identifier")
                or entry.get("bundle_version") != profile.get("version")):
            raise BuildError("Подготовленный пакет не совпадает с выбранным профилем SIM. Проверьте план.")
        payload = inspect_package(package_dir, "forward", manifest, original=for_preparation(profile),
                                  target=state)
        _require_version_identity(state, entry)
        exact_active = operation in ("update-bindings", "rollback-bindings")
        if _is_active(state, entry, exact=exact_active) and not profile.get("content_update"):
            current_version = str(state.get("bundle_version", ""))
            if current_version and current_version != str(entry["bundle_version"]):
                print(f"{slot_label(state.get('slot'))}: уже активна более новая версия "
                      f"{carrier_name(state)} {current_version}; установка {profile['label']} не нужна.")
            else:
                print(f"{slot_label(state.get('slot'))}: {profile['label']} уже активен; установка не нужна.")
            continue
        # An unresolved attempt blocks any new send, including the menu item 7
        # restore path: a revert entry point must not route around it.
        refuse_unresolved_attempt(state, profile.get("label"))
        if remember_original:
            refuse_downgrade_over_own_package(state, entry.get("bundle_identifier"),
                                              entry.get("bundle_version"), profile.get("label"))
        items.append({"state": state, "profile": profile, "manifest": manifest,
                      "payload": payload, "entry": entry})
    if not items:
        print("Все выбранные профили уже активны; телефон не изменён.")
        return 0

    # Every entry that can write a package refuses while a previous attempt is
    # unresolved.  build_plan checks this too; execute_plan is repeated here
    # because the plan-level path (menu item 7, tools) reaches it directly and
    # a revert package must not become a route around the gate.
    for item in items:
        refuse_unresolved_attempt(item["state"], item["profile"].get("label"))
    installation = remember_original and not preserve_baseline
    if installation:
        _require_return(items)

    # The binding is invalidated BEFORE the first byte reaches the phone: from
    # here on the SIM may be bound to our package even if the send result is
    # lost, so a later lower version must not be allowed on a guess.  This
    # record is required: if it cannot be persisted, nothing is sent at all.
    previous_bindings: dict[str, dict[str, object] | None] = {}
    published: list[dict[str, object]] = []
    def restore_not_started(rest: dict[str, object]) -> bool:
        digest=str(rest["manifest"]["selector_sha256"])
        restored=restore_binding(rest["state"],previous_bindings[digest],attempt=rest["binding_attempt"],
                                 expected=rest["pending_record"] or None)
        if restored and attempts is not None and attempts.get(digest)==rest["binding_attempt"]:
            del attempts[digest]
        return restored

    try:
        for item in items:
            digest = str(item["manifest"]["selector_sha256"])
            previous = load_binding(item["state"])
            previous_bindings[digest] = previous
            item["check_record"]=load_verified_evidence(item["state"])
            # Publish the rollback candidate before the required write: a
            # write that succeeds but fails readback must restore this SIM too.
            attempt=_new_attempt()
            item["binding_attempt"]=attempt
            item["pending_record"]={}
            published.append(item)
            save_binding(item["state"], BINDING_PENDING,
                         identity={"bundle_identifier": item["entry"]["bundle_identifier"],
                                   "bundle_version": item["entry"]["bundle_version"]},
                         live_before=_protected_predecessor(previous, item["state"],
                                                            item["state"]),
                         reason=operation, required=True, device=fresh, attempt=attempt,
                         snapshot=item["pending_record"])
            if attempts is not None:
                attempts[digest]=attempt
    except BaseException:
        for item in published:
            restore_not_started(item)
        raise

    marker = None
    receipt_path = None
    marker_token = None
    receipt_created = False
    try:
        material = [(item["manifest"]["selector_sha256"], item["entry"]["sha256"]) for item in items]
        batch_key = hashlib.sha256(json.dumps(material, sort_keys=True).encode()).hexdigest()[:16]
        marker = state_root() / f".{batch_key}-install.once"
        if marker.exists():
            # v5.5 refused here forever, with no way to clear the marker from
            # the menu.  Now the user sees the previous attempt and decides.
            prior_marker=private_bytes(marker,4096)
            if not confirm_retry(latest_receipt(batch_key), items):
                for item in items:
                    restore_not_started(item)
                print("Отменено; телефон не изменён.")
                return 0
            require_pending(items)
            if installation:
                _require_return(items)
            if not _release_marker(marker,prior_marker):
                raise BuildError("Сведения о предыдущей попытке изменились. Прочитайте устройство заново.")
        receipt: dict[str, object] = {
            "operation": operation, "started_utc": _now(),
            "phase": "checked", "before": [safe_state(item["state"]) for item in items],
            "desired": [{"slot": item["state"].get("slot"),
                         "bundle_identifier": item["entry"]["bundle_identifier"],
                         "bundle_version": item["entry"]["bundle_version"]} for item in items],
            "selector_hashes": [item["manifest"]["selector_sha256"] for item in items],
            "identifiers_recorded": False, "app_version": APP_VERSION,
        }
        marker_token=_reserve_marker(marker)
        receipt_path=_reserve_receipt(batch_key)
        receipt_created = True
        write_receipt(receipt_path, receipt)
        log("plan", operation=operation, desired=receipt["desired"])
    except BaseException:
        # No byte has reached the phone in this block.  Remove the new marker
        # and restore every predecessor that was already published as pending.
        try:
            if marker_token and marker is not None:
                _release_marker(marker,marker_token)
            if receipt_created and receipt_path is not None:
                with contextlib.suppress(OSError):
                    if private_file(receipt_path):
                        receipt_path.unlink(missing_ok=True)
        finally:
            # Binding restoration must run even if diagnostic cleanup fails.
            for item in published:
                restore_not_started(item)
        raise

    sent: list[dict[str, object]] = []        # transfer finished or ambiguous: never resend
    uncertain: list[dict[str, object]] = []
    rejected: list[tuple[dict[str, object], str]] = []
    not_sent: list[tuple[dict[str, object], str]] = []

    def save(phase: str, **extra: object) -> None:
        receipt["phase"] = phase
        receipt["sent_selector_hashes"] = [i["manifest"]["selector_sha256"] for i in sent]
        if uncertain:
            receipt["uncertain_selector_hashes"] = [i["manifest"]["selector_sha256"] for i in uncertain]
        if rejected:
            receipt["rejected"] = [{"slot": i["state"].get("slot"), "reason": scrub(r)} for i, r in rejected]
        if not_sent:
            receipt["not_sent"] = [{"slot": i["state"].get("slot"), "reason": scrub(r)} for i, r in not_sent]
        receipt.update(extra)
        write_receipt(receipt_path, receipt)

    def _save_safely(phase: str, **extra: object) -> None:
        """Receipt write that must not abort work already done on the phone.

        A full disk, a read-only file or a broken lock must not skip the
        restart and the verification that follow a real send, and must not
        replace an honest result with a traceback.  The durable pre-send
        attempt record is written elsewhere and is not weakened here.
        """
        try:
            save(phase, **extra)
        except (OSError, BuildError):
            log("receipt", result="not-saved", phase=phase)

    def _save_after_send(phase: str, **extra: object) -> None:
        """Same, with the completion stamp for a final phase."""
        _save_safely(phase, finished_utc=_now(), **extra)

    try:
        for index, item in enumerate(items):
            label = slot_label(item["state"].get("slot"))
            if sent:
                print("Проверяю соединение перед следующей SIM...")
                if not await wait_for_selected_lines(items):
                    reason = "соединение с iPhone не восстановилось после предыдущей SIM"
                    for rest in items[index:]:
                        not_sent.append((rest, reason))
                        restore_not_started(rest)
                    print(f"{label}: пакет не отправлен — {reason}.")
                    break
            print(f"Установка: {label} → {item['profile']['label']}...")
            async def recheck(item=item, label=label):
                try:
                    current = await _read_states_waiting(25)
                except RecheckUnavailable:
                    raise
                except POLL_ERRORS as exc:
                    if reconnect.trust_declined(exc):
                        raise BuildError(explain_error(exc)) from exc
                    # A phone that cannot be read is "unknown", not "changed":
                    # the unlock wait keeps its full 180-second budget, while
                    # the pre-send check treats it as not sent (fail closed).
                    raise RecheckUnavailable(explain_error(exc)) from exc
                reconnect.check_selection(current, (item["state"].get("slot"),))
                _require_same_device(item["state"], current)
                require_supported_ios(current)
                current_matches = [
                    line for line in current.get("lines", [])
                    if _state_matches_manifest(line, item["manifest"])
                ]
                if len(current_matches) != 1:
                    raise BuildError(
                        f"{label}: точный селектор SIM больше не найден перед отправкой; "
                        "пакет не отправлялся"
                    )
                if _restart_line(current, item["manifest"].get("selector_sha256"), item["state"]) is not current_matches[0]:
                    raise BuildError("состав SIM изменился перед отправкой. Пакет не отправлен")
                if any(current_matches[0].get(k) != item['state'].get(k) for k in ('bundle_identifier','bundle_version','mcc','mnc')):
                    if operation == 'update-bindings':
                        raise BuildError("текущий профиль SIM изменился перед отправкой UPDATE; пакет не отправлялся")
                    raise BuildError("текущий профиль SIM изменился перед отправкой. Пакет не отправлен")
                _require_manifest_target(item["manifest"], current_matches[0], required=True)
                # Both lines must still be prepared when the first is sent.
                # Re-check all remaining entries after each USB/unlock wait.
                require_pending(items[index:])
                if installation:
                    _require_return(items[index:])
            try:
                await recheck()
            except POLL_ERRORS as exc:
                reason = explain_error(exc)
                for rest in items[index:]:
                    not_sent.append((rest, reason))
                    restore_not_started(rest)
                print(f"{label}: пакет не отправлен — {reason}")
                break
            try:
                serial = str(item["state"].get("udid", "")) or None
                if operation == 'rollback-bindings':
                    await _send_recovery_wait_unlock(item["payload"], serial, recheck)
                else:
                    await _dispatch(item["payload"], serial)
                sent.append(item)
                log("send", slot=item["state"].get("slot"), result="completed")
                # install_from_bytes returns after installd answered Complete.
                # The percentage bar of pymobiledevice3 is not shown (it stays at
                # 0 % for carrier bundles), so the transfer is reported by this
                # line and the outcome is proven later from the SIM state.
                print(f"{label}: передача пакета завершена, iPhone ответил «Complete».")
            except InstallRejectedError as exc:
                rejected.append((item, scrub(exc)))
                # installd refused before CommCenter: nothing of this package
                # reached the phone, so its pre-send record is rolled back even
                # when another SIM of the same plan was already sent.
                restore_not_started(item)
                log("send", slot=item["state"].get("slot"), result="rejected", reason=str(exc))
                print(f"{label}: {scrub(exc)}")
            except (InstallResultUnknownError, ConnectionTerminatedError) as exc:
                # installation_proxy may close its socket while CommCenter is
                # applying an already-transferred IPCC.  The result is
                # ambiguous, so never resend: reboot once and verify instead.
                sent.append(item)
                uncertain.append(item)
                log("send", slot=item["state"].get("slot"), result="uncertain")
                if reconnect.trust_declined(exc):
                    for rest in items[index+1:]:
                        not_sent.append((rest,"на устройстве отклонено доверие"))
                        restore_not_started(rest)
                    _save_after_send("sent_unconfirmed")
                    return 3
                print("Соединение службы закрылось после отправки. Повторной отправки не будет.")
            except BuildError as exc:
                # PreTransferConnectionError and device-selection errors happen
                # before any byte of the package reached the phone.
                reconnect.trust_declined(exc)
                reason = explain_error(exc)
                for rest in items[index:]:
                    not_sent.append((rest, reason))
                    # Nothing of this package reached the phone: restore the
                    # previous binding state instead of leaving it "pending".
                    restore_not_started(rest)
                log("send", slot=item["state"].get("slot"), result="not_sent", reason=str(exc))
                print(f"{label}: пакет не отправлен — {reason}")
                break
            _save_safely("partially_installed" if len(sent) < len(items) else "installed")
    except BaseException as exc:
        _save_safely("send_failed" if not sent else "partially_installed", finished_utc=_now(),
                     error=scrub(f"{type(exc).__name__}: {exc}"))
        raise

    if not sent:
        # Nothing reached CommCenter: a later attempt is safe without RETRY.
        _save_safely("rejected" if rejected and not not_sent else "not_sent_connection_failed",
                     finished_utc=_now())
        _release_marker(marker,marker_token)
        for item, _reason in rejected + not_sent:
            restore_not_started(item)
        print("\nНичего не установлено; перезагрузка не нужна.")
        for item, reason in rejected + not_sent:
            print(f"  {slot_label(item['state'].get('slot'))}: {reason}")
        return 2

    _save_safely("sent_unconfirmed" if uncertain else "installed")
    if reconnect.pairing_stopped():
        _save_after_send("awaiting_manual_restart")
        return 3
    if uncertain:
        print("Жду восстановления USB-службы перед единственной перезагрузкой...")
        if not await wait_for_selected_lines(sent, timeout=AFTER_SEND_TIMEOUT):
            _save_after_send("awaiting_manual_restart")
            print("USB-служба пока недоступна. Перезагрузите iPhone вручную один раз, разблокируйте его")
            print("и выберите пункт 4 для проверки. Установку повторять не нужно.")
            return 3
    print("Пакеты отправлены. Перезагружаю iPhone один раз...")
    try:
        await restart_once(expected_serial=str(sent[0]["state"].get("udid", "")) or None)
    except (RestartResultUnknownError, ConnectionTerminatedError) as exc:
        if reconnect.trust_declined(exc):
            _save_after_send("unconfirmed_after_restart")
            return 3
        # Diagnostics connection normally disappears as the restart begins.
        print("Связь прервалась после команды перезагрузки. Проверяю, вернулось ли устройство.")
    except (PreTransferConnectionError, RestartRefusedError) as exc:
        reconnect.trust_declined(exc)
        _save_after_send("awaiting_manual_restart", error=scrub(str(exc)))
        log("restart", result="not_done", reason=str(exc))
        if isinstance(exc, RestartRefusedError):
            print("iPhone не принял команду перезагрузки.")
        else:
            print("iPhone не появился для команды перезагрузки.")
        print("Перезагрузите его вручную один раз, разблокируйте и выберите пункт 4.")
        print("Пакеты повторно отправлять не нужно.")
        return 3
    _save_safely("restart_requested")
    try:
        rebooted, verified, last_seen = await _observe_restart(sent)
    except reconnect.WaitEnded:
        _save_after_send("unconfirmed_after_restart")
        raise
    receipt["after"] = [safe_state(state) for state in verified.values()]
    missing = [item for item in sent if str(item["manifest"]["selector_sha256"]) not in verified]
    log("verify", verified=len(verified), expected=len(sent),
        seen=[_short_profile(line) for line in last_seen.values()])
    if not rebooted:
        _save_after_send("restart_not_observed")
        print("ВНИМАНИЕ: перезагрузка не обнаружена, поэтому результат не окончательный.")
        for item in sent:
            seen = last_seen.get(str(item["manifest"]["selector_sha256"]))
            print(f"  {slot_label(item['state'].get('slot'))}: сейчас "
                  f"{_short_profile(seen) if seen else 'iPhone не ответил'}")
        print("Перезагрузите iPhone вручную один раз, разблокируйте и проверьте пунктом 4.")
        print("Пакеты повторно отправлять не нужно.")
        return 3
    binding_problems: list[str] = []
    if verified:
        print("После перезагрузки подтверждены:")
        for state in verified.values():
            print(f"  {slot_label(state.get('slot'))}: {_short_profile(state)}")
        # The identity iOS actually reports after the restart is the only
        # observation behind these records, never the declared one.  Every
        # verified SIM first gets its durable receipt: stopping at the first
        # failure would lose the observation of the second SIM.
        receipt_failed: dict[str, bool] = {}
        for item in sent:
            digest = str(item["manifest"]["selector_sha256"])
            state = verified.get(digest)
            if state is None:
                continue
            try:
                stage_observation(item, state)
            except BuildError:
                receipt_failed[digest] = True
        for item in sent:
            digest = str(item["manifest"]["selector_sha256"])
            state = verified.get(digest)
            if state is None:
                continue
            try:
                publish_observation(item, state, fresh, staged=not receipt_failed.get(digest))
            except BuildError as exc:
                # One SIM may fail while another is stored: keep going, the
                # receipt of this SIM stays for the next read.
                reconnect.local_record_failed(state.get("slot"))
                binding_problems.append(f"  {slot_label(state.get('slot'))}: {exc}")
                continue
            if receipt_failed.get(digest):
                reconnect.local_record_failed(state.get("slot"))
                # The record that protects the SIM is durable, so the outcome is
                # reported accurately instead of claiming the protection is lost.
                binding_problems.append(
                    f"  {slot_label(state.get('slot'))}: квитанция проверки не сохранилась, "
                    "но запись привязки сохранена — защита от более старой версии действует; "
                    "освободите место на диске")
    if binding_problems:
        # The phone is already changed: these warnings must not depend on any
        # further write succeeding, or a full disk would hide the outcome.
        print("ВНИМАНИЕ: профиль установлен и подтверждён, но локальное состояние сохранено не полностью.")
        for line in binding_problems:
            print(line)
        print("Не отправляйте пакеты повторно. Проверьте доступ к Data и свободное место.")
        print("Перечитайте устройство через пункт 4. До проверки записей не устанавливайте более старые версии.")
        _save_after_send("verified_binding_not_saved")
    if missing:
        _save_after_send("unconfirmed_after_restart" if not verified else "partially_verified")
        print("НЕ ПОДТВЕРЖДЕНО (повторной отправки не было):")
        for item in missing:
            seen = last_seen.get(str(item["manifest"]["selector_sha256"]))
            print(f"  {slot_label(item['state'].get('slot'))}: нужен {item['profile']['label']}, "
                  f"сейчас {_short_profile(seen) if seen else 'устройство не ответило'}")
        print("Разблокируйте устройство. "+_binding_steps(missing[0]["state"]))
    else:
        if not binding_problems:
            _save_after_send("verified" if not (rejected or not_sent) else "partially_verified")
            _release_marker(marker,marker_token)
        else:
            _save_after_send("verified_binding_not_saved")
    for item, reason in rejected + not_sent:
        print(f"  {slot_label(item['state'].get('slot'))}: не установлено — {reason}")
    if not missing and not rejected and not not_sent and not binding_problems:
        print("Готово.")
        return 0
    return 3


def current_profiles(catalog: dict[str, object]) -> None:
    overview = asyncio.run(read_states())
    log_overview(overview)
    show_phone(overview, catalog)
    print("Проверка завершена; запись не выполнялась.")


def show_apn_help() -> None:
    print("\n" + APN_HELP_RU)


def audit_catalog(catalog: dict[str, object]) -> None:
    entries = [catalog["revert"]]
    for family in catalog["families"]:
        entries.extend(family.get("donors", []))
    for root in catalog_roots(catalog):
        try:
            entries.extend(catalog_profiles({"name": root, "catalog_root": root}))
        except BuildError as exc:
            # Lean builds intentionally have no embedded full roots; audit
            # every available donor instead of aborting before the loop.
            print(f"  ПРЕДУПРЕЖДЕНИЕ: полный каталог {root} отсутствует: {exc}")
    seen: set[str] = set()
    failures: list[str] = []
    for entry in entries:
        if entry["path"] in seen:
            continue
        seen.add(entry["path"])
        try:
            audit_entry(entry)
        except Exception as exc:
            failures.append(f"{entry.get('label', entry['path'])}: {exc}")
            print(f"  ОШИБКА: {failures[-1]}")
        if len(seen) % 100 == 0:
            print(f"  Проверено: {len(seen)}")
    log("audit", checked=len(seen), failed=len(failures))
    if failures:
        raise BuildError(f"проверено {len(seen)}, не прошли проверку: {len(failures)}; телефон не изменён")
    print(f"Проверено профилей: {len(seen)}, все подписи Apple в порядке. Телефон не изменён.")


def _require_version_identity(line, entry):
    # A sorting key removes suffixes and trailing zeroes. If there is no
    # ordering and the strings differ, neither "current" nor a write is safe.
    if not line or line.get("bundle_identifier") != entry.get("bundle_identifier"):
        return
    current = str(line.get("bundle_version") or "")
    target = str(entry.get("bundle_version") or "")
    if current != target and _version_key(current) == _version_key(target):
        raise BuildError("Номер версии на SIM неоднозначен. Прочитайте данные ещё раз. Пакет не отправлен.")


def already_active(line: dict[str, object], profile: dict[str, object], *,
                   restore: bool = False, exact: bool = False) -> bool:
    """Say so at once (before any confirmation) when nothing has to be sent."""
    desired = {"bundle_identifier": profile.get("identifier"), "bundle_version": profile.get("version")}
    _require_version_identity(line, desired)
    if not _is_active(line, desired, exact=exact):
        return False
    slot = slot_label(line.get("slot"))
    if str(line.get("bundle_version", "")) != str(profile.get("version", "")):
        if restore:
            print(f"{slot}: уже активна более новая версия {carrier_name(line)} "
                  f"{line.get('bundle_version', '')}; возврат не нужен.")
        else:
            print(f"{slot}: уже активна более новая версия {carrier_name(line)} "
                  f"{line.get('bundle_version', '')}. Установка {profile['label']} не нужна.")
    else:
        print(f"{slot}: {profile['label']} уже активен; установка не нужна.")
    return True


def build_plan(
    profiles: list[dict[str, object]], chosen_lines: list[dict[str, object]],
    selected: dict[str, dict[str, object]] | None = None,
    *, allow_legacy_prompt: bool = True, preserve_baseline: bool = False,
    exact_active: bool = False,
) -> list[tuple[dict[str, object], dict[str, object], Path]] | None:
    plan = []
    for line in chosen_lines:
        slot = str(line.get("slot", ""))
        profile = (selected or {}).get(slot)
        if profile is None:
            profile = choose_profile(profiles, line)
        if profile is None:
            return None
        if already_active(line, profile, exact=exact_active) and not profile.get("content_update"):
            continue
        require_suitable(profile, line)
        refuse_unresolved_attempt(line, profile.get("label"))
        refuse_downgrade_over_own_package(line, profile.get("identifier"), profile.get("version"),
                                          profile.get("label"))
        audit_entry(profile)
        forward = prepare_package(profile, line)
        # CDN profiles have no carrier.plist until materialized; re-check
        # Beeline/APN warnings now that the verified bundle is local.
        choice_warnings(profile, line)
        if preserve_baseline:
            original = load_baseline(line)
            if original is None:
                raise BuildError(
                    f"для {slot_label(line.get('slot'))} нет исходного baseline; "
                    "безопасное обновление с сохранением отката невозможно"
                )
            # UPDATE/ROLLBACK have a separate, verified pre-update recovery
            # donor. The native baseline remains historical evidence and must
            # not require an obsolete native bundle after an iOS update.
            # Both callers prepare and verify their recovery before sending;
            # RESET independently resolves a donor for the current firmware.
            plan.append((line, profile, forward))
            continue
        else:
            original = remember_baseline(
                line, allow_current=True, allow_legacy_prompt=allow_legacy_prompt)
        if original is None:
            raise BuildError(f"для {slot_label(line.get('slot'))} не удалось сохранить исходный профиль")
        rollback_profile = exact_profile(profiles, original)
        if str(line.get("product", "")).startswith("iPad"):
            if rollback_profile is None:
                raise BuildError("Нет точного исходного пакета для этой сборки iPadOS. Установка не начата.")
            require_suitable(rollback_profile, line)
        elif rollback_profile is None:
            rollback_profile = compatible_original_profile(profiles, original)
        if rollback_profile is None:
            name = str(original.get("bundle_identifier", "?")).removeprefix("com.apple.")
            raise BuildError(
                f"для {slot_label(line.get('slot'))} нельзя заранее подготовить откат "
                f"{name} {original.get('bundle_version', '')}; установка не начата"
            )
        audit_entry(rollback_profile)
        rollback_dir = prepare_package(rollback_profile, line)
        save_rollback_package(line, original, rollback_profile, rollback_dir)
        profile = dict(profile, _return_point=_PreparedReturn(line, original, rollback_profile, rollback_dir))
        if (str(rollback_profile.get("identifier")) != str(original.get("bundle_identifier"))
                or str(rollback_profile.get("version")) != str(original.get("bundle_version"))):
            print(
                f"{slot_label(line.get('slot'))}: точного исходного пакета "
                f"{str(original.get('bundle_identifier', '?')).removeprefix('com.apple.')} "
                f"{original.get('bundle_version', '')} нет; для безопасного отката подготовлен "
                f"{rollback_profile['label']}."
            )
        else:
            print(f"{slot_label(line.get('slot'))}: обратный пакет {rollback_profile['label']} подготовлен.")
        plan.append((line, profile, forward))
    return plan


def confirm_plan(
    plan: list[tuple[dict[str, object], dict[str, object], Path]], word: str,
    *, remember_original: bool, operation: str,
) -> int:
    print("\nПлан:")
    for line, profile, _ in plan:
        warning = " · старая версия" if profile.get("legacy") else ""
        print(f"  {slot_label(line.get('slot'))} → {profile['label']}{warning}")
    foreign = [line for line, _, _ in plan if str(line.get("mcc", "")) not in {"250", "257"}]
    if foreign:
        print("\nВНИМАНИЕ: выбрана SIM не России/Беларуси:")
        for line in foreign:
            print(f"  {line_label(line)}")
        if input("Чтобы подтвердить выбор иностранной SIM, введите FOREIGN: ").strip() != "FOREIGN":
            print("Отменено; телефон не изменён.")
            return 0
    if input(f"Для одной установки на линию и одной перезагрузки введите {word}: ").strip() != word:
        print("Отменено; телефон не изменён.")
        return 0
    return asyncio.run(execute_plan(
        plan, remember_original=remember_original, operation=operation,
    ))


IOS_READ_FLOOR = MIN_SUPPORTED_IOS
IOS_INSTALL_FLOOR = MIN_SUPPORTED_IOS
IOS_STABLE_WRITE_FLOOR = MIN_SUPPORTED_IOS
IOS_WRITE_LABEL = ".".join(map(str,MIN_SUPPORTED_IOS)) + "+"
_RELEASE_VERSION=re.compile(
    r"([1-9][0-9]{0,2}(?:\.[0-9]{1,4}){0,3})(?: (beta|rc)(?: ?[0-9]{1,3}(?:\.[0-9]{1,3})?)?)?",
    re.I|re.ASCII,
)


def _full_ios_tuple(value: object) -> tuple[int, ...]:
    if not isinstance(value,str) or len(value)>64:
        return ()
    match=_RELEASE_VERSION.fullmatch(value.strip().removesuffix(" · OTA"))
    if not match:
        return ()
    numbers=tuple(map(int,match[1].split(".")))
    return numbers if len(numbers)>=2 else (*numbers,0)


def ios_capabilities(version: object, *, channel: str = "stable",
                     build: object = "") -> dict[str, object]:
    """Only the OS floor. Board, source, signature and SIM checks are separate."""
    parsed = _full_ios_tuple(version)
    text = version.strip().casefold() if parsed else ""
    channel_text = str(channel or "").strip().casefold()
    beta = channel_text=="beta" or " beta" in text
    rc = channel_text in ("rc","release candidate") or " rc" in text
    read = bool(parsed) and parsed >= IOS_READ_FLOOR
    install = read and parsed >= IOS_STABLE_WRITE_FLOOR
    warning = ""
    if beta:
        warning = "Это бета-версия системы. Поведение операторских профилей может измениться."
    return {
        "read": read,
        "fetch": read,
        "install": install,
        "reset": install,
        "stable": bool(parsed) and not beta and not rc and channel_text=="stable",
        "beta": beta,
        "rc": rc,
        "warning": warning,
        "floor": ".".join(map(str, IOS_STABLE_WRITE_FLOOR)),
        "reason": "" if install else (
            f"Для записи требуется iOS или iPadOS {IOS_WRITE_LABEL}." if parsed else
            "Не удалось определить версию системы. Прочитайте устройство заново."
        ),
    }


def require_supported_ios(overview: dict[str, object]) -> None:
    """Gate writes, not device reads or package downloads."""
    require_model(overview)
    if str(overview.get("product", "")).startswith("iPad"):
        if len(overview.get("lines", [])) != 1:
            raise BuildError("Для iPad нужна одна однозначно определённая активная SIM. Доступны просмотр и загрузка.")
    text = str(overview.get("version", "")).strip()
    channel = str(overview.get("channel", "stable"))
    caps = ios_capabilities(overview.get("version"), channel=channel,
                            build=overview.get("build", ""))
    if not caps["install"]:
        if not _full_ios_tuple(overview.get("version")):
            raise BuildError(caps["reason"])
        from carrier_cdn.os_labels import os_title
        title = os_title(overview.get("product", ""), overview.get("build", "?"), text)
        raise BuildError(
            f"на устройстве {title}, а установка "
            f"разрешена только на iOS {IOS_WRITE_LABEL}. "
            "Доступны чтение и загрузка пакетов; телефон не изменён"
        )

def require_profile_installable(profile: dict[str, object], phone: dict[str, object]) -> None:
    """Restrict iPad to a verified exact target and an explicit compatibility result."""
    # RC/RC2 and Beta package channels are not blocked by name alone.  The
    # actual board/identity/signature/build checks decide compatibility.
    # Source package build (catalog/donor) is not the target iPhone build.
    # Compatibility is decided by board, signatures and the package identity;
    # the exact target build is revalidated separately against the device.
    if str(phone.get("product", "")).startswith("iPad"):
        from carrier_cdn.index import supported_score
        require_model(phone)
        source = profile.get("cdn")
        if (not isinstance(source, dict) or source.get("device") != phone["product"]
                or not source.get("build") or source["build"] != phone.get("build")
                or source.get("index_ios") != phone.get("version")
                or not isinstance(source.get("hardware"),str)
                or ("version" in source and source["version"] != profile.get("version"))
                or board_short(source.get("hardware")).casefold() != board_short(phone["hardware"]).casefold()
                or not supported_score(profile.get("compatibility_score"), tablet=True)):
            raise BuildError("Для iPad нужен проверенный пакет из каталога именно этой модели, платы и сборки iPadOS.")


def _require_same_device(original: dict[str, object], current: dict[str, object]) -> None:
    """Fail closed if any identity field changed between plan and write."""
    expected = device_identity(original)
    if not expected or expected != device_identity(current):
        raise BuildError("Не удалось подтвердить устройство и версию системы. Обновите данные по USB.")


def _require_manifest_target(manifest: dict[str, object], state: dict[str, object],
                             *, required: bool = False) -> None:
    """Verify every available package-provenance claim against the current line."""
    sources = [manifest.get(key) for key in ("target", "prepared_from")
               if isinstance(manifest.get(key), dict)]
    if required and len(sources) != 2:
        raise BuildError(
            "подготовленный пакет должен содержать обе записи target и prepared_from; "
            "точная совместимость с текущей моделью/сборкой не доказана, отправка запрещена"
        )
    if not sources:
        return
    singles = {"product": "product", "hardware": "hardware", "version": "version", "build": "build"}
    for target in sources:
        products = target.get("products")
        hardwares = target.get("hardwares")
        if "products" in target and not (isinstance(products, (list, tuple)) and products):
            raise BuildError("products должен быть непустым списком ProductType; отправка запрещена")
        if "hardwares" in target and not (isinstance(hardwares, (list, tuple)) and hardwares):
            raise BuildError("hardwares должен быть непустым списком HardwareModel; отправка запрещена")
        product_present = bool(target.get("product")) or bool(products)
        hardware_present = bool(target.get("hardware")) or bool(hardwares)
        complete = bool(target.get("version")) and bool(target.get("build"))
        complete = complete and product_present and hardware_present
        if required and not complete:
            raise BuildError(
                "target/prepared_from не содержит полной модели, платы, версии и сборки; "
                "точная совместимость не доказана, отправка запрещена"
            )
    recognized = False
    for target in sources:
        for key, field in singles.items():
            expected = target.get(key)
            if expected:
                recognized = True
                if str(state.get(field, "")) != str(expected):
                    raise BuildError(
                        f"подготовленный пакет относится к {key}={expected}, а iPhone сообщает "
                        f"{state.get(field, '?')}; отправка запрещена"
                    )
        for list_key, field in (("products", "product"), ("hardwares", "hardware")):
            values = target.get(list_key)
            if isinstance(values, (list, tuple)) and values:
                recognized = True
                normalized = {str(value).casefold() for value in values}
                if str(state.get(field, "")).casefold() not in normalized:
                    raise BuildError(
                        f"подготовленный пакет относится к семейству {list_key}, а iPhone "
                        f"сообщает {field}={state.get(field, '?')}; отправка запрещена"
                    )
    if required and not recognized:
        raise BuildError(
            "подготовленный пакет содержит target/prepared_from без модели/платы/сборки; "
            "точная совместимость не доказана, отправка запрещена"
        )

def install_interactive(catalog: dict[str, object], *, both: bool = False) -> int:
    overview = asyncio.run(read_states())
    log_overview(overview)
    family, lines = show_phone(overview, catalog)
    require_model(overview)
    require_supported_ios(overview)
    print("Подбираю профили для этой модели…", flush=True)
    profiles = profiles_for(catalog, family, overview)
    usable = [line for line in lines if valid_line(line)]
    if both:
        if len(usable) != 2:
            raise BuildError("для одновременной привязки нужны две доступные SIM-линии")
        chosen_lines = usable
        print("\nВыбраны обе SIM. Пакет задаётся отдельно для каждой линии.")
    else:
        chosen_lines = choose_lines(lines)
    if not chosen_lines:
        print("Отменено; телефон не изменён.")
        return 0
    plan = build_plan(profiles, chosen_lines)
    if plan is None:
        print("Отменено; телефон не изменён.")
        return 0
    if not plan:
        print("Телефон не изменён.")
        return 0
    return confirm_plan(
        plan, "INSTALL", remember_original=True,
        operation="dual-line-carrier-install" if both else "carrier-install",
    )


def restore_preflight(lines: list[dict[str, object]]) -> list[dict[str, object]]:
    """Per-line baseline availability without touching the phone."""
    result = []
    for line in lines:
        try:
            baseline = remember_baseline(line, allow_current=False)
            result.append({"line": line, "baseline": baseline, "error": None})
        except Exception as exc:  # noqa: BLE001 - reported to the caller
            result.append({"line": line, "baseline": None, "error": str(exc)})
    return result


def build_restore_plan(
    profiles: list[dict[str, object]], chosen_lines: list[dict[str, object]],
    *, allow_legacy_prompt: bool = True,
) -> tuple[list[tuple[dict[str, object], dict[str, object], Path]], list[str]]:
    """Build a restore plan from saved baselines; caller executes the plan."""
    plan = []
    notes = []
    for line in chosen_lines:
        original = remember_baseline(
            line, allow_current=False, allow_legacy_prompt=allow_legacy_prompt)
        if original is None:
            raise BuildError(
                f"для {slot_label(line.get('slot'))} на этом компьютере не сохранён "
                "исходный пакет; без него безопасный возврат невозможен"
            )
        profile = exact_profile(profiles, original)
        exact = profile is not None
        if str(line.get("product", "")).startswith("iPad"):
            # Never substitute a different build or an older unscoped receipt.
            # prepare_package uses the verified, board-specific bundle cache.
            if not exact:
                raise BuildError("Для возврата на iPad нужна точная версия исходного пакета.")
            require_suitable(profile, line)
            cached = None
        else:
            if profile is None:
                profile = compatible_original_profile(profiles, original)
            cached = cached_rollback_package(line, original)
        if cached is not None and (profile is None or _version_key(cached[0]["version"])
                                   >= _version_key(profile["version"])):
            if not already_active(line, cached[0], restore=True):
                plan.append((line, cached[0], cached[1]))
            continue
        if profile is None:
            name = str(original.get("bundle_identifier", "?")).removeprefix("com.apple.")
            raise BuildError(
                f"для {slot_label(line.get('slot'))} нет совместимого подписанного "
                f"исходного пакета {name} {original.get('bundle_version', '')}; "
                "телефон не изменён"
            )
        if already_active(line, profile, restore=True):
            continue
        refuse_unresolved_attempt(line, profile.get("label"))
        if not exact:
            notes.append(
                f"{slot_label(line.get('slot'))}: точной версии "
                f"{original.get('bundle_version', '')} нет; будет отправлен "
                f"Apple-подписанный {profile['label']}."
            )
        audit_entry(profile)
        package_dir = prepare_package(profile, line)
        save_rollback_package(line, original, profile, package_dir)
        plan.append((line, profile, package_dir))
    return plan, notes


def restore_interactive(catalog: dict[str, object]) -> int:
    overview = asyncio.run(read_states())
    log_overview(overview)
    family, lines = show_phone(overview, catalog)
    print("Подбираю профили для этой модели…", flush=True)
    profiles = profiles_for(catalog, family, overview)
    chosen_lines = choose_lines(lines)
    if not chosen_lines:
        print("Отменено; телефон не изменён.")
        return 0
    plan = []
    for line in chosen_lines:
        original = remember_baseline(line, allow_current=False)
        if original is None:
            raise BuildError(
                f"для {slot_label(line.get('slot'))} на этом компьютере не сохранён исходный пакет; "
                "без него безопасный возврат невозможен. Возможные причины: установка "
                "делалась на другом компьютере, либо SIM/eSIM перевыпускалась (у неё новый "
                "IMSI/ICCID, и старый профиль к ней не относится)"
            )
        profile = exact_profile(profiles, original)
        exact = profile is not None
        if str(line.get("product", "")).startswith("iPad"):
            # Never substitute a different build or an older unscoped receipt.
            # prepare_package uses the verified, board-specific bundle cache.
            if not exact:
                raise BuildError("Для возврата на iPad нужна точная версия исходного пакета.")
            require_suitable(profile, line)
            cached = None
        else:
            if profile is None:
                profile = compatible_original_profile(profiles, original)
            cached = cached_rollback_package(line, original)
        if cached is not None and (profile is None or _version_key(cached[0]["version"])
                                   >= _version_key(profile["version"])):
            # A package prepared earlier is used only while the catalog has
            # nothing closer to the original (v5.7 kept VimpelCom 72 for a SIM
            # whose own profile is 73; v6 ships the exact 73).
            if not already_active(line, cached[0], restore=True):
                plan.append((line, cached[0], cached[1]))
            continue
        if cached is not None:
            log("rollback_cache_superseded", cached=cached[0]["version"], catalog=profile["version"])
        if profile is None:
            name = str(original.get("bundle_identifier", "?")).removeprefix("com.apple.")
            raise BuildError(
                f"для {slot_label(line.get('slot'))} нет совместимого подписанного исходного "
                f"пакета {name} {original.get('bundle_version', '')}; телефон не изменён"
            )
        if already_active(line, profile, restore=True):
            continue
        refuse_unresolved_attempt(line, profile.get("label"))
        if not exact:
            print(
                f"{slot_label(line.get('slot'))}: точной версии "
                f"{original.get('bundle_version', '')} нет во встроенном каталоге; "
                f"будет отправлен Apple-подписанный {profile['label']}. "
                "Штатная версия той же линии может восстановиться автоматически."
            )
        audit_entry(profile)
        package_dir = prepare_package(profile, line)
        save_rollback_package(line, original, profile, package_dir)
        plan.append((line, profile, package_dir))
    if not plan:
        print("Исходные профили уже активны; телефон не изменён.")
        return 0
    print("\nБудет возвращён исходный пакет каждой выбранной SIM.")
    print("Системная служебная запись может остаться, но выбранный сторонний пакет будет заменён исходным.")
    return confirm_plan(
        plan, "RESTORE", remember_original=False, operation="carrier-baseline-restore",
    )


# ---- v6.2: item 3 — back to the carrier profile built into iOS -------------
#
# Verified on iPhone 15 Pro / iOS 27.2.1 with the CommCenter log:
#   * a package whose carrier.plist has an EMPTY SupportedSIMs makes CommCenter
#     remove the user package bound to this SIM ("Deleting Bundle .../Carrier
#     Bundles/iPhone/<selector>"), then reject the new one ("No symlinks
#     available", kInstallResult=false).  After one reboot the SIM runs on
#     /System/Library/Carrier Bundles — the factory state, updated with iOS;
#   * sent to a SIM without a user package it changes nothing;
#   * only a broken signature (SupportedSIMs kept) is NOT enough: iOS stores
#     the package in the binding and merely ignores it ("Verification is
#     failing"), so the SIM stays bound to a dead package.
# installation_proxy reports success either way; the real answer is read from
# the iPhone's live CommCenter log while the package is sent.

RESET_LOG_WAIT = 15.0      # seconds to wait for CommCenter's answer after the upload
RESET_LOG_SETTLE = 1.5     # let the log stream start before the upload
RESET_LOG_START_TIMEOUT = 25.0


@functools.lru_cache(maxsize=None)
def _native_index(root_name: str) -> dict[str, tuple[tuple[str, str, str], ...]]:
    """MCC+MNC -> ((identifier, version, path), ...) for one full Apple firmware set."""
    found: dict[str, list[tuple[str, str, str]]] = {}
    root = bundle_path(root_name)
    if not root.is_dir():
        return {}
    for directory in sorted(root.glob("*.bundle"), key=lambda path: path.name.casefold()):
        if (directory.stem in {"Default", "DefaultBCAM", "OtherKnown"}
                or directory.name.startswith("._") or not directory.is_dir()):
            continue
        try:
            info = plistlib.loads((directory / "Info.plist").read_bytes())
            carrier = plistlib.loads((directory / "carrier.plist").read_bytes())
        except (OSError, ValueError, plistlib.InvalidFileException):
            continue
        identifier, version = info.get("CFBundleIdentifier"), info.get("CFBundleVersion")
        sims = carrier.get("SupportedSIMs") if isinstance(carrier, dict) else None
        if not isinstance(identifier, str) or not isinstance(version, str) or not isinstance(sims, list):
            continue
        for code in sims:
            if re.fullmatch(r"[0-9]{5,6}", str(code)):
                found.setdefault(str(code), []).append((identifier, version, f"{root_name}/{directory.name}"))
    return {code: tuple(rows) for code, rows in found.items()}


def native_profile(catalog: dict[str, object], line: dict[str, object]) -> dict[str, object] | None:
    """The carrier profile iOS itself picks for this SIM's network (by MCC+MNC)."""
    if line.get("conflict"):
        return None
    cdn = _cdn_integration()
    if cdn is not None:
        dynamic = cdn.dynamic_native_profile(line)
        if dynamic is not None:
            return dynamic
    family = matching_family(catalog, line)
    code = home_plmn(line.get("mcc"), line.get("mnc"))
    if not family or not code:
        return None
    phone_ios = _ios_tuple(line.get("version"))
    release = catalog_release_for(catalog, phone_ios) if phone_ios else ()
    if phone_ios and not release:
        return None
    family_roots = {str(family.get("catalog_root", ""))}
    family_roots.update(str(root) for root in family.get("extra_roots", []))
    ranked: list[tuple[tuple[int, ...], int, str]] = []
    for root in _roots_for_device(catalog, family):
        ios = _root_release(catalog, root)
        if phone_ios and (not ios or ios > release):
            continue
        ranked.append((ios or (0,), 1 if root in family_roots else 0, root))
    for _ios, _priority, root in sorted(ranked, key=lambda item: (item[0], item[1]), reverse=True):
        index = _native_index(str(root))
        rows = index.get(code, ())
        if len(rows) == 1:
            identifier, version, path = rows[0]
            return {
                "key": "native-" + hashlib.sha256(path.encode()).hexdigest()[:12],
                "path": path, "identifier": identifier, "version": version,
                "label": f"{identifier.removeprefix('com.apple.')} {version}", "legacy": False,
            }
    return None


def reset_donor(catalog: dict[str, object], line: dict[str, object],
                native: dict[str, object] | None) -> dict[str, object]:
    """Signed bundle whose copy (with SupportedSIMs emptied) is sent.  CommCenter
    rejects it whatever it is; the SIM's own carrier is used so that even an
    iOS that accepted it would end up on the SIM's own settings."""
    if native is not None:
        return native
    family = matching_family(catalog, line)
    profiles = profiles_for(catalog, family, line)
    wanted = []
    original = load_baseline(line)
    if original:
        wanted.append(str(original.get("bundle_identifier")))
    wanted.append(str(line.get("bundle_identifier", "")))
    for identifier in wanted:
        rows = [row for row in profiles if str(row.get("identifier")) == identifier]
        if rows:
            return max(rows, key=lambda row: (is_suitable(row), _version_key(row.get("version"))))
    if str(line.get("product", "")).startswith("iPad"):
        raise BuildError("У iPad нет подходящего исходного пакета. Пакеты iPhone исключены.")
    return dict(catalog["revert"], key="mts73-common", legacy=False)


# A name character directly before the selector means it belongs to a longer
# name (e.g. `Telia_dk<selector>`). A slash is allowed on the left because the
# selector is normally searched together with its `Carrier Bundles/iPhone/` path.
_NAME_LEFT = re.compile(r"[A-Za-z0-9._-]")
# After the selector, a name character or a slash means a different name or a
# path inside the bundle (`<selector>/payload`), never the bundle itself.
_NAME_RIGHT = re.compile(r"[A-Za-z0-9._/-]")


def _selector_mentioned(message: str, selector: str) -> bool:
    """True only when the selector appears as a complete, standalone name.

    A plain substring test would also accept `<selector>.backup`, a longer name
    that merely starts with our selector, a name that ends with it, or a path
    inside the bundle, and would attribute another bundle's event to this SIM.
    """
    start = 0
    while True:
        index = message.find(selector, start)
        if index < 0:
            return False
        end = index + len(selector)
        left_ok = index == 0 or not _NAME_LEFT.match(message[index - 1])
        right_ok = end >= len(message) or not _NAME_RIGHT.match(message[end])
        if left_ok and right_ok:
            return True
        start = index + 1


def reset_confirmed(evidence: dict[str, object], digest_done: bool, line: object,
                    rebooted: bool) -> bool:
    """True only when the whole return is confirmed.

    The record may become authoritative only when iOS deleted THIS SIM's package,
    the reboot was observed, the final state is the built-in profile, and no
    generic CommCenter answer contradicts the result.  A contradictory
    ``kInstallResult: true`` blocks confirmation even when its own time cannot be
    compared with the send: an unresolved contradiction must fail closed.
    """
    return (evidence.get("removed") is True and digest_done and line is not None and rebooted
            and evidence.get("generic_result") is not True)


def _advance_baseline(evidence: dict[str, object]) -> None:
    """Move the device-clock baseline to the newest record seen so far.

    Called right before the packet is sent: the first stream entry only proves
    the stream is alive, while a buffered record delivered after it can still
    be older than the send and must not confirm anything.
    """
    newest = evidence.get("last_entry_ts")
    if not isinstance(newest, datetime):
        return
    baseline = evidence.get("baseline_ts")
    if not isinstance(baseline, datetime) or newest > baseline:
        evidence["baseline_ts"] = newest


def _proves_fresh(evidence: dict[str, object], event_time: object) -> bool:
    """True only when the device time is newer than the observed baseline.

    The baseline is the newest device timestamp already received before the
    packet was sent, so no host/device clock skew is involved and receipt time
    is never confused with event time.  An event at or before that baseline was
    already in the stream: it cannot be a reaction to our packet.  The
    comparison proves "newer than everything seen before sending", not an
    actual post-send generation time.

    Missing, unparsable or incomparable (naive vs aware) time proves nothing and
    is therefore NOT accepted: an unconfirmed deletion must not authorize a
    lower version later.  The limit stays: a record generated before the send
    but delivered after the boundary is indistinguishable from a new one.
    """
    baseline = evidence.get("baseline_ts")
    if not isinstance(baseline, datetime) or not isinstance(event_time, datetime):
        return False
    try:
        return event_time > baseline
    except TypeError:  # naive and aware timestamps cannot be compared
        return False


def _note_reset_message(message: str, selector: str, evidence: dict[str, object],
                        *, after_send: bool = True, event_time: object = None) -> None:
    """Collect only events this request can be responsible for.

    The path scopes a deletion to this SIM, and its device time must be newer
    than everything received before the packet was sent.  That excludes records
    the stream had already delivered, but NOT a deletion generated just before
    the send and delivered afterwards: it carries no operation identifier, so
    the two cases cannot be told apart and the confirmation keeps that residual risk.

    A generic ``kInstallResult`` is handled separately and BEFORE the time rule:
    it never confirms anything, but a positive one must not be lost just because
    its time cannot be compared.  Dropping it would let a contradictory result
    disappear and a deletion of unknown provenance confirm the reset.
    """
    if "Install bundle:" in message and _selector_mentioned(message, selector):
        evidence["install_seen"] = True
    if not after_send:
        return
    # Generic results have no operation identifier: they are recorded apart so a
    # warning can be raised, never as this request's confirmation.
    if '"kInstallResult"' in message:
        accepted = '"kInstallResult": true' in message
        evidence["generic_result"] = bool(evidence.get("generic_result")) or accepted
    if not _proves_fresh(evidence, event_time):
        evidence["unproven_time"] = True
        return
    if "Deleting Bundle" in message and _selector_mentioned(
            message, f"Carrier Bundles/iPhone/{selector}"):
        evidence["removed"] = True
    if "Verification is failing" in message and _selector_mentioned(message, selector):
        evidence["kept_invalid"] = True


async def watch_reset_answer(serial: str | None, selector: str, started: asyncio.Event,
                             answered: asyncio.Event, evidence: dict[str, object]) -> None:
    """Read CommCenter's live log while the reset package is sent; never raises."""
    # Selector or ordering alone cannot link generic results to this operation.
    evidence["transaction_correlated"] = False
    try:
        from pymobiledevice3.lockdown import create_using_usbmux
        from pymobiledevice3.services.os_trace import OsTraceService

        lockdown = await asyncio.wait_for(
            create_using_usbmux(serial=serial, connection_type="USB", autopair=False), 20)
        try:
            async with OsTraceService(lockdown) as service:
                pids = await asyncio.wait_for(service.get_pid_list(), 15)
            payload = (pids or {}).get("Payload") or {} if isinstance(pids, dict) else {}
            pid = next((int(p) for p, v in payload.items()
                        if isinstance(v, dict) and v.get("ProcessName") == "CommCenter"), -1)
            if pid < 0:
                raise RuntimeError("CommCenter process unavailable")
            async with OsTraceService(lockdown) as service:
                stream = service.syslog(pid=pid)
                # A pending iterator may still be initializing or may have stalled.
                # The first entry proves the stream is actually delivering events.
                entry = await stream.__anext__()
                evidence["log"] = True
                # Device-clock marker taken before sending: anything older is a
                # buffered record, not a reaction to our packet.
                evidence["baseline_ts"] = getattr(entry, "timestamp", None)
                started.set()
                while True:
                    stamp = getattr(entry, "timestamp", None)
                    if isinstance(stamp, datetime):
                        # Out-of-order delivery must not lower the baseline.
                        seen = evidence.get("last_entry_ts")
                        if not isinstance(seen, datetime) or stamp > seen:
                            evidence["last_entry_ts"] = stamp
                    _note_reset_message(str(getattr(entry, "message", "")), selector, evidence,
                                        after_send=bool(evidence.get("send_started")),
                                        event_time=stamp)
                    if evidence.get("transaction_correlated") is True and "result" in evidence:
                        answered.set()
                        break
                    entry = await stream.__anext__()
        finally:
            await close_device(lockdown)
    except asyncio.CancelledError:
        raise
    except Exception as exc:  # missing evidence leaves the reset unconfirmed
        if reconnect.trust_declined(exc):
            evidence["trust_declined"] = True
            answered.set()
        evidence["log_error"] = type(exc).__name__


def _observed_return(line: dict[str, object] | None, item: dict[str, object]) -> bool:
    """Check the line's observed identity, separately from CommCenter evidence.
    Without a mapping, compare the exact original for this SIM. During a
    preflighted update rollback only, the original carrier may have received
    a newer version from an iOS update. A missing, changed or conflicting
    reference cannot authorize the next stage.
    """
    if not line or line.get("slot") != item["state"].get("slot") or not valid_line(line):
        return False
    if selector_digest(line) != item["digest"]:
        return False
    expected = item.get("expected")
    if expected:
        return bool(expected.get("bundle_identifier") and
                    expected.get("bundle_version") not in (None, "", "0") and _is_active(line, expected))
    before = item.get("expected_live") or item["state"]
    if not _identity_ok(before) or _is_active(line, before, exact=True):
        return False
    try:
        original = load_baseline(item["state"])
    except (OSError, ValueError, BuildError):
        return False
    if not original:
        return False
    saved = item.get("rollback_original")
    if saved is not None and saved != original:
        return False
    if _is_active(line, original, exact=True):
        return True
    # A fresh baseline can have been raised to the built-in version of
    # this iOS. The phone may already show the exact older recovery after
    # RESET. Accept that identity only for the preflighted rollback, never
    # an ordinary reset. The caller separately requires deletion evidence,
    # an observed reboot, and a fresh check of the signed recovery.
    target = item.get("rollback_target")
    if (saved is not None and valid_original_identity(target) and valid_original_identity(line)
            and all(line.get(k) and line[k] == item["state"].get(k) for k in ("mcc", "mnc"))
            and _is_active(before, original, exact=True)
            and target["bundle_identifier"] == original["bundle_identifier"]
            and _version_key(target["bundle_version"]) > _version_key("0")
            and _version_key(target["bundle_version"]) < _version_key(original["bundle_version"])
            and _identity(line) == target):
        return True
    # Rollback revalidates the signed recovery file twice. Seeing an update of
    # the original carrier counts only after an identifier switch, with this
    # exact saved reference and the same SIM, operator and device. An ordinary
    # reset, an unrelated profile or a version downgrade cannot use this rule.
    return bool(saved is not None
                and before["bundle_identifier"] != original["bundle_identifier"]
                and str(original["bundle_version"]) not in ("", "0")
                and all(line.get(k) and line[k] == item["state"].get(k) for k in ("mcc", "mnc"))
                and _is_active(line, original))


def _reset_done(line: dict[str, object] | None, item: dict[str, object]) -> bool:
    if line is None:
        return False
    expected = item.get("expected")
    if not expected:
        return True  # no profile of its own in iOS: judged by the log only
    return _is_active(line, expected)


async def wait_for_reset(items: list[dict[str, object]], timeout: float | None = None,
                         ) -> tuple[set[str], dict[str, dict[str, object]]]:
    loop = asyncio.get_running_loop()
    deadline = loop.time() + (VERIFY_TIMEOUT if timeout is None else timeout)
    done: set[str] = set()
    seen: dict[str, dict[str, object]] = {}
    while loop.time() < deadline:
        await asyncio.sleep(min(POLL_INTERVAL, max(0, deadline - loop.time())))
        remaining = deadline - loop.time()
        if remaining <= 0:
            break
        try:
            overview = await _read_states_once(min(25, remaining))
        except POLL_ERRORS as exc:
            reconnect.poll_error(exc)
            continue
        if loop.time() > deadline:
            break
        if not _same_after_restart(overview, items):
            reconnect.progress("other")
            continue
        done = set()
        reconnect.progress("lines")
        for item in items:
            line = _restart_line(overview, item["digest"], item["state"])
            if line is not None:
                seen[item["digest"]] = line
            if _reset_done(line, item):
                done.add(item["digest"])
        if len(done) == len(items):
            break
    return done, seen


@contextlib.asynccontextmanager
async def _reset_observation(serial, selector, started, answered, evidence):
    # Stop the log stream before leaving this SIM, including on disk errors.
    watcher = asyncio.create_task(watch_reset_answer(serial, selector, started, answered, evidence))
    readiness = asyncio.create_task(started.wait())
    try:
        yield readiness, watcher
    finally:
        readiness.cancel()
        watcher.cancel()
        # Collect both results, including the watcher's asynchronous USB cleanup.
        # Cancellation of the caller must still propagate to its owner.
        await asyncio.gather(readiness, watcher, return_exceptions=True)


async def execute_reset(items: list[dict[str, object]]) -> int:
    if reconnect.pairing_stopped():
        raise BuildError("Доверие отклонено. Сброс не начат.")
    fresh = await read_states()
    targets = {it["state"].get("slot"): (
        str((it.get("expected") or {}).get("bundle_identifier", "")).removeprefix("com.apple."),
        str((it.get("expected") or {}).get("bundle_version", ""))) for it in items}
    reconnect.check_selection(fresh, (item["state"].get("slot") for item in items), targets, reset=True)
    log_overview(fresh)
    require_supported_ios(fresh)
    for item in items:
        _require_same_device(item["state"], fresh)
        if _restart_line(fresh, item["digest"], item["state"]) is None:
            raise BuildError(f"{slot_label(item['state'].get('slot'))} не найдена по точному "
                             "селектору SIM; телефон не изменён")
    sent: list[dict[str, object]] = []
    not_sent: list[tuple[dict[str, object], str]] = []
    previous_bindings: dict[str, dict[str, object] | None] = {}
    published: dict[str,str] = {}

    def restore_unstarted(rest: dict[str, object]) -> None:
        """A reset payload that provably did not reach the phone keeps no record."""
        digest = str(rest["digest"])
        if digest in published:
            restore_binding(rest["state"],previous_bindings[digest],attempt=published.pop(digest),
                            expected=rest.get("pending_record") or None)

    for index, item in enumerate(items):
        label = slot_label(item["state"].get("slot"))
        if sent:
            print("Проверяю соединение перед следующей SIM...")
            if not await wait_for_selected_lines_by_digest(items):
                reason = "соединение с iPhone не восстановилось после предыдущей SIM"
                for rest in items[index:]:
                    not_sent.append((rest, reason))
                    restore_unstarted(rest)
                print(f"{label}: пакет не отправлен — {reason}.")
                break
        serial = str(item["state"].get("udid", "")) or None
        evidence: dict[str, object] = {}
        item["evidence"] = evidence
        started, answered = asyncio.Event(), asyncio.Event()
        async with _reset_observation(serial, item["selector"], started, answered, evidence) as (readiness, watcher):
            try:
                await asyncio.wait({readiness, watcher}, timeout=RESET_LOG_START_TIMEOUT,
                                   return_when=asyncio.FIRST_COMPLETED)
                if not started.is_set() or watcher.done():
                    raise BuildError("наблюдение CommCenter не запущено")
                await asyncio.sleep(RESET_LOG_SETTLE)
                if watcher.done():
                    raise BuildError("наблюдение CommCenter прервалось перед отправкой")
                current = await _read_states_waiting(25)
                reconnect.check_selection(current, (item["state"].get("slot"),))
                _require_same_device(item["state"], current)
                require_supported_ios(current)
                live_line = _restart_line(current, item["digest"], item["state"])
                expected_live = item.get("expected_live") or {}
                if (live_line is not None and expected_live
                        and (str(live_line.get("bundle_identifier", "")) != str(expected_live.get("bundle_identifier", ""))
                             or str(live_line.get("bundle_version", "")) != str(expected_live.get("bundle_version", "")))):
                    raise BuildError("профиль SIM изменился перед отправкой; RESET не начат")
                if (serial and str(current.get("udid", "")) != serial) or live_line is None:
                    raise BuildError("iPhone или выбранная SIM изменились перед отправкой")
                if reconnect.pairing_stopped() or evidence.get("trust_declined"):
                    raise BuildError("Доверие отклонено. Отправка остановлена.")
                if watcher.done():
                    raise BuildError("наблюдение CommCenter прервалось перед отправкой")
            except POLL_ERRORS as exc:
                reconnect.trust_declined(exc)
                reason = explain_error(exc)
                for rest in items[index:]:
                    not_sent.append((rest, reason))
                print(f"{label}: пакет не отправлен — {reason}")
                break
            print(f"Сброс: {label} → отправляю пакет сброса...")
            digest = str(item["digest"])
            # Durable pre-send record: an uncertain RESET is an unfinished
            # operation and must block a later package send until a confirmed
            # RESET (or a verified install) resolves it. Written before the first
            # byte; a write failure stops the whole operation here.
            previous_bindings.setdefault(digest, load_binding(item["state"]))
            item["check_record"] = load_verified_evidence(item["state"])
            item["pending_record"] = {}
            published[digest]=_new_attempt()
            try:
                save_binding(item["state"], BINDING_PENDING, identity=item["state"],
                             device=item["state"], reason="reset-started", required=True,attempt=published[digest],
                             snapshot=item["pending_record"])
                require_pending([item])
            except BaseException:
                # The record may have been written before its readback failed:
                # restore the predecessor so a confirmed unbound state is kept.
                restore_unstarted(item)
                raise
            _advance_baseline(evidence)
            evidence["send_started"] = True
            try:
                await _dispatch(item["payload"], serial)
                sent.append(item)
            except InstallRejectedError as exc:
                # installd refused before CommCenter: nothing was changed.
                not_sent.append((item, scrub(exc)))
                restore_unstarted(item)
                print(f"{label}: {scrub(exc)}")
            except (InstallResultUnknownError, ConnectionTerminatedError) as exc:
                sent.append(item)  # harmless to repeat, but never resent blindly here
                if reconnect.trust_declined(exc):
                    return 3
                print("Соединение службы закрылось после отправки. Повторной отправки не будет.")
            except BuildError as exc:
                reconnect.trust_declined(exc)
                reason = explain_error(exc)
                for rest in items[index:]:
                    not_sent.append((rest, reason))
                    restore_unstarted(rest)
                print(f"{label}: пакет не отправлен — {reason}")
                break
            with contextlib.suppress(asyncio.TimeoutError):
                await asyncio.wait_for(answered.wait(), RESET_LOG_WAIT)
        if reconnect.pairing_stopped() or evidence.get("trust_declined"):
            # A refusal from the independent log stream is just as final as
            # one from a USB write. Leave the uncertain line pending.
            print("Доверие отклонено. Другие SIM и перезагрузка пропущены.")
            return 3 if sent else 2
        # observed_result is the unscoped CommCenter answer: log it for support,
        # but never read it back as the outcome of this request.
        log("reset_send", slot=item["state"].get("slot"),
            observed_result={True: "accepted", False: "rejected"}.get(
                evidence.get("generic_result"), "unknown"),
            removed=bool(evidence.get("removed")), no_symlinks=bool(evidence.get("no_symlinks")),
            log_error=evidence.get("log_error", ""))
        if evidence.get("result") is True:
            print(f"ВНИМАНИЕ: {label}: iOS приняла пакет сброса. Так быть не должно — возможно, "
                  "изменилась iOS. Проверьте результат после перезагрузки.")
    if not sent:
        print("\nНичего не отправлено; перезагрузка не нужна.")
        for item, reason in not_sent:
            print(f"  {slot_label(item['state'].get('slot'))}: {reason}")
        return 2

    if reconnect.pairing_stopped():
        return 3
    print("Пакеты сброса отправлены. Перезагружаю iPhone один раз...")
    try:
        await restart_once(expected_serial=str(sent[0]["state"].get("udid", "")) or None)
    except (RestartResultUnknownError, ConnectionTerminatedError) as exc:
        if reconnect.trust_declined(exc):
            return 3
        print("Связь прервалась после команды перезагрузки. Проверяю, вернулось ли устройство.")
    except (PreTransferConnectionError, RestartRefusedError) as exc:
        reconnect.trust_declined(exc)
        log("restart", result="not_done", reason=str(exc))
        print("iPhone не принял команду перезагрузки." if isinstance(exc, RestartRefusedError)
              else "iPhone не появился для команды перезагрузки.")
        print("Перезагрузите его вручную один раз, разблокируйте и проверьте пунктом 4.")
        print("Повторно отправлять пакет сброса не нужно.")
        return 3
    rebooted, done, seen = await _observe_restart(sent, reset=True)
    problems = 0
    print("\nРезультат:")
    for item in sent:
        label = slot_label(item["state"].get("slot"))
        line = seen.get(item["digest"])
        now = _short_profile(line) if line else "iPhone не ответил"
        evidence = item["evidence"]
        log("reset_verify", slot=item["state"].get("slot"), done=item["digest"] in done, after=now,
            rebooted=rebooted)
        # Deletion proof is the selector-scoped CommCenter line: it names this
        # SIM's own bundle path, so it cannot belong to another SIM's request.
        # CommCenter's generic kInstallResult has no operation identifier and is
        # kept separately: it may raise a warning, never confirm anything.
        removed = evidence.get("removed") is True
        unproven = bool(evidence.get("unproven_time"))
        comparable = _observed_return(line, item)
        confirmed = comparable and reset_confirmed(evidence, item["digest"] in done, line, rebooted)
        if evidence.get("generic_result") is True:
            problems += 1
            print(f"  {label}: сейчас {now}. iOS приняла пакет сброса, привязка может остаться.")
        elif not rebooted:
            problems += 1
            print(f"  {label}: сейчас {now}. Перезагрузка не обнаружена — перезагрузите iPhone "
                  "вручную и проверьте пунктом 4.")
        elif item["digest"] not in done:
            problems += 1
            print(f"  {label}: НЕ ПОДТВЕРЖДЕНО — нужен встроенный {item['expected_label']}, сейчас {now}.")
            print("    Если остался прежний профиль, привязка не снялась. Разблокируйте iPhone и перечитайте его по USB.")
            print("    Пока сброс не подтверждён, не отправляйте обновление привязки.")
        elif not comparable:
            problems += 1
            print(f"  {label} · сейчас {now}. Не удалось подтвердить штатный профиль для этой SIM.")
            print("    Сверьте оператора в настройках iPhone. История сохранена, автоматической повторной отправки не будет.")
        elif removed and item.get("rollback_target") and _identity(line) == item["rollback_target"]:
            print(f"  {label} · удаление привязки подтверждено. На SIM уже видна версия для отката {now}.")
        elif removed and not item.get("expected"):
            print(f"  {label}: журнал iPhone сообщил об удалении привязки; "
                  f"по USB виден профиль исходного оператора {now}. Штатный профиль не определён.")
        elif removed:
            # Only the selector-scoped deletion line is evidence: it is reported
            # as such, and the profile check proves identifier and version only,
            # not that the active bundle is the built-in one.
            print(f"  {label}: журнал iPhone сообщил об удалении привязки; на SIM сейчас {now}.")
        else:
            problems += 1
            print(f"  {label}: сейчас {now}. Удаление привязки не подтверждено журналом iPhone.")
            if unproven:
                print("    У записи журнала не было времени новее отправки: "
                      "подтверждением она не считается.")
        if confirmed:
            # Confirmed return: iOS deleted the package bound to this SIM, so a
            # lower version must no longer be refused.  The immutable rollback
            # record (baseline) stays untouched: menu item 7 still needs it.
            try:
                require_pending([item])
                attempt = _new_attempt()
                save_binding(line, BINDING_UNBOUND, reason="reset-confirmed", device=line,
                             attempt=attempt, required=True, after_send=True)
                if load_verified_evidence(line) != item["check_record"]:
                    raise BuildError("запись проверки SIM изменилась при сохранении")
                if item["check_record"] is not None:
                    discard_verified_evidence(line, expected=item["check_record"])
                # Only this invocation observed this exact carrier after reboot.
                # Never persist this handoff or infer it from the carrier name.
                item["verified_return"] = (attempt, _identity(line))
            except POLL_ERRORS:
                problems += 1
                reconnect.local_record_failed(line.get("slot"))
                print(f"  {label}: устройство ответило, но на ПК не удалось подтвердить запись сброса. "
                      "Сохраните папку Data и перечитайте устройство по USB. Не повторяйте сброс вслепую.")
    for item, reason in not_sent:
        problems += 1
        print(f"  {slot_label(item['state'].get('slot'))}: не отправлено — {reason}")
    if problems:
        print("Сохраните папку Data. Когда iPhone включится, разблокируйте его и перечитайте профили по USB. "
              "До сверки не повторяйте сброс и не отправляйте другие пакеты.")
        return 3
    print("Готово.")
    return 0


def build_reset_items(
    catalog: dict[str, object], chosen_lines: list[dict[str, object]],
) -> list[dict[str, object]]:
    """Build the RESET payloads; execution remains a separate confirmed step."""
    items = []
    for line in chosen_lines:
        native = native_profile(catalog, line)
        donor = reset_donor(catalog, line, native)
        if native is None:
            # reset_donor may have just built the dynamic index.
            native = native_profile(catalog, line)
        selector = normalized_selector(str(line.get("imsi", "")), str(line.get("iccid", "")))
        payload = build_reset_payload(bundle_path(str(donor["path"])), selector,
                                      str(donor["identifier"]))
        expected = None
        expected_label = "общий профиль iOS"
        if native is not None:
            identifier = str(native["identifier"])
            version = native_firmware_version(line, identifier) or ""
            expected = {"bundle_identifier": identifier, "bundle_version": version or "0"}
            expected_label = (f"{identifier.removeprefix('com.apple.')} "
                              f"{version + ' или новее' if version else ''}").strip()
        items.append({"state": line, "selector": selector,
                      "digest": selector_digest(line), "payload": payload,
                      "expected_live": {"bundle_identifier": str(line.get("bundle_identifier", "")),
                                        "bundle_version": str(line.get("bundle_version", ""))},
                      "expected": expected, "expected_label": expected_label})
    return items


def reset_interactive(catalog: dict[str, object]) -> int:
    overview = asyncio.run(read_states())
    log_overview(overview)
    _family, lines = show_phone(overview, catalog)
    chosen_lines = choose_lines(lines, reset=True)
    if not chosen_lines:
        print("Отменено; телефон не изменён.")
        return 0
    items = []
    for line in chosen_lines:
        native = native_profile(catalog, line)
        donor = reset_donor(catalog, line, native)
        if native is None:
            # reset_donor may have just built the dynamic index.
            native = native_profile(catalog, line)
        selector = normalized_selector(str(line.get("imsi", "")), str(line.get("iccid", "")))
        payload = build_reset_payload(bundle_path(str(donor["path"])), selector, str(donor["identifier"]))
        expected = None
        expected_label = "общий профиль iOS"
        if native is not None:
            identifier = str(native["identifier"])
            version = native_firmware_version(line, identifier) or ""
            expected = {"bundle_identifier": identifier, "bundle_version": version or "0"}
            expected_label = (f"{identifier.removeprefix('com.apple.')} "
                              f"{version + ' или новее' if version else ''}").strip()
        items.append({"state": line, "selector": selector, "digest": selector_digest(line),
                      "payload": payload,
                      "expected_live": {"bundle_identifier": str(line.get("bundle_identifier", "")),
                                        "bundle_version": str(line.get("bundle_version", ""))},
                      "expected": expected, "expected_label": expected_label})
    print("\nВозврат к профилю, встроенному в iOS (удаление привязки пакета):")
    for item in items:
        line = item["state"]
        note = ""
        if item["expected"] and _is_active(line, item["expected"]):
            note = " · сейчас уже этот оператор; если привязки нет, ничего не изменится"
        target = (f"встроенный профиль iOS {item['expected_label']}" if item["expected"]
                  else "общие настройки iOS (своего профиля у этой сети в iOS нет)")
        print(f"  {line_label(line)} → {target}{note}")
    print("\nКак это работает: на SIM отправляется пакет её оператора с пустым списком SIM.")
    print("iOS удаляет пакет, ранее привязанный к этой SIM, а сам новый пакет не принимает.")
    print("Подтверждением служит только запись журнала iPhone об удалении этой привязки:")
    print("она называет пакет именно этой SIM, а её время на телефоне новее всего, что было")
    print("получено до отправки. Запись без сравнимого времени подтверждением не считается.")
    print("Остаточный риск: запись, созданная до отправки, но доставленная после неё, от новой")
    print("неотличима по журналу. После перезагрузки")
    print("программа проверяет читаемые имя и версию профиля; отсутствие других привязок")
    print("и встроенное происхождение профиля этим не доказываются — по имени и версии")
    print("встроенный профиль и пакет, привязанный к SIM, неразличимы. Другая SIM не затрагивается.")
    if input("Для одной отправки на линию и одной перезагрузки введите RESET: ").strip() != "RESET":
        print("Отменено; телефон не изменён.")
        return 0
    return asyncio.run(execute_reset(items))


install_interactive = serialized_device_operation(install_interactive)
restore_interactive = serialized_device_operation(restore_interactive)
reset_interactive = serialized_device_operation(reset_interactive)


def cache_management_interactive(catalog: dict[str, object]) -> int:
    """The legacy terminal command shares the GUI's exact package selection."""
    from carrier_cdn.paths import cdn_cache_root
    from carrier_cdn.tablets import catalog_models
    from storage_safety import cache_selection, selection_summary, remove_selection, standard_cache_location
    if not standard_cache_location():
        print("Нестандартные пути кеша. Очистка недоступна.")
        return 2
    try:
        with device_operation_lock():
            root=cdn_cache_root()
            models=catalog_models()
            listing=cache_selection(root,models)
            if not listing:
                print("Нет скачанных профилей.")
                return 0
            print(selection_summary(listing))
            print("Данные восстановления и каталоги сборок сохранятся.")
            try:
                reply=input("Для удаления копий с компьютера введите CLEAR. Enter отменяет действие. ").strip()
            except EOFError:
                reply=""
            if reply!="CLEAR":
                print("Удаление отменено.")
                return 0
            if not standard_cache_location() or cdn_cache_root()!=root:
                raise OSError("Путь к кешу изменился.")
            try:
                count=remove_selection(root,models,listing)
            finally:
                bundle_settings.cache_clear()
                adapter=_cdn_integration()
                if adapter is not None:
                    adapter.reset_provider()
            print(f"Удалено папок пакетов — {count}. Данные восстановления сохранены.")
            log("cache_cleared",removed=count)
            return 0
    except (OSError,ValueError,BuildError):
        print("Не удалось завершить очистку. Проверьте кеш и закройте программы, занявшие файлы.")
        return 2


def download_all_interactive(catalog: dict[str, object],
                             target: dict[str, object] | None = None) -> int:
    """Download/verify every dynamic package; target may be supplied without a phone.

    This is intentionally separate from installation: it never changes the
    iPhone and never downloads a full IPSW.
    """
    if target is None:
        overview = asyncio.run(read_states())
        log_overview(overview)
        require_model(overview)
        family = matching_family(catalog, overview)
        profiles = profiles_for(catalog, family, overview)
        target = {key: overview.get(key) for key in ("product", "hardware", "version", "build")}
    else:
        overview = None
        require_model(target)
        profiles = []
    integration = _cdn_integration()
    if integration is None:
        print("Динамический провайдер недоступен.")
        return 2
    dynamic = [row for row in profiles if isinstance(row.get("cdn"), dict)]
    error = integration.last_error()
    if not dynamic and error is not None:
        print("Не удалось получить динамический каталог: " + explain_error(error))
        print("Кеш не изменён; повторите попытку позже.")
        return 2
    if not dynamic and overview is not None:
        print("Для этой модели и сборки нет динамических пакетов.")
        return 0
    provider = integration.provider()
    if overview is None:
        dynamic = provider.profiles(target)
        if not dynamic:
            print("Для указанной модели и сборки нет динамических пакетов.")
            return 0
    cached = sum(1 for row in dynamic if provider.cached_bundle(str(row.get("path", ""))) is not None)
    print(f"\nМодель: {target.get('product')} · плата: {target.get('hardware')}")
    print(f"iOS: {target.get('version')} ({target.get('build')})")
    print(f"Найдено пакетов: {len(dynamic)} · уже в кеше: {cached} · нужно скачать: {len(dynamic)-cached}")
    print("Полная IPSW не скачивается; сохраняются только оригинальные подписанные пакеты.")
    try:
        answer = input("Для скачивания и проверки всех пакетов введите DOWNLOAD: ").strip()
    except EOFError:
        answer = ""
    if answer != "DOWNLOAD":
        print("Отменено; кеш не изменён.")
        return 0
    ok = failed = 0
    for index, row in enumerate(dynamic, 1):
        label = str(row.get("label", row.get("identifier", "?")))
        try:
            provider.materialize(row)
            ok += 1
            print(f"[{index}/{len(dynamic)}] OK  {label}", flush=True)
        except Exception as exc:  # noqa: BLE001 - one package must not stop the batch
            failed += 1
            print(f"[{index}/{len(dynamic)}] ERR {label}: {explain_error(exc)}", flush=True)
    print(f"\nГотово: успешно {ok}, ошибок {failed}, всего {len(dynamic)}.")
    log("download_all", product=target.get("product"), build=target.get("build"),
        total=len(dynamic), ok=ok, failed=failed)
    return 0 if failed == 0 else 2


def run_menu() -> int:
    catalog = load_catalog()
    log("start", platform=f"{platform.system()} {platform.machine()}", python=platform.python_version())
    # The user must see the real folder: it differs between a writable program
    # folder, the fallback in the system data folder, and a complete failure.
    print(f"\nЖурнал программы: {log_location()}")
    last_result = 0
    while True:
        print(f"\nCarrierPrism v.{APP_VERSION}")
        print("1. Привязать пакет: выбрать одну SIM или обе")
        print("2. Обе SIM одновременно: отдельный пакет для каждой")
        print("3. Вернуть профиль, встроенный в iOS (удалить привязку пакета)")
        print("4. Текущие профили всех SIM (без записи)")
        print("5. Проверить встроенные профили (без записи)")
        print("6. Справка: APN и MMS операторов России и Беларуси")
        print("7. Вернуть исходный профиль (baseline)")
        print("8. Скачать все пакеты для модели и установленной сборки iOS")
        print("9. Кеш операторских пакетов")
        print("0. Выход")
        try:
            choice = input("Выберите действие: ").strip()
        except EOFError:
            return last_result
        if choice == "0":
            return last_result
        try:
            if choice == "1":
                last_result = install_interactive(catalog)
            elif choice == "2":
                last_result = install_interactive(catalog, both=True)
            elif choice == "3":
                last_result = reset_interactive(catalog)
            elif choice == "4":
                current_profiles(catalog)
            elif choice == "5":
                audit_catalog(catalog)
            elif choice == "6":
                show_apn_help()
            elif choice == "7":
                last_result = restore_interactive(catalog)
            elif choice == "8":
                last_result = download_all_interactive(catalog)
            elif choice == "9":
                last_result = cache_management_interactive(catalog)
            else:
                print("Неизвестный пункт.")
        except EOFError:
            return last_result
        except KeyboardInterrupt:
            last_result = 130
            log("interrupted", action=choice)
            print("\nДействие прервано (Ctrl+C).")
            print("Если отправка пакета уже началась, не повторяйте её вслепую:")
            print("перезагрузите iPhone один раз и проверьте профили пунктом 4.")
        except Exception as exc:
            last_result = 2
            log("error", action=choice, error=f"{type(exc).__name__}: {exc}",
                trace="".join(traceback.format_exception(type(exc), exc, exc.__traceback__))[-4000:])
            print(f"ОШИБКА: {explain_error(exc)}")
            print("Повторная установка автоматически не выполнялась.")
            print(f"Журнал для разбора (без номеров SIM): {log_path()}")
        try:
            input("\nНажмите Enter, чтобы вернуться в меню...")
        except EOFError:
            return last_result


if __name__ == "__main__":
    try:
        if "--download-all" in sys.argv:
            values = {}
            for flag, key in (("--product", "product"), ("--hardware", "hardware"),
                              ("--version", "version"), ("--build", "build")):
                if flag in sys.argv:
                    index = sys.argv.index(flag)
                    if index + 1 < len(sys.argv):
                        values[key] = sys.argv[index + 1]
            target = values if len(values) == 4 else None
            raise SystemExit(download_all_interactive(load_catalog(), target))
        raise SystemExit(run_menu())
    except KeyboardInterrupt:
        print("\nОперация прервана пользователем.", file=sys.stderr)
        raise SystemExit(130)
