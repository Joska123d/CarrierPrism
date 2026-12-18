"""Opt-in live, file-only test. Use the clean output of qa/check_release.py.

Build an untrusted ZIP from known original files in a prior *test* folder.
No private data, invented signatures, hardware operations or existing user
profiles. The EXE must independently corroborate the files, model and signing
identity before they can be added to a second, empty test cache.
"""
import argparse
import hashlib
import json
import re
import time
import zipfile
from pathlib import Path
from client import ROOT,Client,sha


def run(args):
    exe=args.exe.resolve()
    assert exe.is_relative_to(ROOT/'artifacts') or exe.is_relative_to(ROOT/'tmp')
    assert all(re.fullmatch('[a-z0-9_]+',v) for v in (args.prior,args.tag))
    before=ROOT/'tmp'/args.prior
    after=ROOT/'tmp'/args.tag
    assert not after.exists() and before.resolve().is_relative_to(ROOT/'tmp')
    report=json.loads((before/'check.json').read_bytes())
    t=report['target']
    device=t['product']
    build=t['build']
    board=t['hardware'].lower().removesuffix('ap')
    cdn=before/'Data/cdn'
    ix=json.loads((cdn/'indexes'/f'{device}_{build}_{board}.json').read_bytes())
    doc=dict(source=ix['source_url'],product=device,hardware=board,build=build,version=t['version'],
             verification='Repeated direct Apple HTTPS source comparison only',
             signatureVerified=False,installable=False,contents={})
    assert doc['source'].endswith('_Restore.ipsw')
    folder=after/'Data/Originals'
    folder.mkdir(parents=True)
    test=folder/'verification-sample.zip'
    originals={}
    names=set()
    for entry in (cdn/device/build/board).glob('*/*.bundle.entry'):
        row=json.loads((entry/'metadata.json').read_bytes())
        name=row['bundle']
        names.add(row['identifier'].removeprefix('com.apple.')+' '+row['version'])
        base=entry/name
        for f in base.rglob('*'):
            if not f.is_file():continue
            k='Originals/'+name.removesuffix('.bundle')+'/'+f.relative_to(base).as_posix()
            originals[k]=f.read_bytes()
    assert names=={p['name']+' '+p['version'] for p in report['packages']}
    def write(blobs):
        with zipfile.ZipFile(test,'w') as archive:
            for k,v in sorted(blobs.items()):
                archive.writestr(k,v)
                doc['contents'][k]=hashlib.sha256(v).hexdigest()
            archive.writestr('Verification.json',json.dumps(doc,sort_keys=True,indent=2))
    write(originals)
    digest=sha(test)
    with Client(after, True, exe) as app:
        assert app.command('health')['filesOnly']
        app.command('hello',includeVersions=True)
        a=app.command('archive_check',filename=test.name)
        assert a['signed']==a['count']==len(names) and set(a['approved'])==names,a
        assert a['files']==len(originals) and a['target']==t and a['excluded']==[]
        assert not list(after.rglob('*.entry'))
        # Modify a byte and regenerate the JSON receipt after the initial
        # review. The previous selection cannot authorize the edited archive.
        item=next(k for k in originals if k.endswith('/carrier.plist'))
        write({**originals,item:originals[item]+b' '})
        denial=app.command('archive_import',filename=test.name,stamp=a['stamp'],fail=True)
        assert 'Архив отличается' in denial['message'] and 'Error:' not in denial['message']
        assert not list(after.rglob('*.entry'))
        write(originals)
        rebuilt=sha(test)
        disk=app.command('archive_import',filename=test.name,stamp=a['stamp'])
        assert sha(test)==rebuilt
        assert disk['ready'] and disk['target']==t
        passed={p['name']+' '+p['version'] for p in disk['rows'] if
                p['source']=='apple' and p['state']=='saved' and p['original']}
        assert passed==names
        assert not any(e['type']=='confirm' for e in app.events)
        assert len(list(after.rglob('*.entry')))==len(names)
        assert not list(after.rglob('*.ipsw'))
    with Client(after, False, exe) as reboot:
        assert reboot.command('health')['filesOnly']
        disk=reboot.command('disk',target=t)
        assert {p['name']+' '+p['version'] for p in disk['rows'] if
                p['source']=='apple' and p['state']=='saved'}==names
    print('PASS archive review, tamper rejection, explicit import and offline readback',
          device,build,digest,len(originals),sorted(names),sha(exe))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--exe',type=Path,default=ROOT/'artifacts/rebuilt/CarrierPrism.exe')
    parser.add_argument('--tag',default='archive_'+str(time.time_ns()))
    parser.add_argument('--prior',required=True)
    run(parser.parse_args())
