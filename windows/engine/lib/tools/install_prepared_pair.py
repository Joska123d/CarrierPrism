#!/usr/bin/env python3
"""Preflight or send one already-verified, exact-build carrier IPCC.

Read-only preflight is separate from the mutating commands.  Installation
requires an explicit ``--execute`` flag and leaves a local one-shot marker so
an uncertain result cannot be retried blindly.  ``switch`` sends once, restarts
once, and verifies; it never retries either operation.
"""

from __future__ import annotations

import argparse
import asyncio
import contextlib
from datetime import datetime, timezone
import hashlib
import io
import json
import ntpath
import os
import re
import stat
import sys
import tempfile
import zipfile
import zlib
from pathlib import Path
from collections.abc import Iterator

from pymobiledevice3.exceptions import (
    AppInstallError, DeviceNotFoundError, PyMobileDevice3Exception,
)

if __package__:
    from tools.build_selector_ipcc import BuildError, inspect_bundle, make_private_dir, normalized_selector, verify_apple_signatures
    from tools.device_lock import device_operation_lock
    from tools.read_phone_carrier_state import close_device, close_transport, read_state, scrub, valid_serial, profile_name, profile_version
else:
    from build_selector_ipcc import BuildError, inspect_bundle, make_private_dir, normalized_selector, verify_apple_signatures
    from device_lock import device_operation_lock
    from read_phone_carrier_state import close_device, close_transport, read_state, scrub, valid_serial, profile_name, profile_version
    sys.path.insert(0,str(Path(__file__).resolve().parent.parent))

from storage_safety import (
    local_tree, private_file, private_bytes, private_stamp, receipt as read_private_receipt, receipt_bytes, RECEIPT_LIMIT,
    PROFILE_COUNT, PROFILE_DEPTH, PROFILE_FILE, PROFILE_TOTAL,
)


DIRECTIONS = ("forward", "revert")

# Reconnection limits (seconds); module-level so offline tests can shorten them.
CONNECT_TIMEOUT = 75
RESTART_CONNECT_TIMEOUT = 90
CONNECT_RETRY_DELAY = 2


class PreTransferConnectionError(BuildError):
    """The phone could not be reached before any IPCC transfer began."""


def password_required(exc: BaseException) -> bool:
    """True for a lockdown refusal caused by a locked passcode-protected phone."""
    from pymobiledevice3 import exceptions as pmd3
    classes = tuple(cls for cls in (getattr(pmd3, name, None) for name in
                                    ("PasswordRequiredError", "PasscodeRequiredError")) if cls)
    return bool(classes) and isinstance(exc, classes)


class InstallResultUnknownError(BuildError):
    """The connection failed after the IPCC transfer call had begun."""


class RestartResultUnknownError(BuildError):
    """The diagnostics connection failed after the restart call had begun."""


class InstallRejectedError(BuildError):
    """installation_proxy explicitly answered with an error: nothing was applied."""


class RestartRefusedError(BuildError):
    """The diagnostics service answered the Restart request with a failure."""


INSTALL_ERROR_HINTS = {
    "InstallProhibited": (
        "Установка запрещена на устройстве. Проверьте ограничения в «Экранном времени». "
        "Для устройства организации обратитесь к администратору."
    ),
}


def _explicit_install_error(exc: BaseException) -> BaseException | None:
    """Find an explicit installd answer anywhere in the exception chain.

    pymobiledevice3 deletes the staging folder in a ``finally`` block, so a
    clear refusal can be wrapped by a later cleanup/connection error.
    New drivers populate even an empty AppInstallError with a docstring.
    Only the explicit service code format or a known code is a refusal.
    """
    seen: set[int] = set()
    current: BaseException | None = exc
    while current is not None and id(current) not in seen:
        seen.add(id(current))
        if isinstance(current, AppInstallError):
            message = current.args[0] if len(current.args)==1 else None
            if isinstance(message,str) and (message in INSTALL_ERROR_HINTS or
                    re.match(r"[A-Za-z][A-Za-z0-9._-]{0,80}: ",message)):
                return current
            # The closest response was ambiguous. Do not recover a rejection
            # from an unrelated earlier exception in its implicit context.
            return None
        current = current.__cause__ or current.__context__
    return None


def describe_install_error(exc: BaseException) -> str:
    code = str(exc).partition(":")[0].strip()
    if code in INSTALL_ERROR_HINTS:
        return f"{INSTALL_ERROR_HINTS[code]} ({code})"
    return "Проверьте совместимость пакета и версию системы."


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _package_name(name: object) -> bool:
    return bool(isinstance(name,str) and 5<len(name)<=255 and name.isprintable()
                and name.lower().endswith('.ipcc') and not name.startswith(('~',' '))
                and not any(ch in name for ch in ('/', '\\', ':')) and not ntpath.isreserved(name))


