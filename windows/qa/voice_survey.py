"""Reproduce the supplemental iPhone examples from Apple's public firmware.

Network access only on an explicit invocation. No USB, user data or installation.
Compare two independent runs with dev/voice_examples.py before using the results.
"""
import argparse
import json
from pathlib import Path

from resurvey import roster, snapshot, origin, reference, checks, firmware_download, _verify_identity
from guide_rescan import sources
from carrier_cdn.util import board_component
from carrier_semantics import board_parameters
from profile_info import nested, describe


def survey(example, available):
    target = example['target']
    device = target['product']
    board = board_component(target['hardware'])
    key = '_'.join([device, board, target['build']])
    url, product, hardware, code, version = available[key]
    if (device, board, target['version']) != (product, hardware, version):
        raise ValueError('Different source')
    expected = snapshot.catalog(device, code, board)
    items = {f['name'] + '.bundle': f for f in example['files'] if not f['bundled']}
    if not expected or items.keys() != expected.keys():
        raise ValueError('Incomplete example')
    result = {}
    with firmware_download(lambda: False, lambda msg: None), origin.apple_image(
            url, device, target['hardware'], code, version, repeat=True) as (image, reader):
        data = image.index()
        if (data['device'], data['hardware'], data['build'], data['ios'], data['source_url']) != (
                device, board, code, version, url) or data['profiles'].keys() != expected.keys():
            raise ValueError('Firmware identity or contents changed')
        for name, f in items.items():
            files = image.reference_files(name) if reader is not None else image._tree[name]
            meta = data['profiles'][name]
            _verify_identity(files, meta)
            if meta['version'] != f['version'] or reference.fingerprint(files) != expected[name]:
                raise ValueError('Package differs from approved example')
            origin.witness(device, code, board, name, files)
            groups = checks.verify_apple_signatures(files)
            if not groups:
                raise ValueError('Missing signed groups')
            settings = board_parameters(files, board)
            if [value for _, value in describe(settings)] != f['values']:
                raise ValueError('Previous public features differ: '+key+' / '+name)
            airplane = nested(settings, 'IMSConfig', 'AllowWiFiCallingInAirplaneMode')
            if airplane is not None and type(airplane) is not bool:
                raise ValueError('Unsupported VoWiFi flag')
            result[name] = dict(version=meta['version'], fingerprint=expected[name].hex(),
                                signed=len(groups), airplane=airplane)
    return dict(target=target, key=key, packages=result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--reverse', action='store_true')
    parser.add_argument('--target', action='append')
    options = parser.parse_args()
    inventory = dict(roster())
    if not __debug__:
        raise ValueError('Assertions required')
    rows = [g for g in sources() if g['target']['product'].startswith('iPhone')]
    options.output.mkdir(parents=True, exist_ok=False)
    failures = []
    done = 0
    for g in reversed(rows) if options.reverse else rows:
        t = g['target']
        key = '_'.join([t['product'], board_component(t['hardware']), t['build']])
        if options.target and key not in options.target:
            continue
        try:
            data = survey(g, inventory)
            values = [q['airplane'] for q in data['packages'].values()]
            with (options.output / (key+'.json')).open('x', encoding='utf-8') as stream:
                json.dump(data, stream, sort_keys=True, separators=(',', ':'))
            print(key, len(values), 'true', values.count(True), 'false', values.count(False), flush=True)
            done += 1
        except Exception as exc:
            failures.append((key, type(exc).__name__, str(exc)[:152]))
            print('FAILED', failures[-1], flush=True)
    if failures or not done or options.target and len(set(options.target)) != done:
        raise ValueError('Incomplete voice survey')
    print('PASS', done)


if __name__ == '__main__':
    main()
