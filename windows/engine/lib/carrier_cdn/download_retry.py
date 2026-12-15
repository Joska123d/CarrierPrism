"""Bounded recovery only for opted-in read-only firmware downloads.

The transport reopens exactly the same GET. Verification, publication of the
cache entry, UI actions and device operations are outside the retry boundary.
"""
from contextlib import contextmanager
from contextvars import ContextVar
from http.client import IncompleteRead, RemoteDisconnected
from urllib.error import HTTPError, URLError
import errno
import socket
import ssl
import time

from .errors import DynamicError, NetworkError

_current = ContextVar('carrier_read_policy', default=None)
_DELAYS = (1, 3)
_TRANSIENT_CODES = {408, 429, 500, 502, 503, 504}
_NETWORK_ERRNOS = {errno.ETIMEDOUT, errno.ECONNABORTED, errno.ECONNRESET,
                   errno.ENETRESET, errno.EHOSTUNREACH, errno.ENETUNREACH,
                   errno.ECONNREFUSED, errno.EPIPE}
_TIMEOUT = 'Сервер Apple не ответил вовремя.'
_DROPPED = 'Соединение с сервером Apple прервалось.'
_BUSY = 'Сервер Apple временно недоступен.'


class ReadStopped(DynamicError):
    """Cancellation during index creation or between two reads of a failed range."""


class FirmwareUnavailable(NetworkError):
    """Stop the batch rather than trying the same broken connection for every SIM package."""


class ShortRange(NetworkError):
    """The range header was exact but EOF came before the expected byte count."""


class IncompleteDirectory(NetworkError):
    """The remote ZIP directory could not be decoded. No package was opened."""


def check_read(message=None):
    policy=_current.get()
    if policy is not None:
        if policy.index and policy.cancelled():
            raise ReadStopped('Загрузка отменена')
        if message:
            policy.notify(message+'\n')


class _Policy:
    def __init__(self, cancelled, notify):
        self.cancelled = cancelled
        self.notify = notify
        self.remaining = 8
        self.index = True


@contextmanager
def firmware_download(cancelled, notify):
    policy = _Policy(cancelled, notify)
    token = _current.set(policy)
    try:
        yield policy
    finally:
        _current.reset(token)


def _problem(exc):
    """Classify exceptions by type. Never parse an arbitrary diagnostic to decide to retry."""
    for _ in range(4):
        if isinstance(exc, HTTPError):
            if exc.code not in _TRANSIENT_CODES:
                return None
            raw = (exc.headers or {}).get('Retry-After')
            if raw is None:
                return _BUSY, 0
            value = str(raw).strip()
            # Do not retry early when a server asks for a long or date-based wait.
            if not (value.isascii() and value.isdecimal() and len(value)<=2 and int(value)<=30):
                return _BUSY, None
            return _BUSY, int(value)
        if isinstance(exc,IncompleteDirectory):
            return 'Не удалось прочитать оглавление архива Apple.',0
        # A dropped TLS socket is transient. Trust, certificate and
        # protocol errors remain terminal, including wrapped URLError.
        if isinstance(exc,ssl.SSLEOFError) or (type(exc) is ssl.SSLError and
                getattr(exc,'reason','')=='UNEXPECTED_EOF_WHILE_READING'):
            return _DROPPED,0
        if isinstance(exc, (ssl.SSLError, FirmwareUnavailable)):
            return None
        if isinstance(exc, TimeoutError):
            return _TIMEOUT, 0
        if isinstance(exc, (ShortRange, RemoteDisconnected, IncompleteRead, ConnectionError)):
            return _DROPPED, 0
        if isinstance(exc, URLError):
            exc = exc.reason
            continue
        if isinstance(exc, NetworkError) and exc.__cause__ is not None:
            exc = exc.__cause__
            continue
        if isinstance(exc, socket.gaierror) and exc.errno == socket.EAI_AGAIN:
            return _DROPPED, 0
        if isinstance(exc, OSError) and (exc.errno in _NETWORK_ERRNOS or
                getattr(exc,'winerror',None) in {10051,10052,10053,10054,10060,10061,10065}):
            return _DROPPED, 0
        break
    return None


def _pause(cancelled, seconds):
    end = time.monotonic() + seconds
    while True:
        if cancelled():
            raise ReadStopped('Загрузка отменена')
        remaining = end - time.monotonic()
        if remaining <= 0:
            return
        time.sleep(min(remaining, 0.1))


def read_firmware(operation):
    """Run a single idempotent GET, closing each response before any retry."""
    policy = _current.get()
    if policy is None:
        return operation()
    attempt = 0
    while True:
        if (policy.index or attempt) and policy.cancelled():
            raise ReadStopped('Загрузка отменена')
        try:
            result = operation()
        except (OSError, IncompleteRead, NetworkError) as exc:
            problem = _problem(exc)
            if problem is None:
                raise
            if isinstance(exc, HTTPError):
                exc.close()
            if policy.cancelled():
                raise ReadStopped('Загрузка отменена') from exc
            reason, delay = problem
            if delay is None or attempt >= len(_DELAYS) or policy.remaining <= 0:
                raise FirmwareUnavailable(reason + ' Проверьте соединение и повторите загрузку позже.') from exc
            delay = max(_DELAYS[attempt],delay)
            attempt += 1
            policy.remaining -= 1
            policy.notify(f'{reason} Повтор {attempt} из {len(_DELAYS)} через {delay} с…\n')
            _pause(policy.cancelled,delay)
        else:
            if attempt:
                policy.notify('Связь восстановлена. Продолжаем загрузку…\n')
            return result
