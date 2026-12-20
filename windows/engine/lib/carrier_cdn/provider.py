"""Dynamic provider: metadata first, original signed bundle only on demand."""

import os
from contextlib import contextmanager
from contextvars import ContextVar
from pathlib import Path

from .tablets import TABLETS, supported_product
from . import index as index_module
from .cache import BundleCache, validate_bundle
from .errors import DynamicError, IndexError, IntegrityError, OfflineCacheMiss, SignatureError
from .paths import cdn_cache_root, cdn_data_root
from .util import (require, safe_child, device_component, build_component, board_component,
                   bundle_component, version_component)
from storage_safety import local_tree


_inventory = ContextVar('catalog_display', default=None)


class _Display:
    """Short-lived receipts for one GUI pass, owned by its foreground thread."""
    def __init__(self):
        self.items = {}
        self.remaining = 24 << 20

    def remember(self, key, source, path, plists):
        size = sum(map(len, plists.values()))
        if size <= self.remaining:
            self.remaining -= size
        else:
            plists = {}
        self.items[key] = (source, path, plists)


def displayed_plists(relative, directory):
    active = _inventory.get()
    if active is not None:
        owner, records = active
        match = records.items.get(relative)
        if match and match[0] is owner._rows.get(relative) and match[1] == directory and match[2]:
            return match[2]
    return None


