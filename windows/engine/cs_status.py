"""Public wording for incomplete catalogs. Never forward a URL, response body or exception chain."""
import re
from carrier_cdn import integration
from carrier_cdn.errors import SignatureError, SIGNATURE_GUIDANCE


def source_problem(exc):
    if isinstance(exc, SignatureError) or SIGNATURE_GUIDANCE in str(exc):
        return SIGNATURE_GUIDANCE
    text=str(exc or "").casefold()
    if any(w in text for w in ("certificate_verify_failed","certificate verify","self-signed certificate","certificateverification")):
        return "Не удалось проверить сертификат сервера. Проверьте дату и время Windows и доступ HTTPS. Проверка сертификатов обязательна."
    if any(w in text for w in ("file is not a zip","оглавление архива","bad zip","invalid content-range","ignored range","invalid ipsw size","short ipsw range","unexpected redirect")):
        return "Сервер не отдал нужную часть архива. Проверьте доступ к updates.cdn-apple.com и поддержку частичных загрузок в сети."
    if any(w in text for w in ("exact firmware","нет подходящего источника","build/version was not found")):
        return "Для этой точной сборки пока нет поддерживаемого архива Apple. Проверьте новые выпуски позже. Сборка с другим номером не подойдёт для этой операции."
    if any(w in text for w in ("appledb","metadata request","raw.githubusercontent.com")):
        return "Не получен список прошивок. Проверьте доступ к itunes.apple.com и raw.githubusercontent.com."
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


def exclusions(t):
    if not t or not integration.enabled():return []
    p=integration.provider()
    idx=p.index_for(t["product"],t["build"],t["hardware"])
    if not idx:return []
    return sorted(n.removesuffix(".bundle") for n,reason in idx.get("excluded",{}).items()
                  if reason=="unsupported_resource")
