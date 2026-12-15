"""AppleDB firmware discovery by exact device, iOS version and build.

Third-party services are used only to discover firmware records.  Carrier
bundles themselves are always fetched from an allowlisted Apple HTTPS host.
"""

import re
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import unquote, urlsplit

from .tablets import TABLETS, tablet_archive
from .errors import DynamicError, IntegrityError, NetworkError
from .http import request_json
from .download_retry import read_firmware, ReadStopped
from .paths import cdn_data_root, ensure_private_dir
from .util import atomic_write_json, read_json, require

APPLE_DB_URL = (
    "https://raw.githubusercontent.com/"
    "littlebyteorg/appledb/gh-pages/ios/iOS/main.json"
)
IPSW_HOST = "updates.cdn-apple.com"
MAX_INDEX = 64 << 20


def _version_tuple(value: object) -> tuple[int, ...]:
    match = re.match(r"^(\d+(?:\.\d+)*)", str(value))
    if not match:
        return ()
    return tuple(int(part) for part in match.group(1).split("."))


def _channel(item: dict) -> str:
    version = str(item.get("version", "")).casefold()
    if item.get("rc") or re.search(r"\brc\b|release candidate", version):
        return "rc"
    if item.get("beta") or "beta" in version:
        return "beta"
    return "stable"


def valid_ipsw_url(url: str, device: str, build: str) -> bool:
    parsed = urlsplit(url)
    if (parsed.scheme != "https" or parsed.hostname != IPSW_HOST
            or parsed.username or parsed.password or parsed.port not in (None, 443)
            or parsed.query or parsed.fragment):
        return False
    filename = unquote(parsed.path.rsplit("/", 1)[-1])
    match = re.fullmatch(r"(.+)_([^_]+)_([^_]+)_Restore\.ipsw", filename)
    if not match:
        return False
    devices, version, found_build = match.groups()
    if device in TABLETS:
        return found_build == build and tablet_archive(devices, device)
    identifiers = re.findall(r"iPhone\d+,\d+", devices)
    return device in identifiers and found_build == build


def valid_ota_url(url: str) -> bool:
    # Whitelist the public full ZIP path. No custom hosts, deltas, URLs from
    # local user input, encrypted OTA images, or general-purpose archives.
    return isinstance(url,str) and bool(re.fullmatch(
        r"https://updates\.cdn-apple\.com/[A-Za-z0-9]{4,40}/patches/[0-9]{3}-[0-9]{5}/"
        r"[0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}/"
        r"com_apple_MobileAsset_SoftwareUpdate/[0-9a-f]{40}\.zip", url))


