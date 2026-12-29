"""Selective IPSW/AEA/APFS reader for original Apple carrier bundles.

Only ZIP ranges needed for ``BuildManifest.plist`` and one AEA image are read.
The full IPSW is never downloaded.  Every cryptographic check is mandatory:
HPKE/FCS, root and cluster HMAC chains, segment HMAC/SHA256, and Apple's P-384
signature on the extracted bundle.
"""

import base64
import functools
import hashlib
import hmac
import http.client
import io
import json
import operator
import re
import stat
import struct
import tempfile
import time
import uuid
import zipfile
from contextlib import contextmanager
from contextvars import ContextVar
from pathlib import Path
from typing import NamedTuple
from urllib.error import HTTPError

from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
from cryptography.hazmat.primitives.kdf.hkdf import HKDF
try:
    from pyhpke import AEADId, CipherSuite, KDFId, KEMId, KEMKey
except ImportError:  # fail closed only when an AEA image is actually opened
    AEADId = CipherSuite = KDFId = KEMId = KEMKey = None

from storage_safety import local_tree, PROFILE_FILE, PROFILE_COUNT, PROFILE_DEPTH, PROFILE_TOTAL
from .tablets import TABLETS, PHONE_BOARDS, supported_product
from . import catalog_attempt, partial_index
from .discovery import Discovery, valid_ipsw_url, valid_ota_url
from .errors import (DynamicError, IntegrityError, PackageReadError, PackageStorageError, UnsupportedImage,
                     OfflineCacheMiss, TransferLimit, storage_problem)
from .download_retry import check_read, read_firmware, ReadProgress, ReadStopped, FirmwareUnavailable, ShortRange
from .http import _validate, apple_open, apple_read, network_disabled
from .lzfse import decode as lzfse_decode
from .util import require, safe_child, plist_mapping, board_component, build_component

BASE_PATH = "/System/Library/Carrier Bundles/iPhone"
MAX_RANGE = 4 << 20
MAX_TRANSFER = 128 << 20
MAX_IMAGE = 32 << 30


# Report byte counts only for a caller opting in on the current worker.
# No URL, headers, keys or package contents cross this boundary.
_range_observer = ContextVar('carrier_range_observer', default=None)


@contextmanager
def observe_ranges(notify, fragment=None):
    token = _range_observer.set((notify, fragment))
    try:
        yield
    finally:
        _range_observer.reset(token)


def _range_headers(response, start, end, total=None, etag=None):
    """Stop the whole queue if the common archive cannot supply a valid range."""
    try:
        return _validated_headers(response, start, end, total, etag)
    except FirmwareUnavailable:
        raise
    except DynamicError as exc:
        raise FirmwareUnavailable("range") from exc


@contextmanager
def _apple_interval(url, headers):
    try:
        with apple_open(url, headers=headers) as response:
            yield response
    except HTTPError as exc:
        if exc.code != 412 or "If-Match" not in headers:
            raise
        exc.close()
        raise FirmwareUnavailable("changed") from exc


def _validated_headers(response, start, end, total=None, etag=None):
    """Validate a single representation and interval before consuming a body."""
    require(response.status == 206, "Сервер не поддержал частичную загрузку прошивки.")
    headers = response.headers
    def field(name):
        values = headers.get_all(name, []) if hasattr(headers,"get_all") else (
            [headers[name]] if name in headers else [])
        require(len(values) <= 1, "Повторяющийся заголовок при загрузке прошивки.")
        return values[0] if values else None
    encoding = field("Content-Encoding")
    length = field("Content-Length")
    transfer = field("Transfer-Encoding")
    require(encoding is None or encoding.lower() == "identity", "Неверная кодировка данных прошивки.")
    require(transfer is None or (transfer.lower() == "chunked" and length is None),
            "Неоднозначная длина данных прошивки.")
    require(length is None or length == str(end-start+1), "Длина ответа не совпадает с запрошенной частью прошивки.")
    part = field("Content-Range")
    if total is None:
        match = re.fullmatch(r"bytes 0-0/([1-9][0-9]{0,10})", part or "")
        require(match is not None, "Invalid Content-Range")
        total = int(match[1])
        require(total <= MAX_IMAGE, "Invalid IPSW size")
    else:
        require(part == f"bytes {start}-{end}/{total}", "Invalid Content-Range")
    tag = field("ETag")
    require(tag is None or re.fullmatch(r'(?:W/)?"[\x21\x23-\x7e\x80-\xff]{0,512}"', tag),
            "Неверная метка файла прошивки.")
    if etag is not None and tag != etag:
        raise FirmwareUnavailable("changed")
    return total, tag


def _check_transfer(total):
    if not total <= MAX_TRANSFER:
        raise TransferLimit()


