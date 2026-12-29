"""AppleDB firmware discovery by exact device, iOS version and build.

Third-party services are used only to discover firmware records.  Carrier
bundles themselves are always fetched from an allowlisted Apple HTTPS host.
"""

import re
from urllib.error import HTTPError
from datetime import date, datetime, timezone
from pathlib import Path
from urllib.parse import unquote, urlsplit

from .tablets import TABLETS, tablet_archive
from .errors import DynamicError, IntegrityError, NetworkError
from .http import network_disabled, request_json
from .os_labels import device_title
from .download_retry import read_firmware, ReadStopped
from .paths import cdn_data_root, ensure_private_dir
from .util import atomic_write_json, read_json, require, sha256_bytes
from storage_safety import data_lock, private_bytes

APPLE_DB_URL = (
    "https://raw.githubusercontent.com/"
    "littlebyteorg/appledb/gh-pages/ios/iOS/main.json"
)
IPSW_HOST = "updates.cdn-apple.com"
MAX_INDEX = 64 << 20


def _history_request(headers):
    try:
        return read_firmware(lambda: request_json(
            APPLE_DB_URL, headers=headers, max_bytes=MAX_INDEX, timeout=30
        ), history=True)
    except HTTPError as exc:
        # Only the conditional request may delegate 304 handling to the
        # validator. An error on the directory is never a withdrawn IPSW.
        if exc.code == 304 and headers:
            raise
        exc.close()
        raise NetworkError("Не удалось получить список выпусков AppleDB.") from exc


def _version_tuple(value: object) -> tuple[int, ...]:
    if len(str(value))>90:return ()
    match = re.match(r"^([0-9]{1,6}(?:\.[0-9]{1,6}){0,4})(?![.0-9])", str(value))
    if not match:
        return ()
    return tuple(int(part) for part in match.group(1).split("."))


def _channel(item: dict) -> str | None:
    # The directory also lists SDKs, simulators and supplemental updates.
    # An unrecognised suffix must not imply a public device release.
    version = item.get("version")
    if not (match := device_title(version)):
        return None
    rc, beta = item.get("rc", False), item.get("beta", False)
    if type(rc) is not bool or type(beta) is not bool:
        return None
    name = (match["name"] or "").lower()
    rc = rc or name in ("rc", "release candidate")
    beta = beta or name == "beta"
    if rc and beta:
        return None
    return "rc" if rc else "beta" if beta else "stable"


def previous_stable(records: list[dict], build: str, version: str) -> dict | None:
    """Choose one predecessor from Discovery.records for this product.

    An older OS branch can receive a new patch *after* a beta was released.
    Never pick that future patch just because its version number is lower.
    """
    if not isinstance(version, str) or not re.fullmatch(r"[1-9][0-9]{0,2}(?:\.[0-9]{1,3}){1,3}", version):
        raise DynamicError("Не удалось определить версию системы для поиска предыдущего выпуска.")
    target = _version_tuple(version)
    current = [r for r in records if r["build"] == build]
    if any(_version_tuple(r["version"]) != target for r in current):
        raise DynamicError("Версия системы на устройстве расходится с каталогом выпусков.")
    cutoff = min((r["released"] for r in current), default=None)
    candidates = [r for r in records if r["channel"] == "stable" and r["build"] != build
                  and _version_tuple(r["version"]) < target
                  and (cutoff is None or r["released"] <= cutoff)]
    if not candidates:
        return None

    def rank(row):
        return _version_tuple(row["version"]), row["released"]

    latest = max(map(rank, candidates))
    result = [r for r in candidates if rank(r) == latest]
    if len({r["build"] for r in result}) != 1:
        raise DynamicError("В каталоге несколько предыдущих выпусков с одной версией и датой.")
    return result[0]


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


def _by_product(index,products):
    """Partition the shared directory once. Discovery still validates all download links."""
    groups={device:[] for device in products}
    for row in index:
        if not isinstance(row,dict) or row.get('osStr') not in ('iOS','iPadOS'):continue
        ver=str(row.get('version',''))
        if len(ver)>90 or not ver.isprintable() or _version_tuple(ver)<(18,):continue
        sources=row.get('sources',[])
        if not isinstance(sources,list):continue
        devices=set()
        def include(seq):
            if isinstance(seq,list):devices.update(m for m in seq if isinstance(m,str) and m in groups)
        hints=row.get('devices')
        if isinstance(hints,dict) and supported_ota_release(ver,row.get('build')):
            candidates=row.get('deviceMap')
            if isinstance(candidates,list):
                devices.update(k for k in candidates if isinstance(k,str) and k in groups
                               and isinstance(hints.get(k),dict) and valid_ota_url(hints[k].get('ota')))
        for src in sources:
            if isinstance(src,dict) and src.get('type')=='ipsw':include(src.get('deviceMap'))
        for m in devices:groups[m].append(row)
    return groups