def _entry_role(entry: dict):
    if 'role' in entry:
        return entry['role']
    return {'vodafone-ro-forward.ipcc':'forward','mts-ru-revert.ipcc':'revert'}.get(entry.get('file'))


def load_manifest(pair: Path) -> dict[str, object]:
    try:
        manifest=read_private_receipt(pair/"manifest.json",1<<20)
    except (OSError, ValueError, RecursionError) as exc:
        raise BuildError("Не удалось прочитать описание подготовленного пакета.") from exc
    method=manifest.get("method")
    if method not in ("paired-ipcc-outer-selector", "selector-ipcc"):
        raise BuildError("Неизвестный тип подготовленного пакета.")
    expected=1 if method=="paired-ipcc-outer-selector" else 2
    fmt=manifest.get('format',expected)
    selector=manifest.get('selector_sha256')
    if type(fmt) is not int or fmt!=expected or not isinstance(selector,str) or not re.fullmatch('[a-f0-9]{64}',selector):
        raise BuildError("Повреждено описание подготовленного пакета.")
    if manifest.get("selector_fields") != ["IMSI", "ICCID"]:
        raise BuildError("prepared pair is not the reviewed no-GID selector")
    entries=manifest.get('packages')
    roles=DIRECTIONS if expected==1 else ('forward',)
    if not isinstance(entries,list) or len(entries)!=len(roles):
        raise BuildError("Неожиданный состав подготовленного пакета.")
    names=set()
    seen=set()
    for entry in entries:
        if (not isinstance(entry,dict) or not _package_name(entry.get('file'))
                or not profile_name(entry.get('bundle_identifier')) or not profile_version(entry.get('bundle_version'))
                or not isinstance(entry.get('sha256'),str) or not re.fullmatch('[a-f0-9]{64}',entry['sha256'])):
            raise BuildError("Неполные сведения о подготовленном пакете.")
        name=entry['file'].casefold()
        role=_entry_role(entry)
        if name in names or role not in roles or role in seen:
            raise BuildError("Неоднозначный состав подготовленного пакета.")
        seen.add(role)
        names.add(name)
    return manifest


def package_path(pair: Path, filename: object) -> Path:
    """Resolve a manifest package name strictly inside the prepared pair folder.

    The manifest is user-supplied input, so a name such as ``../x.ipcc``, an
    absolute path, a nested path, a Windows separator or a symlink must not be
    able to make the tool read (and later send) bytes that live outside the
    audited pair.  The name is therefore a plain file name: exactly one path
    component, no traversal, no links, and the resolved file's parent must be
    the resolved pair folder itself.
    """
    name = filename if isinstance(filename, str) else ""
    if not _package_name(name):
        raise BuildError("prepared pair package name is empty or damaged")
    if not private_file(pair/name):
        raise BuildError("Путь к подготовленному пакету перенаправлен.")
    try:
        root = pair.resolve(strict=True)
    except OSError as exc:
        raise BuildError("prepared pair folder is unavailable") from exc
    candidate = root / name
    if candidate.is_symlink():
        raise BuildError("prepared pair package must not be a symbolic link")
    try:
        resolved = candidate.resolve(strict=True)
    except OSError as exc:
        raise BuildError(f"prepared package is missing: {name}") from exc
    if resolved.parent != root or resolved.name != name:
        raise BuildError("prepared package is outside the pair folder")
    if not resolved.is_file():
        raise BuildError("prepared package is not a regular file")
    return resolved