class RemoteRange(io.RawIOBase):
    def __init__(self, url: str, *, expected_device: str | None = None,
                 expected_build: str | None = None):
        super().__init__()
        _validate(url, {"updates.cdn-apple.com"})
        if expected_device and expected_build:
            require(valid_ipsw_url(url, expected_device, expected_build),
                    "IPSW URL does not match model/build")
        self.url = url
        self.pos = 0
        self.requests = 0
        self.transferred = 0
        self._requested = 0
        self._catalog = catalog_attempt.bind(url)
        window = self._catalog.window if self._catalog else None

        def probe():
            with apple_open(url, headers={"Range": "bytes=0-0"}) as response:
                length, tag = _range_headers(response,0,0)
                return length, tag, window is not None and partial_index.permits(response)
        self.length, self.etag, allowed = read_firmware(probe)
        if window is not None:
            window.begin(url, self.etag, self.length, allowed)

    def readable(self):
        self._checkClosed()
        return True

    def seekable(self):
        self._checkClosed()
        return True

    def tell(self):
        self._checkClosed()
        return self.pos

    def seek(self, offset, whence=0):
        self._checkClosed()
        whence=operator.index(whence)
        if whence not in (0,1,2):
            raise ValueError("Invalid seek origin")
        position = (0, self.pos, self.length)[whence] + operator.index(offset)
        if position < 0:
            raise DynamicError("Negative IPSW offset")
        self.pos = position
        return self.pos

    def read(self, size=-1):
        state = self._catalog
        if state is None or state.complete:
            return self._read_interval(size)
        return state.read(self._read_interval, size)

    def _read_interval(self, size):
        self._checkClosed()
        size = -1 if size is None else operator.index(size)
        size = min(size if size >= 0 else self.length,
                   max(0, self.length - self.pos))
        if not size:
            return b""
        require(size <= MAX_RANGE, "IPSW range too large")
        _check_transfer(self.transferred + size)
        start = self.pos
        end = start + size - 1
        window = self._catalog.window if self._catalog else None
        if window is not None:
            payload = window.lookup(start, size)
            if payload is not None:
                # Count the logical read against the same budget, never as
                # a new network transfer or proof of authenticity.
                _check_transfer(self._requested + size)
                self._requested += size
                self.pos = end + 1
                return payload
        strong = self.etag is not None and not self.etag.startswith("W/")
        data = bytearray()
        due = time.monotonic() + 6
        # RFC 9110 §15.3.7.3. A short response is private to this read and
        # this object. Only an exact 206, known length and matching strong
        # ETag permit a suffix request. It never survives a failed read.
        def block():
            nonlocal due
            if len(data) >= size:
                # The final read or response close failed after the complete
                # advertised length. Never synthesize an empty retry.
                data.clear()
            offset = start + len(data)
            remaining = size - len(data)
            headers = {"Range": f"bytes={offset}-{end}"}
            if strong:
                headers["If-Match"] = self.etag
            # A failed GET can already have consumed bytes. Charge the upper
            # bound per attempt without presenting partial data as verified.
            _check_transfer(self._requested + remaining)
            self._requested += remaining
            with _apple_interval(self.url, headers) as response:
                _range_headers(response,offset,end,self.length,self.etag)
                if window is not None and not partial_index.permits(response):
                    window.forget()
                resumable = strong and response.headers.get("Content-Length") is not None
                reader = getattr(response,"read1",None) or response.read
                progress = ReadProgress(len(data))
                try:
                    check_read(network=True)
                    while len(data) <= size:
                        chunk = reader(min(64 << 10, size+1-len(data)))
                        check_read(network=True)
                        if not chunk:
                            break
                        data.extend(chunk)
                        now = progress.observe(len(data), size)
                        if now >= due and len(data) < size:
                            observer = _range_observer.get()
                            if observer is not None and observer[1] is not None:
                                observer[1](len(data), size)
                            else:
                                check_read(f"Получаем часть прошивки Apple · {len(data)//1024} из {(size+1023)//1024} КБ")
                            check_read(network=True)
                            due = now + 10
                    if len(data) < size:
                        raise ShortRange("Short IPSW range")
                    require(len(data) == size, "Oversized IPSW range")
                except (OSError, ShortRange, http.client.IncompleteRead):
                    if not resumable:
                        data.clear()
                    raise
        read_firmware(block, progress=lambda: len(data) if strong and len(data) < size else 0)
        check_read(network=True)
        payload = bytes(data)
        if window is not None:
            window.add(start, payload)
        self.pos = end + 1
        self.requests += 1
        self.transferred += size
        observer = _range_observer.get()
        if observer is not None:
            observer[0](size)
        return payload