class DynamicProvider:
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
        self._indexes: dict[tuple[str, str, str], dict] = {}
        self._rows: dict[str, dict] = {}
        self._index_stats = {}

    def _index_path(self, device: str, build: str, hardware: str) -> Path | None:
        device, build, board = device_component(device), build_component(build), board_component(hardware)
        root = self.index_root
        if root.is_file():
            return root if not root.is_symlink() else None
        path = root / f"{device}_{build}_{board}.json"
        return path if path.is_file() and not path.is_symlink() else None

    @staticmethod
    def _check_index(data, device, build, hardware, version=""):
        if (data.get("device") != device or data.get("build") != build
                or data.get("hardware") != board_component(hardware)
                or (version and str(data.get("ios")) != version)):
            raise IndexError("Dynamic index identity (device/build/board/iOS) mismatch")

    @staticmethod
    def _index_stamp(path: Path):
        stat = path.stat()
        return (path, stat.st_dev, stat.st_ino, stat.st_size, stat.st_mtime_ns, stat.st_ctime_ns)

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
        path = self._index_path(device, build, hardware)
        if path is None:
            if key in self._indexes:
                self._expire(key)
            return None
        stamp = self._index_stamp(path)
        if key in self._indexes and self._index_stats.get(key) == stamp:
            return self._indexes[key]
        self._expire(key)
        data = index_module.load_index(path)
        self._check_index(data, device, build, hardware)
        if stamp != self._index_stamp(path):
            raise IndexError("Index changed during reading")
        self._indexes[key] = data
        self._index_stats[key] = stamp
        return data

    def ensure_index(self, device: str, build: str, version: str,
                     hardware: str) -> dict | None:
        if device in TABLETS:
            require(board_component(hardware) == board_component(TABLETS[device][0]), "Wrong iPad hardware")
        require(version and hardware, "Exact iOS version and HardwareModel are required")
        key = (device_component(device), build_component(build), board_component(hardware))
        data = self.index_for(device, build, hardware)
        if data is not None:
            self._check_index(data, device, build, hardware, version)
            return data
        if self.offline:
            return None
        from .ipsw import fetch_index
        from .util import atomic_write_json
        data = fetch_index(device=device, hardware=hardware,
                           build=build, version=version, offline=self.offline)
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

    def needs_review(self, data, *, verify_files=False):
        if not data or self.offline or self.bundle_root is not None:
            return False
        if data.get('recheck') is True or data.get('catalogReview')!=1:
            return bool(data.get('source_url'))
        if verify_files:
            from .probe import report
            from .snapshot import catalog
            # A build newer than the app may have no embedded hashes yet.
            # Repeat the byte-level check after a restart, before a download
            # can claim previously cached content as an original.
            return (report(data)['state']=='pending' and
                    not catalog(data['device'],data['build'],data['hardware']))
        return False

    def assess_release(self, data, *, force=False):
        from .probe import refresh
        from .util import atomic_write_json

        def update_legacy(fresh):
            device,build,board=data['device'],data['build'],data['hardware']
            self._check_index(fresh,device,build,board,str(data['ios']))
            key=(device,build,board_component(board))
            expected=self._index_stats.get(key)
            path=self._index_path(*key)
            # Recheck file identity immediately before publication. A stale
            # reader must not replace a new catalog or a user-supplied fixture.
            require(path and expected and self._indexes.get(key) is data and
                    self._index_stamp(path)==expected and local_tree(path),
                    "Каталог изменился во время проверки.")
            atomic_write_json(path,fresh)
            published=self.index_for(*key)
            require(published==fresh,"Не удалось обновить каталог этой сборки.")
            data.clear()
            data.update(published)

        publish=(update_legacy if data.get('catalogReview')!=1 and
                 not self.index_root.is_file() else None)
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
        return rows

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
    def display_snapshot(self, rows=(), *, stopped=None, include_settings=True):
        """Share successful reads only within one read-only GUI rendering pass.

        The subsequent preparation and installation paths use materialize(),
        which always reopens the bytes and verifies the hashes and signatures.
        No other thread or future view inherits these display records.
        """
        records = _Display()
        token = _inventory.set((self, records))
        pool = None
        try:
            if len(rows) < 64 or type(self.cache) is not BundleCache:
                yield iter(rows)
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
                    plists = {}
                    path = self._cached_bundle(key, strict=True, display=plists if include_settings else None)
                except Exception:
                    # No negative caching. Let the normal foreground lookup
                    # report damage and handle races with external changes.
                    return row, None
                return row, (key, source, path, plists) if path is not None else None

            def ordered(results):
                for row, hit in results:
                    if hit is not None:
                        key, source, path, plists = hit
                        if self._rows.get(key) is source:
                            records.remember(key, source, path, plists)
                    yield row

            pool = ThreadPoolExecutor(max_workers=8, thread_name_prefix="CatalogRead")
            pending = pool.map(read, rows, buffersize=16)
            yield ordered(pending)
        finally:
            try:
                if pool is not None:
                    pool.shutdown(wait=True, cancel_futures=True)
            finally:
                records.items.clear()
                _inventory.reset(token)

    def cached_bundle(self, relative: str, *, strict=False) -> Path | None:
        snapshot=_inventory.get()
        if snapshot is None or snapshot[0] is not self:
            return self._cached_bundle(relative,strict=strict)
        entries=snapshot[1]
        key=str(relative)
        source=self._rows.get(key)
        previous=entries.items.get(key)
        if previous is not None and previous[0] is source:
            return previous[1]
        plists={}
        found=self._cached_bundle(relative,strict=strict,display=plists)
        if found is not None and self._rows.get(key) is source:
            entries.remember(key,source,found,plists)
        return found

    def _cached_bundle(self, relative: str, *, strict=False, display=None) -> Path | None:
        """Read a verified entry without network access.

        Display inventories must distinguish damage from a simple cache miss.
        The public lookup keeps the original fallback for preflight consumers.
        """
        profile = self._rows.get(str(relative))
        if profile is None:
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
        cdn = row.get("cdn")
        if not isinstance(cdn, dict):
            raise DynamicError("Profile has no dynamic origin")
        device = str(cdn["device"])
        build = str(cdn["build"])
        bundle_version = str(cdn["version"])
        bundle = str(cdn["bundle"])
        identifier = str(row["identifier"])
        ios_version = str(cdn.get("index_ios") or cdn.get("ios_version") or "")
        require(ios_version, "Dynamic profile has no exact iOS version")
        if "index_path" in cdn:
            # A row displayed earlier must still name the same package and board.
            current = self.index_for(device, build, str(cdn["hardware"]))
            if current is None or str(current.get("ios")) != ios_version:
                raise IndexError("Индекс изменился. Обновите список пакетов.")
            exact = current["profiles"].get(bundle)
            if (not isinstance(exact, dict) or str(exact.get("version")) != bundle_version
                    or exact.get("identifier") != identifier
                    or exact.get("bundle", bundle) != bundle):
                raise IndexError("Запись пакета изменилась. Обновите список пакетов.")
        if ("index_path" in cdn and current.get("recheck") is True
                and not (self.offline if offline is None else offline) and self.bundle_root is None):
            self.assess_release(current)
        fixture = self._fixture_bundle(cdn)
        if fixture is not None:
            validate_bundle(fixture, identifier, bundle_version)
            return fixture
        try:
            view = {}
            display = {"display": view} if receipt is not None else {}
            cached = self.cache.get(device, build, bundle_version, bundle, identifier,
                                    hardware=str(cdn["hardware"]), **display)
            if receipt is not None and view:
                key = str(row.get("path", ""))
                if self._rows.get(key) is row:
                    receipt.remember(key, row, cached, view)
            return cached
        except OfflineCacheMiss:
            if (self.offline if offline is None else offline):
                raise
        except IntegrityError:
            # A failed check is not permission to erase a package. A supported
            # newer verifier might read it. Replace it only after a fresh copy
            # has passed the full signature and identity checks.
            if (self.offline if offline is None else offline):
                raise
        hardware = str(cdn.get("hardware", ""))
        if self.fetcher is None:
            from .ipsw import fetch_bundle

            self.fetcher = fetch_bundle
        source = self.fetcher(device=device, build=build, version=ios_version,
                              bundle=bundle, identifier=identifier,
                              hardware=hardware,
                              offline=bool(self.offline if offline is None else offline))
        try:
            def publish():
                return self.cache.put(
                    Path(source), device, build, bundle_version, bundle, identifier,
                    str(cdn.get("source_url", "")), hardware=hardware,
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
        from .discovery import Discovery
        from . import index as index_module
        from carrier_semantics import bundle_digest
        device = str(overview.get("product", ""))
        hardware = str(overview.get("hardware", ""))
        current_build = str(overview.get("build", ""))
        current_version = str(overview.get("version", ""))
        if not device or not hardware or not current_build:
            raise DynamicError("Exact device identity is required for update")

        def vt(value):
            return tuple(int(part) for part in str(value).split(".") if part.isdigit())

        target = vt(current_version)
        discovery = Discovery()
        records = discovery.records(discovery.load(offline=self.offline), device)
        stable = [row for row in records
                  if str(row.get("channel")) == "stable"
                  and str(row.get("build")) != current_build
                  and (not target or vt(row.get("version")) < target)]
        from .os_labels import os_title
        if not stable:
            title=os_title(device,current_build,current_version)
            raise DynamicError(f"В истории AppleDB для {device} нет стабильного выпуска до {title}.")
        # Discovery.records is newest-first; this is the immediately preceding
        # stable release for this exact device.
        previous = stable[0]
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
                   and int(row.get("compatibility_score", 0)) >= 400]
        if not matches:
            raise DynamicError(f"В каталоге {title} для {device} нет пакета {identifier} {version}. Обновление этой SIM не начато.")
        paths = []
        errors = []
        for row in matches:
            try:
                paths.append(self.materialize(row))
            except Exception as exc:
                errors.append(f"{type(exc).__name__}: {str(exc)[:160]}")
        if errors:
            raise DynamicError(f"Не удалось полностью проверить пакет {identifier} {version} для {title}. " + "; ".join(errors))
        digests = {bundle_digest(path): path for path in paths}
        if len(digests) != 1:
            raise DynamicError(f"В каталоге {title} есть разные копии {identifier} {version}. " + ", ".join(sorted(digests))[:300])
        return next(iter(digests.values()))

    def materialize_virtual(self, relative: str) -> Path:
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
        return self.materialize(profile)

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
