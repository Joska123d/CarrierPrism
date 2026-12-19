"""Obtain a genuine alternate NTFS name, or report that this volume has none."""
from pathlib import Path
import os


def short_name(path):
    if os.name != 'nt':
        return None
    import ctypes
    get = ctypes.windll.kernel32.GetShortPathNameW
    buf = ctypes.create_unicode_buffer(32768)
    n = get(str(path), buf, len(buf))
    if not 0 < n < len(buf):
        return None
    result = Path(buf.value)
    return result if result != path and result.samefile(path) else None
