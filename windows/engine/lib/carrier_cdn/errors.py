import re


class DynamicError(ValueError):
    """Base error for the dynamic provider."""


class IndexError(DynamicError):
    """The dynamic profile index is missing or malformed."""


class OfflineCacheMiss(DynamicError):
    """The requested bundle is not in the verified cache and network is off."""


class TransferLimit(DynamicError):
    "The current reader has reached its bounded transfer allowance."

    def __init__(self):
        super().__init__("IPSW transfer budget exceeded")


class NetworkError(DynamicError):
    """A transient metadata/network failure, not a data-integrity failure."""


class FirmwareUnavailable(NetworkError):
    """Public, bounded failure of the common source for a complete queue."""
    messages = {
        "timeout": "Сервер Apple не ответил вовремя. Проверьте подключение и повторите загрузку позже.",
        "dropped": "Соединение с Apple прервалось. Проверьте подключение и повторите загрузку.",
        "busy": "Сервер Apple временно недоступен. Повторите загрузку позже.",
        "limit": "Сервер Apple временно ограничил число запросов. Подождите и повторите загрузку позже.",
        "history": "Не удалось получить историю выпусков AppleDB. Проверьте доступ к raw.githubusercontent.com и повторите обновление списка позже.",
        "range": "Сервер не отдал нужную часть архива. Проверьте доступ к updates.cdn-apple.com и поддержку частичных загрузок в сети.",
        "changed": "Файл прошивки изменился при загрузке. Заново откройте каталог в «Загрузках».",
    }

    def __init__(self, reason):
        self.reason = reason if reason in self.messages else "busy"
        self.public_code = "source-" + self.reason
        super().__init__(self.messages[self.reason])


class IntegrityError(DynamicError):
    """A cache entry, bundle or signature failed verification."""


SIGNATURE_GUIDANCE = (
    "Пакет не прошёл проверку подписи Apple. Использовать его нельзя. "
    "Повторите загрузку. Если ошибка повторится, проверьте обновления CarrierPrism "
    "и нажмите «Скопировать сводку» в журнале. Сохраните данные для возврата."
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


class UnsupportedImage(DynamicError):
    """No carrier data has been read from this container."""
    message = ("Формат системного образа не распознан. Извлечь профили не удалось. "
               "Сверьте модель и версию системы. Если они верны, проверьте обновления CarrierPrism.")

    def __init__(self):
        super().__init__(self.message)


class PackageReadError(DynamicError):
    """An individual bundle failed to extract after opening the image."""

    def __init__(self):
        super().__init__('Не удалось извлечь файлы профиля из прошивки Apple. Повторите загрузку пакета. Если ошибка повторится, сообщите в теме CarrierPrism модель, версию системы и название профиля.')


def public_firmware_failure(exc):
    """Rebuild a typed notice for display only. Do not retain request frames.

    Follow explicit wrappers only. A coincidental __context__, an integrity
    failure, local storage issue or pasted error string cannot supply a code.
    """
    for _ in range(4):
        if isinstance(exc, FirmwareUnavailable):
            return FirmwareUnavailable(exc.reason)
        if type(exc) not in (DynamicError, NetworkError):
            break
        exc = exc.__cause__
    return None


def source_problem(exc):
    failure = public_firmware_failure(exc)
    if failure is not None:
        return str(failure)
    # A device view holds the public string after the source operation has
    # ended. Avoid classifying a known timeout twice as generic HTTPS trouble.
    if (type(exc) is str or type(exc) is DynamicError) and str(exc) in FirmwareUnavailable.messages.values():
        return str(exc)
    if isinstance(exc, SignatureError) or SIGNATURE_GUIDANCE in str(exc):
        return SIGNATURE_GUIDANCE
    if isinstance(exc, UnsupportedImage) or (type(exc) in (str, DynamicError) and str(exc) in (
            UnsupportedImage.message, 'Not an AEA image', 'All firmware URLs failed: Not an AEA image')):
        return UnsupportedImage.message
    text=str(exc or "").casefold()
    if any(w in text for w in ("certificate_verify_failed","certificate verify","self-signed certificate","certificateverification")):
        return "Не удалось проверить сертификат сервера. Проверьте дату и время Windows и доступ HTTPS. Проверка сертификатов обязательна."
    if any(w in text for w in ("file is not a zip","оглавление архива","bad zip","invalid content-range","ignored range","invalid ipsw size","short ipsw range","unexpected redirect")):
        return FirmwareUnavailable.messages["range"]
    if any(w in text for w in ("exact firmware","нет подходящего источника","build/version was not found")):
        return "Для этой точной сборки пока нет поддерживаемого архива Apple. Проверьте новые выпуски позже. Сборка с другим номером не подойдёт для этой операции."
    if any(w in text for w in ("appledb","metadata request","raw.githubusercontent.com")):
        return FirmwareUnavailable.messages["history"]
    if any(w in text for w in ("http error 403","http error 404","http error 410","http 403","http 404","http 410")):
        return ("Сервер не отдаёт этот архив Apple. Проверьте номер сборки. "
                "Если сборка недавно вышла, повторите запрос позже. У отозванной версии файлы могут быть недоступны.")
    if any(w in text for w in ("http error 429","http 429","retry-after")):
        return "Сервер временно ограничил число запросов. Подождите и повторите проверку позже."
    if any(w in text for w in ("eof","handshake","timed out","ssl:","urlopen error","firmware urls failed: http error","не ответил вовремя","соединение с сервером","apple request failed")):
        return "Соединение прервано. Проверьте доступ по HTTPS к updates.cdn-apple.com, wkms-public.apple.com и fcs-keys-pub-prod.cdn-apple.com. Повторите получение каталога."
    if any(w in text for w in ("apple signature","checksum","digest mismatch","hmac mismatch")):
        return "Проверка подлинности данных Apple не пройдена. Использование этих файлов заблокировано."
    if re.search(r"\bota\b",text):
        return "Прочитать полное обновление Apple для этой сборки не удалось. Поддерживаются только проверенные форматы полных OTA-архивов."
    if "transfer budget exceeded" in text:
        return "Для чтения потребовалось слишком много данных. Загрузка остановлена до получения полной прошивки."
    if "all firmware urls failed" in text:
        return "Не удалось прочитать архив этой сборки. Проверьте соединение и повторите запрос. Если ошибка сохраняется, формат архива может не поддерживаться."
    return ""
