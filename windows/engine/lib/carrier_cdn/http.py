"""Strict HTTPS access to the small set of Apple endpoints the provider uses."""

from http.client import HTTPException
import os
from storage_safety import json_document
import ssl
import urllib.error
import urllib.request
import zlib
from urllib.parse import urlsplit

from .errors import DynamicError, IntegrityError, NetworkError, OfflineCacheMiss
from .util import require

APPLE_HOSTS = {
    "updates.cdn-apple.com",
    "wkms-public.apple.com",
    "fcs-keys-pub-prod.cdn-apple.com",
}
METADATA_HOSTS = {"raw.githubusercontent.com"}
USER_AGENT = "CarrierPrism/8.13.0"


def network_disabled() -> bool:
    """Consult the current worker policy, never a cached module-level value."""
    return os.environ.get('CARRIER_CDN_OFFLINE') == '1'


def require_network():
    if network_disabled():
        raise OfflineCacheMiss("В автономном режиме доступны только сохранённые данные.")
    from .download_retry import check_read
    check_read(network=True)


def _validate(url: str, hosts: set[str], *, query: bool = False) -> None:
    if not isinstance(url, str) or url != url.strip() or any(ord(ch) < 32 for ch in url):
        raise DynamicError("Invalid URL")
    try:
        parsed = urlsplit(url)
        port = parsed.port
    except ValueError as exc:
        raise DynamicError("Invalid URL") from exc
    require(parsed.scheme == "https", "Only HTTPS is allowed")
    require(parsed.hostname in hosts, "Host is not allowlisted")
    require(parsed.username is None and parsed.password is None, "Credentials in URL are forbidden")
    require(port in (None, 443), "Non-standard HTTPS port")
    require(not parsed.fragment, "URL fragment is forbidden")
    if not query:
        require(not parsed.query, "URL query is forbidden")


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise DynamicError("Unexpected redirect")


class _AppleRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        _validate(newurl, APPLE_HOSTS)
        require_network()
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def opener_for(hosts: set[str], *, apple: bool = False):
    context = ssl.create_default_context()
    return urllib.request.build_opener(
        _AppleRedirect() if apple else _NoRedirect(),
        urllib.request.HTTPSHandler(context=context),
    )


def _body_bytes(response, max_bytes: int, expected: int | None, source: str) -> bytes:
    """Keep whole-file transfers interruptible even if the socket trickles."""
    from .download_retry import check_read, ReadProgress
    reader = getattr(response, 'read1', None) or response.read
    data = bytearray()
    progress = ReadProgress()
    due = progress.at + 6
    name = {'Metadata':'AppleDB', 'Apple catalog':'Apple'}.get(source)
    check_read(network=True)
    while len(data) <= max_bytes:
        part = reader(min(64 << 10, max_bytes + 1 - len(data)))
        check_read(network=True)
        if not part:
            break
        data.extend(part)
        now = progress.observe(len(data), expected)
        if name and now >= due and (expected is None or len(data) < expected):
            total = f' из {(expected + 1023) // 1024}' if expected else ''
            check_read(f'Список выпусков {name} · получено {(len(data) + 1023) // 1024}{total} КБ')
            check_read(network=True)  # A progress listener may itself request a stop.
            due = now + 10
    return bytes(data)


