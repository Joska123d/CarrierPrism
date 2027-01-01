"""Bound the read-only part of a device operation after its restart request.

Only the two USB observation coroutines run in the isolated event loop. The
operation thread owns all writes, receipts, callbacks and follow-up decisions.
A bad driver can stall even the cleanup of a cancelled asyncio task. In this
case the parent receives an unconfirmed result and retires the adapter *after*
the command has unwound. There is no automatic resend.
"""
import asyncio
import contextlib
import contextvars
import math
import re
import threading
import time

_serial = contextvars.ContextVar("expected_usb_device", default="")
_current = contextvars.ContextVar("reconnect_request", default=None)
_state = contextvars.ContextVar("reconnect_state", default=None)
_selection = contextvars.ContextVar("confirmed_selection", default=None)
LABELS = {
    "down": "Ждём начала перезагрузки",
    "boot": "После включения разблокируйте устройство",
    "absent": "Ждём возврата устройства по USB",
    "locked": "Разблокируйте устройство кодом и подтвердите доверие",
    "multiple": "Оставьте подключённым только исходное устройство",
    "other": "Подключите то же устройство, что до перезагрузки",
    "retry": "Проверяем USB повторно. Не отключайте кабель",
    "lines": "Устройство на связи. Сверяем профили SIM",
    "version": "Профиль пока отличается. Ждём обновления данных SIM",
    "uncertain": "Перезагрузка не обнаружена. Сверяем данные",
}


class WaitEnded(Exception):
    """Neither failure of the installation nor evidence of its success."""


@contextlib.contextmanager
def monitor(observer):
    token = _current.set(observer)
    try:
        yield
    finally:
        _current.reset(token)


@contextlib.contextmanager
def only_device(serial):
    token = _serial.set(serial)
    try:
        yield
    finally:
        _serial.reset(token)


def expected_device():
    return _serial.get()


@contextlib.contextmanager
def watch_selection(check, mark):
    """Keep the original slot assignment within a single adapter command."""
    token = _selection.set((check,mark))
    try:
        yield
    finally:
        _selection.reset(token)


def check_selection(snapshot, slots, targets=None, *, reset=False):
    watch = _selection.get()
    if watch is not None:
        watch[0](snapshot, tuple(slots), targets, reset)


def mark_transfer():
    watch = _selection.get()
    if watch is not None:
        watch[1]()


_MISSING = {"kOne": "SIM 1 · недостаточно данных для сверки профиля.",
            "kTwo": "SIM 2 · недостаточно данных для сверки профиля."}
_MISSING_ONLY = (*_MISSING.values(), " ".join(_MISSING.values()))


def incomplete_notice(text):
    """Only slot-specific statements belong to the incomplete lines phase."""
    return text if text in _MISSING_ONLY else ""


def progress(state, mismatches=(), *, incomplete=()):
    # The progress feed only carries fixed states. On a version mismatch
    # retain at most two short numeric comparisons for the final notice.
    update = _state.get()
    if update and state in LABELS:
        detail = []
        if state == "version":
            for slot, expected, actual, *reason in mismatches[:2]:
                if slot in ("kOne", "kTwo") and all(
                        isinstance(value, str) and re.fullmatch(r"[0-9]{1,4}(?:\.[0-9]{1,4}){1,3}", value)
                        for value in (expected, actual)):
                    label = "SIM 1" if slot == "kOne" else "SIM 2"
                    if reason == ["previous"]:
                        detail.append(f"{label} · по USB виден прежний профиль ({actual}). Ожидалась версия {expected}.")
                    elif reason == ["different"] and expected == actual:
                        detail.append(f"{label} · версия совпала ({actual}), но название отличается.")
                    elif reason == ["different"]:
                        detail.append(f"{label} · другой профиль. Ожидалась версия {expected}, прочитана {actual}.")
                    else:
                        detail.append(f"{label} · ожидалась {expected}, прочитана {actual}.")
        if state in ("lines","version"):
            for slot,notice in _MISSING.items():
                if slot in incomplete and len(detail)<2:
                    detail.append(notice)
        update(state, " ".join(detail))


def pairing_stopped():
    observer = _current.get()
    return bool(observer and observer.declined)


def receipt_not_saved():
    """Only mark this request. A PC receipt never replaces a USB observation."""
    observer = _current.get()
    if observer is not None:
        observer.receipt_issue = True


def local_record_failed(slot):
    """Only keep the affected display slot, never paths or driver text."""
    observer = _current.get()
    if observer is not None:
        observer.local_slots.add("SIM 1" if slot == "kOne" else "SIM 2" if slot == "kTwo" else "SIM")


def return_unavailable(slot):
    """Keep the unsent line distinct from a failed post-send receipt."""
    observer = _current.get()
    if observer is not None:
        observer.return_slot = "SIM 1" if slot == "kOne" else "SIM 2" if slot == "kTwo" else "SIM"


def _causes(exc):
    """Unwind transport wrappers, including failures during asynchronous cleanup."""
    pending = [exc]
    seen = set()
    while pending:
        current = pending.pop()
        if current is None or id(current) in seen:
            continue
        seen.add(id(current))
        yield current
        if isinstance(current, BaseExceptionGroup):
            pending.extend(current.exceptions)
        pending.extend((current.__context__, current.__cause__))


def trust_declined(exc):
    """Only an explicit refusal ends this wait. Never inspect driver text."""
    from pymobiledevice3.exceptions import UserDeniedPairingError
    for exc in _causes(exc):
        if isinstance(exc, UserDeniedPairingError):
            observer = _current.get()
            if observer is not None:
                observer.declined = True
            return True
    return False