def _prepared_files(archive: zipfile.ZipFile, selector_digest: object) -> dict[str, bytes]:
    """Check all declared sizes and paths before inflating even the first plist."""
    entries=archive.infolist()
    if not entries or len(entries)>2*PROFILE_COUNT+1:
        raise BuildError("ZIP: неверное число записей в пакете.")
    root=entries[0].filename
    if (not root.startswith("Payload/") or root.count("/")!=2 or not root.endswith(".bundle/")
            or ntpath.isreserved(root[8:-1])):
        raise BuildError("ZIP: неверный корневой каталог пакета.")
    if sha256(root[8:-1].encode("utf-8"))!=selector_digest:
        raise BuildError("prepared package selector does not match its manifest")
    items={}
    seen=set()
    parents=set()
    total=0
    for entry in entries:
        name=entry.filename
        folder=entry.is_dir()
        if (not name.startswith(root) or name!=entry.orig_filename or "\\" in name
                or entry.flag_bits & 1 or entry.compress_type not in (zipfile.ZIP_DEFLATED,zipfile.ZIP_STORED)
                or stat.S_IFMT(entry.external_attr>>16) not in (0,stat.S_IFDIR if folder else stat.S_IFREG)):
            raise BuildError("ZIP: недопустимый тип записи или имя файла.")
        rel=name[len(root):].removesuffix("/")
        parts=rel.split("/") if rel else []
        key=rel.casefold()
        if (len(parts)>PROFILE_DEPTH or (not parts and name!=root)
                or any(not part or part in (".","..") or ntpath.isreserved(part) for part in parts)
                or key in seen):
            raise BuildError("ZIP: имя файла повторяется или не поддерживается.")
        seen.add(key)
        parents.update("/".join(parts[:i]).casefold() for i in range(1,len(parts)))
        total+=entry.file_size
        if not 0<=entry.file_size<=PROFILE_FILE or total>PROFILE_TOTAL or (folder and entry.file_size):
            raise BuildError("ZIP: превышен размер данных профиля.")
        if not folder:
            items[rel]=entry
    if len(items)>PROFILE_COUNT or any(k.casefold() in parents for k in items):
        raise BuildError("ZIP: неверный состав файлов пакета.")
    return {name:archive.read(item) for name,item in items.items()}


def inspect_package(pair: Path, direction: str, manifest: dict[str, object], *,
                    original: bytes | None = None, target: dict | None = None) -> bytes:
    package_entry = package_entry_for(manifest, direction)
    filename = str(package_entry["file"])
    expected_identifier = str(package_entry["bundle_identifier"])
    path = package_path(pair, package_entry.get("file"))
    payload = private_bytes(path, 2*PROFILE_TOTAL)
    if sha256(payload) != package_entry.get("sha256"):
        raise BuildError(f"prepared package digest changed: {filename}")
    try:
        with zipfile.ZipFile(io.BytesIO(payload)) as archive:
            files=_prepared_files(archive, manifest.get("selector_sha256"))
    except (zipfile.BadZipFile, OverflowError, EOFError, ValueError, zlib.error, NotImplementedError) as exc:
        raise BuildError("ZIP: подготовленный файл повреждён или имеет неизвестный формат.") from exc
    files,info=inspect_bundle(files)
    if original is not None:
        from carrier_cdn.reference import fingerprint
        if fingerprint(files)!=original:
            raise BuildError("Состав или содержимое профиля отличается от оригинала Apple для этой сборки.")
    verify_apple_signatures(files)
    if target is not None and str(target.get('product', '')).startswith('iPad'):
        from carrier_cdn.index import tablet_files_match
        if not tablet_files_match(files, target):
            raise BuildError("В проверенных файлах профиля нет подходящих настроек для этого iPad.")
    if (info.get("CFBundleIdentifier") != expected_identifier
            or info.get("CFBundleVersion") != package_entry.get("bundle_version")):
        raise BuildError("prepared package has an unexpected carrier identity/version")
    return payload


def check_state(state: dict[str, object], manifest: dict[str, object], direction: str) -> None:
    selector = normalized_selector(str(state.get("imsi", "")), str(state.get("iccid", "")))
    if sha256(selector.encode("utf-8")) != manifest.get("selector_sha256"):
        raise BuildError("connected SIM does not match the prepared private selector")
    if not str(state.get("bundle_identifier", "")).startswith("com.apple."):
        raise BuildError("phone reports an unexpected active carrier bundle")


def version_tuple(value: object) -> tuple[int, ...]:
    """Compare carrier versions such as 73.0, 73.0.1 or 47.5a without crashing.

    Each dot-separated part contributes its leading digits.  A version without
    any leading digit is still rejected, because it cannot be ordered safely.
    """
    parts = []
    for part in str(value if value is not None else "").strip().split("."):
        match = re.match(r"\d+", part)
        if not match:
            break
        parts.append(int(match.group()))
    if not parts:
        raise BuildError(f"версия операторского пакета не числовая: {value!r}")
    while len(parts) > 1 and parts[-1] == 0:
        parts.pop()
    return tuple(parts)


def package_entry_for(manifest: dict[str, object], direction: str) -> dict[str, object]:
    entries=manifest.get('packages')
    if direction not in DIRECTIONS or not isinstance(entries,list):
        raise BuildError("Не удалось определить назначение пакета.")
    matches=[p for p in entries if isinstance(p,dict) and _package_name(p.get('file')) and _entry_role(p)==direction]
    if len(matches)!=1:
        raise BuildError(f"manifest does not contain a {direction} package")
    return matches[0]


def safe_state(state: dict[str, object]) -> dict[str, object]:
    return {key: state.get(key) for key in (
        "product", "hardware", "version", "build", "bundle_identifier", "bundle_version"
    )}


