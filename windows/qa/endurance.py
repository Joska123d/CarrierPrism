"""Offline soak of the exact one-file EXE. Uses a disposable, file-only profile.

The three cache samples are built from public test bundles, never from a
person's Data folder. All input, scratch and output paths stay in the lab.
The terminal measurement happens *after* the requested interval.
"""
from pathlib import Path
import argparse
import collections
import hashlib
import json
import math
import os
import re
import shutil
import statistics
import tempfile
import time

import psutil

from client import Client, ROOT, sha, t


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(',', ':')).encode()).hexdigest()


def checked(path, *parents):
    if (path.is_symlink() or path.is_junction() or not path.exists()
            or path.resolve(strict=True) != path.absolute()
            or not any(path.is_relative_to(ROOT / top) for top in parents)):
        raise ValueError('Only physical files and directories inside the staging area are allowed')
    return path


def inventory(root):
    result = {}
    pending = [root]
    while pending:
        for path in pending.pop().iterdir():
            checked(path, 'tmp')
            if path.is_dir():
                pending.append(path)
            elif path.is_file() and path.stat().st_nlink == 1:
                result[path.relative_to(root).as_posix()] = sha(path)
            else:
                raise ValueError('Expected ordinary files with a single name')
    return result


def decode_targets():
    release = dict(t, version='27.3', build='24C69')
    return [(t, 4, 681), (dict(release, product='iPad17,2', hardware='J818AP'), 1, 315), (release, 12, 684)]


def compare_data(data, expected, scratch):
    observed = inventory(data)
    if any(observed.get(name) != proof for name, proof in expected.items()):
        raise RuntimeError('A protected sample was removed or changed')
    # Check all original files even in a logs folder. After a disk read the
    # app creates a one-byte lock. The injected invalid build adds a log.
    extras = observed.keys() - expected.keys()
    if not extras.issuperset(scratch):
        raise RuntimeError('A runtime file was removed during the session')
    for name in extras:
        size = (data / name).stat().st_size
        if name == 'device.lock':
            assert size == 1 and scratch.get(name, observed[name]) == observed[name]
        elif re.fullmatch(r'logs/carrierselector-\d{4}-\d{2}-\d{2}\.log', name):
            assert 0 < size < 4*1024*1024
        else:
            raise RuntimeError('A disk scan created an unexpected file')
        scratch[name] = observed[name]


def validate_fixture(source, files):
    """Require the actual three inventories instead of counting stale indexes."""
    check = set()
    for (device, expected, _), names, count in zip(decode_targets(), PACKAGES, (679,315,681), strict=True):
        product, build = device['product'], device['build']
        board = device['hardware'].lower().removesuffix('ap')
        version = '73.0' if build == '24B156' else '74.0'
        index = f'indexes/{product}_{build}_{board}.json'
        if len(names) != expected or index not in files:
            raise ValueError('Missing public test index')
        check.add(index)
        info = json.loads((source/index).read_bytes())
        identity = product, build, board
        if ((info['device'], info['build'], info['hardware'].lower().removesuffix('ap')) != identity
                or info['ios'] != device['version'] or len(info['profiles']) != count):
            raise ValueError('Wrong cache identity')
        for name in names:
            bundle = name + '.bundle'
            entry = f'{product}/{build}/{board}/{version}/{bundle}.entry/'
            location = entry + 'metadata.json'
            if location not in files:
                raise ValueError('Missing public test package')
            check.add(location)
            meta = json.loads((source/location).read_bytes())
            if ((meta['device'], meta['build'], meta['hardware']) != identity or
                    meta['bundle'] != bundle or meta['version'] != version or not meta['files']):
                raise ValueError('Wrong public package identity')
            for path, digest_ in meta['files'].items():
                leaf = entry + bundle + '/' + path.replace('\\', '/')
                if leaf in check or leaf not in files or files[leaf] != digest_:
                    raise ValueError('Changed public package')
                check.add(leaf)
    if check != files.keys():
        raise ValueError('Unexpected public test input')


