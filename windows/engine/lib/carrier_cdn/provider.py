"""Dynamic provider: metadata first, original signed bundle only on demand."""

import hashlib
import os
from collections import OrderedDict
from contextlib import contextmanager
from contextvars import ContextVar
from pathlib import Path

from .tablets import TABLETS, supported_product
from . import index as index_module
from .cache import BundleCache, validate_bundle
from .partial_index import Session as CatalogRetry
from .errors import DynamicError, IndexError, IntegrityError, OfflineCacheMiss, SignatureError
from .paths import cdn_cache_root, cdn_data_root
from .util import (require, safe_child, device_component, build_component, board_component,
                   bundle_component, version_component)
from storage_safety import local_tree, private_bytes, redirected


_inventory = ContextVar('catalog_display', default=None)
_disk_view = ContextVar('local_catalog_read', default=None)
_CHANGED = 'Каталог изменился во время проверки кеша. Откройте его заново.'


def _local_reads(pool, read, rows, limit, *, adaptive=False):
    from collections import deque
    from time import monotonic
    pending = deque()
    source = iter(rows)
    width = 4
    waited = 0.0
    count = 0
    missed = 0
    draining = False
    while True:
        while not draining and len(pending) < width:
            try:
                row = next(source)
            except StopIteration:
                break
            pending.append(pool.submit(read, row))
        if not pending:
            return
        start = monotonic()
        result = pending.popleft().result()
        waited += monotonic() - start
        if adaptive:
            # A cluster of local files often has a long, empty tail. Stop
            # adding work but yield every future already in flight, in order.
            missed = 0 if result[1] is not None else missed + 1
            if missed >= 24:
                draining = True
        count += 1
        if count % 32 == 0:
            if waited > 0.185:
                width = limit
            elif waited < 0.035:
                width = 4
            waited = 0.0
        yield result


def _catalog_reads(pool, read, rows, limit, observer=None):
    """Keep sparse inventories on the caller; overlap only sustained disk work."""
    from collections import deque
    from time import monotonic
    source = iter(rows)
    hits = deque(maxlen=16)
    slow_misses = 0
    for index, row in enumerate(source, 1):
        if observer is None:
            started = monotonic()
            result = read(row)
            hit, slow = result[1] is not None, monotonic() - started >= 0.003
            yield result
        else:
            # The local listing consumer already calls cached_bundle for
            # every row. Count its actual I/O, not time spent rendering.
            observer.sample = (False, False)
            try:
                yield row, None
                hit, slow = observer.sample
            finally:
                observer.sample = None
        if hit:
            hits.append(index)
        elif slow:
            slow_misses += 1
        # A few hundred names are typical even for an almost empty cache.
        # ThreadPoolExecutor starts its threads only on the first submit.
        # Don't count either the consumer's pauses or one isolated slow read.
        dense = len(hits) == 16 and (observer is None or index - hits[0] < 32)
        if dense or slow_misses >= 4:
            yield from _local_reads(pool, read, source, limit, adaptive=observer is not None)
            if observer is None:
                return
            hits.clear()
            slow_misses = 0
        if index % 16 == 0:
            slow_misses = 0


def _display_identity(row):
    """Freeze mutable fields before I/O, even when the row object is reused."""
    origin = row.get("cdn")
    return (row.get("path"), row.get("identifier"), row.get("version"),
            row.get("key"), row.get("ios"), row.get("build"),
            dict(origin) if isinstance(origin, dict) else None)


class _Display:
    """Short-lived receipts for one GUI pass, owned by its foreground thread."""
    def __init__(self):
        self.items = {}
        self.sample = None
        self.clear()

    def clear(self):
        self.items.clear()
        self.prefetched = None
        self.remaining = 24 << 20

    def lookup(self, key, source):
        item = self.items.get(key)
        if item and source is item[0] and item[3] == _display_identity(source):
            return item
        return None

    def remember(self, key, source, path, plists, identity):
        if identity != _display_identity(source):
            return
        size = sum(map(len, plists.values()))
        if size <= self.remaining:
            self.remaining -= size
        else:
            plists = {}
        self.items[key] = (source, path, plists, identity)