class _SilentBar:
    """Stand-in for pymobiledevice3.progress.ProgressBar that draws nothing.

    Only installation_proxy's bar is replaced: sys.stderr, logging and every
    other progress bar stay live, so a real diagnostic is never swallowed.
    """

    def __init__(self, *_args: object, **_kwargs: object) -> None:
        self._n = 0.0

    @property
    def n(self) -> float:
        return self._n

    @n.setter
    def n(self, value: float) -> None:
        self._n = float(value)

    def update(self, amount: float = 1) -> None:
        self._n += amount

    def close(self) -> None:
        pass

    def __enter__(self) -> "_SilentBar":
        return self

    def __exit__(self, *_exc: object) -> bool:
        return False


@contextlib.contextmanager
def _without_install_progress_bar() -> Iterator[None]:
    """Hide the "0 %" bar of one installation_proxy install (see send_once)."""
    from pymobiledevice3.services import installation_proxy

    original = installation_proxy.ProgressBar
    installation_proxy.ProgressBar = _SilentBar
    try:
        yield
    finally:
        installation_proxy.ProgressBar = original


async def _open_selected_usb(expected_serial: str | None, *, restart: bool):
    """Retry only opening the chosen device. Never retry a command or a refusal."""
    from pymobiledevice3.lockdown import create_using_usbmux
    from pymobiledevice3.usbmux import list_devices
    from device_reconnect import trust_declined

    if not valid_serial(expected_serial):
        raise PreTransferConnectionError("Сначала прочитайте подключённое устройство по USB.")
    loop = asyncio.get_running_loop()
    deadline = loop.time() + (RESTART_CONNECT_TIMEOUT if restart else CONNECT_TIMEOUT)
    last_error = None
    while (remaining := deadline - loop.time()) > 0:
        try:
            devices = await asyncio.wait_for(list_devices(), min(12, remaining))
            usb = [dev for dev in devices if getattr(dev, "connection_type", "") == "USB"]
            if not usb:
                raise DeviceNotFoundError("USB")
            if len(usb) != 1 or getattr(usb[0], "serial", None) != expected_serial:
                raise PreTransferConnectionError(
                    "Подключите по USB только то устройство, на котором подтвердили план.")
            remaining = deadline - loop.time()
            if remaining <= 0:
                break
            return await asyncio.wait_for(
                create_using_usbmux(serial=expected_serial, connection_type="USB", autopair=not restart,
                                    pair_timeout=min(15 if restart else 25, remaining)),
                min(25 if restart else 35, remaining),
            )
        except PreTransferConnectionError:
            raise
        except (PyMobileDevice3Exception, OSError, asyncio.TimeoutError) as exc:
            if trust_declined(exc):
                raise PreTransferConnectionError("На устройстве выбрано «Не доверять».") from exc
            if password_required(exc):
                raise PreTransferConnectionError("Устройство заблокировано.") from exc
            last_error = exc
            await asyncio.sleep(min(CONNECT_RETRY_DELAY, max(0, deadline - loop.time())))
    raise PreTransferConnectionError("Нет подключения к выбранному устройству по USB.") from last_error


@contextlib.asynccontextmanager
async def _usb_service(factory, expected_serial, *, restart, not_after=None):
    """Keep opening, command and cleanup deadlines separate for both services."""
    loop = asyncio.get_running_loop()
    limit = loop.time() + (RESTART_CONNECT_TIMEOUT if restart else CONNECT_TIMEOUT)
    if not_after is not None:
        limit = min(limit, not_after)
    if loop.time() >= limit:
        raise PreTransferConnectionError("Время ожидания подключения истекло. Команда не отправлена.")
    device = None
    stack = contextlib.AsyncExitStack()
    try:
        try:
            async with asyncio.timeout_at(limit):
                device = await _open_selected_usb(expected_serial, restart=restart)
                service = await stack.enter_async_context(factory(device))
        except TimeoutError as exc:
            raise PreTransferConnectionError("Время ожидания подключения истекло. Команда не отправлена.") from exc
        if loop.time() >= limit:
            raise PreTransferConnectionError("Время ожидания подключения истекло. Команда не отправлена.")
        yield service
    finally:
        try:
            # Closing the diagnostics channel is part of requesting a restart.
            # Wait for it before closing lockdown or observing the USB link.
            await close_transport(stack.aclose)
        finally:
            if device is not None:
                await close_device(device)


