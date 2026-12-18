"""Strict HTTPS access to the small set of Apple endpoints the provider uses."""

from http.client import HTTPException
import json
import ssl
import urllib.error
import urllib.request
from urllib.parse import urlsplit

from .errors import DynamicError, IntegrityError, NetworkError
from .util import require

APPLE_HOSTS = {
    "updates.cdn-apple.com",
    "wkms-public.apple.com",
    "fcs-keys-pub-prod.cdn-apple.com",
}
METADATA_HOSTS = {"raw.githubusercontent.com"}
USER_AGENT = "CarrierPrism/8.6.1"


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
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def opener_for(hosts: set[str], *, apple: bool = False):
    context = ssl.create_default_context()
    return urllib.request.build_opener(
        _AppleRedirect() if apple else _NoRedirect(),
        urllib.request.HTTPSHandler(context=context),
    )


def _bounded_response(response, max_bytes: int, source: str) -> bytes:
    """An incomplete HTTP body can still be valid JSON. Never publish it."""
    require(isinstance(max_bytes, int) and max_bytes >= 0, "Invalid response limit")
    length = response.headers.get("Content-Length")
    expected = None
    if length is not None:
        text = str(length).strip()
        if not (text.isascii() and text.isdecimal() and len(text) <= 19):
            raise IntegrityError(f"{source} response has an invalid length")
        expected = int(text)
        if expected > max_bytes:
            raise IntegrityError(f"{source} response is too large")
    data = response.read(max_bytes + 1)
    if len(data) > max_bytes:
        raise IntegrityError(f"{source} response is too large")
    if expected is not None and len(data) != expected:
        raise NetworkError(f"{source} response length mismatch")
    return data


def request_json(url: str, *, headers: dict[str, str] | None = None,
                 timeout: int = 60, max_bytes: int = 64 << 20) -> tuple[object, object]:
    _validate(url, METADATA_HOSTS)
    request = urllib.request.Request(url, headers={
        "User-Agent": USER_AGENT,
        "Accept-Encoding": "identity",
        **(headers or {}),
    })
    try:
        with opener_for(METADATA_HOSTS).open(request, timeout=timeout) as response:
            raw = _bounded_response(response, max_bytes, "Metadata")
            return json.loads(raw), response.headers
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