def displayed_plists(relative, directory):
    active = _inventory.get()
    if active is not None:
        owner, records = active
        match = records.lookup(relative, owner._rows.get(relative))
        if match and match[1] == directory and match[2]:
            return match[2]
    return None


class DynamicProvider:
    # One foreground adapter owns this LRU. Inventory workers only read rows
    # already resolved by their caller. Keep the connected device, current
    # download and a pair of builds for comparison hot across tab changes.
    INDEX_LIMIT = 4

    def __init__(
        self,
        index_root: Path | None = None,
        bundle_root: Path | None = None,
        cache_root: Path | None = None,
        *,
        offline: bool | None = None,
        fetcher=None,
    ):
        self.index_root = Path(index_root or os.environ.get(
            "CARRIER_CDN_INDEX_ROOT", cdn_data_root() / "indexes"
        ))
        bundle_env = os.environ.get("CARRIER_CDN_BUNDLE_ROOT")
        self.bundle_root = Path(bundle_root or bundle_env) if (bundle_root or bundle_env) else None
        self.cache = BundleCache(Path(cache_root or os.environ.get(
            "CARRIER_CDN_CACHE_ROOT", cdn_cache_root()
        )))
        self.offline = (
            os.environ.get("CARRIER_CDN_OFFLINE") == "1" if offline is None else bool(offline)
        )
        self.fetcher = fetcher
        self._indexes: OrderedDict[tuple[str, str, str], dict] = OrderedDict()
        self._rows: dict[str, dict] = {}
        self._index_stats = {}
        self.catalog_retry = CatalogRetry()

    def _index_path(self, device: str, build: str, hardware: str) -> Path | None:
        device, build, board = device_component(device), build_component(build), board_component(hardware)
        root = self.index_root
        if not local_tree(root):
            raise IntegrityError("Папка каталогов перенаправлена. Выберите локальную копию.")
        if root.is_file():
            return root
        path = root / f"{device}_{build}_{board}.json"
        if redirected(path):
            raise IntegrityError("Файл каталога перенаправлен. Выберите локальную копию.")
        return path if path.is_file() else None

    @staticmethod
    def _check_index(data, device, build, hardware, version=""):
        if (data.get("device") != device or data.get("build") != build
                or data.get("hardware") != board_component(hardware)
                or (version and str(data.get("ios")) != version)):
            raise IndexError("Dynamic index identity (device/build/board/iOS) mismatch")

    @staticmethod
    def _index_sample(path: Path):
        # st_ctime on Windows can refer to creation. Matching length and mtime
        # alone do not prove that the profile identities are still current.
        try:
            raw = private_bytes(path, 16 << 20)
            stat = path.stat(follow_symlinks=False)
        except OSError as exc:
            raise IntegrityError("Не удалось проверить файл каталога. Проверьте папку данных.") from exc
        stamp = (path, stat.st_dev, stat.st_ino, stat.st_size,
                 stat.st_mtime_ns, stat.st_ctime_ns, hashlib.sha256(raw).digest())
        return stamp, raw

    @classmethod
    def _index_stamp(cls, path: Path):
        return cls._index_sample(path)[0]

    def _expire(self, key):
        self._indexes.pop(key, None)
        self._index_stats.pop(key, None)
        prefix = "cdn/" + "/".join(key) + "/"
        for name in tuple(self._rows):
            if name.startswith(prefix):
                self._rows.pop(name, None)

    def index_for(self, device: str, build: str, hardware: str) -> dict | None:
        if not device or not build or not hardware:
            return None
        key = (device_component(device), build_component(build), board_component(hardware))
        try:
            path = self._index_path(*key)
            if path is None:
                self._expire(key)
                return None
            stamp, raw = self._index_sample(path)
        except (OSError, DynamicError):
            self._expire(key)
            raise
        if key in self._indexes and self._index_stats.get(key) == stamp:
            self._indexes.move_to_end(key)
            return self._indexes[key]
        self._expire(key)
        data = index_module.parse_index(raw)
        del raw
        self._check_index(data, device, build, hardware)
        if stamp != self._index_stamp(path):
            raise IndexError("Index changed during reading")
        self._indexes[key] = data
        self._index_stats[key] = stamp
        while len(self._indexes) > self.INDEX_LIMIT:
            self._expire(next(iter(self._indexes)))
        return data

    @contextmanager
    def local_catalog(self, data):
        """A missing file must not turn a disk-only command into a new download."""
        token = _disk_view.set((self, data))
        try:
            yield
            if self.index_for(data['device'],data['build'],data['hardware']) is not data:
                raise IndexError(_CHANGED)
        finally:
            _disk_view.reset(token)

    def ensure_index(self, device: str, build: str, version: str,
                     hardware: str) -> dict | None:
        if device in TABLETS:
            require(board_component(hardware) == board_component(TABLETS[device][0]), "Wrong iPad hardware")
        require(version and hardware, "Exact iOS version and HardwareModel are required")
        key = (device_component(device), build_component(build), board_component(hardware))
        data = self.index_for(device, build, hardware)
        pinned = _disk_view.get()
        if pinned is not None and (pinned[0] is not self or data is not pinned[1]):
            raise IndexError(_CHANGED)
        if data is not None:
            self._check_index(data, device, build, hardware, version)
            return data
        if self.offline:
            return None
        from .ipsw import fetch_index
        from .util import atomic_write_json
        data = fetch_index(device=device, hardware=hardware,
                           build=build, version=version, offline=self.offline)
        index_module.validate_index(data)
        self._check_index(data, device, build, hardware, version)
        if self.index_root.is_file():
            raise IndexError("Cannot publish index into fixture file")
        require(local_tree(self.index_root), "Redirected index path")
        atomic_write_json(self.index_root / f"{device}_{build}_{key[2]}.json", data)
        # Re-read the actual file that won publication, including schema checks.
        published = self.index_for(device, build, hardware)
        if published is None:
            raise IndexError("Index publication failed")
        self._check_index(published, device, build, hardware, version)
        return published

    def repair_index(self,device,build,hardware,version):
        """Only for an explicit online catalog request. Never repair packages here."""
        import hashlib
        from storage_safety import private_bytes, json_object
        from .download_retry import check_read
        from .ipsw import fetch_index
        from .probe import report
        from .util import atomic_write_json

        require(not self.offline and self.bundle_root is None and self.index_root.is_dir(),
                "Откройте каталог при подключённом интернете.")
        board=board_component(hardware)
        key=device,build,board
        path=self._index_path(*key)
        require(path is not None,"Каталог исчез. Откройте его заново.")
        stamp=self._index_stamp(path)
        raw=private_bytes(path,16<<20)
        try:
            current=json_object(raw)
        except (ValueError,RecursionError,OverflowError):
            current=None
        if current is not None:
            require(type(current.get('format')) is int and current['format']==index_module.FORMAT,
                    "Неизвестный формат каталога. Проверьте обновления CarrierPrism.")
            self._check_index(current,device,build,board,version)
            try:
                index_module.validate_index(current)
            except DynamicError:
                pass
            else:
                raise IndexError("Каталог уже обновлён. Откройте его заново.")

        def unchanged():
            check_read()
            require(self._index_stamp(path)==stamp and private_bytes(path,16<<20)==raw,
                    "Каталог изменился во время загрузки. Откройте его заново.")

        unchanged()
        fresh=fetch_index(device=device,hardware=hardware,build=build,version=version,offline=False)
        index_module.validate_index(fresh)
        self._check_index(fresh,device,build,hardware,version)
        evidence=report(fresh)
        require(evidence['state'] in ('ready','ota','rotated','adapted') and
                evidence.get('total')==len(fresh['profiles']) and evidence.get('verified',0)>0,
                "Не удалось подтвердить новый каталог по данным Apple. Старый файл сохранён.")
        unchanged()
        fingerprint=hashlib.sha256(raw).hexdigest()[:20]
        for attempt in range(4):
            backup=path.with_suffix(f'.{fingerprint}.{attempt}.damaged')
            try:
                with backup.open('xb') as f:
                    f.write(raw)
                    f.flush()
                    os.fsync(f.fileno())
            except FileExistsError:
                pass
            if private_bytes(backup,16<<20)==raw:
                break
        else:
            raise IndexError("Не удалось сохранить прежний каталог.")
        atomic_write_json(path,fresh,before_replace=unchanged)
        self._expire(key)
        require(self.index_for(*key)==fresh,"Проверьте доступ к папке с каталогами.")

    def needs_review(self, data, *, verify_files=False):
        if not data or self.offline or self.bundle_root is not None:
            return False
        if data.get('recheck') is True or data.get('catalogReview')!=1:
            return bool(data.get('source_url'))
        if verify_files:
            from .probe import report
            from .snapshot import covers
            if data.get('source_url') and index_module.has_legacy_scopes(data):
                return True
            # A build newer than the app may have no embedded hashes yet.
            # Repeat the byte-level check after a restart, before a download
            # can claim previously cached content as an original.
            return report(data)['state']=='pending' and not covers(data)
        return False

    def assess_release(self, data, *, force=False):
        from .probe import refresh
        from .util import atomic_write_json

        def update_legacy(fresh):
            device,build,board=data['device'],data['build'],data['hardware']
            index_module.validate_index(fresh)
            self._check_index(fresh,device,build,board,str(data['ios']))
            key=(device,build,board_component(board))
            expected=self._index_stats.get(key)
            path=self._index_path(*key)
            # Recheck file identity immediately before publication. A stale
            # reader must not replace a new catalog or a user-supplied fixture.
            def unchanged():
                require(path and expected and self._indexes.get(key) is data and
                        self._index_stamp(path)==expected and local_tree(path),
                        "Каталог изменился во время проверки.")
            unchanged()
            atomic_write_json(path,fresh,before_replace=unchanged)
            published=self.index_for(*key)
            require(published==fresh,"Не удалось обновить каталог этой сборки.")
            data.clear()
            data.update(published)

        legacy = data.get('catalogReview')!=1 or index_module.has_legacy_scopes(data)
        publish = update_legacy if legacy and not self.index_root.is_file() else None
        return refresh(data, offline=self.offline or self.bundle_root is not None,
                       force=force, publish=publish)

    def profiles(self, overview: dict) -> list[dict]:
        device = str(overview.get("product", ""))
        build = str(overview.get("build", ""))
        hardware = str(overview.get("hardware", ""))
        if not supported_product(device) or not build:
            return []
        data = self.ensure_index(device, build, str(overview.get("version", "")), hardware)
        if data is None:
            return []
        # Rows are cheap metadata. Recompute compatibility instead of trusting
        # old disk rows that did not bind their contents to HardwareModel.
        index_path = self._index_path(device, build, hardware)
        rows = index_module.profile_rows(data, overview)
        for row in rows:
            row["cdn"]["index_path"] = str(index_path or "")
            self._rows[row["path"]] = row
            # A local, verified copy can fill the gap while offline. Do not
            # persist this hint or let it replace an authenticated scan.
            if device in TABLETS and row['compatibility_score'] == index_module.OTHER_BOARD:
                meta = data['profiles'][row['cdn']['bundle']]
                if index_module.needs_device_list(meta) and not meta.get('override_groups'):
                    self._recover_device_list(row, meta, overview)
        return rows

    def _recover_device_list(self, row, meta, overview):
        from .download_retry import check_read
        check_read()
        try:
            captured = {}
            path = self._cached_bundle(row['path'], strict=True, display=captured)
            if path is None or 'supported_devices.plist' not in captured:
                return
            current = dict(meta)
            index_module.record_device_scope(current, captured)
            row['compatibility_score'], row['compatibility'] = index_module.compatibility(current, overview)
        except (OSError, DynamicError):
            # The normal cache status pass reports damage per profile.
            return

    def _fixture_bundle(self, cdn: dict) -> Path | None:
        if self.bundle_root is None:
            return None
        candidates = (
            safe_child(self.bundle_root, cdn["device"], cdn["build"], board_component(cdn["hardware"]), cdn["bundle"]),
        )
        for candidate in candidates:
            if candidate.is_dir() and not candidate.is_symlink():
                return candidate
        return None

    @contextmanager
    def display_snapshot(self, rows=(), *, stopped=None, include_settings=True, single_pass=False,
                         local_listing=False):
        """Share successful reads only within one read-only GUI rendering pass.

        The subsequent preparation and installation paths use materialize(),
        which always reopens the bytes and verifies the hashes and signatures.
        No other thread or future view inherits these display records.
        """
        records = _Display()
        token = _inventory.set((self, records))
        pool = None

        def stream(source):
            # Downloads already turned the yielded row into display data.
            # Device recommendations make a second pass and keep their view.
            for row in source:
                try:
                    yield row
                finally:
                    records.clear()

        try:
            if len(rows) < 64 or type(self.cache) is not BundleCache:
                yield stream(rows) if single_pass else iter(rows)
                return

            # Overlap disk latency in large, freshly copied catalogs. Only local
            # immutable reads happen in workers. Keep verification and publication
            # separate: no UI, no network, no device access or callbacks here.
            from concurrent.futures import ThreadPoolExecutor

            def read(row):
                if not row.get("cdn") or (stopped and stopped()):
                    return row, None
                key = str(row.get("path", ""))
                source = self._rows.get(key)
                if source is None:
                    return row, None
                try:
                    # Freeze identities before I/O, including the board. Only a
                    # single provisional row may consume the successful read.
                    identity = _display_identity(source)
                    prepared = identity if single_pass and include_settings and source is row else None
                    plists = {}
                    path = self._cached_bundle(key, strict=True, display=plists if include_settings else None)
                except Exception:
                    # No negative caching. Let the normal foreground lookup
                    # report damage and handle races with external changes.
                    return row, None
                return row, (key, source, path, plists, identity, prepared) if path is not None else None

            def ordered(results):
                for row, hit in results:
                    if hit is not None:
                        key, source, path, plists, identity, prepared = hit
                        if self._rows.get(key) is source:
                            records.remember(key, source, path, plists, identity)
                            records.prefetched = prepared
                    yield row

            # Keep the queue short on a fast volume. When an entire window is
            # blocked on reads we can overlap more disk waits. Don't charge work
            # done by the foreground caller (UI, network, etc.) to local I/O.
            capacity = min(12, max(4, (os.process_cpu_count() or 2) + 2))
            pool = ThreadPoolExecutor(max_workers=capacity, thread_name_prefix="CatalogRead")
            observer = records if local_listing and single_pass and include_settings else None
            listing = ordered(_catalog_reads(pool, read, rows, capacity, observer))
            yield stream(listing) if single_pass else listing
        finally:
            try:
                if pool is not None:
                    pool.shutdown(wait=True, cancel_futures=True)
            finally:
                records.clear()
                _inventory.reset(token)

    def cached_bundle(self, relative: str, *, strict=False) -> Path | None:
        key=str(relative)
        if key not in self._rows:
            if not key.startswith('cdn/'):
                return None
            try:
                # The row can belong to a live, older device selection.
                # Reconstruct only from a validated catalog on disk, never
                # from caller metadata and never over the network.
                self._resolve_virtual(key)
            except (OSError, DynamicError):
                if strict:
                    raise
                return None
        snapshot=_inventory.get()
        if snapshot is None or snapshot[0] is not self:
            return self._cached_bundle(relative,strict=strict)
        entries=snapshot[1]
        source=self._rows.get(key)
        previous=entries.lookup(key, source)
        if previous is not None:
            return previous[1]
        if source is None:
            return None
        identity=_display_identity(source)
        plists={}
        if entries.sample is None:
            found=self._cached_bundle(relative,strict=strict,display=plists)
        else:
            from time import monotonic
            started=monotonic()
            found=self._cached_bundle(relative,strict=strict,display=plists)
            entries.sample=(found is not None,monotonic()-started>=0.003)
        if found is not None and self._rows.get(key) is source:
            entries.remember(key,source,found,plists,identity)
        return found

    def _cached_bundle(self, relative: str, *, strict=False, display=None) -> Path | None:
        """Read a verified entry without network access.

        Display inventories must distinguish damage from a simple cache miss.
        The public lookup keeps the original fallback for preflight consumers.
        """
        profile = self._rows.get(str(relative))
        if profile is None:
            return None
        try:
            index_module.selected_row(profile, str(relative))
        except DynamicError:
            if strict:
                raise
            return None
        cdn = profile.get("cdn")
        if not isinstance(cdn, dict):
            return None
        fixture = self._fixture_bundle(cdn)
        if fixture is not None:
            validate_bundle(fixture, str(profile["identifier"]), str(cdn["version"]))
            return fixture
        # A miss is common for the hundreds of catalog entries. Probe a
        # validated name once. Every positive path still goes through get(),
        # including its full link, digest and Apple-signature checks.
        if type(self.cache) is BundleCache:
            try:
                entry = (self.cache.root / device_component(cdn["device"])
                         / build_component(cdn["build"]) / board_component(cdn["hardware"])
                         / version_component(cdn["version"])
                         / (bundle_component(cdn["bundle"]) + ".entry"))
            except DynamicError:
                pass  # The full validator also handles uncommon Apple file names.
            else:
                if not entry.exists():
                    return None
        try:
            captured = {"display": display} if display is not None and type(self.cache) is BundleCache else {}
            return self.cache.get(str(cdn["device"]), str(cdn["build"]),
                                  str(cdn["version"]), str(cdn["bundle"]),
                                  str(profile["identifier"]), hardware=str(cdn["hardware"]), **captured)
        except OfflineCacheMiss:
            return None
        except IntegrityError:
            if strict:raise
            return None

    def materialize(self, row: dict, *, offline: bool | None = None) -> Path:
        # Preparing a package for a device always starts with a fresh read.
        return self._materialize(row, offline, receipt=None)

    def transfer_for_display(self, row: dict) -> Path:
        """One provisional GUI row, only when an independent batch readback follows.

        Reuse settings from a verified *existing* file for this row. A new
        download, repair or fixture never publishes an existing-file receipt.
        The final disk read and device writes cannot consume this receipt.
        """
        active = _inventory.get()
        receipt = (active[1] if active is not None and active[0] is self
                   and type(self.cache) is BundleCache else None)
        return self._materialize(row, None, receipt=receipt)

    def _materialize(self, row: dict, offline: bool | None, *, receipt: _Display | None) -> Path:
        # A caller may ask for cache-only access, never opt a restricted
        # provider into downloads (including attempts to repair a bad copy).
        local_only = self.offline or bool(offline)
        cdn = row.get("cdn")
        if not isinstance(cdn, dict):
            raise DynamicError("Profile has no dynamic origin")
        indexed = index_module.selected_row(row)
        device = str(cdn["device"])
        build = str(cdn["build"])
        bundle_version = str(cdn["version"])
        bundle = str(cdn["bundle"])
        identifier = str(row["identifier"])
        ios_version = str(cdn.get("index_ios") or cdn.get("ios_version") or "")
        require(ios_version, "Dynamic profile has no exact iOS version")
        if indexed:
            # A row displayed earlier must still name the same package and board.
            current = self.index_for(device, build, str(cdn["hardware"]))
            if current is None or str(current.get("ios")) != ios_version:
                raise IndexError("Индекс изменился. Обновите список пакетов.")
            exact = current["profiles"].get(bundle)
            if (not isinstance(exact, dict) or str(exact.get("version")) != bundle_version
                    or exact.get("identifier") != identifier
                    or exact.get("bundle", bundle) != bundle):
                raise IndexError("Запись пакета изменилась. Обновите список пакетов.")
        if (indexed and current.get("recheck") is True
                and not local_only and self.bundle_root is None):
            self.assess_release(current)
        fixture = self._fixture_bundle(cdn)
        if fixture is not None:
            validate_bundle(fixture, identifier, bundle_version)
            return fixture
        if receipt is not None and receipt.prefetched is not None:
            # Progress only. Index checks above, network fetches, repairs,
            # final disk verification and every device write stay independent.
            key = str(row.get("path", ""))
            found = receipt.lookup(key, row)
            expected, receipt.prefetched = receipt.prefetched, None
            if (found is not None and self._rows.get(key) is row
                    and expected == found[3]):
                return found[1]
            receipt.clear()
        try:
            identity = _display_identity(row) if receipt is not None else None
            view = {}
            display = {"display": view} if receipt is not None else {}
            cached = self.cache.get(device, build, bundle_version, bundle, identifier,
                                    hardware=str(cdn["hardware"]), **display)
            if receipt is not None and view:
                key = str(row.get("path", ""))
                if self._rows.get(key) is row:
                    receipt.remember(key, row, cached, view, identity)
            return cached
        except OfflineCacheMiss:
            if local_only:
                raise
        except IntegrityError:
            # A failed check is not permission to erase a package. A supported
            # newer verifier might read it. Replace it only after a fresh copy
            # has passed the full signature and identity checks.
            if local_only:
                raise
        hardware = str(cdn.get("hardware", ""))
        from .ipsw import ExtractedBundle, fetch_bundle
        if self.fetcher is None:
            self.fetcher = fetch_bundle
        source = self.fetcher(device=device, build=build, version=ios_version,
                              bundle=bundle, identifier=identifier,
                              hardware=hardware,
                              offline=local_only)
        try:
            source_note = (source.receipt_url(device, build, ios_version)
                           if isinstance(source, ExtractedBundle) else "")
            def publish():
                return self.cache.put(
                    Path(source), device, build, bundle_version, bundle, identifier,
                    source_note, hardware=hardware,
                )
            try:
                return publish()
            except SignatureError as failure:
                # A catalog from an older release can predate our checks.
                # Never attempt recovery from a downloaded package's own key.
                from .probe import report
                from tools.build_selector_ipcc import UnrecognizedSigner,SignatureFormatError
                if (self.offline or offline or self.bundle_root is not None or
                        not isinstance(failure.__cause__, (UnrecognizedSigner,SignatureFormatError))):
                    raise
                index=self.index_for(device,build,hardware)
                if (not index or report(index)['state']!='pending'
                        or self.assess_release(index)['state'] not in ('rotated','adapted')):
                    raise
                return publish()
        finally:
            import shutil
            temp_root = Path(source).parent
            if temp_root.name.startswith("cs-cdn-"):
                shutil.rmtree(temp_root, ignore_errors=True)

    def find_update_source_bundle(self, identifier: str, version: str,
                                  overview: dict, *, progress=None) -> Path:
        """Find a verified rollback donor for the reported identity.

        iOS exposes the bundle identifier/version, not a byte digest. Prefer
        unambiguous original packages cached for this exact device and board,
        independent of the iOS release on which they were obtained. Never guess
        between differing contents. If none are cached, retain the previous
        stable release lookup as a fallback.
        """
        from carrier_semantics import bundle_digest
        device = str(overview.get("product", ""))
        hardware = str(overview.get("hardware", ""))
        if not device or not hardware or not overview.get("build"):
            raise DynamicError("Exact device identity is required for update")
        paths = self.cache.find_identities(identifier, version, device=device, hardware=hardware)
        if paths:
            digests = {bundle_digest(path): path for path in paths}
            if len(digests) != 1:
                raise DynamicError(f"Несколько разных подписанных копий {identifier} {version} для этой модели/платы; пакет отката неоднозначен")
            if progress:
                progress(f"Пакет отката {identifier} {version} найден в кеше этой модели и платы")
            return next(iter(digests.values()))
        return self.find_previous_release_bundle(identifier, version, overview, progress=progress)

    def find_previous_release_bundle(self, identifier: str, version: str,
                                     overview: dict, *, progress=None) -> Path:
        """Find the current package in the immediately preceding stable iOS.

        UPDATE is an iOS-upgrade operation, not a history scan.  For a stable
        target this is the preceding stable release; for RC/Beta it is the
        latest stable release before the target.  If the package is absent
        there, the caller leaves that SIM unchanged.
        """
        from .discovery import Discovery, previous_stable
        from .download_retry import check_read, ReadStopped
        from . import index as index_module
        from carrier_semantics import bundle_digest
        device = str(overview.get("product", ""))
        hardware = str(overview.get("hardware", ""))
        current_build = str(overview.get("build", ""))
        current_version = str(overview.get("version", ""))
        if not device or not hardware or not current_build:
            raise DynamicError("Exact device identity is required for update")

        discovery = Discovery()
        records = discovery.records(discovery.load(offline=self.offline), device)
        previous = previous_stable(records, current_build, current_version)
        from .os_labels import os_title
        if previous is None:
            title=os_title(device,current_build,current_version)
            raise DynamicError(f"В истории AppleDB для {device} нет стабильного выпуска до {title}.")
        build = str(previous["build"]); ios = str(previous["version"])
        title=os_title(device,build,ios)
        if progress:
            progress(f"Проверка предыдущего стабильного выпуска {title}")
        data = self.ensure_index(device, build, ios, hardware)
        if data is None:
            raise DynamicError(f"Не найден каталог {title}. Пакет для возврата {identifier} {version} недоступен.")
        rows = index_module.profile_rows(data, overview)
        matches = [row for row in rows
                   if str(row.get("identifier")) == identifier
                   and str(row.get("version")) == version
                   and index_module.exact_score(row.get("compatibility_score"))]
        if not matches:
            raise DynamicError(f"В каталоге {title} для {device} нет пакета {identifier} {version}. Обновление этой SIM не начато.")
        paths = []
        errors = []
        for row in matches:
            try:
                check_read()
                paths.append(self.materialize(row))
            except ReadStopped:
                raise
            except Exception as exc:
                errors.append(f"{type(exc).__name__}: {str(exc)[:160]}")
        if errors:
            raise DynamicError(f"Не удалось полностью проверить пакет {identifier} {version} для {title}. " + "; ".join(errors))
        digests = {bundle_digest(path): path for path in paths}
        if len(digests) != 1:
            raise DynamicError(f"В каталоге {title} есть разные копии {identifier} {version}. " + ", ".join(sorted(digests))[:300])
        return next(iter(digests.values()))

    def _resolve_virtual(self, relative: str) -> dict:
        profile = self._rows.get(str(relative))
        if profile is None:
            parts = str(relative).split("/")
            require(len(parts) == 6 and parts[0] == "cdn",
                    "Invalid dynamic profile path")
            _, device, build, hardware, version, bundle = parts
            data = self.index_for(device, build, hardware)
            if data is None:
                raise IndexError("Dynamic index is unavailable")
            row = data["profiles"].get(bundle)
            if not isinstance(row, dict) or str(row.get("version")) != version:
                raise IndexError("Dynamic profile is not in the index")
            profile = index_module.make_profile(data, bundle, row, {"product": device, "hardware": hardware})
            if profile["path"] != relative:
                raise IndexError("Dynamic profile identity mismatch")
            path = self._index_path(device, build, hardware)
            if path is None:
                raise IndexError("Dynamic index is unavailable")
            profile["cdn"]["index_path"] = str(path)
            self._rows[relative] = profile
        index_module.selected_row(profile, str(relative))
        return profile

    def materialize_virtual(self, relative: str) -> Path:
        return self.materialize(self._resolve_virtual(str(relative)))

    def native_profile(self, line: dict) -> dict | None:
        data = self.index_for(str(line.get("product", "")), str(line.get("build", "")), str(line.get("hardware", "")))
        if data is None:
            return None
        self._check_index(data, str(line["product"]), str(line["build"]), str(line["hardware"]), str(line.get("version", "")))
        profile = index_module.native_profile(data, line, line)
        if profile is not None:
            profile["cdn"]["index_path"] = str(
                self._index_path(data["device"], data["build"], str(line.get("hardware", ""))) or ""
            )
            self._rows[profile["path"]] = profile
        return profile

    def native_version(self, state: dict, identifier: str) -> str | None:
        data = self.index_for(str(state.get("product", "")), str(state.get("build", "")), str(state.get("hardware", "")))
        if data is None:
            return None
        self._check_index(data, str(state["product"]), str(state["build"]), str(state["hardware"]), str(state.get("version", "")))
        return index_module.native_version(data, identifier)
