"""Read-only evidence for a device comparison. No fetch, no device operations."""
import hashlib
import re

_BASE = frozenset(('carrier.plist', 'Info.plist', 'supported_devices.plist', 'profile.mobileconfig',
                   'carrier.ims', 'signatures/common.plist'))
_BOARD = re.compile(r'(?:signatures/)?overrides(?:_[A-Z][0-9]{1,3}[A-Z]?){1,16}\.(?:plist|der\.pri)')
_FIELDS = ('VoWiFi без проверки услуги', 'VoLTE по умолчанию', 'SMS через IMS в Wi-Fi',
           'SMS через IMS в LTE', 'Режим модема', 'APN интернета', 'VoWiFi в роуминге',
           '5G по умолчанию', 'Выбор 5G в меню', 'Приоритет звонков', 'Приоритет в роуминге')


def _file_id(key):
    # Private paths, labels and filenames never enter the USB reply. For less
    # common members retain only an opaque content-list key, never the path.
    if key in _BASE or _BOARD.fullmatch(key):
        return key
    return 'part-' + hashlib.sha256(key.encode('utf-8')).hexdigest()


def _facts(info):
    result = []
    for i, key in enumerate(_FIELDS):
        value = info.get(key)
        if i in (4, 5):
            item = next((n for suffix, n in ((' · редактируется', 3), (' · фиксирован', 4),
                                              (' · нет флага правки', 5))
                         if type(value) is str and value.endswith(suffix)), 0)
        elif i in (9, 10):
            item = {'Wi-Fi': 6, 'Сотовая сеть': 7, 'IMS': 8}.get(value, 0)
        else:
            item = {'Включено': 1, 'Выключено': 2}.get(value, 0)
        result.append(item)
    return result


def _evidence(folder, row, device, *, inspect=None):
    from carrier_cdn.cache import _files, validate_bundle
    from profile_info import profile_details, describe
    # Re-validate the exact same bounded bytes used for display and digest.
    # No authority to install or restore is obtained by this observation.
    payload = {}
    _files(folder, collect=payload)
    if not 1 <= len(payload) <= 128:
        return None
    validate_bundle(folder, row['identifier'], str(row['version']), payload=payload)
    board = re.sub('AP$', '', device['hardware'], flags=re.I)
    values, _ = profile_details(payload, board, device['product'])
    files = {_file_id(k):hashlib.sha256(v).hexdigest() for k,v in sorted(payload.items())}
    if len(files) != len(payload):
        return None
    if inspect is not None:
        inspect(payload)
    return dict(files=files, facts=_facts(dict(describe(values))))


def observe(output, rows):
    """Only take exact, already verified Apple cache rows from this read."""
    from carrier_cdn import integration
    from carrier_cdn.errors import DynamicError
    source = output['lines']
    # An empty fallback may carry [] instead of a slot map. Never infer
    # a real slot from a position, or preserve evidence from the prior read.
    if isinstance(source, list) and not source:
        source = {}
    if not isinstance(source, dict) or any(
            not isinstance(k, str) or not isinstance(v, dict) for k,v in source.items()):
        raise ValueError('Invalid SIM slot map')
    lines = {k:{name:value for name,value in line.items() if name != 'comparisonFiles'}
             for k,line in source.items()}
    output['lines'] = lines
    if not lines or not output.get('ready'):
        return
    target = output['target']
    device = target['product']
    build = target['build']
    hardware = re.sub('AP$', '', target['hardware'], flags=re.I).lower()
    seen = {}
    for line in output['lines'].values():
        pair = line.get('profile'), line.get('version')
        if not all(type(v) is str and v for v in pair):
            continue
        if pair not in seen:
            seen[pair] = None
            try:
                identifier = 'com.apple.' + pair[0]
                matches = [r for r in rows if r.get('identifier') == identifier and
                           str(r.get('version')) == pair[1] and r.get('cdn')]
                if len(matches) != 1:
                    continue
                row = matches[0]
                cdn = row['cdn']
                if (cdn.get('device') != device or cdn.get('build') != build or
                        cdn.get('index_ios') != target.get('version') or
                        re.sub('AP$', '', cdn.get('hardware', ''), flags=re.I).lower() != hardware or
                        str(cdn.get('version')) != pair[1]):
                    continue
                displayed = [r for r in (*output['rows'], *output.get('downloadOnly', ()))
                             if (r['name'], r['version']) == pair and r.get('source') == 'apple']
                if len(displayed) != 1 or displayed[0].get('state') != 'saved' or displayed[0].get('previewFacts'):
                    continue
                folder = integration.cached_bundle(row['path'])
                if folder is not None:
                    seen[pair] = _evidence(folder, row, target)
            except (OSError, ValueError, TypeError, KeyError, AttributeError, RecursionError,
                    OverflowError, IndexError, DynamicError):
                continue
        if seen.get(pair):
            line['comparisonFiles'] = seen[pair]
