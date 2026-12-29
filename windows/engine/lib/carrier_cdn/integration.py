"""Small adapter used by carrier_app; the embedded catalog stays the fallback."""

import os
from pathlib import Path

from .errors import (IndexError as CDNIndexError, IntegrityError, DynamicError,
                     NetworkError, public_firmware_failure, source_problem, storage_problem)
from .provider import DynamicProvider
from .download_retry import ReadStopped

_PROVIDER = None
_LAST_ERROR: Exception | None = None


def enabled() -> bool:
    return os.environ.get("CARRIER_CDN_DISABLE") != "1"


def last_error() -> Exception | None:
    return _LAST_ERROR


def provider() -> DynamicProvider:
    global _PROVIDER
    if _PROVIDER is None:
        _PROVIDER = DynamicProvider()
    return _PROVIDER


def reset_provider() -> None:
    global _PROVIDER, _LAST_ERROR
    _PROVIDER = None
    _LAST_ERROR = None


def set_worker_offline(offline: bool) -> None:
    """Only the serial IPC dispatcher calls this, while no request is running.

    Every HTTP entry point reads the process flag. A provider kept between
    requests has its own cached flag, too. Keep its known rows and receipts
    intact so the connected device does not need another USB handshake.
    """
    if offline != (os.environ.get("CARRIER_CDN_OFFLINE") == "1"):
        os.environ["CARRIER_CDN_OFFLINE"] = "1" if offline else "0"
    if _PROVIDER is not None:
        _PROVIDER.offline = offline


def catalog_notice(exc: Exception) -> DynamicError:
    """Keep neither raw response text nor a traceback with USB and HTTP frames."""
    failure = public_firmware_failure(exc)
    if failure is not None:
        return failure
    public = source_problem(exc)
    if public:
        return DynamicError(public)
    disk = storage_problem(exc)
    if disk:
        return DynamicError(str(disk))
    if isinstance(exc, (IntegrityError, CDNIndexError)):
        return DynamicError("Каталог не прошёл проверку. Заново откройте его в «Загрузках».")
    if isinstance(exc, (NetworkError, ConnectionError, TimeoutError)):
        return DynamicError("Не удалось получить каталог Apple. Проверьте подключение и повторите.")
    return DynamicError("Каталог недоступен. Проверьте модель и версию системы в «Загрузках».")


def dynamic_profiles(catalog: dict, overview: dict | None) -> list[dict]:
    global _LAST_ERROR
    _LAST_ERROR = None
    if not enabled() or not overview:
        return []
    try:
        return provider().profiles(overview)
    except ReadStopped:
        raise
    except (IntegrityError, CDNIndexError) as exc:
        # A tampered/wrong index must stop selection, never silently fall back.
        _LAST_ERROR = catalog_notice(exc)
        raise
    except Exception as exc:
        _LAST_ERROR = catalog_notice(exc)
        return []


def dynamic_bundle(relative: str) -> Path:
    return provider().materialize_virtual(relative)


def cached_bundle(relative: str) -> Path | None:
    return provider().cached_bundle(relative)


def dynamic_native_profile(line: dict) -> dict | None:
    if not enabled():
        return None
    try:
        return provider().native_profile(line)
    except (ReadStopped, IntegrityError, CDNIndexError):
        raise
    except Exception:
        return None


def dynamic_native_version(state: dict, identifier: str) -> str | None:
    if not enabled():
        return None
    try:
        return provider().native_version(state, identifier)
    except (ReadStopped, IntegrityError, CDNIndexError):
        raise
    except Exception:
        return None