async def send_once(payload: bytes, expected_serial: str | None = None, *,
                    not_after: float | None = None) -> None:
    from pymobiledevice3.services.installation_proxy import InstallationProxyService
    transfer_started = False
    try:
        async with _usb_service(InstallationProxyService,expected_serial,restart=False,not_after=not_after) as service:
            transfer_started = True
            # pymobiledevice3 draws a rich progress bar for installation_proxy.
            # installd reports PercentComplete for apps, but not for a carrier
            # bundle: the bar stays at "0 %" through a successful install and
            # reads like a hang.  Only that bar object is replaced, so stderr,
            # logging and any real diagnostic stay untouched.  The bar is never
            # the result: the outcome comes from the iPhone journal and the
            # state of the SIM, read after the restart.
            with _without_install_progress_bar():
                await asyncio.wait_for(service.install_from_bytes(payload), 75)
    except Exception as exc:
        if not transfer_started and isinstance(exc, PreTransferConnectionError):
            raise
        explicit = _explicit_install_error(exc)
        if explicit is not None:
            # installd answered with an explicit Error/ErrorDescription.  The
            # package was refused, so there is nothing to reboot or verify.
            raise InstallRejectedError(
                f"Устройство отклонило пакет. {describe_install_error(explicit)}"
            ) from exc
        if transfer_started:
            raise InstallResultUnknownError(
                "Связь прервалась после начала отправки. Не отправляйте пакет повторно до проверки."
            ) from exc
        raise PreTransferConnectionError(
            "Служба установки недоступна. Пакет не отправлен. Проверьте подключение по USB."
        ) from exc


async def restart_once(expected_serial: str | None = None) -> None:
    from pymobiledevice3.services.diagnostics import DiagnosticsService
    restart_started = False
    try:
        async with _usb_service(DiagnosticsService,expected_serial,restart=True) as service:
            restart_started = True
            await asyncio.wait_for(service.restart(), 15)
    except Exception as exc:
        if not restart_started and isinstance(exc, PreTransferConnectionError):
            raise
        if (isinstance(exc, PyMobileDevice3Exception)
                and "failed the restart" in str(exc).casefold()):
            # The phone answered "not Success": it will not reboot by itself.
            raise RestartRefusedError(
                "Устройство отклонило команду перезагрузки."
            ) from exc
        if restart_started:
            raise RestartResultUnknownError(
                "Связь прервалась после команды перезагрузки. Дождитесь повторного подключения."
            ) from exc
        raise PreTransferConnectionError(
            "Служба перезагрузки недоступна. Команда не отправлена."
        ) from exc


async def wait_for_verified_state(args, manifest, entry, original) -> dict[str, object] | None:
    # Observe the same USB device, slot, network, OS, profile and exact version
    # as the graphical operation. A version ordering is never proof of a send.
    app = app_module()
    serial = str(original.get("udid") or "")
    if not valid_serial(serial):
        return None
    loop = asyncio.get_running_loop()
    deadline = loop.time() + args.verify_timeout
    try:
        if not await app.wait_for_reboot({serial}, timeout=min(args.verify_timeout, app.REBOOT_DOWN_TIMEOUT)):
            return None
        remaining = deadline - loop.time()
        if remaining <= 0:
            return None
        with app.reconnect.only_device(serial):
            verified, _ = await app.wait_for_plan(
                [{"state":original, "entry":entry, "manifest":manifest}], timeout=remaining)
        return verified.get(manifest["selector_sha256"])
    except app.reconnect.WaitEnded:
        return None


def auxiliary_receipt(path: Path | None, receipt: dict[str, object]) -> str | None:
    """Best-effort operational receipt; returns the failure text, never raises.

    The switch log lives next to the markers, not in the binding folder.  If the
    state folder runs out of space, that must not stop the authoritative
    publication of what the phone reported: an unused receipt is a diagnostic
    loss, a lost ``bound`` record is a safety loss.  The caller reports the
    failure in its own words instead of letting an OSError escape after the
    phone was already changed.
    """
    if path is None:
        return "Не удалось создать файл журнала операции."
    try:
        write_receipt(path, receipt)
    except OSError:
        return "Не удалось записать журнал операции."
    return None