PACKAGES = (
    ('MegaFon_ru', 'MobiCom_mn', 'MTN_cy', 'Tele2_ru'),
    ('MobiCom_mn',),
    ('MegaFon_ru', 'MegaFon_Yota_ru', 'MobiCom_mn', 'MTN_cy', 'MTS_by', 'MTS_ru', 'Tele2_ru',
     'Tele2_Sberbank_ru', 'Telia_dk', 'VimpelCom_ru', 'Vodafone_ro', 'Vodafone_tr'),
)


def seed(source, data):
    allowed = {'iPhone18,1', 'iPad17,2', 'indexes'}
    if {p.name for p in source.iterdir()} != allowed:
        raise ValueError('Expected the three public cache sample folders')
    before = inventory(source)
    if len(before) != 105 or sum((source / name).stat().st_size for name in before) > 8*1024*1024:
        raise ValueError('Unexpected public fixture size')
    validate_fixture(source, before)
    dest = data / 'cdn'
    for name in sorted(before):
        target = dest / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source / name, target)
    if inventory(dest) != before:
        raise RuntimeError('Fixture changed while copying')
    for name in ('Originals/not-a-package.txt', 'Local/keep.json', 'history/placeholder',
                 'restore/keep.dat', 'cdn/metadata/external.txt'):
        path = data / name
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open('xb') as f:
            f.write(b'Independent QA marker')
    return digest(before)


def sample(parent, seen):
    items = [parent, *parent.children(recursive=True)]
    seen.update(items)
    memories = [p.memory_info() for p in items]
    return dict(processes=len(items), private=sum(m.private for m in memories),
                rss=sum(m.rss for m in memories), handles=sum(p.num_handles() for p in items),
                threads=sum(p.num_threads() for p in items),
                cpu=round(sum(sum(p.cpu_times()[:2]) for p in items), 4))