def _identities(manifest: dict) -> list[dict]:
    result = []
    identities = manifest.get("BuildIdentities")
    require(isinstance(identities, list) and 1 <= len(identities) <= 512,
            "Invalid IPSW identities")
    for identity in identities:
        require(isinstance(identity, dict) and isinstance(identity.get("Info"), dict)
                and isinstance(identity.get("Manifest"), dict), "Incomplete IPSW identity")
        info = identity["Info"]
        os_record = identity["Manifest"].get("OS", {})
        require(isinstance(os_record, dict) and isinstance(os_record.get("Info", {}), dict),
                "Invalid IPSW image metadata")
        os_info = os_record.get("Info", {})
        require(all(isinstance(info.get(k,""), str) for k in ("DeviceClass", "Variant", "RestoreBehavior"))
                and isinstance(os_info.get("Path",""), str), "Invalid IPSW image fields")
        result.append({
            "board": info.get("DeviceClass", ""),
            "variant": info.get("Variant", ""),
            "restore_behavior": info.get("RestoreBehavior", ""),
            "os_path": os_info.get("Path", ""),
            "build": info.get("BuildNumber", manifest.get("ProductBuildVersion")),
        })
    return result


def select_image(manifest: dict, product: str, hardware: str, build: str) -> dict:
    require(manifest.get("ProductBuildVersion") == build_component(build), "BuildVersion mismatch")
    models = manifest.get("SupportedProductTypes")
    require(supported_product(product) and isinstance(models,list) and 1<=len(models)<=128
            and all(isinstance(m,str) and re.fullmatch(r"i(?:Pad|Phone)[0-9]{1,3},[0-9]{1,3}",m)
                    for m in models) and len(set(models)) == len(models) and product in models,
            "ProductType mismatch")
    board = board_component(hardware)
    if product in PHONE_BOARDS:
        require(board == board_component(PHONE_BOARDS[product]), "Mismatched iPhone board")
    if product.startswith("iPad"):
        require(product in TABLETS and board == TABLETS[product][0].casefold().removesuffix("ap"),
                "Unsupported or mismatched iPad board")
    candidates = []
    for item in _identities(manifest):
        if item["board"].casefold().removesuffix("ap") != board:
            continue
        variant = item["variant"].casefold()
        behavior = item["restore_behavior"].casefold()
        path = item["os_path"]
        if not path or "recovery" in variant or "recovery" in behavior:
            continue
        if behavior not in {"erase", "update"} or "install" not in variant:
            continue
        require(item["build"] == build, "IPSW target build mismatch")
        require(len(path)<=1024 and all(s.strip()==s and s not in ("",".","..") for s in path.split("/"))
                and "\\" not in path and ":" not in path and path.isprintable(),
                "Unsafe OS image path")
        require(path.lower().endswith((".dmg", ".dmg.aea")), "Unexpected OS image")
        candidates.append(item)
    paths = sorted({item["os_path"] for item in candidates})
    require(len(paths) == 1, f"Expected one system image, found {len(paths)}")
    return {
        "product": product, "hardware": board, "build": build,
        "version": str(manifest.get("ProductVersion", "")),
        "os_path": paths[0],
    }


def _derive(key: bytes, info: bytes, length: int, salt: bytes | None = None) -> bytes:
    return HKDF(algorithm=hashes.SHA256(), length=length, salt=salt, info=info).derive(key)


def _mac(key: bytes, data: bytes, salt: bytes = b"") -> bytes:
    return hmac.digest(key, salt + data + struct.pack("<Q", len(salt)), "sha256")


def _decrypt(data: bytes, key: bytes) -> bytes:
    decryptor = Cipher(algorithms.AES(key[32:64]), modes.CTR(key[64:80])).decryptor()
    return decryptor.update(data) + decryptor.finalize()


def _fcs_key(fields: dict, opener) -> bytes:
    require(CipherSuite is not None, "pyhpke is required for AEA images")
    raw = fields.get("com.apple.wkms.fcs-response")
    require(isinstance(raw, bytes), "Missing FCS response")
    response = json.loads(raw)
    key_url = fields.get("com.apple.wkms.fcs-key-url")
    require(isinstance(key_url, bytes), "Missing FCS key URL")
    url = key_url.decode()
    _validate(url, {"wkms-public.apple.com", "fcs-keys-pub-prod.cdn-apple.com"})
    pem = read_firmware(lambda: apple_read(url, max_bytes=65536))
    require(0 < len(pem) <= 65536, "Invalid FCS key")
    suite = CipherSuite.new(KEMId.DHKEM_P256_HKDF_SHA256, KDFId.HKDF_SHA256,
                            AEADId.AES256_GCM)
    recipient = suite.create_recipient_context(
        base64.b64decode(response["enc-request"]), KEMKey.from_pem(pem.decode())
    )
    key = recipient.open(base64.b64decode(response["wrapped-key"]))
    require(len(key) == 32, "Invalid FCS key length")
    return key