class Discovery:
    def __init__(self, root: Path | None = None):
        import os
        base = ensure_private_dir(Path(root or os.environ.get(
            "CARRIER_CDN_METADATA_ROOT", cdn_data_root() / "metadata"
        )))
        self.index_path = base / "ios-index.json"
        self.state_path = base / "http-state.json"
        self.checked = False
        self.fallback = None

    def checked_at(self):
        try:
            state = read_json(self.state_path,max_bytes=1<<20)
            when = datetime.fromisoformat(state["checked_at"])
            if state.get("url")==APPLE_DB_URL and when.tzinfo and when<=datetime.now(timezone.utc):
                return when
        except (OSError,ValueError,TypeError,KeyError,AttributeError):
            pass
        return None

    def _cached(self):
        data = read_json(self.index_path, max_bytes=MAX_INDEX)
        require(isinstance(data, list) and data, "Invalid AppleDB cache")
        return data

    def load(self, *, offline: bool = False):
        self.checked=False
        self.fallback=None
        if offline:
            if not self.index_path.is_file():
                raise DynamicError("AppleDB index is not cached")
            return self._cached()
        headers = {}
        if self.index_path.is_file() and self.state_path.is_file():
            try:
                state = read_json(self.state_path, max_bytes=1 << 20)
            except IntegrityError:
                state = {}
            if isinstance(state, dict) and state.get("url") == APPLE_DB_URL:
                if state.get("etag"):
                    headers["If-None-Match"] = str(state["etag"])
                if state.get("last_modified"):
                    headers["If-Modified-Since"] = str(state["last_modified"])
        try:
            data, response = read_firmware(lambda: request_json(
                APPLE_DB_URL, headers=headers, max_bytes=MAX_INDEX, timeout=30
            ))
        except ReadStopped:
            raise
        except Exception as exc:
            import urllib.error
            if isinstance(exc, urllib.error.HTTPError) and exc.code == 304 and headers:
                exc.close()
                result=self._cached()
                self.checked=True
                state["checked_at"]=datetime.now(timezone.utc).isoformat()
                atomic_write_json(self.state_path,state)
                return result
            # A metadata outage must not discard a previously verified cache.
            if isinstance(exc, (NetworkError,urllib.error.HTTPError)) and self.index_path.is_file():
                if isinstance(exc,urllib.error.HTTPError):exc.close()
                self.fallback=exc
                return self._cached()
            raise
        require(isinstance(data, list) and data, "Invalid AppleDB response")
        atomic_write_json(self.index_path, data)
        self.checked=True
        atomic_write_json(self.state_path, {
            "url": APPLE_DB_URL,
            "etag": response.get("ETag"),
            "last_modified": response.get("Last-Modified"),
            "checked_at": datetime.now(timezone.utc).isoformat(),
        })
        return data

    @staticmethod
    def records(index: list, device: str) -> list[dict]:
        today = datetime.now(timezone.utc).date().isoformat()
        records = []
        for item in index:
            if not isinstance(item, dict) or item.get("osStr") != ("iPadOS" if device in TABLETS else "iOS"):
                continue
            build = str(item.get("build", ""))
            version = str(item.get("version", ""))
            released = str(item.get("released", ""))
            if not build or not _version_tuple(version):
                continue
            if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", released) or released > today:
                continue
            urls = set()
            for source in item.get("sources", []):
                if not isinstance(source, dict) or source.get("type") != "ipsw":
                    continue
                if device not in (source.get("deviceMap") or []):
                    continue
                for link in source.get("links", []):
                    if not isinstance(link, dict) or link.get("active") is False:
                        continue
                    url = str(link.get("url", ""))
                    if valid_ipsw_url(url, device, build):
                        urls.add(url)
            if not urls and _version_tuple(version)[:2]==(18,7) and device in (item.get("deviceMap") or []):
                models=item.get("devices")
                entry=models.get(device) if isinstance(models,dict) else None
                ota=entry.get("ota") if isinstance(entry,dict) else None
                if valid_ota_url(ota):
                    urls.add(ota)
            if urls:
                records.append({
                    "device": device, "version": version, "build": build,
                    "released": released, "channel": _channel(item),
                    "urls": sorted(urls),
                })
        # AppleDB may publish the same final archive twice as RC and stable.
        # Collapse only *identical* URL sets for a single device/build/version.
        # A conflicting set remains ambiguous and find() rejects it.
        unique={}
        for rec in records:
            key=(rec["build"],_version_tuple(rec["version"]),tuple(rec["urls"]))
            if key not in unique or rec["channel"]=="stable":
                unique[key]=rec
        return sorted(unique.values(), key=lambda row: (
            _version_tuple(row["version"]),
            {"beta": 0, "rc": 1, "stable": 2}[row["channel"]],
            row["released"],
        ), reverse=True)

    def find(self, device: str, build: str, version: str | None = None,
             *, offline: bool = False) -> dict:
        from . import apple_feed
        from .download_retry import ReadStopped
        def exact(row):
            return row and row["build"]==build and (
                not version or _version_tuple(row["version"])==_version_tuple(version))
        def official(mapping):
            return apple_feed.record(mapping.get(device),device)
        candidate=official(apple_feed.cached(self)[0])
        if exact(candidate):
            return candidate
        # A known release does not need another directory request for every
        # bundle. Its Apple manifest and the package are still checked afresh.
        if self.index_path.is_file():
            try:
                local=[row for row in self.records(self._cached(),device) if exact(row)]
                if len(local)==1:return local[0]
            except (OSError,ValueError,TypeError):
                if offline:raise
        error=None
        try:
            matches=[row for row in self.records(self.load(offline=offline),device) if exact(row)]
        except ReadStopped:
            raise
        except (OSError,NetworkError) as exc:
            matches=[]
            error=exc
        if not matches and not offline:
            candidate=official(apple_feed.lookup(self,force=True)[0])
            if exact(candidate):
                return candidate
        if error is not None:raise error
        if len(matches) != 1:
            raise DynamicError("Exact firmware build/version was not found")
        return matches[0]
