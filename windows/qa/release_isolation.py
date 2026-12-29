"""Verify separation of neighboring Apple builds in one portable Data folder.

Run check_release.py for several targets with the same first --bundle.
Pass the names of those QA runs to this program. All inputs are read from
tmp. It copies caches to a new folder for the files-only offline exercise.
"""
import argparse
import json
import re
import shutil
import tempfile
from pathlib import Path

from client import Client, ROOT, sha, save
from original_reader import snapshot


def local(tag):
    assert re.fullmatch('[a-z0-9_]+', tag)
    root = ROOT / 'tmp' / tag
    assert root.resolve() == root and root.is_dir()
    report = json.loads((root / 'check.json').read_bytes())
    folder = root / 'Data' / 'cdn'
    assert folder.resolve() == folder
    # Test fixtures are local ordinary files, never follow a directory junction.
    for path in folder.rglob('*'):
        assert not path.is_symlink() and not path.is_junction()
    return folder, report


def verify(home, exe, sources):
    mixed = home / 'Data' / 'cdn'
    keys = [z['original']['key'] for _, z in sources]
    assert len(set(keys)) == len(keys) >= 2
    assert len({z['original']['item']['name'] for _, z in sources}) == 1
    assert all(z['sha256'] == sha(exe) and z['original']['same'] and z['original']['signed']
               for _, z in sources)
    expected = []
    for folder, report in sources:
        target = report['target']
        device, hw, build = target['product'], target['hardware'], target['build']
        board = hw.lower().removesuffix('ap')
        root = Path(device) / build / board
        assert (folder / root).resolve().is_relative_to(folder)
        index = f'{device}_{build}_{board}.json'
        if not mixed.exists():
            shutil.copytree(folder / 'metadata', mixed / 'metadata')
            (mixed / 'indexes').mkdir()
        shutil.copyfile(folder / 'indexes' / index, mixed / 'indexes' / index)
        shutil.copytree(folder / root, mixed / root)
        rows = {}
        for file in (mixed / root).glob('*/*.bundle.entry/metadata.json'):
            m = json.loads(file.read_bytes())
            assert (m['device'], m['build'], m['hardware']) == (device, build, board)
            name = m['bundle'].removesuffix('.bundle')
            data, digest = snapshot(file.parent / m['bundle'])
            assert data == {Path(k).as_posix():v for k, v in m['files'].items()}
            assert name not in rows
            rows[name] = dict(version=m['version'], digest=digest, files=len(data))
        assert {k:v['version'] for k,v in rows.items()} == {
            r['name']:r['version'] for r in report['packages']}
        first = report['original']
        assert rows[first['item']['name']]['digest'] == first['fingerprint']
        expected.append(dict(target=target, key=first['key'], rows=rows))
    before = {q.relative_to(mixed).as_posix():sha(q) for q in mixed.rglob('*')
              if q.is_file() and '.bundle.entry' in str(q)}
    invalid = 0
    for order in (expected, list(reversed(expected))):
        with Client(home, False, exe) as c:
            assert c.command('health')['filesOnly']
            for record in order:
                dest = record['target']
                rows = c.command('disk', target=dest)['rows']
                local_rows = {r['name']:r for r in rows if r['state']=='saved'}
                assert {k:r['version'] for k,r in local_rows.items()} == {
                    k:v['version'] for k,v in record['rows'].items()}
                assert record['key'] in {r['key'] for r in local_rows.values()}
                for other in keys:
                    if other != record['key']:
                        c.command('download', target=dest, mode='selection', keys=[other], fail=True)
                        invalid += 1
                result = c.command('download', target=dest, mode='selection', keys=[record['key']])
                assert result['status']=='verified' and not result['issues']
                assert not result['fetched'] and result['existing']==result['saved']==1
                assert [r['key'] for r in result['items']]==[record['key']]
    after = {q.relative_to(mixed).as_posix():sha(q) for q in mixed.rglob('*')
             if q.is_file() and '.bundle.entry' in str(q)}
    assert before == after and before
    return dict(binary=sha(exe), cases=expected, rejected=invalid, unchanged=len(before))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('tags', nargs='+')
    options = parser.parse_args()
    examples = [local(tag) for tag in options.tags]
    exe = ROOT / 'artifacts' / 'rebuilt' / 'CarrierPrism.exe'
    output = Path(tempfile.mkdtemp(dir=ROOT/'tmp', prefix='separate-'))
    print('QA folder', output.name, flush=True)
    tested = verify(output, exe, examples)
    save(output/'separation.json', tested)
    print('PASS distinct targets, foreign selections refused', tested['rejected'],
          'files unchanged', tested['unchanged'])