def write_receipt(path: Path, receipt: dict[str, object], *, create_only: bool=False) -> None:
    data=receipt_bytes(receipt)
    conflict="Запись для восстановления изменилась во время сохранения. Проверьте папку Data."
    def previous():
        try:
            stamp=private_stamp(path)
        except FileNotFoundError:
            return None
        try:
            return stamp,private_bytes(path,RECEIPT_LIMIT)
        except FileNotFoundError as exc:
            raise OSError(conflict) from exc

    before=previous()
    if create_only and before is not None:
        raise FileExistsError("Запись в истории уже существует. Проверьте прежнюю копию.")
    draft=None
    owner=None
    written=False

    def ours():
        return (owner is not None and private_stamp(draft)[2:]==owner and
                (not written or private_bytes(draft,len(data))==data))

    try:
        with tempfile.NamedTemporaryFile(prefix=".receipt-", dir=path.parent,delete=False) as handle:
            draft=Path(handle.name)
            info=os.fstat(handle.fileno())
            owner=info.st_dev,info.st_ino
            if handle.write(data)!=len(data):
                raise OSError("Файл восстановления записан не полностью.")
            handle.flush()
            written=True
            os.fsync(handle.fileno())
        if not ours() or previous()!=before:
            raise OSError(conflict)
        if before is None and os.name=='nt':
            os.rename(draft,path)  # On Windows rename cannot overwrite a new file.
        else:
            os.replace(draft,path)
        draft=None
    finally:
        if draft is not None:
            with contextlib.suppress(OSError):
                if ours():
                    draft.unlink()


def app_module():
    """The application module: one implementation of the binding rules.

    The import is deliberately late.  ``carrier_app`` imports this module, so a
    module-level import would be circular, and a direct-script run would then
    load a second copy of the helper.  The import goes through the repository
    root, the same way ``tools/device_lock.py`` resolves the state folder.
    """
    try:
        import carrier_app
    except ImportError:  # запуск отдельным скриптом из папки tools
        sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
        import carrier_app
    return carrier_app


async def run(args: argparse.Namespace) -> int:
    """Preflight reads freely; a mutating run reserves the phone first.

    The reservation is taken before any planning state is read and held until
    the final state is published, so a standalone ``--execute`` cannot run
    beside a window operation that already holds the phone.
    """
    if not args.execute:
        return await _run(args)
    with device_operation_lock():
        return await _run(args)


