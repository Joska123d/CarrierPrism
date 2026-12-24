"""Live regression: an exact original can still have an unconfirmed signature.

This only tests the files-only interface and the public iPad Air 4 Apple image.
No iPad, USB, private credentials, app Data or full firmware download is needed.
Run this with the kit315 interpreter from a completed build.
"""
import argparse
import hashlib
import json
import os
import re
import sys
import time
import zipfile
from client import ROOT,Client,sha

sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
from carrier_cdn import origin,reference
from carrier_cdn.download_retry import firmware_download

SOURCE=('https://updates.cdn-apple.com/2024FallSeed/fullrestores/072-10993/'
        '3FCE4A28-1F24-4A7F-82B8-E707C30199BE/iPad_Fall_2020_18.2_22C5125e_Restore.ipsw')
TARGET=dict(product='iPad13,2',hardware='J308AP',build='22C5125e',version='18.2')
UNCONFIRMED='0761247efeb5f73c7fdbd45f9370eb8334768071a20de92e47d12c184b3f3b47'


def offline(base,exe):
    """Re-open without any session witnesses, then check a damaged copy."""
    bundle=next((base/'Data/cdn').rglob('MTS_ru.bundle.entry'))/'MTS_ru.bundle'
    support=bundle/'supported_devices.plist'
    pristine=support.read_bytes()
    before=sha(support)
    with Client(base,False,exe) as app:
        assert app.command('health')['filesOnly']
        def verify(expected):
            disk=app.command('disk',target=TARGET)
            rows={p['name']:p for p in disk['rows'] if p['source']=='apple'}
            assert len(rows)==305 and disk['ready']
            assert rows['MySIM']['state']=='cloud' and not rows['MySIM']['original']
            assert rows['MTS_ru']['state']==expected,rows['MTS_ru']['state']
            assert rows['MTS_ru']['original']==(expected=='saved')
            assert bool(rows['MTS_ru']['features'])==(expected=='saved')
            assert not any(e['type']=='confirm' for e in app.events)
        verify('saved')
        try:
            support.write_bytes(pristine+b' ')
            verify('error')
        finally:
            support.write_bytes(pristine)
        assert sha(support)==before
        verify('saved')
    print('PASS offline restart, damage detected, recovery without a network request')


def run(tag):
    assert __debug__ and re.fullmatch('[a-z0-9_]+',tag)
    exe=ROOT/'artifacts/rebuilt/CarrierPrism.exe'
    base=ROOT/'tmp'/tag
    assert not base.exists() and base.resolve().is_relative_to(ROOT/'tmp')
    folder=base/'Data/Originals'
    folder.mkdir(parents=True)
    test=folder/'mixed-originals.zip'
    t=TARGET
    doc=dict(source=SOURCE,**{**t,'hardware':'j308'},
             verification='Repeated direct Apple HTTPS source comparison only',
             signatureVerified=False,installable=False,contents={})
    with firmware_download(lambda:False,lambda msg:None), \
         origin.apple_image(SOURCE,t['product'],t['hardware'],t['build'],t['version'],repeat=True) as (image,_), \
         zipfile.ZipFile(test,'x') as out:
        for name in ('MySIM','MTS_ru'):
            files=image.reference_files(name+'.bundle')
            if name=='MySIM':
                assert reference.fingerprint(files).hex()==UNCONFIRMED
            for key,body in sorted(files.items()):
                member='Originals/'+name+'/'+key
                out.writestr(member,body)
                doc['contents'][member]=hashlib.sha256(body).hexdigest()
        out.writestr('Verification.json',json.dumps(doc,sort_keys=True,indent=2))
    original=sha(test)
    with Client(base,True,exe) as app:
        assert app.command('health')['filesOnly']
        app.command('hello',includeVersions=True)
        a=app.command('archive_check',filename=test.name)
        assert a['count']==2 and a['signed']==1 and a['target']==t,a
        assert a['files']==len(doc['contents']) and a['approved']==['MTS_ru 60.5'],a
        assert a['excluded']==['MySIM 60.5.3'],a
        assert not list(base.rglob('*.entry'))
        disk=app.command('archive_import',filename=test.name,stamp=a['stamp'])
        assert disk['ready'] and disk['target']==t
        assert {p['name'] for p in disk['rows'] if p['source']=='apple' and
                p['state']=='saved' and p['original']}=={'MTS_ru'}
        assert not any(e['type']=='confirm' for e in app.events)
        assert [f.name for f in base.rglob('*.entry')]==['MTS_ru.bundle.entry']
        assert sha(test)==original and not list(base.rglob('*.ipsw'))
    offline(base,exe)
    assert sha(test)==original
    print('PASS 2 originals, 1 approved, 1 excluded, ZIP unchanged, files only',sha(exe))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--tag',default='mixed_'+str(time.time_ns()))
    run(parser.parse_args().tag)
