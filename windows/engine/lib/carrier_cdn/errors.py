class DynamicError(ValueError):
    """Base error for the dynamic provider."""


class IndexError(DynamicError):
    """The dynamic profile index is missing or malformed."""


class OfflineCacheMiss(DynamicError):
    """The requested bundle is not in the verified cache and network is off."""


class NetworkError(DynamicError):
    """A transient metadata/network failure, not a data-integrity failure."""


class IntegrityError(DynamicError):
    """A cache entry, bundle or signature failed verification."""


SIGNATURE_GUIDANCE = (
    "Пакет не прошёл проверку подписи Apple. Использовать его нельзя. "
    "Повторите загрузку. Если ошибка повторится, проверьте обновления CarrierPrism "
    "и сообщите модель, номер сборки системы и версию пакета. Сохраните данные для возврата."
)


class SignatureError(IntegrityError):
    """The signed payload or its signature was missing, invalid or unsupported."""

    def __init__(self):
        super().__init__(SIGNATURE_GUIDANCE)


class PackageStorageError(DynamicError):
    """A local I/O interruption. A second Apple mirror cannot repair it."""

    _messages = {
        'space': 'На диске не хватает места. Проверьте, где хранятся папка Data и временные файлы Windows. Освободите место и повторите загрузку.',
        'access': 'Windows не разрешила записать файл. Закройте программы, которые используют файлы профиля. Проверьте доступ на запись в Data и во временную папку Windows.',
        'path': 'Слишком длинный путь к файлу. Закройте программу и перенесите всю папку вместе с Data ближе к корню диска. Проверьте также путь к временной папке Windows.',
        'redirect': 'Папка для записи перенаправлена через ссылку. Используйте обычную локальную папку для программы, Data и временных файлов Windows.',
        'folder': 'Не удалось открыть папку для записи. Проверьте доступность папки Data и временной папки Windows, затем повторите загрузку.',
        'disk': 'Не удалось сохранить файлы на компьютере. Проверьте диск, папку Data и временную папку Windows.',
    }

    def __init__(self, kind):
        self.kind = kind
        super().__init__(self._messages[kind])


def storage_problem(exc):
    """Do not mistake a network OSError for a filesystem error or expose paths."""
    import errno
    from urllib.error import URLError
    if isinstance(exc, PackageStorageError):
        return exc
    if isinstance(exc, DynamicError) and str(exc) in (
            'Redirected extraction directory', 'Redirected root', 'Redirected path component',
            'Redirected cache directory'):
        return PackageStorageError('redirect')
    if not isinstance(exc, OSError) or isinstance(exc, (URLError, ConnectionError, TimeoutError)):
        return None
    win = getattr(exc, 'winerror', None)
    if exc.errno in (errno.ENOSPC, getattr(errno, 'EDQUOT', -1)) or win in (39, 112):
        return PackageStorageError('space')
    if exc.errno == errno.ENAMETOOLONG or win == 206:
        return PackageStorageError('path')
    if isinstance(exc, PermissionError) or exc.errno in (errno.EROFS, errno.EBUSY) or win in (5, 32, 33):
        return PackageStorageError('access')
    if isinstance(exc, (FileNotFoundError, NotADirectoryError, IsADirectoryError)) or win in (3, 267):
        return PackageStorageError('folder')
    if exc.filename is not None or exc.errno == errno.EIO:
        return PackageStorageError('disk')
    return None


class PackageReadError(DynamicError):
    """An individual bundle failed to extract after opening the image."""

    def __init__(self):
        super().__init__('Не удалось извлечь файлы профиля из прошивки Apple. Повторите загрузку пакета. Если ошибка повторится, сообщите в теме CarrierPrism модель, версию системы и название профиля.')