async def _run(args: argparse.Namespace) -> int:
    if not local_tree(args.pair):
        raise BuildError("Папка подготовленного пакета перенаправлена. Выберите исходную папку.")
    pair = args.pair.resolve()
    manifest = load_manifest(pair)
    # Validate every package present before considering an install.
    inspect_package(pair, "forward", manifest)
    if any(package.get("role") == "revert" for package in manifest.get("packages", [])):
        inspect_package(pair, "revert", manifest)
    payload = inspect_package(pair, args.direction, manifest)
    state = await read_state(args.slot)
    check_state(state, manifest, args.direction)
    entry = package_entry_for(manifest, args.direction)
    desired_identifier = str(entry["bundle_identifier"])
    desired_version = str(entry["bundle_version"])

    print(
        "Предварительная проверка пройдена. SIM совпадает, подпись пакета Apple проверена."
    )
    if args.command == "preflight":
        print("Чтение завершено. Установка и перезагрузка не выполнялись.")
        return 0
    # This standalone write path must obey the same install policy as the
    # interactive/GUI workers. Read-only preflight remains available.
    app = app_module()
    app.require_supported_ios(state)
    app._require_manifest_target(manifest, state, required=True)
    app.require_profile_installable({
        'label': f"{desired_identifier.removeprefix('com.apple.')} {desired_version}",
        'channel': manifest.get('channel', 'stable'),
        'catalog_build': manifest.get('catalog_build', ''),
        'static_only': manifest.get('static_only', False),
    }, state)
    marker_suffix = "switch-sent" if args.command == "switch" else "sent"
    marker_material = {
        "selector": manifest.get("selector_sha256"),
        "target": manifest.get("target"),
        "packages": [
            {key: package.get(key) for key in ("role", "bundle_identifier", "bundle_version", "sha256")}
            for package in manifest.get("packages", [])
        ],
    }
    pair_key = sha256(json.dumps(marker_material, sort_keys=True).encode())[:16]
    label = f"{desired_identifier.removeprefix('com.apple.')} {desired_version}"
    # The already-active shortcut is a no-op, but it must not destroy evidence:
    # when the previous attempt is still unresolved the one-shot marker stays on
    # disk and only the pending record plus a confirmed reset can resolve it.
    # Live equality never resolves an attempt, so it cannot clear the marker.
    unresolved = app.has_unresolved_attempt(state)
    if (state.get("bundle_identifier") == desired_identifier
            and version_tuple(state.get("bundle_version")) >= version_tuple(desired_version)):
        print(f"На устройстве уже есть {desired_identifier} {state.get('bundle_version')}. Установка и перезагрузка не выполнялись.")
        if unresolved:
            print("Результат прошлой попытки не подтверждён. Служебные записи сохранены.")
            print(app._binding_steps(state))
        return 0
    if not args.execute:
        raise BuildError("Для установки нужен явный параметр --execute.")

    if not local_tree(args.state_dir or pair):
        raise BuildError("Выберите неперенаправленную папку для записей об операции.")
    state_dir = (args.state_dir or pair).resolve()
    make_private_dir(state_dir)
    marker = state_dir / f".{pair_key}-{args.direction}-{marker_suffix}.once"
    if marker.exists():
        raise BuildError("Сохранилась отметка прошлой попытки. Сначала проверьте устройство по USB.")
    # Same authoritative rules as the menu: the downgrade guard runs before the
    # marker and before the first byte, and the pre-send binding record is
    # required — an unpersisted state must stop the send, not be ignored.
    previous_binding = app.load_binding(state)
    # An unresolved attempt blocks this entry point too, for every direction:
    # a revert package must not become an accidental way around the gate.
    app.refuse_unresolved_attempt(state, label)
    if args.direction == "forward":
        app.refuse_downgrade_over_own_package(
            state, desired_identifier, desired_version, label)
    attempt=app._new_attempt()
    pending={}
    previous_check=app.load_verified_evidence(state)
    row={"state":state,"pending_record":pending,"check_record":previous_check,"binding_attempt":attempt}
    marker_token=None
    def restore_before_transfer():
        if marker_token:
            app._release_marker(marker,marker_token)
        app.restore_binding(row["state"],previous_binding,attempt=attempt,expected=pending or None)
    try:
        app.save_binding(
            state, app.BINDING_PENDING,
            identity={"bundle_identifier": desired_identifier, "bundle_version": desired_version},
            live_before=app._protected_predecessor(previous_binding, state, state),
            reason=f"standalone-{args.command}", required=True,attempt=attempt,
            device=state,snapshot=pending)
    except BaseException:
        restore_before_transfer()
        raise
    # Re-read immediately before the only transfer: a build/SIM change after
    # preflight must abort, not send an old pair.
    try:
        current = await read_state(args.slot)
        app._require_same_device(state, current)
        app.require_supported_ios(current)
        app._require_manifest_target(manifest, current, required=True)
        app.require_profile_installable({
            'label': f"{desired_identifier.removeprefix('com.apple.')} {desired_version}",
            'channel': manifest.get('channel', 'stable'),
            'catalog_build': manifest.get('catalog_build', ''),
            'static_only': manifest.get('static_only', False),
        }, current)
        check_state(current, manifest, args.direction)
        if (not app.valid_line(current) or app.network_key(current) != app.network_key(state)
                or any(current.get(k) != state.get(k) for k in
                       ("slot","mcc","mnc","bundle_identifier","bundle_version"))):
            raise BuildError("SIM или её текущий профиль изменились. Сначала прочитайте устройство заново.")
        app.require_pending([row])
        state = current
        marker_token=app._reserve_marker(marker)
        app.require_pending([row])
    except BaseException:
        # Nothing reached the phone in this block; do not leave a false pending
        # attempt that would block every later operation.
        restore_before_transfer()
        raise
    try:
        await send_once(payload, expected_serial=str(state.get("udid", "")) or None)
    except (InstallRejectedError, PreTransferConnectionError):
        # Refused before any byte reached the phone: the pre-send record is
        # rolled back.  An unknown outcome keeps it "pending" on purpose.
        restore_before_transfer()
        raise
    if args.command == "install":
        print("Служба установки сообщила о завершении. Перезагрузите устройство вручную один раз.")
        return 0

    receipt_path = None
    with contextlib.suppress(OSError, app.BuildError):
        receipt_path = app._reserve_receipt(f"{pair_key}-{args.direction}",switch_folder=state_dir)
    receipt = {
        "operation": "paired-ipcc-switch",
        "direction": args.direction,
        "started_utc": datetime.now(timezone.utc).isoformat(),
        "before": safe_state(state),
        "desired": {"bundle_identifier": desired_identifier, "bundle_version": desired_version},
        "phase": "install_complete",
        "identifiers_recorded": False,
    }
    # From here on the package has reached the phone: every diagnostic write is
    # best-effort, because an auxiliary receipt must never decide whether the
    # observed profile becomes durable.
    receipt_problem = auxiliary_receipt(receipt_path, receipt)
    print("Служба установки сообщила о завершении. Запрашиваю одну перезагрузку…")
    try:
        await restart_once(expected_serial=str(state.get("udid", "")) or None)
    except RestartResultUnknownError as exc:
        if app.reconnect.trust_declined(exc):
            print("Доверие отклонено. Повторных обращений к устройству не будет.")
            return 3
        # The link may drop as the device starts its restart. Never reissue it.
    receipt["phase"] = "restart_requested"
    receipt_problem = auxiliary_receipt(receipt_path, receipt) or receipt_problem
    print("Проверяю устройство и состояние SIM после перезагрузки…")
    after = await wait_for_verified_state(args, manifest, entry, state)
    if after is None:
        receipt["phase"] = "unconfirmed_after_restart"
        receipt["finished_utc"] = datetime.now(timezone.utc).isoformat()
        receipt_problem = auxiliary_receipt(receipt_path, receipt) or receipt_problem
        print("Результат пока не подтверждён. Повторных команд не было. Проверьте устройство по USB.")
        if receipt_problem:
            print(f"ВНИМАНИЕ: служебная квитанция не сохранена ({receipt_problem}); телефон уже изменён.")
        return 3
    receipt["phase"] = "observed"
    receipt["after"] = safe_state(after)
    receipt["finished_utc"] = datetime.now(timezone.utc).isoformat()
    receipt_problem = auxiliary_receipt(receipt_path, receipt) or receipt_problem
    # The observed profile iOS reports is the only evidence behind a "bound"
    # record.  It is required: a silently lost write would leave the ledger on
    # the declared version and weaken the next downgrade guard.
    # The observation is made durable before the BOUND publication: if that
    # write fails, the next guard still knows which profile the phone reported.
    # Both authoritative writes are attempted independently: a failure of the
    # receipt must not discard an observation the phone actually reported, and a
    # failure of the binding record must not hide the receipt that still carries
    # the threshold.  Only a fully persisted pair is a success.
    evidence_problem = None
    try:
        app.stage_observation(row, after)
    except app.BuildError as exc:
        evidence_problem = str(exc)
    bound_problem = None
    try:
        app.publish_observation(row, after, state, staged=evidence_problem is None)
    except app.BuildError as exc:
        bound_problem = str(exc)
    receipt["phase"] = ("verified" if evidence_problem is None and bound_problem is None
                        else "verified_binding_not_saved")
    receipt_problem = auxiliary_receipt(receipt_path, receipt) or receipt_problem
    print(f"После перезагрузки устройство показало {desired_identifier} {after.get('bundle_version')}.")
    if evidence_problem is None and bound_problem is None:
        if not app._release_marker(marker,marker_token):
            print("Служебная отметка изменилась. Данные оставлены для проверки.")
        if receipt_problem:
            # The authoritative records are durable; only the switch log is missing.
            print("ВНИМАНИЕ: служебная квитанция не сохранена "
                  f"({receipt_problem}). Телефон уже изменён, запись привязки сохранена; "
                  "повторная отправка не нужна.")
        return 0
    # Post-send failure: never report success, never claim the phone is
    # untouched, and keep the marker so the next run cannot resend blindly.
    print("Не удалось подтвердить сохранение всех данных на компьютере.")
    if bound_problem is not None:
        print("Запись привязки не подтверждена.")
    if evidence_problem is not None:
        print("Отдельное подтверждение результата сохранить не удалось.")
    if receipt_problem:
        print(receipt_problem)
    print("Сохраните папку Data. Проверьте свободное место и доступ к ней. "
          "Не отправляйте пакет повторно до проверки устройства по USB.")
    return 3


