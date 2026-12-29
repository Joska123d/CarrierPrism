"""Bounded recovery only for opted-in read-only firmware downloads.

The transport reopens a GET or its validated suffix. Verification, publication
of the cache entry, UI actions and device operations are outside this boundary.
"""
from contextlib import contextmanager
from contextvars import ContextVar
from http.client import IncompleteRead, RemoteDisconnected
from urllib.error import HTTPError, URLError
import errno
import socket
import ssl
import time

from .errors import DynamicError, FirmwareUnavailable, NetworkError

_current = ContextVar('carrier_read_policy', default=None)
_DELAYS = (1, 3)
_MIN_ADVANCE = 64 << 10
_RESUMES_PER_RANGE = 4
_TRANSIENT_CODES = {408, 429, 500, 502, 503, 504}
_NETWORK_ERRNOS = {errno.ETIMEDOUT, errno.ECONNABORTED, errno.ECONNRESET,
                   errno.ENETRESET, errno.EHOSTUNREACH, errno.ENETUNREACH,
                   errno.ECONNREFUSED, errno.EPIPE}
_TIMEOUT = 'Сервер Apple не ответил вовремя.'
_DROPPED = 'Соединение с сервером Apple прервалось.'
_BUSY = 'Сервер Apple временно недоступен.'
_LIMIT = 'Сервер Apple временно ограничил число запросов.'


class ReadProgress:
    """Bound a trickling response. Each fresh GET gets its own window."""
    __slots__ = ('at', 'offset')

    def __init__(self, offset=0):
        self.at = time.monotonic()
        self.offset = offset

    def observe(self, size, expected):
        # A regular socket timeout resets on every single byte. As long as
        # there is meaningful progress, don't set a total download deadline.
        now = time.monotonic()
        if size - self.offset >= 4096:
            self.at, self.offset = now, size
        elif now - self.at >= 45 and (expected is None or size < expected):
            raise TimeoutError("Response stalled")
        return now


class ReadStopped(DynamicError):
    """Cancellation during index creation or between two reads of a failed range."""


class ShortListing(NetworkError):
    """The directory stream ended before the announced number of bytes."""


class ShortRange(NetworkError):
    """The range header was exact but EOF came before the expected byte count."""


class IncompleteDirectory(NetworkError):
    """The remote ZIP directory could not be decoded. No package was opened."""


def inventory_stop_signal():
    """Capture only the caller's stop flag before starting disk workers."""
    policy = _current.get()
    return policy.cancelled if policy is not None and policy.index else None


def check_read(message=None, *, network=False):
    policy=_current.get()
    if policy is not None:
        if (policy.index or network and policy.interrupt_network) and policy.cancelled():
            raise ReadStopped('Загрузка отменена')
        if message:
            policy.notify(message+'\n')


def preserved_copy_notice():
    """A completed disk repair is not cancelled by its optional notification."""
    policy=_current.get()
    if policy is not None:
        try:
            policy.notify('Прежняя папка сохранена отдельно рядом с пакетом под именем .previous-…\n')
        except (OSError,ValueError,RuntimeError):
            pass


class _Policy:
    def __init__(self, cancelled, notify):
        self.cancelled = cancelled
        self.notify = notify
        self.remaining = 8
        self.resumes = 16
        self.index = True
        # A file-only download can stop while remote bytes are still private
        # to a reader or its staging folder. Do not interrupt cache commits
        # or final disk checks.
        self.interrupt_network = False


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
            status = _LIMIT if exc.code == 429 else _BUSY
            raw = (exc.headers or {}).get('Retry-After')
            if raw is None:
                return status, 0
            value = str(raw).strip()
            # Do not retry early when a server asks for a long or date-based wait.
            if not (value.isascii() and value.isdecimal() and len(value)<=2 and int(value)<=30):
                return status, None
            return status, int(value)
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
        if isinstance(exc, (ShortRange, ShortListing, RemoteDisconnected, IncompleteRead, ConnectionError)):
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


def read_firmware(operation, *, history=False, progress=None):
    """Run a single idempotent GET, closing each response before any retry."""
    policy = _current.get()
    if policy is None:
        return operation()
    attempt = 0
    resumes = 0
    high_water = 0
    while True:
        if (policy.index or policy.interrupt_network or attempt or resumes) and policy.cancelled():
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
            # Only RemoteRange can attest a retained prefix for the same
            # strong ETag. Never extend the budget for a stalled connection,
            # a replay of the same prefix, an HTTP status or an index feed.
            if progress is not None and not history:
                marker = progress()
                advance = marker - high_water
                high_water = max(high_water, marker)
                if (reason in (_DROPPED, _TIMEOUT) and delay == 0
                        and advance >= _MIN_ADVANCE and policy.resumes > 0
                        and resumes < _RESUMES_PER_RANGE):
                    delay = _DELAYS[min(resumes, len(_DELAYS)-1)]
                    resumes += 1
                    policy.resumes -= 1
                    policy.notify(f'{reason} Продолжим с {marker//1024} КБ. Повтор через {delay} с…\n')
                    _pause(policy.cancelled,delay)
                    continue
            if delay is None or attempt >= len(_DELAYS) or policy.remaining <= 0:
                # Only a local code passes the boundary. Do not copy the OS
                # diagnostic, the server's status line, URL or Retry-After.
                kind = 'history' if history else {
                    _TIMEOUT:'timeout', _DROPPED:'dropped', _BUSY:'busy', _LIMIT:'limit'
                }.get(reason, 'range')
                raise FirmwareUnavailable(kind) from exc
            if history:
                # The only non-Apple host in this transport supplies an index
                # of release dates and URLs, never a firmware or profile.
                reason = {
                    _BUSY: 'Список выпусков AppleDB временно недоступен.',
                    _LIMIT: 'AppleDB временно ограничила число запросов.',
                    _DROPPED: 'Соединение с AppleDB прервалось.',
                    _TIMEOUT: 'AppleDB не успел передать список выпусков.',
                }.get(reason, 'Не удалось прочитать список выпусков AppleDB.')
            delay = max(_DELAYS[attempt],delay)
            attempt += 1
            policy.remaining -= 1
            policy.notify(f'{reason} Повтор {attempt} из {len(_DELAYS)} через {delay} с…\n')
            _pause(policy.cancelled,delay)
        else:
            if attempt or resumes:
                policy.notify('Связь восстановлена. Продолжаем загрузку…\n')
            return result
