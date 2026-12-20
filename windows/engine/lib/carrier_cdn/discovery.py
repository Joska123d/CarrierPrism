"""AppleDB firmware discovery by exact device, iOS version and build.

Third-party services are used only to discover firmware records.  Carrier
bundles themselves are always fetched from an allowlisted Apple HTTPS host.
"""

import re
from datetime import date, datetime, timezone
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
    if len(str(value))>90:return ()
    match = re.match(r"^([0-9]{1,6}(?:\.[0-9]{1,6}){0,4})(?![.0-9])", str(value))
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


def valid_ipsw_url(url: str, device: str, build: str, expected_version: str | None = None) -> bool:
    if (not isinstance(url,str) or len(url)>512 or not url.isascii() or not url.isprintable()
            or url.strip()!=url or not url.startswith("https://") or "\\" in url):
        return False
    try:
        parsed = urlsplit(url)
        port = parsed.port
    except (ValueError,TypeError):
        return False
    if (parsed.scheme != "https" or parsed.hostname != IPSW_HOST
            or parsed.username is not None or parsed.password is not None or port not in (None, 443)
            or parsed.query or parsed.fragment):
        return False
    if any(part in ('..','.') for part in unquote(parsed.path).split('/')):
        return False
    filename = unquote(parsed.path.rsplit("/", 1)[-1])
    match = re.fullmatch(r"(.+)_([^_]+)_([^_]+)_Restore\.ipsw", filename)
    if not match:
        return False
    devices, version, found_build = match.groups()
    if (not re.fullmatch(r"[0-9]{1,3}(?:\.[0-9]{1,3}){1,3}", version)
            or expected_version is not None and _version_tuple(version) != _version_tuple(expected_version)):
        return False
    if device in TABLETS:
        return found_build == build and tablet_archive(devices, device)
    return (found_build == build
            and re.fullmatch(r"iPhone[0-9]+,[0-9]+(?:,iPhone[0-9]+,[0-9]+)*", devices) is not None
            and device in re.findall(r"iPhone[0-9]+,[0-9]+", devices))