def _unambiguous(records):
    # One device/build is a single menu and diagnostics key. If records
    # disagree on the OS number or URL set, only an exact Apple entry wins.
    by_build={}
    conflicts=set()
    for r in records:
        key=r["build"]
        sources=(r["version"].partition(" ")[0],frozenset(r.get("urls",())))
        if by_build.setdefault(key,sources)!=sources:
            conflicts.add(key)
    if conflicts:
        return [r for r in records if r["build"] not in conflicts]
    return records


def with_partial(history,additions):
    """Offer extra builds from an incomplete feed without replacing known keys."""
    if not additions:return history
    seen={row["build"] for row in history}
    return [*history,*(row for row in additions if row["build"] not in seen)]


def _coverage_tag(counts,digest):
    # Detect accidental edits or counts from an older coverage rule.
    # This local cache hint grants no trust to a build or a profile.
    import json
    raw=json.dumps(["selectable-v1",digest,counts],sort_keys=True,separators=(",",":"))
    return sha256_bytes(raw.encode("ascii"))


def _coverage(data):
    """Count distinct supported builds, not raw rows, URLs, or SDK records."""
    from .tablets import TABLETS, PHONE_BOARDS
    from .download_retry import check_read
    result={}
    for product,rows in _by_product(data,(*PHONE_BOARDS,*TABLETS)).items():
        if rows:
            check_read()
            result[product]=len({r["build"] for r in _unambiguous(Discovery.records(rows,product))})
    return result