class AEAImage:
    def __init__(self, remote: RemoteRange, image: zipfile.ZipInfo, manifest: dict):
        self.remote = remote
        self.image = image
        remote.seek(image.header_offset)
        header = remote.read(30)
        require(header[:4] == b"PK\x03\x04", "Invalid ZIP image header")
        self.base = image.header_offset + 30 + sum(struct.unpack_from("<HH", header, 26))
        self.manifest = manifest
        # Keep segments local to this reader so an unrelated firmware cannot
        # retain its data or invalidate another open image on close.
        self._segment = functools.lru_cache(maxsize=128)(self._read_segment)
        self._parse()

    def _read_at(self, offset: int, size: int) -> bytes:
        require(0 <= offset <= self.image.file_size, "AEA offset outside image")
        require(0 <= size <= self.image.file_size - offset, "AEA size outside image")
        self.remote.seek(self.base + offset)
        return self.remote.read(size)

    def _parse(self):
        header = self._read_at(0, 12)
        if len(header) == 12 and header[:4] != b"AEA1":
            raise UnsupportedImage()
        require(len(header) == 12, "Truncated AEA header")
        profile, auth_size = struct.unpack_from("<II", header, 4)
        require(profile & 0xFFFFFF == 1 and auth_size <= 1 << 20, "Unsupported AEA profile")
        auth = self._read_at(12, auth_size)
        fields = {}
        pos = 0
        while pos < len(auth):
            require(pos + 4 <= len(auth), "Truncated AEA auth")
            size = struct.unpack_from("<I", auth, pos)[0]
            require(5 <= size <= len(auth) - pos, "Invalid AEA auth field")
            name, value = auth[pos + 4:pos + size].split(b"\0", 1)
            fields[name.decode()] = value
            pos += size
        key = _fcs_key(fields, None)
        pos = 12 + auth_size
        salt = self._read_at(pos, 32)
        pos += 32
        main = _derive(key, b"AEA_AMK" + header[4:8], 32, salt)
        root_key = _derive(main, b"AEA_RHEK", 80)
        root = self._read_at(pos, 112)
        pos += 112
        root_mac, encrypted_root, cluster_mac = root[:32], root[32:80], root[80:112]
        require(hmac.compare_digest(root_mac, _mac(root_key[:32], encrypted_root,
                                                  cluster_mac + auth)),
                "AEA root HMAC failed")
        plain = _decrypt(encrypted_root, root_key)
        length, encrypted_size, segment_size, per_cluster, compression, checksum = (
            struct.unpack_from("<QQIIBB", plain)
        )
        require(encrypted_size == self.image.file_size, "AEA image size mismatch")
        require(0 < segment_size <= 4 << 20, "Invalid AEA segment size")
        require(0 < per_cluster <= 4096, "Invalid AEA cluster size")
        require(0 < length <= MAX_IMAGE, "Invalid AEA plaintext size")
        require(compression == ord("e") and checksum == 2, "Unsupported AEA compression")
        checksum_size = {0: 0, 1: 8, 2: 32}[checksum]
        entry_size = 8 + checksum_size
        headers_size = per_cluster * entry_size
        cluster_size = headers_size + 32 + per_cluster * 32
        self.length = length
        self.segment_size = segment_size
        self.segments = []
        decoded = 0
        cluster = 0
        while decoded < length:
            ck = _derive(main, b"AEA_CK" + struct.pack("<I", cluster), 32)
            hk = _derive(ck, b"AEA_CHEK", 80)
            block = self._read_at(pos, cluster_size)
            pos += cluster_size
            enc_headers, macs = block[:headers_size], block[headers_size:]
            require(hmac.compare_digest(cluster_mac, _mac(hk[:32], enc_headers, macs)),
                    f"AEA cluster {cluster} HMAC failed")
            cluster_mac = macs[:32]
            entries = _decrypt(enc_headers, hk)
            for index in range(per_cluster):
                start = index * entry_size
                unpacked, packed = struct.unpack_from("<II", entries, start)
                expected = min(segment_size, length - decoded)
                require(unpacked == expected, "AEA segment size mismatch")
                if not unpacked:
                    require(packed == 0, "Invalid empty AEA segment")
                    continue
                require(0 < packed <= unpacked and pos + packed <= self.image.file_size,
                        "Invalid AEA segment range")
                self.segments.append((
                    pos, packed, unpacked, ck, index,
                    macs[32 + index * 32:64 + index * 32],
                    entries[start + 8:start + entry_size],
                ))
                pos += packed
                decoded += unpacked
            cluster += 1
        self._partitions = self._partition()

    def _partition(self) -> tuple[int, int]:
        first = self.read_plain(0, min(1024, self.length))
        last = self.read_plain(max(0, self.length - 512), min(512, self.length))
        if last[-4:] == b"koly" if len(last) >= 4 else False:
            raise DynamicError("UDIF images are not supported by this reader")
        if len(first) >= 36 and first[32:36] == b"NXSB":
            return 0, self.length
        if len(first) >= 520 and first[512:520] == b"EFI PART":
            gpt = first[512:1024]
            entries_lba, count, entry_size = struct.unpack_from("<QII", gpt, 72)
            require(0 < count <= 4096 and 128 <= entry_size <= 4096
                    and count * entry_size <= 4 << 20, "Invalid GPT")
            table = self.read_plain(entries_lba * 512, count * entry_size)
            apfs = uuid.UUID("7C3457EF-0000-11AA-AA11-00306543ECAC").bytes_le
            partitions = []
            for index in range(count):
                entry = table[index * entry_size:(index + 1) * entry_size]
                if entry[:16] == apfs:
                    start, end = struct.unpack_from("<QQ", entry, 32)
                    partitions.append((start * 512, (end - start + 1) * 512))
            require(len(partitions) == 1, "Expected one APFS partition")
            offset, size = partitions[0]
            require(offset + size <= self.length, "APFS partition outside image")
            require(self.read_plain(offset + 32, 4) == b"NXSB", "Invalid APFS container")
            return offset, size
        raise DynamicError("Unknown disk image format")

    def _read_segment(self, index: int) -> bytes:
        offset, packed, unpacked, ck, number, expected_mac, digest = self.segments[index]
        sk = _derive(ck, b"AEA_SK" + struct.pack("<I", number), 80)
        encrypted = self._read_at(offset, packed)
        require(hmac.compare_digest(expected_mac, _mac(sk[:32], encrypted)),
                "AEA segment HMAC failed")
        data = _decrypt(encrypted, sk)
        if packed != unpacked:
            data = lzfse_decode(data, unpacked)
        require(hashlib.sha256(data).digest() == digest, "AEA segment SHA256 failed")
        return data

    def read_plain(self, offset: int, size: int) -> bytes:
        require(0 <= offset <= self.length and 0 <= size <= self.length - offset,
                "Plain read outside image")
        chunks = []
        while size:
            index, inner = divmod(offset, self.segment_size)
            data = self._segment(index)
            count = min(size, len(data) - inner)
            require(count > 0, "Invalid AEA segment")
            chunks.append(data[inner:inner + count])
            offset += count
            size -= count
        return b"".join(chunks)

    def apfs_reader(self, status=None):
        offset, size = self._partitions
        outer = self
        if status is None:
            status = catalog_attempt.ReadStatus()

        class Reader(io.RawIOBase):
            def __init__(self):
                self.pos = 0

            def readable(self):
                self._checkClosed()
                return True

            def seekable(self):
                self._checkClosed()
                return True

            def tell(self):
                self._checkClosed()
                return self.pos

            def seek(self, value, whence=0):
                self._checkClosed()
                whence = operator.index(whence)
                if whence not in (io.SEEK_SET, io.SEEK_CUR, io.SEEK_END):
                    raise ValueError("Invalid seek origin")
                position = (0, self.pos, size)[whence] + operator.index(value)
                require(position >= 0, "Negative APFS offset")
                self.pos = position
                return position

            def get_size(self):
                self._checkClosed()
                return size

            def read(self, value=-1):
                self._checkClosed()
                value = -1 if value is None else operator.index(value)
                count = min(value if value >= 0 else size, max(0, size - self.pos))
                require(count <= 16 << 20, "APFS read limit")
                if not count:
                    return b""
                data = status.read(outer.read_plain, offset + self.pos, count)
                require(len(data) == count, "Incomplete APFS read")
                self.pos += count
                return data

        return Reader()

    def container(self, status=None):
        try:
            import pyfsapfs  # type: ignore
        except ImportError as exc:
            raise DynamicError("APFS reader is unavailable on this platform") from exc
        with status or catalog_attempt.ReadStatus() as active:
            return pyfsapfs.open_file_object(self.apfs_reader(active))

    @property
    def carrier_path(self):
        if self.manifest.get("device") in TABLETS:
            return "/System/Library/Carrier Bundles/iPad"
        return BASE_PATH

    def carrier_directory(self, status=None):
        if status is None:
            with catalog_attempt.ReadStatus() as active:
                return self.carrier_directory(active)
        container = self.container(status)
        matches = []
        for index in range(container.get_number_of_volumes()):
            volume = container.get_volume(index)
            entry = volume.get_file_entry_by_path(self.carrier_path)
            if entry is not None:
                matches.append((volume, entry))
        require(len(matches) == 1 and stat.S_ISDIR(matches[0][1].get_file_mode()),
                "Carrier Bundles directory not found")
        self._volume, directory = matches[0]
        return container, directory

    @staticmethod
    def _plist(entry) -> dict:
        require(stat.S_ISREG(entry.get_file_mode()), "Expected regular plist")
        size = entry.get_size()
        require(0 < size <= 1 << 20, "Plist too large")
        data = entry.read_buffer(size)
        require(len(data) == size, "Short plist")
        return plist_mapping(data, 1 << 20, "Invalid IPSW plist")

    def index(self) -> dict:
        with catalog_attempt.ReadStatus() as status:
            return self._index(status)

    def _index(self, status) -> dict:
        container, directory = self.carrier_directory(status)
        count = directory.get_number_of_sub_file_entries()
        require(0 < count <= 20000, "Unexpected carrier bundle count")
        rows, aliases, physical = {}, {}, set()
        pending = []
        for index in range(count):
            entry = directory.get_sub_file_entry(index)
            name = entry.get_name()
            mode = entry.get_file_mode()
            require(name not in ("", ".", "..") and "/" not in name and "\x00" not in name,
                    "Unsafe carrier entry")
            if stat.S_ISLNK(mode):
                target = entry.get_symbolic_link_target()
                if isinstance(target, bytes):
                    target = target.decode("utf-8")
                if isinstance(target, str) and 0 < len(target) <= 4096:
                    aliases[name] = target
            elif stat.S_ISDIR(mode) and name.endswith(".bundle"):
                physical.add(name)
                pending.append((index, name))
        for number, (index, name) in enumerate(pending):
            entry = directory.get_sub_file_entry(index)
            require(entry.get_name() == name, "Directory enumeration changed")
            if name.startswith("._") or name.removesuffix(".bundle") in {
                "Default", "DefaultBCAM", "OtherKnown"
            }:
                continue
            children = {}
            for child_index in range(entry.get_number_of_sub_file_entries()):
                child = entry.get_sub_file_entry(child_index)
                children[child.get_name()] = child
            if not {"Info.plist", "carrier.plist"} <= set(children):
                continue
            info = self._plist(children["Info.plist"])
            carrier = self._plist(children["carrier.plist"])
            identifier, version = info.get("CFBundleIdentifier"), info.get("CFBundleVersion")
            if not isinstance(identifier, str) or not identifier.startswith("com.apple.") \
                    or not isinstance(version, str):
                continue
            overrides = sorted(name for name in children
                               if name.startswith("overrides_") and name.endswith(".plist")
                               and stat.S_ISREG(children[name].get_file_mode()))
            rows[name] = {
                "bundle": name, "identifier": identifier, "version": version,
                "name": str(info.get("CFBundleName") or name.removesuffix(".bundle")),
                "public_name": str(carrier.get("CarrierName") or ""),
                "override_groups": [name.removesuffix(".plist").removeprefix("overrides_").split("_")
                                    for name in overrides],
                "override_files": overrides, "files": sorted(children),
                "metadata_verified": True, "apple_signatures_verified": False,
            }
        resolved = {}
        for name in aliases:
            current, seen = name, set()
            for _ in range(16):
                if current in seen:
                    break
                seen.add(current)
                if current in physical:
                    resolved[name] = current
                    break
                target = aliases.get(current)
                if target is None:
                    break
                current = target.rsplit("/", 1)[-1]
        numeric = {name: target for name, target in resolved.items()
                   if re.fullmatch(r"\d{5,6}", name)}
        return {
            "format": 1,
            "device": self.manifest.get("device"),
            "hardware": self.manifest.get("hardware"),
            "build": self.manifest.get("build"),
            "ios": self.manifest.get("version"),
            "source_url": self.manifest.get("url"),
            "profiles": rows, "excluded": {},
            "aliases": aliases, "resolved_aliases": resolved,
            "unresolved_aliases": {name: target for name, target in aliases.items()
                                   if name not in resolved},
            "numeric_aliases": numeric,
            "downloaded_bytes": self.remote.transferred,
            "http_requests": self.remote.requests,
        }

    def extract_bundle(self, bundle: str, destination: Path) -> Path:
        raw=self._read_bundle(bundle, Path(destination))
        from .origin import witness
        witness(self.manifest['device'],self.manifest['build'],self.manifest['hardware'],bundle,raw)
        return Path(destination)

    def reference_files(self, bundle: str) -> dict[str, bytes]:
        # In-memory reference, no writable staging tree or local cache.
        return self._read_bundle(bundle, None)

    def _read_bundle(self, bundle: str, destination: Path | None) -> dict[str, bytes]:
        # A single batch can keep the image alive across several bundles.
        # Keep each traversal independent, including in-memory comparisons.
        with catalog_attempt.ReadStatus() as status:
            return self._copy_bundle(bundle, destination, status)

    def _copy_bundle(self, bundle, destination, status) -> dict[str, bytes]:
        check_read(network=True)
        require(re.fullmatch(r"[A-Za-z0-9_.+-]+\.bundle", bundle), "Invalid bundle name")
        container, directory = self.carrier_directory(status)
        entry = self._volume.get_file_entry_by_path(self.carrier_path + "/" + bundle)
        require(entry is not None and stat.S_ISDIR(entry.get_file_mode()),
                "Bundle not found")
        memory: dict[str, bytes] = {}
        if destination is not None:
            require(local_tree(destination), "Redirected extraction directory")
            require(not destination.exists(), "Destination exists")
            destination.mkdir(parents=True, mode=0o700)
        files = total = 0

        # APFS names are the source of truth for the original-file map. On
        # Windows safe_child expands 8.3 aliases, so its resolved path need
        # not have the same spelling as TEMP (or a relative staging root).
        def copy(item, target: Path | None, parts: tuple[str, ...] = ()):
            nonlocal files, total
            check_read(network=True)
            require(len(parts) <= PROFILE_DEPTH, "Bundle tree too deep")
            mode = item.get_file_mode()
            if stat.S_ISDIR(mode):
                if target is not None and parts:
                    target.mkdir(mode=0o700)
                for index in range(item.get_number_of_sub_file_entries()):
                    child = item.get_sub_file_entry(index)
                    name = child.get_name()
                    require(name not in ("", ".", "..") and "/" not in name
                            and "\\" not in name and ":" not in name
                            and "\x00" not in name, "Unsafe bundle entry")
                    output = safe_child(target, name) if target is not None else None
                    copy(child, output, (*parts, name))
            elif stat.S_ISREG(mode):
                size = item.get_size()
                require(0 <= size <= PROFILE_FILE, "Bundle file too large")
                files += 1
                total += size
                require(files <= PROFILE_COUNT and total <= PROFILE_TOTAL, "Bundle too large")
                data = item.read_buffer(size) if size else b""
                require(len(data) == size, "Short bundle file")
                relative = "/".join(parts)
                require(relative not in memory, "Duplicate file in Apple archive")
                memory[relative] = data
                if target is not None:
                    with target.open("xb") as handle:
                        handle.write(data)
            else:
                raise DynamicError("Unsupported bundle file type")

        copy(entry, destination)
        check_read(network=True)
        return memory


