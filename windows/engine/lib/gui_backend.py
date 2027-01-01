"""Structured GUI adapter for the CarrierSelector 7.0.1 engine.
Only one worker may use an Engine. No CLI output parsing for profile selection.
"""
from __future__ import annotations
import asyncio
import contextlib
from dataclasses import dataclass
from operation_result import WriteResult
from storage_safety import recovery_generation
import os
import re
from pathlib import Path
import shutil
import uuid
from tools.read_phone_carrier_state import device_identity, network_key, profile_name, profile_version, generic_profile
from carrier_cdn.download_retry import ReadStopped, check_read, inventory_stop_signal
from carrier_cdn.index import exact_score, supported_score

from operation_dialog import channel, PLAN_PROMPTS
from threading import RLock


@dataclass(frozen=True)
class Choice:
    identifier: str
    version: str
    path: str


@dataclass(frozen=True)
class OperationOutcome:
    status: str
    message: str


def operation_outcome(operation, code, transcript):
    """Use only the core result for state. Text is diagnostic, never evidence."""
    if code is WriteResult.CANCELLED:
        return OperationOutcome('cancelled', 'Операция отменена. Устройство не изменено.')
    if code is WriteResult.UNCHANGED:
        return OperationOutcome('unchanged', 'Выбранные профили уже активны. Изменений нет.')
    if ((operation == 'RESET' and code is WriteResult.RESET_REPORTED) or
            (operation in ('INSTALL', 'UPDATE', 'ROLLBACK', 'RESTORE') and
             code is WriteResult.PROFILE_REPORTED)):
        return OperationOutcome('reported', 'Получен ответ устройства. Сверяем профили по USB.')
    if code is WriteResult.REJECTED:
        lines = (line.strip() for line in reversed(''.join(transcript).splitlines()))
        reason = next((line for line in lines if line and line != 'Готово.'), '')
        return OperationOutcome('failed', ('Операция не завершена. '+reason) if reason
                                else 'Операция не завершена. Подробности в журнале.')
    return OperationOutcome('unconfirmed', 'Состояние профилей не подтверждено. Перечитайте устройство по USB и сверьте каждую SIM до новой отправки.')


def eligible_for_target(core,target,row):
    """Same decision on USB, in Downloads, and after one disk operation."""
    if generic_profile(row.get('identifier')) or not supported_score(row.get('compatibility_score')):
        return False
    if str(target.get('product','')).startswith('iPad'):
        try:
            core.require_profile_installable(row,target)
        except (core.BuildError,ValueError,TypeError,KeyError):
            return False
    return True


def identity(row):
    return Choice(str(row['identifier']), str(row['version']), str(row['path']))


def active_choices(core, rows, slots):
    """Match the unfiltered catalog. A line cannot identify either of two files."""
    active = {}
    for slot, line in slots.items():
        matches = (identity(row) for row in rows if core.is_active_row(row, line))
        match = next(matches, None)
        if match is not None and next(matches, None) is None:
            active[slot] = match
    return active


def update_disabled(identifier: str, version: str) -> bool:
    return identifier == 'com.apple.Telia_dk' and version in ('62.0', '68.0')


def catalog_observation(core, line, native=None, version=None):
    """Compare USB identifiers to one resolved catalog row, never to local history.

    The catalog describes a mapping for this build, not what installed the active
    package. No local receipt, write permission or reset result follows from it.
    """
    from carrier_cdn.errors import DynamicError
    from carrier_cdn.util import board_component
    result = dict(catalogMatch='unknown', catalogSource='unknown',
                  catalogIdentifier='', catalogVersion='')
    if not isinstance(native, dict) or line.get('conflict'):
        return result
    expected = profile_name(native.get('identifier'))
    if not expected or generic_profile(expected):
        return result
    raw_version = profile_version(native.get('version'))
    if 'cdn' in native:
        # A local copy of a firmware index still describes the firmware, not
        # the user's saved original. Reject stray rows instead of relabelling them.
        meta = native['cdn']
        if not isinstance(meta, dict):
            return result
        try:
            if (not line.get('product') or meta.get('device') != line['product']
                    or not line.get('build') or meta.get('build') != line['build']
                    or meta.get('index_ios') != line.get('version') or not line.get('version')
                    or meta.get('version') != native.get('version')
                    or board_component(meta.get('hardware')) != board_component(line.get('hardware'))):
                return result
        except DynamicError:
            return result
        source = 'firmware'
    elif str(native.get('key', '')).startswith('native-'):
        # carrier_app.native_profile makes these only after _local_native_root
        # established the exact build, model family and board.
        source = 'local'
    else:
        return result
    checked = profile_version(version)
    if checked and checked != raw_version:
        return result
    result.update(catalogSource=source, catalogIdentifier=expected, catalogVersion=checked)
    actual = profile_name(line.get('bundle_identifier'))
    if not actual or generic_profile(actual):
        return result
    if actual != expected:
        result['catalogMatch'] = 'different'
        return result
    live = profile_version(line.get('bundle_version'))
    if not live or not checked:
        result['catalogMatch'] = 'same-id'
        return result
    active, reference = core.version_tuple(live), core.version_tuple(checked)
    result['catalogMatch'] = 'same' if active == reference else 'newer' if active > reference else 'older'
    return result


def firmware_identity(overview):
    return device_identity(overview)


def same_firmware(expected, current):
    identity = firmware_identity(expected)
    return bool(identity and identity == firmware_identity(current))


def slot_map(core, overview):
    out = {}
    for line in overview.get('lines', []):
        slot = str(line.get('slot', ''))
        if slot not in ('kOne', 'kTwo') or slot in out:
            raise core.BuildError('Неоднозначные SIM-слоты; операции запрещены')
        out[slot] = line
    return out


def identified_lines(core,snapshot):
    """Identify a coherent USB reading. Return raw rows to the caller only."""
    if not snapshot:return None
    try:
        owner=firmware_identity(snapshot)
        if not owner:return None
        lines={}
        rows={}
        cards=set()
        for slot,row in slot_map(core,snapshot).items():
            if not core.valid_line(row):
                if row.get('conflict') or row.get('imsi') or row.get('iccid'):return None
                continue
            if any(k in row and row[k] != snapshot.get(k)
                   for k in ('udid','product','hardware','version','build')):
                return None
            if row['iccid'] in cards:return None
            cards.add(row['iccid'])
            line=(core.selector_digest(row),str(row.get('mcc') or ''),str(row.get('mnc') or ''),network_key(row))
            if not all(line):return None
            lines[slot]=line
            rows[slot]=row
        if not lines or len({v[0] for v in lines.values()})!=len(lines):return None
        return owner,lines,rows
    except (AttributeError,TypeError,KeyError,ValueError,core.BuildError):
        return None


_CATALOG_MESSAGES = {
    'Dynamic index identity (device/build/board/iOS) mismatch':
        'каталог не подходит этой модели, плате или версии iOS. Обновите данные устройства и загрузите каталог точной сборки',
    'Damaged cache entry cannot be repaired offline':
        'копия в кеше повреждена. Подключитесь к интернету и загрузите пакет заново',
    'Bundle is not cached': 'пакета нет в кеше. Подключитесь к интернету и загрузите его',
    'Dynamic index is unavailable': 'каталог недоступен. Проверьте соединение и обновите данные устройства',
    'Unsupported dynamic index format': 'формат каталога устарел. Загрузите каталог заново',
    'Dynamic profile is not in the index': 'пакет отсутствует в каталоге этой прошивки. Обновите список пакетов',
    'Dynamic profile identity mismatch': 'данные пакета и каталога расходятся. Обновите список пакетов',
    'Index changed during reading': 'во время чтения каталог изменился. Обновите список пакетов',
    'Index publication failed': 'не удалось сохранить каталог. Проверьте свободное место и доступ к папке данных',
    'Metadata request failed': 'не удалось получить метаданные прошивки. Проверьте подключение к интернету',
    'Apple request failed': 'нет ответа от сервера Apple. Проверьте подключение к интернету',
}


def catalog_message(value):
    """Keep actual backend exceptions intact for decision logic."""
    value = str(value)
    for fragment, replacement in _CATALOG_MESSAGES.items():
        if fragment in value:
            for prefix in ('NetworkError: ', 'IntegrityError: ', 'IndexError: '):
                value = value.replace(prefix + fragment, fragment)
            value = value.replace(fragment, replacement)
    return value


def _local_clock(match):
    """Format just the known retry timestamp. Stored events stay in UTC."""
    from datetime import datetime, timezone
    try:
        stamp = datetime.strptime(match[1], '%Y-%m-%d %H:%M').replace(tzinfo=timezone.utc)
        return stamp.astimezone().strftime('%d.%m.%Y %H:%M') + ' по времени компьютера'
    except (ValueError, OverflowError, OSError):
        return match[0]


def gui_message(value):
    """Translate console navigation in display text only. Keep command tokens intact."""
    actions = {'3': '«Восстановление → Сбросить привязку»',
               '4': '«Профили → Обновить» (F5)',
               '7': '«Восстановление → Вернуть исходный профиль»'}
    value = catalog_message(value).replace('ответьте Q', 'нажмите «Отмена»')
    value = value.replace('Пункт 4 только читает телефон и показывает профили: он ничего не записывает и запрет не снимает.',
                          'В разделе «Профили» клавиша F5 перечитывает данные без записи на устройство. Ограничение сохраняется.')
    value = value.replace(' (повтор RETRY)', ' повторно')
    value = re.sub(r'\bпунктом\s+([347])\b', lambda m: 'через ' + actions[m[1]], value, flags=re.IGNORECASE)
    value = re.sub(r'\bпункт(?:а|е|у)?\s+([347])\b', lambda m: actions[m[1]], value, flags=re.IGNORECASE)
    return re.sub(r'(?<!\d)(\d{4}-\d{2}-\d{2} \d{2}:\d{2}) UTC\b', _local_clock, value)


