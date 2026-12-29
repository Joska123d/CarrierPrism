"""Prepare an isolated public fixture over HTTPS. No USB, no user Data folder."""
from pathlib import Path
import argparse
import os
import re
import shutil
import tempfile

from endurance import PACKAGES, checked, decode_targets, digest, inventory, validate_fixture
from client import Client, ROOT, sha


def main():
    if not __debug__ or os.name != 'nt':
        raise RuntimeError('Run without -O on Windows')
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('label')
    parser.add_argument('exe', type=Path)
    parser.add_argument('sha256')
    args = parser.parse_args()
    base = checked(ROOT / 'tmp', 'tmp')
    exe = checked(args.exe.absolute(), 'tmp', 'artifacts')
    if (not re.fullmatch('[a-z][a-z0-9_]{0,40}', args.label) or (base / args.label).exists()
            or exe.name != 'CarrierPrism.exe' or (exe.parent / 'CarrierPrism.dll').exists()
            or sha(exe) != args.sha256):
        parser.error('Expected an unused label, a one-file build and its lowercase SHA-256')
    with tempfile.TemporaryDirectory(dir=base, prefix='public-cache-') as tmp:
        home = Path(tmp)
        with Client(home, True, exe, runtime=home/'runtime') as app:
            assert app.command('health', silent=True)['filesOnly']
            for (target, total, size), names in zip(decode_targets(), PACKAGES, strict=True):
                result = app.command('catalog', target=target, silent=True)
                rows = result['rows']
                assert len(rows) == size
                chosen = [r for r in rows if r['source']=='apple' and r['name'] in names]
                assert len(chosen) == total and {r['name'] for r in chosen} == set(names)
                outcome = app.command('download', target=target, mode='selection', silent=True,
                                      keys=[r['key'] for r in chosen])
                assert outcome['status']=='verified' and not outcome['issues']
                assert outcome['fetched']==outcome['saved']==total
                assert len(outcome['items'])==total and all(r['original'] for r in outcome['items'])
                print(target['product'], target['build'], total, flush=True)
        cache = checked(home/'Data/cdn', 'tmp')
        items = inventory(cache)
        selection = {n:h for n,h in items.items() if not n.startswith('metadata/')}
        validate_fixture(cache, selection)
        out = base / args.label
        out.mkdir()
        for rel, expected in selection.items():
            dest=out / rel
            dest.parent.mkdir(parents=True, exist_ok=True)
            checked(dest.parent,'tmp')
            with (cache/rel).open('rb') as src, dest.open('xb') as f:
                shutil.copyfileobj(src, f)
            assert sha(dest) == expected
        assert inventory(out) == selection
        print('PASS cache fixture', args.label, len(selection), digest(selection))


if __name__ == '__main__':
    main()