def checked_zip(remote):
    # Retry only retrieval of the ZIP directory, never a failed integrity
    # check, compressed member, profile operation or install.
    from .download_retry import IncompleteDirectory
    def open_directory():
        remote.seek(0)
        try:
            return zipfile.ZipFile(remote)
        except zipfile.BadZipFile as exc:
            if exc.__cause__ is not None or exc.__context__ is not None:
                raise
            raise IncompleteDirectory("Не удалось прочитать оглавление архива Apple.") from exc
    return read_firmware(open_directory)


@contextmanager
def open_image(url, device, hardware, build, version):
    """Own the exact range reader and release its memory on every exit path."""
    if valid_ota_url(url):
        from .ota import open_ota
        from .util import board_component
        # The OTA snapshot is already materialized and owns no live reader.
        yield open_ota(url, device, board_component(hardware), build, version), None
        return
    from .pinned_transport import image_session
    with image_session():
        remote, manifest, info = _remote_and_manifest(url, device, hardware, build, version)
        try:
            image = AEAImage(remote, info, manifest)
            try:
                yield image, remote
            finally:
                image._segment.cache_clear()
        finally:
            remote.close()


def _restore_member(archive, name: str):
    """Look up one exact ZIP entry. A dict lookup silently takes the last copy."""
    folded = name.casefold()
    matches = [z for z in archive.infolist() if z.filename.casefold() == folded]
    require(len(matches) == 1 and matches[0].filename == name and matches[0].orig_filename == name,
            "Missing or ambiguous IPSW member")
    item = matches[0]
    require(not item.is_dir() and not item.flag_bits & 1 and item.file_size>0 and item.compress_size>0,
            "Invalid IPSW member")
    return item