def poll_error(exc):
    if trust_declined(exc):
        # The independent observation thread does not own the USB session.
        # Tell the caller to preserve its pending receipt and stop polling.
        raise WaitEnded("denied") from exc
    progress(error_state(exc))


def usb_topology(exc):
    from tools.read_phone_carrier_state import DeviceAbsent, DifferentDevice, MultipleDevices
    from pymobiledevice3.exceptions import DeviceNotFoundError
    missing = False
    for cause in _causes(exc):
        if isinstance(cause, DifferentDevice):
            return "other"
        if isinstance(cause, MultipleDevices):
            return "multiple"
        if isinstance(cause, (DeviceAbsent, DeviceNotFoundError)):
            missing = True
    return "absent" if missing else ""


def error_state(exc):
    from pymobiledevice3.exceptions import (PasswordRequiredError, PasscodeRequiredError,
                                           PairingDialogResponsePendingError, InvalidHostIDError)
    if status := usb_topology(exc):
        return status
    for cause in _causes(exc):
        if isinstance(cause, (PasswordRequiredError, PasscodeRequiredError,
                              PairingDialogResponsePendingError, InvalidHostIDError)):
            return "locked"
        # A legacy message is a display hint only. It cannot change the
        # device identity or decide whether to abandon a connection.
        if isinstance(cause, RuntimeError) and re.match(
                r"^(?:iPhone|iPad|Устройство) заблокирован(?:о)?\b", str(cause), re.I):
            return "locked"
    return "retry"


@contextlib.contextmanager
def observation_window():
    """One cancellation window covers disconnect and return, even between polls."""
    observer = _current.get()
    if observer is None:
        yield
    else:
        with observer.window():
            yield


async def observe(reader, seconds, stage):
    observer = _current.get()
    if observer is None:  # Original command line or a standalone functional test.
        return await reader()
    return await observer.run(reader, seconds, stage)


class Observer:
    def __init__(self, notify):
        self.notify = notify
        self._gate = threading.Lock()
        self._active = False
        self._cancelled = threading.Event()
        self.declined = False
        self.local_slots = set()
        self.receipt_issue = False
        self.return_slot = ""
        self.retire = False
        self.used = False
        self.last = ""
        self.detail = ""

    def cancel(self):
        with self._gate:
            if self._active:
                self._cancelled.set()
                return True
        return False

    @property
    def active(self):
        with self._gate:
            return self._active

    @contextlib.contextmanager
    def window(self):
        with self._gate:
            if self._active or self.retire or self._cancelled.is_set():
                raise WaitEnded("stopped")
            self._active = self.used = True
        try:
            yield
            # The last result is committed only after we atomically leave
            # the cancellable phase. A late stop cannot cancel another write.
            with self._gate:
                self._active = False
                if self._cancelled.is_set():
                    raise WaitEnded("stopped")
        finally:
            with self._gate:
                self._active = False
            self.notify("end", 0)

    async def run(self, reader, seconds, stage):
        started = time.monotonic()
        deadline = started + seconds
        finished = threading.Event()
        retired = threading.Event()
        channel = {}
        report = (stage, "")

        def update(code, comparison):
            # A stalled reader may outlive this wait. It can only update its
            # own snapshot, never the published observer or a later window.
            nonlocal report
            report = (code, comparison)

        async def query():
            token = _state.set(update)
            try:
                channel["task"] = asyncio.current_task()
                # The worker may start after the owner's stop, deadline or
                # cancellation, before task.cancel could even be scheduled.
                # Publish the task first, then check this particular window.
                if retired.is_set() or self._cancelled.is_set() or not self.active:
                    raise WaitEnded("stopped")
                if time.monotonic() >= deadline:
                    raise WaitEnded("timeout")
                return await reader()
            finally:
                _state.reset(token)

        def watch_usb():
            try:
                if retired.is_set():
                    return
                channel["value"] = asyncio.run(query())
            except BaseException as exc:
                channel["error"] = exc
            finally:
                finished.set()

        if not self.active or self._cancelled.is_set():
            raise WaitEnded("stopped")
        try:
            self.last, self.detail = report
            self.notify(stage, math.ceil(seconds))
            if self._cancelled.is_set():
                finished.set()
                raise WaitEnded("stopped")
            threading.Thread(target=watch_usb, name="UsbObservation", daemon=True).start()
            previous = (stage, math.ceil(seconds))
            # Allow a short grace for orderly event-loop shutdown at the poll deadline.
            while not finished.is_set() and not self._cancelled.is_set():
                now = time.monotonic()
                if now >= deadline + 0.7:
                    break
                self.last, self.detail = report
                tick = (self.last, max(0, math.ceil(deadline - now)))
                if tick != previous:
                    previous = tick
                    self.notify(*tick)
                await asyncio.sleep(0.12)
            self.last, self.detail = report
            if self._cancelled.is_set() or not finished.is_set():
                raise WaitEnded("stopped" if self._cancelled.is_set() else "timeout")
            if "error" in channel:
                raise channel["error"]
            return channel["value"]
        finally:
            retired.set()
            if not finished.is_set():
                task = channel.get("task")
                if task is not None:
                    with contextlib.suppress(RuntimeError):
                        task.get_loop().call_soon_threadsafe(task.cancel)
                # This worker can only read. Never reuse a transport that refused cancellation.
                if not finished.wait(0.55):
                    self.retire = True