def _bounded_response(response, max_bytes: int, source: str, *, allow_gzip=False) -> bytes:
    """An incomplete HTTP body can still be valid JSON. Never publish it."""
    require(isinstance(max_bytes, int) and max_bytes >= 0, "Invalid response limit")
    headers=response.headers
    for key in ("Content-Length","Content-Encoding","Transfer-Encoding"):
        if hasattr(headers,"get_all") and len(headers.get_all(key) or ())>1:
            raise IntegrityError(f"{source} response has ambiguous headers")
    # All callers here expect a complete document, including the uncompressed
    # project release. Actual IPSW ranges have a separate, exact validator.
    if getattr(response, 'status', 200) != 200 or 'Content-Range' in headers:
        raise IntegrityError(f"{source} response is partial")
    transfer = headers.get("Transfer-Encoding")
    if transfer is not None and (transfer.strip().lower() != 'chunked' or 'Content-Length' in headers):
        raise IntegrityError(f"{source} response has ambiguous framing")
    coding=headers.get("Content-Encoding","identity").strip().lower()
    if coding!="identity" and (not allow_gzip or coding!="gzip"):
        raise IntegrityError(f"{source} response has an unsupported content encoding")
    length = headers.get("Content-Length")
    expected = None
    if length is not None:
        text = str(length).strip()
        if not (text.isascii() and text.isdecimal() and len(text) <= 19):
            raise IntegrityError(f"{source} response has an invalid length")
        expected = int(text)
        if expected > max_bytes:
            raise IntegrityError(f"{source} response is too large")
    data = _body_bytes(response, max_bytes, expected, source)
    if len(data) > max_bytes:
        raise IntegrityError(f"{source} response is too large")
    if expected is not None and len(data) != expected:
        if allow_gzip:
            if len(data) > expected:
                raise IntegrityError(f"{source} response exceeds the announced length")
            from .download_retry import ShortListing
            raise ShortListing(f"{source} response ended early")
        raise NetworkError(f"{source} response length mismatch")
    if coding=="gzip":
        # A single complete member. Limit the *decoded* size even when the
        # wire size is tiny. No unbounded flush and no ignored suffix.
        decoder=zlib.decompressobj(zlib.MAX_WBITS+16)
        try:
            decoded=decoder.decompress(data,max_bytes+1)
        except zlib.error as exc:
            raise IntegrityError(f"{source} compressed response is invalid") from exc
        if len(decoded)>max_bytes or decoder.unconsumed_tail:
            raise IntegrityError(f"{source} decoded response is too large")
        if not decoder.eof or decoder.unused_data:
            raise IntegrityError(f"{source} response is incomplete or ambiguous")
        return decoded
    return data


def request_json(url: str, *, headers: dict[str, str] | None = None,
                 timeout: int = 60, max_bytes: int = 64 << 20) -> tuple[object, object]:
    _validate(url, METADATA_HOSTS)
    require_network()
    request = urllib.request.Request(url, headers={
        "User-Agent": USER_AGENT,
        "Accept-Encoding": "gzip",
        **(headers or {}),
    })
    try:
        with opener_for(METADATA_HOSTS).open(request, timeout=timeout) as response:
            raw = _bounded_response(response, max_bytes, "Metadata", allow_gzip=True)
            return json_document(raw.removeprefix(b"\xef\xbb\xbf")), response.headers
    except urllib.error.HTTPError:
        raise
    except (urllib.error.URLError, HTTPException, TimeoutError, OSError) as exc:
        raise NetworkError("Metadata request failed") from exc
    except DynamicError:
        raise
    except (ValueError, RecursionError) as exc:
        raise IntegrityError("Metadata response is invalid") from exc


def apple_open(url: str, *, headers: dict[str, str] | None = None, timeout: int = 30):
    _validate(url, APPLE_HOSTS)
    require_network()
    request = urllib.request.Request(url, headers={
        "User-Agent": USER_AGENT,
        "Accept-Encoding": "identity",
        **(headers or {}),
    })
    from .pinned_transport import reference_client
    client = reference_client(url)
    return (client or opener_for(APPLE_HOSTS, apple=True)).open(request, timeout=timeout)


def apple_read(url: str, *, max_bytes: int, headers: dict[str, str] | None = None,
               timeout: int = 30) -> bytes:
    try:
        with apple_open(url, headers=headers, timeout=timeout) as response:
            return _bounded_response(response, max_bytes, "Apple")
    except urllib.error.HTTPError:
        raise
    except (HTTPException, OSError) as exc:
        raise NetworkError("Apple request failed") from exc