def _remote_and_manifest(url: str, device: str, hardware: str, build: str, version: str):
    remote = RemoteRange(url, expected_device=device, expected_build=build)
    try:
        with checked_zip(remote) as archive:
            entry = _restore_member(archive, "BuildManifest.plist")
            require(entry.file_size<=32<<20 and entry.compress_size<=32<<20
                    and entry.compress_type in (zipfile.ZIP_STORED,zipfile.ZIP_DEFLATED),
                    "Invalid IPSW manifest size or format")
            raw = archive.read(entry)
            require(len(raw)==entry.file_size, "Incomplete IPSW manifest")
            manifest = plist_mapping(raw, 32 << 20, "Invalid IPSW manifest")
            require(manifest.get("ProductBuildVersion") == build, "BuildVersion mismatch")
            require(manifest.get("ProductVersion") == version, "ProductVersion mismatch")
            image_path = select_image(manifest, device, hardware, build)
            info = _restore_member(archive, image_path["os_path"])
            require(info.compress_type == zipfile.ZIP_STORED and info.compress_size == info.file_size,
                    "Compressed or incomplete AEA image")
        manifest = dict(manifest, device=device, build=build, version=version, url=url, hardware=image_path["hardware"])
        return remote, manifest, info
    except BaseException:
        remote.close()
        raise


