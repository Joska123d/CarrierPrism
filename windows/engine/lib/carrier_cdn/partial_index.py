"""Short-lived, process-local retry of a manual catalog read.

This is not a cache of trusted profiles. Revalidate the exact IPSW with
a live range probe on every attempt and repeat the normal image checks.
"""
import re
import threading
import time
import weakref
from contextlib import contextmanager
from contextvars import Context, ContextVar
from .download_retry import check_read
from .errors import FirmwareUnavailable


_manual = ContextVar("manual_catalog_retry", default=None)
MAX_BYTES = 20 << 20
MAX_PARTS = 2048
LIFETIME = 1200


def permits(response):
    """Opt in to a narrow subset of publicly reusable 206 replies."""
    h = response.headers
    fields = h.get_all("Cache-Control", []) if hasattr(h, "get_all") else [h.get("Cache-Control", "")]
    if (len(fields) != 1 or h.get("Vary") is not None
            or h.get("Content-Length") is None or h.get("Set-Cookie") is not None):
        return False
    rules = [item.strip().lower() for item in fields[0].split(",")]
    if len(rules) != 2 or "public" not in rules:
        return False
    rules.remove("public")
    match = re.fullmatch(r"max-age=([1-9][0-9]{0,9})", rules[0])
    age = h.get("Age", "0")
    return bool(match and re.fullmatch("[0-9]{1,10}", age) and int(age) < int(match[1]))


class Session:
    """Only one failed public directory per running files worker."""
    def __init__(self):
        self.saved = None
        self._lock = threading.Lock()
        self._expiry = None

    def _take(self):
        with self._lock:
            if self._expiry:
                self._expiry.cancel()
                self._expiry = None
            result, self.saved = self.saved, None
            return result

    def clear(self):
        self._take()

    def _store(self, item):
        # A worker may stay blocked on stdin for the rest of the session.
        # Drop stale data even if no other command is received. Capture
        # neither the public data nor an adapter request in the callback.
        delay = item.expires - time.monotonic()
        if delay <= 0:
            return
        owner = weakref.ref(self)
        def release():
            instance = owner()
            if instance is not None:
                with instance._lock:
                    if instance._expiry is threading.current_thread():
                        instance.saved = instance._expiry = None
        try:
            timer = threading.Timer(delay, release)
            timer.daemon = True
            timer.name = "CatalogExpiry"
            with self._lock:
                if self._expiry:
                    self._expiry.cancel()
                self.saved = item
                self._expiry = timer
                Context().run(timer.start)
        except (RuntimeError, OSError):
            # Optional acceleration must not mask the real network error.
            self.clear()

    @contextmanager
    def request(self, key):
        saved = self._take()
        if saved and (saved.key != key or time.monotonic() >= saved.expires):
            saved = None
        slot = _Window(key, saved)
        del saved
        token = _manual.set(slot)
        try:
            yield
        finally:
            _manual.reset(token)
            if slot.retained:
                self._store(slot.pending)
            slot.forget()


class _Parts:
    def __init__(self, key, identity):
        self.key = key
        self.identity = identity
        self.parts = {}
        self.size = 0
        self.expires = 0


class _Window:
    def __init__(self, key, saved):
        self.key = key
        self.pending = saved
        self.parts = None
        self.previous = frozenset()
        self.used = False
        self.retained = False

    def begin(self, url, tag, length, allowed):
        previous, self.pending = self.pending, None
        if not allowed or not tag or not tag.startswith('"') or tag == '""':
            return
        identity = (url, tag, length)
        if (previous and previous.identity == identity and
                time.monotonic() < previous.expires):
            self.parts = previous
            self.previous = frozenset(previous.parts)
        else:
            self.parts = _Parts(self.key, identity)

    def forget(self):
        self.parts = self.pending = None
        self.previous = frozenset()
        self.retained = False

    def lookup(self, start, size):
        if self.parts is None or (start, size) not in self.previous:
            return None
        check_read()
        if not self.used:
            self.used = True
            check_read("Продолжаем загрузку каталога. Уже полученные части взяты из памяти.")
            check_read()
        return self.parts.parts[start, size]

    def add(self, start, data):
        part = self.parts
        key = (start, len(data))
        if part is None or key in part.parts:
            return
        if len(part.parts) < MAX_PARTS and part.size + len(data) <= MAX_BYTES:
            part.parts[key] = data
            part.size += len(data)


@contextmanager
def primary(key):
    """Only typed, transient failures of directory reads can retain bytes."""
    slot = _manual.get()
    if slot is None or key != slot.key:
        yield None
        return
    token = _manual.set(None)
    try:
        try:
            yield slot
        except FirmwareUnavailable as exc:
            part = slot.parts
            slot.forget()
            if exc.reason in ("timeout", "dropped") and part and part.size:
                check_read()
                part.expires = time.monotonic() + LIFETIME
                slot.pending = part
                slot.retained = True
            raise
        except BaseException:
            slot.forget()
            raise
        else:
            slot.forget()
    finally:
        _manual.reset(token)