class Discovery:
    def __init__(self, root: Path | None = None):
        import os
        base = ensure_private_dir(Path(root or os.environ.get(
            "CARRIER_CDN_METADATA_ROOT", cdn_data_root() / "metadata"
        )))
        self.index_path = base / "ios-index.json"
        self.state_path = base / "http-state.json"
        self.checked = False
        self._invalid_history=None
        self.transient = False
        self.fallback = None
        self.partial = []

    def _index_stamp(self):
        # Only coordinates HTTP caching between processes. Package integrity
        # and release identity are checked independently by the provider.
        try:
            info=self.index_path.stat()
            return [info.st_size,info.st_mtime_ns]
        except OSError:
            return None

    def _same_copy(self,state):
        if self._invalid_history is not None and self._invalid_history==self._generation():
            return False
        stamp=self._index_stamp()
        # Old histories remain available offline. Without a file stamp and
        # digest we cannot bind the server's HTTP validators to this copy.
        digest=state.get("index_digest")
        return (stamp is not None and state.get("index_stamp")==stamp
                and isinstance(digest,str) and re.fullmatch(r"[a-f0-9]{64}",digest) is not None)

    @staticmethod
    def _revision(path):
        try:
            s=path.stat()
            return s.st_dev,s.st_ino,s.st_size,s.st_mtime_ns,s.st_ctime_ns
        except OSError:
            return None

    def _generation(self):
        return self._revision(self.index_path),self._revision(self.state_path)

    def _commit(self,observed,data,state,*,unchanged=False):
        from .download_retry import check_read
        # Never hold the write lock across a remote request.
        with data_lock(self.index_path.parent,"ReleaseDirectory",timeout_ms=3500) as lock:
            check_read()
            require(lock in ("ok","abandoned"),"Список выпусков сейчас обновляется. Повторите проверку позже.")
            if self._generation()!=observed:
                self.fallback=IntegrityError("Release directory changed")
                return self._cached()
            def unavailable(expected):
                check_read()
                if self._generation()!=expected:
                    self.fallback=IntegrityError("Release directory changed")
                    return self._cached()
                self.transient=True
                return data
            def stable(expected):
                check_read()
                # External backup and sync tools don't take our mutex.
                # Route a late change to the same reread as a conflict
                # observed before writing. Never label it as a live check.
                if self._generation()!=expected:
                    raise OSError("Release directory changed during update")
            def publish(path,value,expected,position):
                prepared=None
                def inspect(temp):
                    nonlocal prepared
                    prepared=self._revision(temp)
                    if prepared is None:raise OSError("Working file missing")
                    if position==0:
                        # The validator describes the response just saved,
                        # not a file placed at its destination by a peer.
                        state["index_digest"]=sha256_bytes(private_bytes(temp,MAX_INDEX))
                atomic_write_json(path,value,before_replace=lambda:stable(expected),inspect_staged=inspect)
                current=self._generation()
                # ctime can legitimately change when renaming on another
                # filesystem. Check device, file id, size and mtime.
                moved=current[position]
                if (not prepared or not moved or prepared[:4]!=moved[:4]
                        or current[1-position]!=expected[1-position]):
                    raise OSError("Release directory replaced after move")
                return current
            selected=observed
            if not unchanged:
                try:selected=publish(self.index_path,data,observed,0)
                except OSError:return unavailable(observed)
            state["index_stamp"]=self._index_stamp()
            state["checked_at"]=datetime.now(timezone.utc).isoformat()
            if "index_digest" not in state:
                state["index_digest"]=sha256_bytes(private_bytes(self.index_path,MAX_INDEX))
            if not unchanged:
                state["coverage_tag"]=_coverage_tag(state["coverage"],state["index_digest"])
            try:publish(self.state_path,state,selected,1)
            except OSError:return unavailable(selected)
            self.checked=True
            return data

    def checked_at(self):
        try:
            state = read_json(self.state_path,max_bytes=1<<20)
            when = datetime.fromisoformat(state["checked_at"])
            if state.get("url")==APPLE_DB_URL and self._same_copy(state) and when.tzinfo and when<=datetime.now(timezone.utc):
                return when
        except (OSError,ValueError,TypeError,KeyError,AttributeError):
            pass
        return None

    def read_at(self,when):
        # The file behind an unchanged size/time pair can have been replaced.
        # Check the bytes being parsed, not an earlier, independent read.
        observed=self._generation()
        try:
            state=read_json(self.state_path,max_bytes=1<<20)
            require(isinstance(state,dict) and state.get("url")==APPLE_DB_URL and self._same_copy(state)
                    and datetime.fromisoformat(state["checked_at"])==when,"Release directory changed")
            data=self._cached(recover_rows=False,digest=state["index_digest"])
            require(self._generation()==observed,"Release directory changed")
            return data
        except ReadStopped:
            raise
        except (OSError,ValueError,TypeError,KeyError,RecursionError) as exc:
            self._invalid_history=observed
            raise IntegrityError("Release directory changed") from exc

    def _cached(self, *, recover_rows=True,digest=None):
        data = read_json(self.index_path, max_bytes=MAX_INDEX,recover_rows=recover_rows,expected_digest=digest)
        require(isinstance(data, list) and data, "Invalid AppleDB cache")
        return data

    def load(self, *, offline: bool = False):
        self.checked=False
        self.transient=False
        self.fallback=None
        self.partial=[]
        if offline or network_disabled():
            if not self.index_path.is_file():
                raise DynamicError("AppleDB index is not cached")
            return self._cached()
        headers = {}
        observed=self._generation()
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
            data, response = _history_request(headers)
        except ReadStopped:
            raise
        except Exception as exc:
            if isinstance(exc, HTTPError) and exc.code == 304 and headers:
                exc.close()
                if self._generation()!=observed:
                    self.fallback=IntegrityError("Release directory changed")
                    return self._cached()
                try:
                    result=self._cached(recover_rows=False,digest=state["index_digest"])
                    require(self._same_copy(state) and self._usable(result),"Invalid cached release list")
                except (OSError,ValueError,TypeError,RecursionError):
                    # 304 describes the remote file. The local one may have
                    # been truncated or deleted. Retry once without validators.
                    data, response = _history_request({})
                else:
                    return self._commit(observed,result,state,unchanged=True)
            # A metadata outage must not discard a previously verified cache.
            elif isinstance(exc, NetworkError) and self.index_path.is_file():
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
        coverage=_coverage(data)
        if self.index_path.is_file():
            # A syntactically valid 200 can contain just the newest build.
            # Keep the older searchable history in that case, without hiding
            # fresh individual links or treating them as a complete refresh.
            cached=None
            try:
                cached_state=state if headers else {}
                previous=cached_state.get("coverage") if self._same_copy(cached_state) else None
                if (not isinstance(previous,dict) or not previous or
                        not all(type(n) is int and 0<=n<=100000 for n in previous.values())
                        or cached_state.get("coverage_tag")!=_coverage_tag(previous,cached_state.get("index_digest"))):
                    cached=self._cached()
                    previous=_coverage(cached)
                if any(count>=3 and coverage.get(product,0)*2<count for product,count in previous.items()):
                    cached=cached or self._cached()
                    if self._usable(cached):
                        self.fallback=IntegrityError("Incomplete AppleDB response")
                        self.partial=data
                        return cached
            except ReadStopped:
                raise
            except (OSError,ValueError,TypeError,RecursionError):
                # A damaged prior copy cannot prevent a usable rebuild.
                pass
        return self._commit(observed,data,{
            "url": APPLE_DB_URL,
            "coverage": coverage,
            "etag": response.get("ETag"),
            "last_modified": response.get("Last-Modified"),
        })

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
                    or not version.isprintable() or _version_tuple(version)<(18,)):
                continue
            channel = _channel(item)
            if channel is None or not isinstance(item.get("sources",[]),list):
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
                    "released": released, "channel": channel,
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
        def publication(row):
            # One archive may move from preview to public with no byte
            # changes. Retain the first publication in its final channel.
            return ({"stable":0,"rc":1,"beta":2}[row["channel"]],row["released"],
                    " " not in row["version"],row["version"])
        for rec in records:
            if ((rec["build"],_version_tuple(rec["version"])) in restores
                    and all(valid_ota_url(u) for u in rec["urls"])):
                continue
            key=(rec["build"],_version_tuple(rec["version"]),tuple(rec["urls"]))
            if key not in unique or publication(rec)<publication(unique[key]):
                unique[key]=rec
        # A stable visual order for equal dates, not release precedence.
        ordered=sorted(unique.values(),key=lambda row:(row["build"],row["urls"]))
        return sorted(ordered, key=lambda row: (
            _version_tuple(row["version"]),
            {"beta": 0, "rc": 1, "stable": 2}[row["channel"]],
            row["released"],
        ), reverse=True)

    def find(self, device: str, build: str, version: str | None = None,
             *, offline: bool = False, package_hardware: str | None = None) -> dict:
        from . import apple_feed
        from .download_retry import ReadStopped
        offline = offline or network_disabled()
        def exact(row):
            return row and _version_tuple(row["version"])>=(18,) and row["build"]==build and (
                not version or _version_tuple(row["version"])==_version_tuple(version))
        def official(mapping):
            # A prior exact URL is still a discovery hint, never a proof
            # that the build is current or the requested package is authentic.
            item,_=apple_feed.for_model(mapping,device)
            return apple_feed.record(item,device)
        candidate=official(apple_feed.cached(self)[0])
        if exact(candidate):
            return candidate
        # A known release does not need another directory request for every
        # bundle. Its Apple manifest and the package are still checked afresh.
        use_card=not self.index_path.is_file()
        if not use_card:
            try:
                rows=self.records(self._cached(),device)
                local=[row for row in _unambiguous(rows) if exact(row)]
                if len(local)==1:return local[0]
                # An exact card can predate an unrelated global history.
                # Never use it to settle conflicting releases for this build.
                use_card=not any(row["build"]==build for row in rows)
            except ReadStopped:raise
            except (OSError,ValueError,TypeError):
                if offline:raise
        # A first visit to a current stable build needs only Apple's small
        # current-release list. A stale copy, beta or OTA still has the full
        # directory route. A listing is never used as signature evidence.
        from . import build_card
        if use_card:
            known=build_card.lookup(self,device,build,version,local=True,offline=offline)
            if known:return known
        if not self.index_path.is_file():
            # This route is specifically requested by the download queue.
            # Do not promote historical URLs to current release records.
            if package_hardware and not offline and version:
                from .snapshot import package_source
                hint=package_source(device,build,package_hardware,version)
                if hint:return dict(urls=[hint],surveyed=True)
        looked_up=False
        if not offline and not self.index_path.is_file() and re.fullmatch(r"[0-9]{2,3}[A-Z][0-9]{1,5}",build):
            candidate=official(apple_feed.lookup(self,force=True)[0])
            looked_up=True
            if exact(candidate):
                return candidate
        if not offline and not self.index_path.is_file():
            one=build_card.lookup(self,device,build,version)
            if one:return one
        error=None
        try:
            rows=self.records(self.load(offline=offline),device)
            if self.partial:rows=with_partial(rows,self.records(self.partial,device))
            matches=[row for row in _unambiguous(rows) if exact(row)]
        except ReadStopped:
            raise
        except (OSError,NetworkError) as exc:
            matches=[]
            error=exc
        if len(matches) != 1 and not offline and not looked_up:
            candidate=official(apple_feed.lookup(self,force=True)[0])
            if exact(candidate):
                return candidate
        if error is not None:raise error
        if len(matches) != 1:
            raise DynamicError("Exact firmware build/version was not found")
        return matches[0]