def staging_directory(bundle: str) -> Path:
    # Check the name and the parent before creating anything. Do not resolve
    # redirected directories to work around an unsupported TEMP configuration.
    from .util import bundle_component
    bundle_component(bundle)
    parent = Path(tempfile.gettempdir())
    require(local_tree(parent), "Redirected extraction directory")
    return Path(tempfile.mkdtemp(prefix="cs-cdn-", dir=parent))


def check_bundle_failure(exc):
    """Keep cancellation and verification failures intact across all mirrors."""
    if isinstance(exc, (ReadStopped, IntegrityError, PackageStorageError, UnsupportedImage)):
        raise exc
    problem = storage_problem(exc)
    if problem is not None:
        raise problem from exc


class ExtractedBundle(NamedTuple):
    """Result of one completed image read, before validating the signed bundle."""
    path: Path
    url: str

    def __fspath__(self):
        return str(self.path)

    def receipt_url(self, device: str, build: str, version: str) -> str:
        # Keep a historical note only for public, conventional firmware paths.
        # Unknown layouts can still be read under the normal transport rules.
        # Do not publish a query, fragment or private path to metadata.json.
        if valid_ota_url(self.url):
            return self.url
        if (valid_ipsw_url(self.url,device,build,version) and
                re.fullmatch(r"https://updates\.cdn-apple\.com/[0-9]{4}[A-Za-z0-9]{2,28}/"
                             r"[0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}/"
                             r"(?:[A-Za-z0-9.,_+-]|%2[cC])+\.ipsw", self.url)):
            return self.url
        return ""


