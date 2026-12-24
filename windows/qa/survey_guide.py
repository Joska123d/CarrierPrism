"""Reproduce the model-specific, public fields from the authenticated catalog.
No device access and no telemetry. Run only on a fresh isolated QA copy.
"""
import argparse
import json
from pathlib import Path
import re
from client import Client, ROOT, sha, save
from reference_fields import check_complete, public_details


def survey(source, output, exe, *, include_bundled=False):
    # The input is only a target. Never supply its local files to the new EXE.
    target = json.loads(source.read_bytes())['target']
    assert set(target) == {'product', 'hardware', 'build', 'version'}
    assert re.fullmatch(r'i(?:Phone|Pad)\d+,\d+', target['product'])
    assert re.fullmatch(r'[A-Za-z0-9]+AP', target['hardware'])
    assert re.fullmatch(r'[A-Za-z0-9]+', target['build'])
    assert re.fullmatch(r'\d+(?:\.\d+){1,2}', target['version'])
    assert not output.exists()
    fields = json.loads((ROOT/'app/Assets/GuideExamples.json').read_bytes())['fields']
    assert len(fields) == len(set(fields)) == 31
    with Client(output, True, exe) as app:
        assert app.command('health')['filesOnly']
        scan = app.command('changes', target=target, autoPackages=False, favorites=[])
        proof = scan['sigcheck']
        check_complete(proof, scan['total'])
        catalog = app.command('catalog', target=target)['rows']
        rows = [r for r in catalog if r['source']=='apple']
        assert len(rows) == proof['verified'] == proof['total'] == scan['total']
        assert len(rows) == len({(r['name'],r['version']) for r in rows})
        assert all(r['state']=='cloud' and r.get('previewFacts') and list(r['features'])==fields for r in rows)
        assert not list(output.rglob('*.bundle.entry')) and not list(output.rglob('*.ipsw'))
        files = []
        bundled = [r for r in catalog if r['source']=='app'] if include_bundled else []
        assert all(r['state']=='included' and list(r['features'])==fields for r in bundled)
        for r in sorted(rows+bundled,key=lambda x:x['name']+'@'+x['version']):
            values = list(r['features'].values())
            assert all(isinstance(v,str) and len(v)<115 and not re.search(r'https?://|[A-Za-z]:[\\/]|[\r\n\x00]',v) for v in values)
            files.append(dict(name=r['name'], version=r['version'], bundled=r['source']=='app',
                              international=r['globalFlag'], values=values, **public_details(r)))
    sample = dict(target=target, files=files)
    save(output/'facts.json',sample)
    save(output/'proof.json', dict(exe=sha(exe), proof=proof, file=sha(output/'facts.json')))
    print('PASS',target, len(rows), 'Apple files,', len(bundled),'included. Every row authenticated.', sha(output/'facts.json'),flush=True)


if __name__ == '__main__':
    args = argparse.ArgumentParser()
    args.add_argument('source',type=Path)
    args.add_argument('name')
    args.add_argument('--exe',type=Path,default=ROOT/'artifacts/rebuilt/CarrierPrism.exe')
    opts = args.parse_args()
    assert re.fullmatch('[a-z0-9_]+', opts.name)
    survey(opts.source, ROOT/'tmp'/opts.name, opts.exe)
