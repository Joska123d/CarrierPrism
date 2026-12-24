"""Online integration check in a new temporary directory. Uses no device.

An isolated directory containing only public Apple test packages is required.
Never point this test at the installed Data folder or a customer backup.
"""
import argparse
import json
import re
import shutil
import time
from client import ROOT,Client,sha


def check(exe,prior,tag):
    assert __debug__ and all(re.fullmatch('[a-z0-9_]+',s) for s in (tag,prior))
    home=ROOT/'tmp'/tag
    before=ROOT/'tmp'/prior/'Data/cdn'
    assert not home.exists() and before.resolve().is_relative_to((ROOT/'tmp').resolve())
    assert home.resolve().is_relative_to((ROOT/'tmp').resolve())
    source,=(before/'indexes').glob('iP*.json')
    header=json.loads(source.read_bytes())
    model,build,board=map(header.get,('device','build','hardware'))
    assert re.fullmatch(r'i(?:Phone|Pad)[0-9]+,[0-9]+',model)
    assert re.fullmatch(r'[0-9]+[A-Z][0-9]+[a-z]?',build)
    assert re.fullmatch(r'[a-z][0-9][a-z0-9]*',board)
    t=dict(product=model,build=build,hardware=board.upper()+'AP',version=header['ios'])
    root=home/'Data/cdn'
    local=root/'indexes'/source.name
    local.parent.mkdir(parents=True)
    old=source.read_bytes()[:83]
    local.write_bytes(old)
    for folder in ('metadata',model):
        area=before/folder
        assert area.resolve().is_relative_to(before.resolve())
        assert not any(f.is_symlink() or f.is_junction() for f in area.rglob('*'))
        shutil.copytree(area,root/folder)

    def inventory():
        return {p.relative_to(root):sha(p) for p in (root/model).rglob('*') if p.is_file()}

    files=inventory()
    existing={p.name.removesuffix('.bundle.entry') for p in (root/model).rglob('*.bundle.entry')}
    assert files and existing

    def readback(disk):
        assert disk['ready'] and disk['target']==t
        assert len([r for r in disk['rows'] if r['source']=='apple'])==len(header['profiles'])
        assert {r['name'] for r in disk['rows'] if r['source']=='apple'
                and r['original'] and r['state']=='saved'}==existing
        assert inventory()==files

    with Client(home,True,exe) as app:
        assert app.command('health')['filesOnly']
        app.command('disk',target=t,fail=True)
        assert local.read_bytes()==old and not list(local.parent.glob('*.damaged'))
        readback(app.command('catalog',target=t,previewRows=True))
        assert not any(e['type']=='confirm' for e in app.events)
    backup,=local.parent.glob('*.damaged')
    assert backup.read_bytes()==old
    fixed=sha(local)
    assert json.loads(local.read_bytes())['profiles'].keys()==header['profiles'].keys()
    with Client(home,False,exe) as restart:
        assert restart.command('health')['filesOnly']
        readback(restart.command('disk',target=t))
    assert sha(local)==fixed and backup.read_bytes()==old and not list(home.rglob('*.ipsw'))
    print('PASS index repair',model,build,len(header['profiles']),'rows,',len(existing),
          'cached,',len(files),'unchanged files, offline restart, EXE',sha(exe))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--prior',required=True)
    parser.add_argument('--tag',default='repair_'+str(time.time_ns()))
    args=parser.parse_args()
    check(ROOT/'artifacts/rebuilt/CarrierPrism.exe',args.prior,args.tag)