def _version_parts(row):
    return tuple(int(x) for x in re.findall(r'(?<=\.)\d+|^\d+', str(row['version'])))


def _latest_profiles(rows):
    """Build once per snapshot rather than scanning the catalog per SIM/row."""
    latest = {}
    for item in rows:
        try:
            key = str(item['identifier'])
            latest[key] = max(latest.get(key, ()), _version_parts(item))
        except (ValueError, KeyError, TypeError):
            continue
    return latest


def older_note(row, rows, latest=None):
    if latest is None:
        latest = _latest_profiles(rows)
    try:
        older = latest.get(str(row['identifier']), ()) > _version_parts(row)
    except (ValueError, KeyError, TypeError):
        older = False
    if not (older or row.get('legacy')):
        return ''
    curated = not row.get('cdn') and bool(row.get('key')) and not str(row['key']).startswith('catalog-')
    return 'Проверенная старая версия' if row.get('tested') is True or (curated and 'tested' not in row) else 'Старая версия'


class BatchSourceProblem(ValueError):
    """The firmware reader itself failed. Do not retry it for every operator."""


class BatchBundleFetcher:
    """One exact firmware, one reader at a time; original validation is unchanged.

    Scoped to a bulk download under the existing operation lock. Each cache put
    still verifies the Apple signature and hashes independently. No cross-board
    reader reuse, background network task or increase of the transfer budget.
    """
    def __init__(self, target):
        from carrier_cdn.util import board_component
        self.key = (target['product'], target['build'], target['version'], board_component(target['hardware']))
        self.urls = None
        self.from_survey = False
        self.image = None
        self.remote = None
        self.url = None
        self._reader = contextlib.ExitStack()

    def close(self):
        self.image = self.remote = self.url = None
        self._reader.close()

    def __call__(self, *, device, build, version, bundle, identifier, hardware, offline=False):
        from carrier_cdn import ipsw
        from carrier_cdn.util import board_component, require
        require(not offline, 'Bundle is not cached and network is disabled')
        require((device, build, version, board_component(hardware)) == self.key,
                'Batch firmware identity mismatch')
        from urllib.error import HTTPError
        def locate(*,survey):
            try:
                reply=ipsw.Discovery().find(device,build,version,offline=False,
                    package_hardware=hardware if survey else None)
                self.from_survey=reply.get('surveyed') is True
                return tuple(reply['urls'])
            except (ipsw.ReadStopped,ipsw.FirmwareUnavailable):
                raise
            except (OSError,ValueError) as exc:
                ipsw.check_bundle_failure(exc)
                raise BatchSourceProblem(str(exc)) from exc
        if self.urls is None:
            self.urls=locate(survey=True)
        urls = list(self.urls)
        if self.url in urls:
            urls.remove(self.url)
            urls.insert(0, self.url)
        for url in urls:
            reused = self.image is not None and self.url == url
            for attempt in range(2 if reused else 1):
                directory = None
                opening = self.image is None or self.url != url
                try:
                    if opening:
                        self.close()
                        from carrier_cdn.origin import apple_image
                        self.image, self.remote = self._reader.enter_context(
                            apple_image(url, device, hardware, build, version))
                        self.url = url
                    opening=False
                    directory = ipsw.staging_directory(bundle)
                    # extract_bundle retains the original path, file-size and
                    # authenticated AEA/APFS checks.
                    path = self.image.extract_bundle(bundle, directory / bundle)
                    return ipsw.ExtractedBundle(path, url)
                except Exception as exc:
                    if directory is not None:
                        shutil.rmtree(directory, ignore_errors=True)
                    self.close()
                    if isinstance(exc,HTTPError):exc.close()
                    ipsw.check_bundle_failure(exc)
                    if (opening and self.from_survey and isinstance(exc,HTTPError)
                            and exc.code in (404,410) and exc.geturl()==url):
                        # Only a missing historical file permits one fresh
                        # lookup. Never retry a signature, identity or TLS error.
                        self.from_survey=False
                        self.urls=tuple(x for x in locate(survey=False) if x!=url)
                        if self.urls:
                            urls.extend(self.urls)
                            break
                    if isinstance(exc, ipsw.FirmwareUnavailable) and url == urls[-1]:
                        raise
                    if opening and url == urls[-1]:
                        raise BatchSourceProblem(str(exc)) from exc
                    # A batch may use its per-reader transfer budget. Reopen a
                    # fresh verified image, without increasing the budget.
                    if not (reused and attempt == 0 and isinstance(exc, ipsw.TransferLimit)):
                        if url == urls[-1]:
                            raise ipsw.PackageReadError() from exc
                        break
        raise BatchSourceProblem('Для этой сборки нет доступного архива Apple.')


@contextlib.contextmanager
def batch_bundle_fetcher(provider, target):
    from carrier_cdn.provider import DynamicProvider
    from carrier_cdn.ipsw import fetch_bundle
    if not isinstance(provider, DynamicProvider) or provider.offline or (provider.fetcher is not None and provider.fetcher is not fetch_bundle):
        yield
        return
    original = provider.fetcher
    batch = BatchBundleFetcher(target)
    provider.fetcher = batch
    try:
        yield
    finally:
        provider.fetcher = original
        batch.close()