def supported_ota_release(version: object, build: object) -> bool:
    """Filter directory hints only. Every actual archive needs all three manifests."""
    if not isinstance(version, str) or not isinstance(build, str):
        return False
    if not re.fullmatch(r"[1-9][0-9]{1,2}(?:\.[0-9]{1,3}){1,2}(?: (?:beta|RC)(?: [0-9]{1,2})?)?", version):
        return False
    ver = _version_tuple(version)
    code = re.fullmatch(r"([1-9][0-9]{1,2})([A-Z])[0-9]{1,6}[a-z]?", build)
    if not code or not ver or ver < (18,):
        return False
    generation=int(code.group(1))
    if ver[:2] == (18,7):
        return generation == 22 and code.group(2) == "H"
    known={18:22,26:23,27:24}
    return generation == known[ver[0]] if ver[0] in known else ver[0] >= 28 and generation >= 25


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

    def _index_stamp(self):
        # Only coordinates HTTP caching between processes. Package integrity
        # and release identity are checked independently by the provider.
        try:
            info=self.index_path.stat()
            return [info.st_size,info.st_mtime_ns]
        except OSError:
            return None

    def _same_copy(self,state):
        stamp=self._index_stamp()
        # Older portable installations do not yet have a file stamp.
        return stamp is not None and ("index_stamp" not in state or state["index_stamp"]==stamp)

    def checked_at(self):
        try:
            state = read_json(self.state_path,max_bytes=1<<20)
            when = datetime.fromisoformat(state["checked_at"])
            if state.get("url")==APPLE_DB_URL and self._same_copy(state) and when.tzinfo and when<=datetime.now(timezone.utc):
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
            except (OSError,ValueError,RecursionError):
                state = {}
            if isinstance(state, dict) and state.get("url") == APPLE_DB_URL and self._same_copy(state):
                if isinstance(state.get("etag"),str) and state["etag"].isascii() and state["etag"].isprintable() and len(state["etag"])<300:
                    headers["If-None-Match"] = str(state["etag"])
                if isinstance(state.get("last_modified"),str) and state["last_modified"].isascii() and state["last_modified"].isprintable() and len(state["last_modified"])<160:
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
                try:
                    result=self._cached()
                    require(self._same_copy(state) and self._usable(result),"Invalid cached release list")
                except (OSError,ValueError,TypeError,RecursionError):
                    # 304 describes the remote file. The local one may have
                    # been truncated or deleted. Retry once without validators.
                    data, response=read_firmware(lambda: request_json(
                        APPLE_DB_URL,headers={},max_bytes=MAX_INDEX,timeout=30))
                else:
                    self.checked=True
                    state["index_stamp"]=self._index_stamp()
                    state["checked_at"]=datetime.now(timezone.utc).isoformat()
                    atomic_write_json(self.state_path,state)
                    return result
            # A metadata outage must not discard a previously verified cache.
            elif isinstance(exc, (NetworkError,urllib.error.HTTPError)) and self.index_path.is_file():
                if isinstance(exc,urllib.error.HTTPError):exc.close()
                self.fallback=exc
                return self._cached()
            else:
                raise
        # A partial outage can return valid JSON with an error object, an old
        # directory or no restore links. Never overwrite the last working index.
        if not self._usable(data):
            if self.index_path.is_file():
                self.fallback=IntegrityError("Invalid AppleDB response")
                return self._cached()
            raise IntegrityError("Invalid AppleDB response")
        atomic_write_json(self.index_path, data)
        self.checked=True
        atomic_write_json(self.state_path, {
            "url": APPLE_DB_URL,
            "index_stamp": self._index_stamp(),
            "etag": response.get("ETag"),
            "last_modified": response.get("Last-Modified"),
            "checked_at": datetime.now(timezone.utc).isoformat(),
        })
        return data

    @staticmethod
    def _usable(data):
        from .tablets import supported_product
        if not isinstance(data,list) or not data:
            return False
        for item in reversed(data):
            if not isinstance(item,dict) or item.get("osStr") not in ("iOS","iPadOS"):
                continue
            if _version_tuple(item.get("version",""))<(18,):
                continue
            sources=item.get("sources", [])
            if not isinstance(sources,list):
                continue
            products=item.get("deviceMap")
            if isinstance(products,list) and isinstance(item.get("devices"),dict) and supported_ota_release(item.get("version"),item.get("build")):
                if any(supported_product(p) and Discovery.records([item],p) for p in products[:128]):
                    return True
            for source in sources:
                if not isinstance(source,dict) or source.get("type")!="ipsw":
                    continue
                devices=source.get("deviceMap")
                if isinstance(devices,list) and any(supported_product(d) and Discovery.records([item],d) for d in devices[:128]):
                    return True
        return False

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
            if (not re.fullmatch(r"[0-9]{1,3}[A-Z][0-9]{1,6}[a-z]?",build)
                    or not version.isprintable() or not _version_tuple(version)):
                continue
            if not isinstance(item.get("sources",[]),list):
                continue
            if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", released) or released > today:
                continue
            try:
                date.fromisoformat(released)
            except ValueError:
                continue
            urls = set()
            for source in item.get("sources", []):
                if not isinstance(source, dict) or source.get("type") != "ipsw":
                    continue
                if (not isinstance(source.get("deviceMap"),list) or device not in source["deviceMap"]
                        or not isinstance(source.get("links"),list)):
                    continue
                for link in source.get("links", []):
                    if not isinstance(link, dict) or link.get("active") is False:
                        continue
                    url = str(link.get("url", ""))
                    if valid_ipsw_url(url, device, build, version):
                        urls.add(url)
            # Only a per-product, complete Apple ZIP is a potential fallback.
            # No incremental patches, arbitrary source links, or release guessing.
            if (not urls and supported_ota_release(version,build) and
                    not any(item.get(k) for k in ("prerequisiteBuild","prerequisiteOSVersion","delta")) and
                    isinstance(item.get("deviceMap"),list) and device in item["deviceMap"]):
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
        # Multiple rows can describe one release. Prefer a restore image
        # across all of them, including a public build that replaced an RC.
        restores={(r["build"],_version_tuple(r["version"])) for r in records
                  if any(u.endswith(".ipsw") for u in r["urls"])}
        unique={}
        for rec in records:
            if ((rec["build"],_version_tuple(rec["version"])) in restores
                    and all(valid_ota_url(u) for u in rec["urls"])):
                continue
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