def fetch_bundle(*, device: str, build: str, version: str, bundle: str,
                 identifier: str, hardware: str = "", offline: bool = False,
                 metadata_offline: bool | None = None) -> ExtractedBundle:
    if offline or network_disabled():
        raise OfflineCacheMiss("В автономном режиме доступны только сохранённые пакеты.")
    require(hardware, "HardwareModel is required to select the system image")
    discovery = Discovery()
    firmware = discovery.find(
        device, build, version,
        offline=offline if metadata_offline is None else metadata_offline,
    )
    for url in firmware["urls"]:
        directory = None
        try:
            from .origin import apple_image
            with apple_image(url, device, hardware, build, version) as (image, _):
                directory = staging_directory(bundle)
                image.extract_bundle(bundle, directory / bundle)
            return ExtractedBundle(directory / bundle, url)
        except Exception as exc:
            if directory is not None:
                import shutil
                shutil.rmtree(directory, ignore_errors=True)
            check_bundle_failure(exc)
            if url == firmware["urls"][-1]:
                if isinstance(exc, FirmwareUnavailable):
                    raise
                if directory is None:
                    raise DynamicError("Не удалось открыть прошивку Apple. Проверьте подключение и повторите запрос.") from exc
                raise PackageReadError() from exc
    raise DynamicError("Для этой сборки нет доступного архива Apple.")


def fetch_index(*, device: str, hardware: str, build: str, version: str,
                offline: bool = False) -> dict:
    require(hardware, "HardwareModel is required to select the system image")
    if offline or network_disabled():
        # Discovery can return a cached URL even in local mode. Opening
        # that URL would still issue a network request for the Apple image.
        raise OfflineCacheMiss("В автономном режиме доступны только сохранённые каталоги.")
    discovery = Discovery()
    firmware = discovery.find(device, build, version, offline=offline)
    errors = []
    for url in firmware["urls"]:
        try:
            from .origin import apple_image
            key = (device, hardware, build, version)
            with partial_index.primary(key) as window, catalog_attempt.inventory(url, window) as attempt:
                with apple_image(url, device, hardware, build, version) as (image, reader):
                    data = image.index()
                    attempt.finish_directory()
                    if window is not None and window.used and isinstance(image, AEAImage):
                        image._segment.cache_clear()
                    from .probe import assess
                    assess(image,data,authenticated=reader is not None)
                    if reader is not None:
                        data['downloaded_bytes']=getattr(reader,'transferred',0)
                        data['http_requests']=getattr(reader,'requests',0)
            data["channel"] = str(firmware.get("channel", "stable"))
            return data
        except (ReadStopped, IntegrityError, PackageStorageError, UnsupportedImage):
            raise
        except Exception as exc:
            if isinstance(exc, FirmwareUnavailable) and url == firmware["urls"][-1]:
                raise
            errors.append(str(exc))
    raise DynamicError("All firmware URLs failed: " + " | ".join(errors))