class Engine:
    def __init__(self, core=None):
        if core is None:
            import carrier_app as core
        self.core = core
        self.catalog = core.load_catalog()
        self.snapshot = None
        self.last_read_usb_id = None
        self.rows = []
        self.dynamic_rows = []
        self._catalog_warning = ''
        self.emit = lambda text: None
        self.ask = lambda prompt, transcript, **kw: False
        self.transcript = []
        self.confirm_targets = None
        self._session = RLock()

    @contextlib.contextmanager
    def callbacks(self, emit, ask):
        c = self.core
        if not self._session.acquire(blocking=False):
            raise c.BuildError("Сеанс уже занят другой операцией.")
        prior = self.emit, self.ask, self.transcript
        transcript = []

        def output(text):
            value = gui_message(c.scrub(text))
            transcript.append(value)
            emit(value)

        def confirm(action):
            if type(action) is not str or action not in PLAN_PROMPTS:
                raise c.BuildError('Неизвестное подтверждение ядра. Действие остановлено.')
            return ask(action, ''.join(transcript)[-12000:])

        try:
            self.emit, self.ask, self.transcript = emit, ask, transcript
            with channel(output, confirm):
                yield
        finally:
            self.emit, self.ask, self.transcript = prior
            self._session.release()

    def read(self):
        overview = asyncio.run(self.core.read_states())
        self.core.require_model(overview, read_only=True)
        if not firmware_identity(overview):
            raise self.core.BuildError('Не удалось определить устройство и версию системы по USB.')
        slot_map(self.core, overview)
        return overview

    def _checked_snapshot(self):
        if self.snapshot is None:
            raise self.core.BuildError('Сначала прочитайте данные устройства')
        now = self.read()
        if not same_firmware(self.snapshot, now):
            raise self.core.BuildError('Устройство или прошивка изменились. Обновите список')
        old, fresh = slot_map(self.core, self.snapshot), slot_map(self.core, now)
        for slot in old.keys() | fresh.keys():
            if slot not in old or slot not in fresh:
                raise self.core.BuildError('Состав SIM изменился. Обновите список')
            if self.core.valid_line(old[slot]) != self.core.valid_line(fresh[slot]):
                raise self.core.BuildError('Доступность SIM изменилась. Обновите список')
            if self.core.valid_line(old[slot]) and self.core.selector_digest(old[slot]) != self.core.selector_digest(fresh[slot]):
                raise self.core.BuildError('SIM изменилась. Обновите список')
            if (network_key(old[slot]) != network_key(fresh[slot]) or
                    any(old[slot].get(k) != fresh[slot].get(k) for k in ('bundle_identifier','bundle_version','mcc','mnc'))):
                raise self.core.BuildError('Текущий профиль или оператор изменился. Обновите список')
        return now

    def _read_for_plan(self):
        # A standalone inventory has no visible state to compare against.
        # In a session, reconfirm all visible slots before downloading files
        # or offering recovery actions, including a line outside the plan.
        return self._checked_snapshot() if self.snapshot is not None else self.read()

    def view_identity(self):
        """Opaque in-memory continuity guard for a manual refresh, never persisted.

        The write path still re-reads the phone independently. Ambiguous or
        incomplete identities must not retain a previous operator's choices.
        """
        if not self.snapshot:
            return None
        try:
            import hashlib
            owner=firmware_identity(self.snapshot)
            slots=slot_map(self.core,self.snapshot)
            if not owner or not slots:
                return None
            lines=[]
            for key,line in sorted(slots.items()):
                if not self.core.valid_line(line):
                    return None
                values=tuple(str(line.get(name) or '') for name in
                             ('bundle_identifier','bundle_version','mcc','mnc'))
                if not all(values):
                    return None
                digest=self.core.selector_digest(line)
                if not digest:
                    return None
                lines.append((key,digest,values,network_key(line)))
            return hashlib.sha256(repr((owner,lines)).encode('utf-8')).digest()
        except (ValueError,TypeError,KeyError,AttributeError,self.core.BuildError):
            return None

    def _profiles(self, overview):
        return self.profile_inventory(overview)[0]

    def profile_inventory(self, overview, *, strict=False):
        c = self.core
        c.require_model(overview)
        family = c.matching_family(self.catalog, overview)
        return c.profile_inventory(self.catalog, family, overview, strict=strict)

    def refresh(self):
        self._catalog_warning = ''
        self.last_read_usb_id = None
        self.snapshot = None
        self.rows = []
        self.dynamic_rows = []
        with self.core.device_operation_lock():
            self.emit('Чтение данных устройства и SIM…\n')
            overview = self.read()
            self.last_read_usb_id = str(overview['udid'])
            self.core.log_overview(overview)
            try:
                check_read()
                return self._refresh_catalog(overview)
            except ReadStopped:
                self.snapshot = None; self.rows = []; self.dynamic_rows = []
                raise
            except Exception as exc:
                from carrier_cdn.integration import catalog_notice
                self.snapshot = None; self.rows = []; self.dynamic_rows = []
                self._catalog_warning = str(catalog_notice(exc))
                self.emit(self._catalog_warning+'\n')
                view = self.device_view(overview, self._catalog_warning)
                observed = identified_lines(self.core, overview)
                # Retain neither the raw observation nor the ability to write.
                view['observed_slots'] = tuple(observed[1]) if observed else ()
                return view

    def _refresh_catalog(self, overview):
        from carrier_cdn.os_labels import os_title
        self.emit(f"Получение каталога для {os_title(overview['product'],overview['build'],overview['version'])}…\n")
        profiles, raw = self.profile_inventory(overview)
        cdn = self.core._cdn_integration()
        self._catalog_warning = str(cdn.last_error() or '') if cdn is not None else ''
        if (not raw and not self._catalog_warning and cdn is not None and cdn.enabled()
                and getattr(cdn.provider(),'offline',False) is True):
            self._catalog_warning = 'Автономный режим. Для этой модели и версии системы на компьютере нет каталога.'
        if raw and cdn is not None and cdn.enabled() and cdn.last_error() is None:
            provider = cdn.provider()
            if hasattr(provider,'assess_release') and not provider.offline:
                catalog=provider.index_for(overview['product'],overview['build'],overview['hardware'])
                if catalog and hasattr(provider,'needs_review') and provider.needs_review(catalog):
                    provider.assess_release(catalog)
                    # The review can replace metadata even when the number
                    # of bundles is unchanged. Reconcile both views together.
                    profiles, raw = self.profile_inventory(overview, strict=True)
        self.dynamic_rows = raw
        self.rows = [p for p in self.core.offered_profiles(profiles) if eligible_for_target(self.core,overview,p)]
        self.snapshot = overview
        try:
            self.emit('Проверка кеша и рекомендаций для обнаруженных SIM…\n')
            return self.view()
        except Exception:
            self.snapshot = None; self.rows = []; self.dynamic_rows = []
            raise

    def cache_status(self, row):
        if not isinstance(row.get('cdn'), dict):
            return 'В комплекте'
        provider = self.core._cdn_integration().provider()
        try:
            from carrier_cdn.provider import DynamicProvider
            path=str(row['path'])
            found=(provider.cached_bundle(path,strict=True) if isinstance(provider,DynamicProvider)
                   else provider.cached_bundle(path))
            return 'Проверен' if found is not None else 'Не загружен'
        except Exception as exc:
            self.emit('Кеш: '+self.core.scrub(exc)+'\n')
            return 'Ошибка проверки'

    def device_view(self, overview, warning=''):
        c = self.core
        lines = {}
        slots = slot_map(c, overview)
        for slot, line in slots.items():
            kind = str(line.get('sim_type') or line.get('kind') or '').strip().casefold()
            form = {'physical': 'SIM', 'psim': 'SIM', 'sim': 'SIM', 'esim': 'eSIM', 'embedded': 'eSIM'}.get(kind, '')
            name = None if line.get('conflict') else c.operator_name(line)
            if not name and not line.get('conflict') and line.get('mcc') and line.get('mnc'):
                name = f"{line['mcc']}-{line['mnc']}"
            lines[slot] = {
                'kind': form,
                'operator': name or 'Оператор не определён',
                'profile': c.carrier_name(line), 'version': str(line.get('bundle_version','')),
                'mcc': str(line.get('mcc','')), 'mnc': str(line.get('mnc','')),
                'usable': c.valid_line(line), 'status': c.line_status(line),
                'baselineState': 'unchecked',
                **catalog_observation(c, line),
            }
        return {'device':{k:str(overview.get(k,'')) for k in ('product','hardware','version','build')},
                'lines':lines, 'rows':[], 'cache_summary':None, 'warning':warning,
                'catalog_ready':False}

    def view(self):
        if self.snapshot is None:
            raise self.core.BuildError('Нет актуальных данных устройства')
        # Clear lookups before recommendations too. A successful download
        # can turn an earlier negative result into verified settings.
        clear=getattr(getattr(self.core,'bundle_settings',None),'cache_clear',None)
        if callable(clear):clear()
        try:
            check_read()
            if self.dynamic_rows:
                from carrier_cdn.provider import DynamicProvider
                provider=self.core._cdn_integration().provider()
                if isinstance(provider,DynamicProvider):
                    with provider.display_snapshot(self.dynamic_rows, stopped=inventory_stop_signal()) as inventory:
                        return self._compose_view(inventory)
            return self._compose_view()
        finally:
            if callable(clear):clear()

    def _compose_view(self, inventory=None):
        c = self.core
        overview = self.snapshot
        base = self.device_view(overview)
        slots = slot_map(c, overview)
        lines = base['lines']
        tablet = str(overview['product']).startswith('iPad')
        warning = self._catalog_warning
        restriction = ''
        if tablet and self.dynamic_rows and not self.rows and not warning:
            restriction = 'tablet-compatibility'
            warning = ('В этом каталоге нет профилей с подтверждённой совместимостью для вашего iPad. '
                       'Посмотреть все пакеты можно в «Загрузках».')
        for slot, line in slots.items():
            if not lines[slot]['usable']:
                continue
            lines[slot]['native_profile'] = 'Не определён (нет данных каталога)'
            # A saved original is evidence about the previous state, not the
            # native profile of the currently installed firmware.
            try:
                load = getattr(c, 'load_baseline', None)
                original = load(line) if load else None
                if original:
                    lines[slot]['baseline_profile'] = (str(original['bundle_identifier']).removeprefix('com.apple.')+' '+str(original['bundle_version']))
                    lines[slot]['baselineState'] = ('incomplete' if generic_profile(original['bundle_identifier'])
                                                    else 'saved')
                elif load:
                    lines[slot]['baselineState'] = 'missing'
                if tablet:
                    source = c.exact_profile(self.rows, original or line)
                    if len(slots) != 1:
                        lines[slot].update(usable=False, status='Нужна одна активная SIM.')
                    elif source is None:
                        lines[slot].update(usable=False, status='Нет точного исходного пакета для возврата.')
                        if self.dynamic_rows and not warning:
                            restriction = 'tablet-return'
                            warning = ('Для этого iPad нет подходящей версии исходного профиля для возврата. '
                                       'В «Загрузках» можно изучить пакеты без записи на устройство.')
            except Exception as exc:
                if lines[slot]['baselineState'] == 'unchecked':
                    lines[slot]['baselineState'] = 'unreadable'
                if str(overview['product']).startswith('iPad'):
                    lines[slot].update(usable=False, status='Не удалось проверить исходный пакет.')
                self.emit('Исходный профиль: '+c.scrub(exc)+'\n')
            try:
                native = c.native_profile(self.catalog, line)
                if native is not None:
                    identifier = str(native['identifier'])
                    version = c.native_firmware_version(line, identifier)
                    comparison = catalog_observation(c, line, native, version)
                    lines[slot].update(comparison)
                    if comparison['catalogIdentifier']:
                        value = comparison['catalogVersion']
                        lines[slot]['native_profile'] = identifier.removeprefix('com.apple.') + (' ' + value + ' или новее' if value else ' (версия не определена)')
            except Exception as exc:
                self.emit('Штатный профиль: '+c.scrub(exc)+'\n')
        # Prime the per-render snapshot before computing profile recommendations.
        statuses = {}
        for r in (self.dynamic_rows if inventory is None else inventory):
            check_read()
            statuses[identity(r)] = self.cache_status(r)
        check_read()
        rec = {slot: {identity(row): note for row,note in c.recommended_rows(self.rows, line)} if lines[slot]['usable'] else {} for slot,line in slots.items()}
        display = []
        from profile_info import describe
        load = getattr(c, 'bundle_settings', None)
        snapshot=getattr(c,'profile_snapshot',None)
        board = re.sub('AP$', '', str(overview.get('hardware', '')), flags=re.I)
        cache_summary = self.count_cache(statuses.values()) if self.dynamic_rows else None
        latest = _latest_profiles(self.rows)
        active = active_choices(c, self.rows, slots)
        for row in self.rows:
            check_read()
            key = identity(row)
            notes = {}
            file_notes = {}
            note = older_note(row, self.rows, latest)
            cache = statuses[key] if key in statuses else self.cache_status(row)
            for slot,line in slots.items():
                text = []
                if key in rec[slot]: text.append('★ '+str(rec[slot][key]))
                if active.get(slot) == key: text.append('Активен')
                if note: text.append(note)
                if row.get('compatibility'): text.append(str(row['compatibility']))
                if cache in ('Проверен', 'В комплекте') and c.valid_line(line):
                    try:
                        details=c.profile_warnings(row,line,catalogue=True,tablet=tablet)
                        if details:file_notes[slot]=' · '.join(details)
                    except Exception as exc:
                        file_notes[slot]='Не удалось проверить предупреждения по этому файлу.'
                        self.emit(c.scrub(exc)+'\n')
                notes[slot] = ' · '.join(text)
            identifier = str(row['identifier']).removeprefix('com.apple.')
            region = identifier.rsplit('_', 1)[-1].upper() if '_' in identifier else '—'
            info = ()
            evidence=international=None
            if cache in ('Проверен', 'В комплекте') and callable(load):
                try:
                    if callable(snapshot):
                        raw,evidence=snapshot(str(row['path']),board)
                    else:
                        raw=load(str(row['path']),board)
                    info = describe(raw)
                    if isinstance(raw,dict) and type(raw.get("GlobalMVNO")) is bool:
                        international=raw["GlobalMVNO"]
                except (OSError,ValueError,TypeError,KeyError,AttributeError,RecursionError) as exc:
                    self.emit('Не удалось прочитать параметры профиля: '+c.scrub(exc)+'\n')
            display.append({'info':info,'choice':key,'label':str(row['label']),'identifier':identifier,'country':region,'version':key.version,
                            'compatibility':str(row.get('compatibility') or ''),
                            'globalFlag':international,'deviceEvidence':evidence,
                            'cache':cache,'notes':notes,'fileNotes':file_notes,
                            'recommended':tuple(s for s in rec if key in rec[s])})
        # A non-selectable entry (e.g. Unknown) still belongs in Downloads.
        # Reuse the status from this exact pass. Don't reopen hundreds of
        # packages or expand the set of action choices. Tablets already have
        # a separate full catalog path that checks the board-specific files.
        offered = {r['choice'] for r in display}
        extra = [] if tablet else [(r,statuses[identity(r)]) for r in self.dynamic_rows
                                  if identity(r) not in offered]
        return dict(base, rows=display, download_only=extra, cache_summary=cache_summary,
                    restriction=restriction, warning=warning, catalog_ready=True)

    def _selected(self, now, slots):
        mapped = slot_map(self.core, now)
        selected = []
        for slot in slots:
            line = mapped.get(slot)
            if line is None or not self.core.valid_line(line):
                raise self.core.BuildError('Выбранная SIM недоступна')
            selected.append(line)
        if not selected:
            raise self.core.BuildError('Не выбрана ни одна SIM')
        return selected

    def _read_recovery_point(self, line, *, pending):
        """Absence is explicit. Never fall through on incomplete state."""
        c = self.core
        read = c.pending_recovery_bundle_state if pending else c.recovery_bundle_state
        state, record, reason = read(line)
        if state == 'absent' and record is None and reason == '':
            return None
        label = 'Незавершённая копия' if pending else 'Предыдущая копия'
        if state == 'damaged':
            raise c.BuildError(f'{label} для возврата повреждена ({reason}). Сохраните папку Data и проверьте восстановление.')
        if state != 'valid' or not isinstance(record, dict) or not record or reason != '':
            raise c.BuildError('Не удалось прочитать данные для возврата. Проверьте папку Data.')
        return record

    def _rollback_point(self, line):
        """An interrupted update has priority over the last committed point."""
        pending = self._read_recovery_point(line, pending=True)
        if pending is not None:
            return pending, True
        return self._read_recovery_point(line, pending=False), False

    def _checked_update_points(self,line,overview):
        """A damaged active copy cannot be archived at commit. Stop before USB."""
        c=self.core
        previous=pending=None
        for is_pending in (False, True):
            record = self._read_recovery_point(line, pending=is_pending)
            if record is None:
                continue
            label = 'Незавершённая копия' if is_pending else 'Предыдущая копия'
            if issue := self._point_owner_issue(c,record,overview):
                raise c.BuildError(f'{label}. {issue}')
            if is_pending:
                pending=record
            else:
                previous=record
        return recovery_generation(previous),pending

    def _check_update_pair(self,pending,identifier,version,digest,profile):
        if not pending:
            return
        target=pending.get('target')
        if (pending.get('digest')!=digest or pending.get('identifier')!=identifier or pending.get('version')!=version
                or isinstance(target,dict) and (
                    any(target.get(key)!=profile.get(key) for key in ('identifier','version'))
                    or 'digest' in target and target['digest']!=profile.get('package_digest'))):
            raise self.core.BuildError('Сохранилась копия для другого обновления. Откройте «Восстановление» и проверьте вариант отката.')
        if not isinstance(target,dict):
            raise self.core.BuildError('Старая копия для возврата сохранена, но цель обновления неизвестна. Сначала проверьте откат в разделе «Восстановление».')

    def update_binding_plan(self):
        """Propose newer signed profiles, with a verified rollback donor.

        Semantic differences are informational; technical verification and
        recovery availability remain mandatory. The phone does not expose a
        digest of its installed bundle, so never claim a byte-for-byte match
        against the phone itself.
        """
        from carrier_cdn import integration
        from carrier_cdn.cache import validate_bundle
        from carrier_cdn.util import board_component
        from carrier_semantics import bundle_digest, compare_bundles
        c = self.core
        with c.device_operation_lock():
            overview = self._read_for_plan()
            updates, blockers, no_update = [], [], []
            check_read()
            def report(line, result, reason):
                text = f"{c.slot_label(line.get('slot'))}: {reason}"
                if result == 'blocked': blockers.append(text)
                elif result == 'unchanged': no_update.append(text)
                self.emit(text + '\n')
                # Preserve the reason in the ordinary disk journal as well.
                logger = getattr(c, 'log', None)
                if logger:
                    logger('update_check', slot=str(line.get('slot', '')), result=result,
                           identifier=str(line.get('bundle_identifier', '')),
                           version=str(line.get('bundle_version', '')), reason=text)
            try:
                c.require_supported_ios(overview)
                provider = integration.provider()
                # Raw exact-build rows retain variants which profiles_for()
                # may deduplicate. Do not silently use a stale/static index.
                all_rows = provider.profiles(overview)
                if not all_rows:
                    raise c.BuildError('нет проверенного индекса пакетов текущей сборки iOS')
                board = board_component(overview['hardware'])
            except ReadStopped:
                raise
            except Exception as exc:
                for line in slot_map(c, overview).values():
                    report(line, 'blocked', c.explain_error(exc))
                if not blockers: blockers.append(c.explain_error(exc))
                return {'updates': [], 'blockers': blockers, 'no_update': []}
            lines = slot_map(c, overview)
            if not lines:
                blockers.append('Не обнаружено SIM для проверки обновлений')
            for line in lines.values():
                check_read()
                identifier = str(line.get('bundle_identifier', ''))
                version = str(line.get('bundle_version', ''))
                name = identifier.removeprefix('com.apple.')
                if not c.valid_line(line):
                    report(line, 'blocked', 'SIM недоступна'); continue
                if not identifier or not version:
                    report(line, 'blocked', 'текущая привязка не определена'); continue
                # An unfinished previous send/RESET must never be reported as
                # "no update needed", even when the phone shows the native
                # profile right now.
                try:
                    c.refuse_unresolved_attempt(line, 'обновление')
                except ReadStopped:
                    raise
                except Exception as exc:
                    report(line, 'blocked', c.explain_error(exc)); continue
                try:
                    previous_key,pending_record=self._checked_update_points(line,overview)
                    native = c.native_profile(self.catalog, line)
                    if (native is not None and str(native.get('identifier')) == identifier
                            and str(native.get('version')) == version):
                        report(line, 'unchanged', 'имя и версия совпадают с каталогом. Происхождение профиля не подтверждено. Обновление пропущено.'); continue
                    if update_disabled(identifier, version):
                        report(line, 'blocked', 'Telia_dk — UPDATE отключён; исторический донорский пакет сохраняется намеренно'); continue
                    candidates = [row for row in all_rows
                                  if str(row.get('identifier')) == identifier
                                  and exact_score(row.get('compatibility_score'))
                                  and isinstance(row.get('cdn'), dict)
                                  and str(row['cdn'].get('device')) == str(overview['product'])
                                  and board_component(row['cdn'].get('hardware', '')) == board
                                  and str(row['cdn'].get('build')) == str(overview['build'])]
                    if not candidates:
                        report(line, 'blocked', f'для {name} нет пакета точной модели/платы/сборки'); continue
                    # Ordering ignores trailing zeroes. A receipt, on the other
                    # hand, identifies an exact string, including those zeroes.
                    versions={profile_version(row.get('version')) for row in candidates}
                    if '' in versions or not profile_version(version):
                        report(line,'blocked','не удалось определить точную версию пакета'); continue
                    ranked={text:c.version_tuple(text) for text in versions}
                    best=max(ranked.values())
                    current_rank=c.version_tuple(version)
                    if best < current_rank:
                        report(line, 'blocked', 'в каталоге есть только более старые пакеты'); continue
                    if best == current_rank:
                        report(line, 'unchanged', f'{name} {version}: номер версии актуален'); continue
                    exact=[text for text,rank in ranked.items() if rank==best]
                    if len(exact)!=1:
                        report(line,'blocked',f'{name} · у новой версии несколько обозначений. Автоматический выбор невозможен.'); continue
                    cversion=exact[0]
                    # A clean installation is eligible. Read only on preview.
                    needs_original = c.load_baseline(line) is None
                    line_with_device = dict(line, product=overview['product'], hardware=overview['hardware'],
                                            version=overview['version'], build=overview['build'])
                    verified = []
                    for row in candidates:
                        check_read()
                        if str(row.get('version')) != cversion: continue
                        self.emit(f"Скачивание и проверка варианта {row.get('label', cversion)}\n")
                        path = provider.materialize(row)
                        check_read()
                        validate_bundle(path, identifier, cversion)
                        c.require_suitable(row, line_with_device)
                        verified.append((bundle_digest(path), row, path))
                    candidate_digests = {digest: (row, path) for digest, row, path in verified}
                    if len(candidate_digests) != 1:
                        report(line, 'blocked', f'несколько разных вариантов {name} {cversion}; новый пакет неоднозначен'); continue
                    candidate_digest, (candidate, cdir) = next(iter(candidate_digests.items()))
                    c.refuse_unresolved_attempt(line_with_device, candidate.get('label'))
                    current = provider.find_update_source_bundle(identifier, version, overview,
                                                              progress=lambda text: self.emit(text+'\n'))
                    check_read()
                    validate_bundle(current, identifier, version)
                    if not supported_score(c.profile_compatibility(current, line_with_device)[0]):
                        raise c.BuildError('Не подтверждена совместимость пакета для отката с этим устройством.')
                    current_digest = bundle_digest(current)
                    candidate = dict(candidate, package_digest=candidate_digest, source_digest=current_digest)
                    self._check_update_pair(pending_record,identifier,version,current_digest,candidate)
                    # No semantic gate: the user decides whether the changes
                    # in APN/IMS/etc. are acceptable. A comparison failure
                    # also cannot prove functional incompatibility.
                    try:
                        comparison = compare_bundles(current, cdir, board)
                        changes = list(comparison.get('changes', []))
                        changes += ['Предупреждение: ' + text for text in comparison.get('blockers', [])]
                    except ReadStopped:
                        raise
                    except Exception as exc:
                        changes = ['Не удалось сравнить функциональные настройки: ' + c.explain_error(exc)]
                    if needs_original:
                        changes.insert(0, 'Для этой SIM ещё нет записи об исходном профиле. '
                                       'После подтверждения программа сохранит данные для возврата до записи на iPhone. '
                                       'Текущий профиль может отличаться от заводского.')
                    updates.append({'slot': line.get('slot'), 'line': line, 'profile': candidate,
                                    'current': current, 'candidate': cdir, 'current_digest': current_digest,
                                    'candidate_digest': candidate_digest, 'version': cversion, 'changes': changes,
                                    'previous_key': previous_key, 'same_version_content_change': False})
                    report(line, 'available', f'{name} {version} → {cversion}; подписанный пакет отката найден; функциональность не гарантируется')
                except ReadStopped:
                    raise
                except Exception as exc:
                    report(line, 'blocked', f'{name} {version}: {c.explain_error(exc)}')
            warnings = []
            if updates:
                warnings.append('Обновление на ваш страх и риск. Возможны изменения интернета, звонков, VoLTE, VoWiFi, SMS и USSD. iOS может отказать в установке или откате. iPhone сообщает название и версию, но не хеш установленного пакета.')
            if any('beta' in str(item.get('profile', {}).get('channel', '')).casefold() for item in updates):
                warnings.append('Beta-пакет: технические проверки пройдены, но канал экспериментальный')
            return {'updates': updates, 'blockers': blockers, 'no_update': no_update, 'warnings': warnings,
                    'overview': {key: overview.get(key) for key in ('udid','product','hardware','version','build')}}

    def _discard_unwritten(self,created):
        """Only for points created here, before any device write was attempted."""
        c=self.core
        failures=[]
        for line,point in created:
            try:
                c.discard_recovery_pending(line,expected=point)
            except Exception:
                failures.append(c.slot_label(line.get('slot')))
        if not failures:return ''
        message=(', '.join(failures)+' — не удалось завершить очистку временных копий. '
                 'Запись на устройство не началась. Проверьте раздел «Восстановление».')
        # A closed UI channel must not obscure the preparation error either.
        with contextlib.suppress(Exception):
            self.emit(message+'\n')
        return message

    def update_binding_apply(self, plan):
        """Prepare forward and rollback packages before any device write."""
        from carrier_cdn.cache import validate_bundle
        from carrier_semantics import bundle_digest
        c = self.core
        if not plan.get('updates'):
            raise c.BuildError('План обновления не подтверждён: нет доступных обновлений')
        expected = plan.get('overview') or {}
        with c.device_operation_lock():
            now = self.read()
            if not same_firmware(expected, now):
                raise c.BuildError('Устройство или прошивка изменились после проверки; обновление не начато')
            current_slots = slot_map(c, now)
            chosen, selected, before_bindings = [], {}, {}
            previous_keys={}
            for item in plan['updates']:
                old = item.get('line') or {}
                slot = item.get('slot')
                current_line = current_slots.get(slot)
                if (slot in selected or current_line is None or not c.valid_line(current_line)
                        or network_key(current_line) != network_key(old)
                        or any(str(current_line.get(k)) != str(old.get(k)) for k in ('bundle_identifier','bundle_version','mcc','mnc'))
                        or c.selector_digest(current_line) != c.selector_digest(old)):
                    raise c.BuildError('Текущая привязка/профиль SIM изменились после проверки; обновление не начато')
                profile = item['profile']
                identifier, version = str(old['bundle_identifier']), str(old['bundle_version'])
                if (str(profile.get('identifier')) != identifier or update_disabled(identifier, version)
                        or c.version_tuple(profile.get('version')) <= c.version_tuple(version)):
                    raise c.BuildError('План не содержит более новой версии этой привязки')
                if (not item.get('current_digest') or not item.get('candidate_digest')
                        or item['current_digest'] != bundle_digest(item['current'])
                        or item['candidate_digest'] != bundle_digest(item['candidate'])
                        or profile.get('package_digest') != item['candidate_digest']):
                    raise c.BuildError('Пакет изменился после утверждения плана; обновление не начато')
                validate_bundle(item['current'], identifier, version)
                validate_bundle(item['candidate'], identifier, str(profile['version']))
                c.refuse_unresolved_attempt(current_line, profile.get('label'))
                before_bindings[slot] = c.load_binding(current_line)
                try:
                    previous_keys[slot],pending=self._checked_update_points(current_line,now)
                    if previous_keys[slot]!=item.get('previous_key'):
                        raise c.BuildError('Предыдущая точка возврата изменилась. Проверьте обновления заново.')
                    self._check_update_pair(pending,identifier,version,item['current_digest'],profile)
                except c.BuildError as exc:
                    raise c.BuildError(f"{c.slot_label(slot)}: {exc}") from exc
                chosen.append(current_line)
                selected[slot] = profile
            # A fresh state may have no saved original profile for this SIM.
            # The current bundle is preserved as pending recovery below, so
            # record the active profile as the original baseline now; an
            # existing baseline is never replaced.
            for line in chosen:
                if c.load_baseline(line) is not None:
                    continue
                record = dict(line, product=now['product'], hardware=now['hardware'],
                              version=now['version'], build=now['build'])
                if now.get('udid'):
                    record['udid'] = now['udid']
                try:
                    saved = c.remember_baseline(record, allow_current=True)
                except Exception as exc:
                    raise c.BuildError(
                        f"{c.slot_label(line.get('slot'))}: не удалось сохранить исходный профиль: "
                        f"{c.explain_error(exc)}; обновление не начато")
                if saved is None:
                    raise c.BuildError(
                        f"{c.slot_label(line.get('slot'))}: не удалось сохранить исходный профиль; "
                        "обновление не начато")
            # Every selected donor is explicit and already verified. Do not
            # re-resolve the historical native baseline from today's catalog.
            built = c.build_plan([], chosen, selected,
                                 preserve_baseline=True, exact_active=True)
            if not built or len(built) != len(chosen):
                raise c.BuildError('Не удалось подготовить все выбранные обновления; телефон не изменён')
            # Preparation of the forward plan succeeded; baseline is unchanged.
            # Preserve the old active recovery; publish a separate pending
            # donor and build a signed SIM-specific rollback IPCC before send.
            created = []
            prepared_points = {}
            prepared_packages = {}
            try:
                for item, line in zip(plan['updates'], chosen):
                    slot = item['slot']
                    profile = selected[slot]
                    identifier, version = str(line['bundle_identifier']), str(line['bundle_version'])
                    preparation=uuid.uuid4().hex
                    relative = c.save_recovery_bundle(
                        line, item['current'], identifier, version, pending=True,
                        metadata={'device':dict(expected), 'selector':c.selector_digest(line),'preparation':preparation,
                                  'source':{'identifier':identifier,'version':version},
                                  'target':{'identifier':str(profile['identifier']),'version':str(profile['version']),
                                            'digest':item['candidate_digest']},
                                  'origin':str(profile.get('path','')),
                                  'compatibility':str(profile.get('compatibility',''))})
                    saved = c.load_pending_recovery_bundle(line)
                    if not saved or saved.get('digest') != item['current_digest'] or saved.get('path') != relative:
                        raise c.BuildError('Подготовленный пакет отката не соответствует утверждённому')
                    self._check_update_pair(saved,identifier,version,item['current_digest'],profile)
                    if not self._recovery_belongs_to_device(c,saved,now):
                        raise c.BuildError('Копия для отката относится к другому устройству. Запись не начата.')
                    prepared_points[slot]=saved
                    if saved.get('preparation')==preparation:
                        created.append((line,saved))
                    rollback = {'key':'recovery-'+c.selector_digest(line)[:12], 'path':relative,
                                'identifier':identifier, 'version':version, 'label':f'{identifier} {version}',
                                'legacy':False, 'channel':'stable', 'package_digest':item['current_digest']}
                    c.require_suitable(rollback, line)
                    validate_bundle(c.bundle_path(relative), identifier, version)
                    prepared = c.prepare_package(rollback, line)
                    manifest = c.load_manifest(prepared)
                    c.check_state(line, manifest, 'forward')
                    c._require_manifest_target(manifest, line, required=True)
                    entry = c.package_entry_for(manifest, 'forward')
                    if (str(entry.get('bundle_identifier')) != identifier
                            or str(entry.get('bundle_version')) != version):
                        raise c.BuildError(f"{c.slot_label(slot)}: подготовленный пакет восстановления не совпадает с recovery; обновление не начато")
                    c.inspect_package(prepared, 'forward', manifest)
                    prepared_packages[slot]=(prepared,manifest)
                    self.emit(f"{c.slot_label(slot)}: пакет для отката {identifier.removeprefix('com.apple.')} {version} подготовлен и проверен.\n")
                # Bind each consent to its own recovery files, including SIM 2
                # while a retry or USB wait is outstanding for SIM 1.
                built=[(line,dict(profile,_return_point=c._PreparedPoint(
                    line,prepared_points[line['slot']],*prepared_packages[line['slot']],pending=True,
                    previous_key=previous_keys[line['slot']])),folder)
                    for line,profile,folder in built]
            except BaseException:
                # Only discard pending points created by this invocation, and
                # only while no device write has started. Keep older points.
                self._discard_unwritten(created)
                raise
            attempts={}
            code = asyncio.run(c.execute_plan(built, remember_original=True, operation='update-bindings',
                                              preserve_baseline=True,attempts=attempts))
            if code in (WriteResult.CANCELLED, WriteResult.UNCHANGED, WriteResult.PROFILE_REPORTED):
                # Promote only after a new verified binding for every target.
                # A cancelled command may discard only its own untouched drafts.
                confirmed = []
                owner=c.device_proof(now)
                for item, line in zip(plan['updates'], chosen):
                    slot = item['slot']; binding = c.load_binding(line) or {}
                    profile = selected[slot]; identity = binding.get('identity') or {}
                    attempt=attempts.get(c.selector_digest(line))
                    if (binding.get('status') == c.BINDING_BOUND and binding.get('reason') == 'install-verified'
                            and attempt and binding.get('attempt') == attempt
                            and attempt != (before_bindings[slot] or {}).get('attempt')
                            and owner and binding.get('device_proof')==owner
                            and c.load_pending_recovery_bundle(line)==prepared_points[slot]
                            and recovery_generation(self._read_recovery_point(line,pending=False))==previous_keys[slot]
                            and str(identity.get('bundle_identifier')) == str(profile['identifier'])
                            and str(identity.get('bundle_version')) == str(profile['version'])):
                        confirmed.append(line)
                if code is WriteResult.PROFILE_REPORTED and len(confirmed) == len(chosen):
                    for line in confirmed:
                        c.commit_recovery_bundle(line,expected=prepared_points[line['slot']],
                                                 previous_key=previous_keys[line['slot']])
                elif code is not WriteResult.PROFILE_REPORTED and not attempts and not confirmed and all(c.load_binding(line) == before_bindings[line['slot']] for line in chosen):
                    cleanup_error=self._discard_unwritten(created)
                    if cleanup_error:raise c.BuildError(cleanup_error)
                else:
                    getattr(c, 'print', print)('Не удалось подтвердить обновление всех SIM. Копии для возврата сохранены. Снова прочитайте устройство по USB.')
                    return WriteResult.UNCERTAIN
            # Partial/unconfirmed writes retain pending points for recovery.
            return code

    def _confirmed_reset_for_recovery(self, line, recovery, overview):
        """Resume only an evidenced RESET on the same recovery target.

        A native-looking profile alone is not proof of deletion. The core's
        durable unbound record must still be current and must belong to this
        physical iPhone, and the live profile must match native.
        """
        c = self.core
        # A resumed RESET needs two independent records for this device.
        # Older, ownerless records are never enough to skip the first stage.
        if 'device' not in recovery or not self._recovery_belongs_to_device(c,recovery,overview):
            return None
        proof = c.device_proof(overview)
        binding = c.load_binding(line) or {}
        # Older versions recorded send-not-started when restoring the unbound
        # predecessor. Current versions leave the original reason unchanged.
        if (binding.get('status') != c.BINDING_UNBOUND
                or binding.get('reason') not in ('reset-confirmed', 'send-not-started')
                or not binding.get('attempt')
                or not proof or str(binding.get('device_proof') or '') != proof):
            return None
        native = c.native_profile(self.catalog, line)
        if native is not None:
            # When iOS has a built-in profile for this SIM, the live profile
            # must be exactly that profile.
            if (not native.get('identifier') or not native.get('version')
                    or str(native['identifier']) != str(line.get('bundle_identifier'))
                    or str(native['version']) != str(line.get('bundle_version'))):
                return None
        # No built-in profile in iOS for this SIM (the core judges such a RESET
        # by the iPhone log alone): the durable confirmed-unbound record is the
        # evidence, so an evidenced RESET is not repeated.
        return str(binding['attempt'])

    def rollback_binding_plan(self):
        """Return exact recovery packages without touching a phone."""
        c = self.core
        with c.device_operation_lock():
            overview = self._read_for_plan()
            updates, blockers, no_rollback = [], [], []
            for line in slot_map(c, overview).values():
                check_read()
                slot = c.slot_label(line.get('slot'))
                if not c.valid_line(line):
                    blockers.append(f"{slot}: SIM недоступна")
                    continue
                try:
                    recovery, _ = self._rollback_point(line)
                except ReadStopped:
                    raise
                except Exception as exc:
                    blockers.append(f"{slot}: данные восстановления не читаются: {c.explain_error(exc)}")
                    continue
                check_read()
                if recovery is None:
                    # A SIM without a recovery point must not block another SIM's
                    # rollback. Explain the missing item for each line.
                    no_rollback.append(f"{slot}: нет точки восстановления. Для отката нужна сохранённая копия профиля до обновления.")
                    continue
                if issue := self._point_owner_issue(c, recovery, overview):
                    blockers.append(f"{slot}: {issue}")
                    continue
                baseline = c.load_baseline(line)
                if baseline is None:
                    blockers.append(f"{slot}: нет сохранённого исходного профиля. Откат недоступен")
                    continue
                try:
                    from carrier_cdn.cache import validate_bundle
                    validate_bundle(c.bundle_path(str(recovery['path'])), str(recovery['identifier']),
                                    str(recovery['version']))
                except ReadStopped:
                    raise
                except Exception as exc:
                    blockers.append(f"{slot}: пакет восстановления не прошёл проверку до RESET: {c.explain_error(exc)}")
                    continue
                check_read()
                try:
                    if self._recovery_already_active(c, line, recovery):
                        no_rollback.append(f"{slot}: профиль восстановления уже активен")
                        continue
                    resume_reset = self._confirmed_reset_for_recovery(line, recovery, overview)
                except ReadStopped:
                    raise
                except Exception as exc:
                    blockers.append(f"{slot}: состояние привязки не читается: {c.explain_error(exc)}")
                    continue
                updates.append({'slot': line.get('slot'), 'line': line,
                                'recovery': recovery,
                                'resume_reset': resume_reset,
                                'profile': {
                                    'key': 'recovery-' + c.selector_digest(line)[:12],
                                    'path': recovery['path'],
                                    'identifier': recovery['identifier'],
                                    'version': recovery['version'],
                                    'label': f"восстановление {recovery['identifier'].removeprefix('com.apple.')} {recovery['version']}",
                                    'legacy': False,
                                    'channel': 'stable',
                                }})
            return {'updates': updates, 'blockers': blockers, 'no_rollback': no_rollback,
                    'overview': {key: overview.get(key) for key in ('udid','product','hardware','version','build')}}

    @staticmethod
    def _device_owner_matches(c, owner, overview):
        if isinstance(owner,dict) and set(owner)=={'proof'}:
            current=c.device_proof(overview)
            return bool(current and current==owner['proof'])
        expected = device_identity(owner, stable=True)
        return bool(expected and expected == device_identity(overview, stable=True))

    @staticmethod
    def _point_owner_issue(c, recovery, overview):
        """A readable v1 entry can lack any link with the hardware. A SIM can move."""
        state, owner, _reason = c.recovery_owner(recovery)
        if state == 'legacy':
            return ('В старой точке возврата не указано устройство. Сохраните Data. '
                    'Для записи нужна копия с подтверждением этого устройства.')
        if state != 'valid':
            return 'Не удалось проверить устройство для этой точки возврата. Сохраните папку Data.'
        if not Engine._device_owner_matches(c, owner, overview):
            return 'Копия создана на другом устройстве или подключение не подтверждено. Проверьте устройство и папку Data.'
        return ''

    @staticmethod
    def _recovery_belongs_to_device(c, recovery, overview):
        # An OS upgrade alone does not invalidate the stable device identity.
        return not Engine._point_owner_issue(c, recovery, overview)

    @staticmethod
    def _recovery_already_active(c, line, recovery):
        """True when our confirmed install of the recovery package is live.

        Only the durable bound record written from the observed post-reboot
        profile counts; a matching identifier/version alone (for example the
        built-in profile) is not proof that this recovery is installed.
        """
        binding = c.load_binding(line) or {}
        identity = binding.get('identity') or {}
        if binding.get('status') != c.BINDING_BOUND or binding.get('reason') != 'install-verified':
            return False
        target_identifier = str(recovery.get('identifier'))
        target_version = str(recovery.get('version'))
        if (str(identity.get('bundle_identifier')) != target_identifier
                or str(identity.get('bundle_version')) != target_version
                or str(line.get('bundle_identifier')) != target_identifier):
            return False
        reported = str(line.get('bundle_version') or '')
        if c.version_tuple(reported) != c.version_tuple(target_version):
            return False
        # A numeric alias is not confirmation. Do not silently schedule
        # a RESET either; surface the conflict for this SIM only.
        if reported != target_version:
            raise c.BuildError('Версия на SIM не совпадает с точной версией точки восстановления.')
        return True

    def rollback_binding_apply(self, plan):
        """Confirmed RESET, then reinstall the exact saved recovery package."""
        c = self.core
        if not plan.get('updates'):
            raise c.BuildError('План отката не подтверждён: нет выбранных SIM')
        # Per-SIM blockers belong to their own SIM and must not block another
        # selected SIM. A blocker without a SIM prefix is global and remains
        # fatal.
        global_blockers = [b for b in plan.get('blockers') or [] if not str(b).startswith('SIM ')]
        if global_blockers:
            raise c.BuildError('План отката содержит блокирующие причины: ' + '; '.join(global_blockers))
        expected = plan.get('overview') or {}
        with c.device_operation_lock():
            now = self.read()
            if not same_firmware(expected, now):
                raise c.BuildError('Устройство или прошивка изменились после проверки отката')
            # Re-validate the selected SIM, live profile and exact recovery
            # generation before the first destructive action. A valid signature
            # alone does not establish that the confirmed package is unchanged.
            from carrier_cdn.cache import validate_bundle
            from carrier_semantics import bundle_digest
            current_slots = slot_map(c, now)
            chosen = []
            reset_chosen = []
            verified_targets = {}
            verified_returns = {}
            baselines = {}
            points = {}
            seen = set()
            for item in plan['updates']:
                slot = item.get('slot')
                old = item.get('line') or {}
                line = current_slots.get(slot)
                if (slot in seen or line is None or not c.valid_line(line)
                        or network_key(line) != network_key(old)
                        or c.selector_digest(line) != c.selector_digest(old)
                        or any(line.get(k) != old.get(k) for k in
                               ('bundle_identifier', 'bundle_version', 'mcc', 'mnc'))):
                    raise c.BuildError(f"{c.slot_label(slot)}: SIM или профиль изменились; RESET не начат")
                seen.add(slot)
                recovery = item.get('recovery') or {}
                profile = item.get('profile') or {}
                fresh, is_pending = self._rollback_point(line)
                if not self._recovery_belongs_to_device(c, recovery, now):
                    raise c.BuildError(f"{c.slot_label(slot)}: пакет восстановления сохранён на другом iPhone; RESET не начат")
                if (not fresh or not recovery.get('digest') or fresh != recovery
                        or any(str(recovery.get(k)) != str(profile.get(k))
                               for k in ('path', 'identifier', 'version'))):
                    raise c.BuildError(f"{c.slot_label(slot)}: recovery изменился после проверки; RESET не начат")
                path = c.bundle_path(str(recovery['path']))
                validate_bundle(path, str(recovery['identifier']), str(recovery['version']))
                if bundle_digest(path) != recovery['digest']:
                    raise c.BuildError(f"{c.slot_label(slot)}: содержимое recovery изменилось; RESET не начат")
                c.require_suitable(profile, line)
                baseline = c.load_baseline(line)
                if baseline is None:
                    raise c.BuildError(f"{c.slot_label(slot)}: нет исходного baseline; RESET не начат")
                baselines[slot] = dict(baseline)
                # Preflight the exact recovery IPCC before RESET, not a
                # historical native baseline. A firmware upgrade may have
                # removed the old native bundle from the current catalog.
                prepared = c.prepare_package(dict(profile, package_digest=recovery['digest']), line)
                manifest = c.load_manifest(prepared)
                c.check_state(line, manifest, 'forward')
                c._require_manifest_target(manifest, line, required=True)
                entry = c.package_entry_for(manifest, 'forward')
                if (str(entry.get('bundle_identifier')) != str(recovery['identifier'])
                        or str(entry.get('bundle_version')) != str(recovery['version'])):
                    raise c.BuildError(f"{c.slot_label(slot)}: подготовленный пакет восстановления не совпадает с recovery; RESET не начат")
                c.inspect_package(prepared, 'forward', manifest)
                points[slot]=c._PreparedPoint(line,recovery,prepared,manifest,pending=is_pending)
                if item.get('resume_reset'):
                    if self._confirmed_reset_for_recovery(line, recovery, now) != item['resume_reset']:
                        raise c.BuildError(f"{c.slot_label(slot)}: подтверждение предыдущего RESET изменилось; восстановление не начато")
                else:
                    reset_chosen.append(line)
                    # Only a committed, signed recovery from this device can
                    # identify an exact return when iOS has no SIM mapping.
                    if not is_pending and c.recovery_owner(recovery)[0] == 'valid':
                        verified_targets[c.selector_digest(line)] = {
                            'bundle_identifier': str(recovery['identifier']),
                            'bundle_version': str(recovery['version']),
                        }
                chosen.append(line)
            # The normal RESET builder resolves and verifies a signed donor
            # for the current firmware; it does not install the old baseline.
            if reset_chosen:
                reset_items = c.build_reset_items(self.catalog, reset_chosen)
                # All selected returns must remain possible before resetting
                # the first line. Include any line already waiting to resume.
                checks=tuple(dict(state=line,profile={'_return_point':points[line['slot']]}) for line in chosen)
                for reset in reset_items:
                    reset['_rollback_checks']=checks
                    if not reset.get('expected'):
                        # Pin the original reference before the first transfer.
                        # iOS may have updated its version since it was saved.
                        original = c.load_baseline(reset['state'])
                        if original:
                            reset['rollback_original'] = dict(original)
                            target = verified_targets.get(c.selector_digest(reset['state']))
                            if target:
                                reset['rollback_target'] = target
                reset_code = asyncio.run(c.execute_reset(reset_items))
                if reset_code is not WriteResult.RESET_REPORTED:
                    return reset_code
                verified_returns = {r['digest']: r.get('verified_return') for r in reset_items}
            else:
                getattr(c, 'print', print)('Сброс уже подтверждён. Продолжаю восстановление без повторного сброса.')
            # After the confirmed RESET, install the exact previous bundle with
            # the existing downgrade/recovery/baseline guards.  This is a
            # second explicit reboot and transfer, never a downgrade bypass.
            now = self.read()
            # RESET can take long enough for the SIM to move to another phone.
            # The second stage installs onto the exact device that was confirmed.
            if not same_firmware(expected, now):
                raise c.BuildError('устройство или прошивка изменились после RESET; повторная установка не начата')
            chosen = []
            selected = {}
            seen = set()
            for item in plan['updates']:
                slot = item['slot']; old_line=item['line']
                target_digest=c.selector_digest(old_line)
                line = c._restart_line(now, target_digest, old_line)
                if line is None or slot in seen:
                    raise c.BuildError(f"{c.slot_label(slot)}: после сброса состав SIM изменился. Обновите сведения об устройстве.")
                seen.add(slot)
                recovery = item['recovery']
                if item.get('resume_reset'):
                    confirmed = (self._confirmed_reset_for_recovery(line, recovery, now) == item['resume_reset']
                                 and c._identity(line) == c._identity(old_line))
                else:
                    binding = c.load_binding(line) or {}
                    proof = c.device_proof(now)
                    confirmed = (proof and binding.get('device_proof') == proof
                                 and binding.get('status') == c.BINDING_UNBOUND
                                 and binding.get('reason') == 'reset-confirmed'
                                 and binding.get('attempt')
                                 and verified_returns.get(target_digest) == (binding['attempt'], c._identity(line)))
                if not confirmed:
                    raise c.BuildError(f"{c.slot_label(slot)}: изменился профиль или подтверждение сброса. Откат остановлен. Сверьте профили по USB.")
                fresh, _ = self._rollback_point(line)
                if fresh != recovery or c.load_baseline(line) != baselines[slot]:
                    raise c.BuildError(f"{c.slot_label(slot)}: после сброса точка восстановления изменилась. Откат остановлен. Проверьте копию.")
                if not self._recovery_belongs_to_device(c, recovery, now):
                    raise c.BuildError(f"{c.slot_label(slot)}: пакет восстановления сохранён на другом устройстве. Установка остановлена.")
                path = c.bundle_path(str(recovery['path']))
                validate_bundle(path, str(recovery['identifier']), str(recovery['version']))
                if bundle_digest(path) != recovery['digest']:
                    raise c.BuildError(f"{c.slot_label(slot)}: recovery изменился после RESET; повторная установка не начата")
                chosen.append(line)
                selected[slot]=dict(item['profile'],package_digest=recovery['digest'],_return_point=points[slot])
            # Every selected donor is explicit and already verified. Do not
            # re-resolve the historical native baseline from today's catalog.
            built = c.build_plan([], chosen, selected,
                                 preserve_baseline=True, exact_active=True)
            if not built:
                # A reset alone does not establish a successful rollback.
                return WriteResult.UNCERTAIN
            return asyncio.run(c.execute_plan(built, remember_original=True, operation='rollback-bindings', preserve_baseline=True))

    def _confirm_profiles(self,plan,word,**options):
        # Expose only the final, prepared package identity to the UI. A
        # two-line request may shrink if one of the packages is already active.
        self.confirm_targets = {
            str(line.get('slot','')): (str(profile.get('identifier','')).removeprefix('com.apple.'),
                                      str(profile.get('version','')), str(profile.get('label','')))
            for line,profile,_ in plan
        }
        from profile_info import review_host
        try:
            self.confirm_servers = {
                line["slot"]: review_host(self.core, profile, line)
                for line, profile, _ in plan
            }
            return self.core.confirm_plan(plan,word,**options)
        finally:
            self.confirm_targets = None
            self.confirm_servers = {}

    def bind(self, choices):
        c = self.core
        with c.device_operation_lock():
            now = self._checked_snapshot()
            version_gate = getattr(c, 'require_supported_ios', None)
            if version_gate:
                version_gate(now)
            chosen = self._selected(now, choices)
            profiles = self._profiles(now)
            offered = {identity(row):row for row in c.offered_profiles(profiles)}
            selected = {}
            for slot, key in choices.items():
                if key not in offered:
                    raise c.BuildError('Пакет больше не предлагается для этой модели. Обновите список')
                selected[slot] = offered[key]
            if str(now.get('product','')).startswith('iPad'):
                for line in chosen:
                    original = c.load_baseline(line) or line
                    donor = c.exact_profile(profiles, original)
                    if not donor:
                        raise c.BuildError('Нет точного исходного пакета для возврата на этом iPad. Доступны просмотр и загрузка.')
                    c.require_profile_installable(donor, line)
                    c.require_profile_installable(selected[line['slot']], line)
            # Use original forward+rollback preparation, downgrade gate and receipt handling.
            plan = c.build_plan(profiles, chosen, selected)
            if not plan:
                c.print('Отменено; телефон не изменён.' if plan is None else 'Все выбранные профили уже активны; установка не требуется.')
                return WriteResult.CANCELLED if plan is None else WriteResult.UNCHANGED
            return self._confirm_profiles(plan, 'INSTALL', remember_original=True,
                                  operation='dual-line-carrier-install' if len(plan)==2 else 'carrier-install')

    def restore(self, slots):
        c = self.core
        with c.device_operation_lock():
            now = self._checked_snapshot()
            version_gate = getattr(c, 'require_supported_ios', None)
            if version_gate:
                version_gate(now)
            chosen = self._selected(now, slots)
            profiles = self._profiles(now)
            if str(now.get('product','')).startswith('iPad'):
                for line in chosen:
                    original = c.load_baseline(line)
                    exact = c.exact_profile(profiles, original) if original else None
                    if not exact:
                        raise c.BuildError('В текущей сборке iPadOS нет точной версии исходного профиля. Устройство не изменено.')
                    c.require_profile_installable(exact, line)
            plan, notes = c.build_restore_plan(profiles, chosen)
            for note in notes: c.print(note)
            if not plan:
                c.print('Возврат не требуется; телефон не изменён.')
                return WriteResult.UNCHANGED
            c.print('Возвращается сохранённый подписанный пакет; системная запись может остаться.')
            return self._confirm_profiles(plan, 'RESTORE', remember_original=False, operation='carrier-baseline-restore')

    def reset(self, slots):
        c = self.core
        with c.device_operation_lock():
            now = self._checked_snapshot()
            version_gate = getattr(c, 'require_supported_ios', None)
            if version_gate:
                version_gate(now)
            selected = self._selected(now, slots)
            if str(now.get('product','')).startswith('iPad'):
                raise c.BuildError('На iPad доступен возврат исходного пакета. Сброс привязки не проверен.')
            items = c.build_reset_items(self.catalog, selected)
            c.print('RESET: удаление привязки выбранной SIM, а не сброс iPhone.')
            for item in items:
                c.print(c.line_label(item['state'])+' → '+item['expected_label'])
            c.print('Подтверждение — только запись журнала CommCenter с новым временем. '
                    'Проверка имени и версии после перезагрузки не доказывает встроенное происхождение профиля. '
                    'Сохраняется риск задержанной записи журнала. Не отключайте кабель.')
            self.confirm_targets = {
                str(it['state']['slot']): (
                    str((it.get('expected') or {}).get('bundle_identifier','')).removeprefix('com.apple.'),
                    str((it.get('expected') or {}).get('bundle_version','')), '')
                for it in items}
            try:
                if not c.confirm_action('RESET'):
                    c.print('Отменено; телефон не изменён.')
                    return WriteResult.CANCELLED
            finally:
                self.confirm_targets=None
            return asyncio.run(c.execute_reset(items))

    def device_models(self):
        from carrier_cdn.tablets import catalog_models
        return catalog_models()

    @staticmethod
    def count_cache(statuses):
        values = list(statuses)
        return {'total': len(values), 'cached': values.count('Проверен'),
                'missing': values.count('Не загружен'), 'errors': values.count('Ошибка проверки')}

    def validate_target(self, target):
        from carrier_cdn.util import valid_release
        product=target.get('product') if isinstance(target,dict) else None
        expected=dict(self.device_models()).get(product) if isinstance(product,str) else None
        if (not expected or not isinstance(board:=target.get('hardware'),str)
                or not board.isascii() or board.lower()!=expected.lower()
                or not valid_release(target.get('version'),target.get('build'))):
            raise self.core.BuildError('Недопустимая идентичность модели, платы или прошивки')

    def cache_inventory(self):
        from carrier_cdn.paths import cdn_cache_root, cdn_data_root
        from gui_polish import cache_inventory
        cache=Path(os.environ.get('CARRIER_CDN_CACHE_ROOT') or cdn_cache_root())
        index=Path(os.environ.get('CARRIER_CDN_INDEX_ROOT') or (cdn_data_root()/'indexes'))
        return cache_inventory(cache,index,self.device_models())

    def _remove_local_packages(self,root,listing,folder=None):
        from carrier_cdn import integration
        from storage_safety import remove_selection,ManualStateError,RemovalInterrupted
        try:
            remove_selection(root,self.device_models(),listing,folder)
        except (ManualStateError,RemovalInterrupted) as exc:
            return OperationOutcome('changed',str(exc))
        except OSError:
            return OperationOutcome('changed','Не все копии удалось удалить. Проверьте кеш и закройте программы, занявшие файлы.')
        finally:
            self.core.bundle_settings.cache_clear()
            integration.reset_provider()
            self.snapshot=None
            self.rows=[]
            self.dynamic_rows=[]
        return None

    def delete_cache_set(self, target):
        from carrier_cdn.paths import cdn_cache_root
        from gui_polish import cache_set_path
        c=self.core
        product,hardware,build=(target[k] for k in ('product','hardware','build'))
        with c.device_operation_lock():
            from storage_safety import standard_cache_location
            if not standard_cache_location():
                raise c.BuildError('Нестандартные пути кеша: удаление запрещено')
            root=cdn_cache_root()
            path=cache_set_path(root,product,hardware,build,self.device_models())
            if not path.is_dir():return OperationOutcome('unchanged','Комплект уже отсутствует в кеше.')
            from carrier_cdn.os_labels import os_title
            title=os_title(product,build,target.get('version',''))
            from device_art import model_name
            from storage_safety import cache_selection, selection_summary
            listing=cache_selection(root,self.device_models(),path)
            if not listing:return OperationOutcome('unchanged','Пакетов для удаления нет.')
            notice=f'{model_name(product)} · {title}\n{selection_summary(listing)}'
            scope=dict(product=product,hardware=hardware,version=target.get('version',''),build=build)
            if not self.ask('DELETE_CACHE',notice,cache_target=scope):
                return OperationOutcome('cancelled','Удаление отменено. Кеш не изменён.')
            if not standard_cache_location() or cdn_cache_root()!=root:
                raise c.BuildError('Путь кеша изменился. Удаление отменено.')
            interruption=self._remove_local_packages(root,listing,path)
            if interruption is not None:return interruption
            return OperationOutcome('verified',f'{model_name(product)} · {title} · пакеты удалены из кеша.')

    def clear_cache_after_prompt(self):
        """Compatibility entry point. Always confirm the actual inventory."""
        return self.clear_cache()

    def clear_cache(self):
        from carrier_cdn import integration
        from carrier_cdn.paths import cdn_cache_root
        c=self.core
        with c.device_operation_lock():
            from storage_safety import local_tree, cache_selection, selection_summary
            root=cdn_cache_root()
            from storage_safety import standard_cache_location
            if not standard_cache_location():
                raise c.BuildError('Нестандартные пути кеша. Автоматическая очистка запрещена.')
            if not local_tree(root) or integration.provider().cache.root.resolve()!=root.resolve():
                raise c.BuildError('Путь кеша перенаправлен. Очистка запрещена.')
            listing=cache_selection(root,self.device_models())
            if not listing:return OperationOutcome('unchanged','Пакетов для удаления нет.')
            if not self.ask('CLEAR',selection_summary(listing)):
                return OperationOutcome('cancelled','Очистка отменена. Кеш не изменён.')
            if not standard_cache_location() or cdn_cache_root()!=root:
                raise c.BuildError('Путь кеша изменился. Очистка отменена.')
            interruption=self._remove_local_packages(root,listing)
            if interruption is not None:return interruption
            return OperationOutcome('verified','Кеш очищен. Данные восстановления не затронуты.')