def distribution(rows, key):
    values = [r[key] for r in rows]
    warm = len(values)//5
    width = max(1, len(values)//6)
    return dict(first=values[0], last=values[-1], med0=statistics.median(values[warm:warm+width]),
                med1=statistics.median(values[-width:]), min=min(values), max=max(values))


def exercise(options, home, log):
    app = options.exe
    data = home / 'Data'
    fingerprint = seed(options.cache, data)
    anchors = inventory(data)
    targets = decode_targets()
    rows, signatures, seen, scratch = [], {}, set(), {}
    launch = time.monotonic()
    with Client(home, exe=app, runtime=home/'runtime') as client:
        parent = psutil.Process(client.p.pid)
        def health():
            status = client.command('health', silent=True)
            assert status['filesOnly'] and status['release'] == options.version and not status['oldUi']
            return status
        ready = health()
        first = time.monotonic()-launch
        stable = inventory(data)
        assert all(stable.get(k) == v for k, v in anchors.items())
        added = stable.keys() - anchors.keys()
        assert len(added) == 161 and all(k.startswith('Profiles/') for k in added)
        print('EXE', options.sha256, 'ready', round(first, 3), 'anchors', len(stable), 'fixture', fingerprint, flush=True)
        start = time.monotonic()
        while True:
            i = len(rows)
            before = time.monotonic()
            last = i >= 9 and before-start >= options.seconds
            key = i % len(targets)
            target, expected, size = targets[key]
            result = client.command('disk', silent=True, target=target)
            timing = time.monotonic()-before
            entries = result['rows']
            states = collections.Counter(row['state'] for row in entries)
            assert result['ready'] and result['target']['build'] == target['build']
            assert len(entries) == size and states['saved'] == expected and states['error'] == 0, (i, states, size)
            stamp = digest([(r['key'], r['state'], r['version'], r['name'], r.get('source')) for r in entries])
            assert signatures.setdefault(key, stamp) == stamp
            if i % 7 == 0:
                assert len(client.command('hello', silent=True)['models']) == ready['models']
            if i % 11 == 0:
                assert health() == ready
            if i % 29 == 0:
                compare_data(data, stable, scratch)
            if i % 23 == 0:
                bad = dict(target, build='BAD__BUILD')
                assert not client.command('disk', silent=True, target=bad, fail=True)['success']
                assert health() == ready
            assert not client.errors
            client.events.clear()
            row = sample(parent, seen)
            row.update(i=i, at=round(time.monotonic()-start, 4), call=client.count, rowCount=len(entries), key=key,
                       diskMs=round(1000*timing, 4), ms=round(1000*(time.monotonic()-before), 3))
            if row['processes'] != 1 or row['handles'] > 5000 or row['private'] > 1024**3:
                raise RuntimeError('Unexpected worker tree or resource growth')
            rows.append(row)
            log.write(json.dumps(row, separators=(',', ':'))+'\n')
            log.flush()
            if i % 20 == 0 or last:
                print('Sample', row, flush=True)
            if last:
                break
            pause = min(before+options.step, start+options.seconds) - time.monotonic()
            if pause > 0:
                time.sleep(pause)
        elapsed = time.monotonic()-start
        assert parent.is_running() and not client.errors and elapsed >= options.seconds
        assert not any(b['at']-a['at'] > max(30, 3*options.step) for a,b in zip(rows, rows[1:]))
        seen.update(parent.children(recursive=True))
    assert not any(process.is_running() for process in seen)
    assert not any(thread.is_alive() for thread in client.threads)
    assert client.p.returncode == 0 and sha(app) == sha(client.exe) == options.sha256
    compare_data(data, stable, scratch)
    assert digest(inventory(options.cache)) == fingerprint
    keys = ('processes', 'private', 'rss', 'handles', 'threads', 'ms', 'diskMs')
    return dict(executable=options.sha256, version=options.version, fixture=fingerprint, name=options.label,
                coldSeconds=round(first, 5), checks=len(rows), calls=client.count, seconds=round(elapsed, 4),
                step=options.step, dataFiles=len(stable), dataDigest=digest(stable), totals=sum(r['rowCount'] for r in rows),
                targets=signatures, stats={k:distribution(rows, k) for k in keys},
                observedProcesses=len(seen), noWorkers=True, anchorsUnchanged=True, exit=client.p.returncode,
                serviceFiles=sorted(scratch))


def main():
    if not __debug__ or os.name != 'nt':
        raise RuntimeError('Run without -O on Windows')
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('label')
    parser.add_argument('exe', type=Path)
    parser.add_argument('sha256')
    parser.add_argument('version')
    parser.add_argument('cache', type=Path)
    parser.add_argument('--seconds', default=5520, type=float)
    parser.add_argument('--step', default=4.08, type=float)
    options = parser.parse_args()
    if (not re.fullmatch('[a-zA-Z][a-zA-Z0-9_]{0,47}', options.label) or not re.fullmatch(r'\d+\.\d+\.\d+', options.version)
            or not (math.isfinite(options.seconds) and 0 < options.seconds <= 86400 and 0.1 <= options.step < 120)):
        parser.error('Invalid label, version or durations')
    options.exe = checked(options.exe.absolute(), 'tmp', 'artifacts')
    options.cache = checked(options.cache.absolute(), 'tmp')
    if (options.exe.name != 'CarrierPrism.exe' or sha(options.exe) != options.sha256 or
            (options.exe.parent / 'CarrierPrism.dll').exists()):
        parser.error('Expected an exact, unpacked one-file application')
    report = checked(ROOT/'tmp','tmp') / options.label
    report.mkdir()
    with tempfile.TemporaryDirectory(dir=ROOT/'tmp', prefix='session-') as scratch:
        with (report / 'samples.jsonl').open('x', encoding='utf-8') as log:
            result = exercise(options, Path(scratch), log)
    with (report / 'result.json').open('x', encoding='utf-8') as f:
        json.dump(result, f, indent=2)
    print('PASS long session', result, flush=True)


if __name__ == '__main__':
    main()
