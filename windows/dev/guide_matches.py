"""Build the read-only, whole-catalog handbook cross-reference.

List the required qa/resurvey.py --target values by running without arguments.
Pass --surveys with directories produced by that tool and --output with a NEW
file. Review the diff before replacing the resource. No data under Data is used.
The resource is UI information only. It never authorizes package installation.
"""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / 'app/Assets'
sys.path.insert(0, str(ROOT / 'qa'))
from compile_catalogs import _existing, _read_reports
from partial_survey import denied_for
from carrier_cdn.tablets import TABLETS, PHONE_BOARDS
from carrier_cdn.util import board_component
from storage_safety import private_bytes, json_object
from guide_details import roster as roster_hash


def examples():
    yield from json.loads((ASSETS / 'GuideExamples.json').read_bytes())['snapshots']
    for path in sorted((ASSETS / 'Guides').glob('*.json')):
        yield json.loads(path.read_bytes())


def identity(target):
    product = target['product']
    expected = PHONE_BOARDS.get(product) or TABLETS[product][0]
    if expected.casefold() != target['hardware'].casefold():
        raise ValueError('Hardware mismatch')
    return '_'.join([product, board_component(expected), target['build']])


def roster(example):
    files = [f for f in example['files'] if not f['bundled']]
    versions = {f['name'] + '.bundle': f['version'] for f in files}
    if not versions or len({n.casefold() for n in versions}) != len(files):
        raise ValueError('Empty or ambiguous reference list')
    return versions


def table_hash(catalog, versions):
    if catalog.keys() != versions.keys():
        raise ValueError('Mismatched reference names')
    data = [[k, versions[k], catalog[k]] for k in sorted(catalog)]
    return sha256(json.dumps(data, separators=(',', ':')).encode()).hexdigest()


def manifest(guides, catalogs, menu):
    """No matches by quantity, labels, nearest version, another board or chains."""
    def version(product, code):
        rows = [r for r in menu[product] if r['build'] == code]
        if len(rows) != 1 or not rows[0]['version']:
            raise ValueError('Missing or ambiguous firmware')
        return rows[0]['version']

    bases = {identity(g['target']): g for g in guides}
    if len(bases) != len(guides):
        raise ValueError('Duplicate handbook source')
    pairs = {}
    needed = {}
    for key, example in sorted(bases.items()):
        source = example['target']
        device, board, code = key.split('_')
        if denied_for(key) or version(device, code) != source['version']:
            raise ValueError('Ineligible source')
        names = roster(example)
        original = catalogs[key][1]
        stamp = table_hash(original, names)
        needed[key] = (source['version'], names)
        for dest, (_, entries) in catalogs.items():
            product, hw, build = dest.split('_')
            if (dest in bases or (product, hw) != (device, board) or
                    denied_for(dest) or entries != original):
                continue
            if dest in pairs:
                raise ValueError('Multiple examples for a single target')
            target = dict(source, build=build, version=version(product, build))
            pairs[dest] = dict(target=target, source=source, count=len(original), fingerprint=stamp,
                               roster=roster_hash([r for r in example['files'] if not r['bundled']]))
            needed[dest] = (target['version'], names)
    return [pairs[k] for k in sorted(pairs)], needed


def verify_reports(directories, needed, catalogs):
    # Check signer set, completeness and addresses as in compile_catalogs.
    reports = _read_reports(directories, transcript={}, identities=set())
    if not needed.keys() <= reports.keys():
        raise ValueError('Incomplete survey')
    for key, (version, names) in sorted(needed.items()):
        if reports[key] != catalogs[key]:
            raise ValueError('Survey differs from pinned archive for ' + key)
        filename = key + '.json'
        path, = [folder / filename for folder in directories if (folder / filename).is_file()]
        raw = json_object(private_bytes(path, 16 << 20))
        metadata = raw['record']
        actual = {name: p['version'] for name, p in raw['packages'].items()}
        if (metadata['version'] != version or actual != names or
                reports[key] != (metadata['urls'][0], {n: p['hash'] for n, p in raw['packages'].items()})):
            raise ValueError('Survey versions or bytes differ for ' + key)


def compute():
    catalogs = _existing()
    matches, needed = manifest(list(examples()), catalogs, json.loads((ASSETS / 'Builds.json').read_bytes()))
    return catalogs, matches, needed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--surveys', type=Path, nargs='+')
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    catalogs, matches, needed = compute()
    if args.surveys is None and args.output is None:
        print('\n'.join(sorted(needed)))
        return
    if not args.surveys or not args.output:
        parser.error('Use --surveys and --output together')
    verify_reports(args.surveys, needed, catalogs)
    with args.output.open('x', encoding='utf-8', newline='\n') as stream:
        json.dump(matches, stream, ensure_ascii=False, indent=2)
        stream.write('\n')
    print('PASS', len(needed), 'targets,', len(matches), 'additional references,',
          sum(m['count'] for m in matches), 'applicable rows')


if __name__ == '__main__':
    main()
