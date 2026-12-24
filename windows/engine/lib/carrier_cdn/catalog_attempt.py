"""Preserve terminal read status across a native filesystem callback."""
from contextlib import contextmanager
from contextvars import ContextVar
from .download_retry import ReadStopped
from .errors import FirmwareUnavailable, TransferLimit


_attempt = ContextVar("catalog_attempt", default=None)


class ReadStatus:
    """One native traversal. Contains no paths, payloads or resume window."""
    def __init__(self):
        self.stopped = False
        self.reason = None
        self.exhausted = False

    def __enter__(self):
        return self

    def __exit__(self, kind, value, trace):
        # A callback may be swallowed or come back as an unrelated native
        # IOError. Do not mask an explicit integrity or storage rejection.
        if kind is None or issubclass(kind, (OSError, SystemError)):
            self.check()

    def read(self, fn, *args):
        self.check()
        try:
            return fn(*args)
        except ReadStopped:
            self.stopped = True
            raise
        except TransferLimit:
            self.exhausted = True
            raise
        except FirmwareUnavailable as exc:
            self.reason = exc.reason
            raise

    def check(self):
        if self.stopped:
            raise ReadStopped("Загрузка отменена")
        if self.exhausted:
            raise TransferLimit()
        if self.reason:
            raise FirmwareUnavailable(self.reason)


class _Attempt(ReadStatus):
    def __init__(self, url, window):
        super().__init__()
        self.url = url
        self.window = window
        self.complete = False
        self.claimed = False

    def finish_directory(self):
        self.check()
        self.complete = True
        if self.window is not None:
            self.window.forget()
            self.window = None


def bind(url):
    """Only the main reader. Never attach a second or reference reader."""
    state = _attempt.get()
    if state is not None and not state.claimed and state.url == url:
        state.claimed = True
        return state
    return None


@contextmanager
def inventory(url, window=None):
    state = _Attempt(url, window)
    token = _attempt.set(state)
    try:
        with state:
            yield state
    finally:
        _attempt.reset(token)
