"""Locate one build without replacing the complete release history.

Directory rows are discovery hints only. As in full history mode, origin,
manifest, hardware and signature checks happen on the Apple image.
"""
from datetime import datetime, timezone, timedelta
import json
import re
from urllib.error import HTTPError

from storage_safety import data_lock
from . import discovery as db
from .download_retry import check_read, ReadStopped
from .errors import NetworkError
from .http import network_disabled
from .os_labels import device_title
from .tablets import TABLETS, PHONE_BOARDS
from .util import atomic_write_json, read_json

_BASE = db.APPLE_DB_URL.rsplit('/', 2)[0] + '/'
_LIST = _BASE + 'iOS/index.json'
_MAX_CARD = 256 << 10


def _get(url, limit):
    check_read()
    try:
        value, _ = db.request_json(url, max_bytes=limit, timeout=20)
    except HTTPError as exc:
        exc.close()
        if exc.code == 429 or (exc.headers or {}).get('Retry-After') is not None:
            raise NetworkError('AppleDB temporarily unavailable') from exc
        return None
    check_read()
    return value


def _documents(key, build):
    # Only two hard-coded key variants can enter a URL.
    names = _get(_LIST, 1 << 20)
    if not isinstance(names, list) or not 0 < len(names) <= 20000:
        return None
    if not all(isinstance(s, str) and 0 < len(s) <= 128 and s.isascii() and s.isprintable()
               and not any(ch in s for ch in '\\/?#%') for s in names):
        return None
    if len(set(names)) != len(names) or key not in names:
        return None
    selected = [s for s in names if (s == key or s.startswith(key + '-'))
                and not s.endswith(('-SDK', '-sim'))]
    if set(selected) - {key, key + '-RC'}:
        return None
    rows = []
    for name in sorted(selected):
        row = _get(_BASE + name + '.json', 4 << 20)
        if (not isinstance(row, dict) or row.get('key') != name or row.get('build') != build
                or row.get('osStr') != name.split(';')[0] or row.get('uniqueBuild') != name.split(';')[1]
                or not isinstance(row.get('deviceMap'), list) or not isinstance(row.get('sources', []), list)
                or db._channel(row) is None or name.endswith('-RC') and db._channel(row) != 'rc'
                or any(row.get(k) for k in ('prerequisiteBuild', 'prerequisiteOSVersion', 'delta'))):
            return None
        rows.append(row)
    return rows


def _trim(docs, os_name):
    # Retain only standard, eligible URLs for catalog models. Discard the
    # large deltas, baseband fields, third-party links and release notes.
    result = []
    for device in TABLETS if os_name == 'iPadOS' else PHONE_BOARDS:
        check_read()
        rows = db.Discovery.records(docs, device)
        if not rows:
            continue
        if len(rows) != 1 or any(device not in doc['deviceMap'] and db.Discovery.records([doc], device)
                                 for doc in docs):
            return None
        r = rows[0]
        item = dict(osStr=os_name, build=r['build'], version=r['version'], released=r['released'],
                    beta=r['channel'] == 'beta', rc=r['channel'] == 'rc', deviceMap=[device])
        if len(r['urls']) == 1 and db.valid_ota_url(r['urls'][0]):
            item['devices'] = {device: {'ota': r['urls'][0]}}
        else:
            item['sources'] = [dict(type='ipsw', deviceMap=[device], links=[{'url': u} for u in r['urls']])]
        if db.Discovery.records([item], device) != rows:
            return None
        result.append(item)
    return result


def _pick(rows, device, build, version):
    if not isinstance(rows, list) or len(rows) > 160:
        return None
    matches = db.Discovery.records(rows, device)
    if (len(matches) == 1 and matches[0]['build'] == build
            and db._version_tuple(matches[0]['version']) == db._version_tuple(version)):
        return matches[0]
    return None


def lookup(directory, device, build, version, *, local=False, offline=False):
    offline = offline or network_disabled()
    if (not isinstance(build, str) or not re.fullmatch(r'[1-9][0-9]{1,2}[A-Z][0-9]{1,6}[a-z]?', build)
            or not isinstance(device, str) or device not in TABLETS and device not in PHONE_BOARDS
            or not device_title(version)):
        return None
    os_name = 'iPadOS' if device in TABLETS else 'iOS'
    key = os_name + ';' + build
    path = directory.index_path.with_name(f'release-{os_name}-{build}.json')
    try:
        if local or offline:
            saved = read_json(path, max_bytes=_MAX_CARD)
            if not isinstance(saved, dict) or saved.get('source') != _LIST or saved.get('key') != key:
                return None
            age = datetime.now(timezone.utc) - datetime.fromisoformat(saved['at'])
            if age < timedelta(0) or not offline and age > timedelta(hours=24):
                return None
            return _pick(saved.get('rows'), device, build, version)
        check_read('Ищем адрес выбранного выпуска в AppleDB…')
        def generation():
            return directory._generation(), directory._revision(path)
        observed = generation()
        def published_elsewhere():
            check_read()
            if generation() == observed:
                return None
            try:
                # Only a complete, unambiguous exact match is useful here.
                # Never turn a network outage into another remote request.
                return directory.find(device, build, version, offline=True)
            except ReadStopped:
                raise
            except (OSError, ValueError, TypeError):
                return None
        try:
            docs = _documents(key, build)
        except NetworkError:
            posted = published_elsewhere()
            if posted:
                return posted
            raise
        if not docs:
            return published_elsewhere()
        rows = _trim(docs, os_name)
        current = _pick(rows, device, build, version)
        if not current:
            return published_elsewhere()
        item = dict(source=_LIST, key=key, at=datetime.now(timezone.utc).isoformat(), rows=rows)
        if len(json.dumps(item, ensure_ascii=False).encode()) > _MAX_CARD:
            return None
        with data_lock(path.parent, 'ReleaseDirectory', timeout_ms=3500) as lock:
            check_read()
            if lock not in ('ok', 'abandoned'):
                return None
            if generation() == observed and not directory.index_path.exists():
                def unchanged():
                    check_read()
                    if generation() != observed:
                        raise OSError('Release card or directory changed')
                try:
                    atomic_write_json(path, item, before_replace=unchanged, verify_moved=True)
                except OSError:
                    if generation() == observed:
                        raise
                else:
                    if directory._generation() == observed[0]:
                        return current
        # A concurrent reader has published a card or a full directory.
        # Release the lock before parsing that copy. Never restart network
        # discovery from here, and never overwrite it with our late reply.
        check_read()
        return directory.find(device, build, version, offline=True)
    except ReadStopped:
        raise
    except NetworkError as exc:
        if isinstance(exc.__cause__, HTTPError):
            raise
        return None
    except (OSError, ValueError, TypeError, KeyError, OverflowError):
        return None
