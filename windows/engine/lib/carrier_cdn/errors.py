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
