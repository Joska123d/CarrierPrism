"""Narrower HTTPS policy for reading original Apple firmware ranges.

Normal DNS, hostname, certificate chain and expiry checks still apply. The
additional SPKI pin is for the Apple issuing CA, not the short-lived leaf.
There is no "accept anyway" mode and no redirects for reference IPSWs.
"""
import contextlib
import contextvars
import hashlib
from http.client import HTTPSConnection
import ssl
import urllib.request
import urllib.error
from urllib.parse import urlsplit

from .errors import IntegrityError

_HOST = "updates.cdn-apple.com"
_ISSUERS = frozenset({
    # Apple Public Server RSA CA 1 - G1. SPKI SHA-256, not the carrier key.
    "f55c393b3f8cdfa6daa40943a33fa78e0c1a17e01a40baca4a685c6599f101c6",
    # Apple Public EV Server RSA and ECC CA 1 - G1.
    "f42ee67f827bf3d2af2d7e7d95c332629b07e9ba5d9a80064c1c9936172eb0b0",
    "2ebd9f63cf5ab1b13da2177b596f2d2c8d29be83cb5fe5adfcdee63feae2ddcd",
})
_session = contextvars.ContextVar('apple_reference_tls', default=None)


def _check_peer(sock):
    from cryptography import x509
    from cryptography.hazmat.primitives import serialization
    if sock.server_hostname != _HOST or not sock.context.check_hostname or sock.context.verify_mode != ssl.CERT_REQUIRED:
        raise IntegrityError("Не подтверждён сервер контрольной прошивки Apple.")
    chain = sock.get_verified_chain()
    if not chain or len(chain) < 2:
        raise IntegrityError("Не найдена цепочка доверия сервера Apple.")
    cert = x509.load_der_x509_certificate(chain[1])
    spki = cert.public_key().public_bytes(serialization.Encoding.DER,
                                         serialization.PublicFormat.SubjectPublicKeyInfo)
    if hashlib.sha256(spki).hexdigest() not in _ISSUERS:
        raise IntegrityError("Не удалось подтвердить издателя сертификата Apple.")


class _ReferenceConnection(HTTPSConnection):
    def connect(self):
        super().connect()
        try:
            _check_peer(self.sock)
            state = _session.get()
            if state is None:
                raise IntegrityError("Нет проверенного соединения с Apple.")
            state["connections"] += 1
        except BaseException:
            self.close()
            raise


class _ReferenceHandler(urllib.request.HTTPSHandler):
    def https_open(self, request):
        return self.do_open(_ReferenceConnection, request, context=self._context)


class _RangeClient:
    """One bounded range reader per image and context, no global connection pool.

    Network failures are retried *only* by download_retry, using the same
    range and object validators. A second source comparison gets a new
    instance, a separate TLS session and no response cache.
    """
    def __init__(self,ctx):
        from .http import _NoRedirect
        self.ctx=ctx
        self.current=None
        self.url=''
        self.proxy=(urllib.request.getproxies().get("https") or
                    urllib.request.getproxies().get("all"))
        self.standard=urllib.request.build_opener(_NoRedirect(),_ReferenceHandler(context=ctx))

    def close(self):
        if self.current is not None:
            self.current.close()
        self.current=None

    @contextlib.contextmanager
    def open(self,request,*,timeout):
        url=request.full_url
        parsed=urlsplit(url)
        if (parsed.scheme!="https" or parsed.netloc!=_HOST or parsed.query or parsed.fragment or
            request.get_method()!="GET" or request.data is not None):
            raise IntegrityError("Неподходящий адрес прошивки Apple.")
        from .http import require_network
        require_network()
        if self.proxy or not request.get_header("Range"):
            # Preserve Windows proxy behaviour. The pinned HTTPS implementation
            # is used for CONNECT too. No direct retry on proxy/certificate errors.
            with self.standard.open(request,timeout=timeout) as response:
                yield response
            return
        if self.url!=url:
            self.close()
            self.url=url
        try:
            if self.current is None or self.current.sock is None:
                self.close()
                self.current=_ReferenceConnection(_HOST,timeout=timeout,context=self.ctx)
                self.current.connect()
            conn=self.current
            headers={k:v for k,v in request.header_items()
                     if k.lower() in ("accept-encoding","user-agent","range","if-match")}
            headers["Connection"]="keep-alive"
            conn.request("GET",parsed.path,headers=headers)
            with conn.getresponse() as response:
                if response.status not in (200,206):
                    raise urllib.error.HTTPError(url,response.status,response.reason,response.headers,None)
                if response.headers.get("Content-Encoding","identity").casefold()!="identity":
                    raise IntegrityError("Сервер изменил кодировку файла прошивки.")
                yield response
                # The initial length probe intentionally uses headers only.
                # Consume the single byte before reusing its TLS connection.
                if (request.get_header("Range")=="bytes=0-0" and response.status==206
                        and not response.isclosed()):
                    if len(response.read(2))!=1:
                        raise IntegrityError("Некорректный ответ при проверке размера прошивки.")
                if response.will_close or not response.isclosed():
                    self.close()
        except BaseException:
            self.close()
            raise


@contextlib.contextmanager
def reference_session():
    import certifi
    # Deliberately use the runtime's bundled CA store for this step, never a
    # user-supplied path, a custom trust flag, an environment URL or a proxy CA.
    ctx = ssl.create_default_context(cafile=certifi.where())
    client=_RangeClient(ctx)
    state = {"connections": 0, "client": client}
    token = _session.set(state)
    try:
        yield state
    finally:
        _session.reset(token)
        client.close()


def image_session():
    """Ensure the catalog and its control profiles also use the pinned channel."""
    return reference_session() if _session.get() is None else contextlib.nullcontext()


def reference_client(url: str):
    state = _session.get()
    if state is None or urlsplit(url).hostname != _HOST:
        return None
    return state["client"]