def parser() -> argparse.ArgumentParser:
    result = argparse.ArgumentParser(description=__doc__)
    result.add_argument(
        "--pair", type=Path, default=Path(".private/24B119-no-gid-pair"),
        help="prepared owner-only forward/revert directory",
    )
    result.add_argument("--slot", help="Slot value when more than one line is active")
    result.add_argument("--state-dir", type=Path, help="persistent owner-only markers and receipts")
    sub = result.add_subparsers(dest="command", required=True)
    preflight = sub.add_parser("preflight", help="read-only package and phone checks")
    preflight.add_argument("direction", choices=DIRECTIONS)
    # run() checks --execute to decide whether to reserve the phone; preflight
    # is read-only and must not abort on a missing attribute.
    preflight.set_defaults(execute=False)
    install = sub.add_parser("install", help="send exactly one package; never reboots")
    install.add_argument("direction", choices=DIRECTIONS)
    install.add_argument("--execute", action="store_true")
    switch = sub.add_parser("switch", help="send once, restart once, and verify without retry")
    switch.add_argument("direction", choices=DIRECTIONS)
    switch.add_argument("--execute", action="store_true")
    switch.add_argument("--verify-timeout", type=int, default=180, choices=range(60, 301))
    return result


def main(argv: list[str] | None = None) -> int:
    args = parser().parse_args(argv)
    try:
        return asyncio.run(run(args))
    except (BuildError, OSError, zipfile.BadZipFile, asyncio.TimeoutError, PyMobileDevice3Exception) as exc:
        print(f"error: {scrub(exc)}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
