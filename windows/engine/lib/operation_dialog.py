"""Confirmation and output belong to the live request on the owning thread."""
from contextlib import contextmanager
from contextvars import ContextVar
from threading import current_thread

PLAN_PROMPTS = frozenset({'FOREIGN', 'INSTALL', 'RESTORE', 'RESET', 'RETRY'})
ACTION_CODES = PLAN_PROMPTS | {'CLEAR', 'DELETE_CACHE', 'DELETE_PROFILES', 'UPDATE', 'ROLLBACK'}


class _Channel:
    def __init__(self, write, request):
        self.owner = current_thread()
        self.write = write
        self.request = request

    def close(self):
        # A copied context cannot retain the previous request or approve it.
        self.owner = self.write = self.request = None


_live = ContextVar('carrierprism_dialog', default=None)


@contextmanager
def channel(write, request):
    destination = _Channel(write, request)
    token = _live.set(destination)
    try:
        yield
    finally:
        destination.close()
        _live.reset(token)


def write(*values, sep=' ', end='\n', **_):
    dest = _live.get()
    if dest is not None and dest.owner is current_thread():
        dest.write(sep.join(map(str, values)) + end)


def confirm_action(action: str) -> bool:
    dest = _live.get()
    if dest is None or dest.owner is not current_thread():
        return False
    return dest.request(action) is True
