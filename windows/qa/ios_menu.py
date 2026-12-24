"""Freeze only public display fields, never package URLs, paths or installability."""
from pathlib import Path
import argparse,json,re,os,tempfile
from datetime import date
from versions_probe import ROOT,expected,display_digest
from carrier_cdn.tablets import TABLETS, supported_product

asset=ROOT/'app/Assets/Builds.json'

def menu(folder):
    verification=json.loads((folder/'version-proof.json').read_bytes())
    assert verification['archive']==verification['apple']=='live'
    source=expected(folder/'Data/cdn/metadata',verification['per_model'],live=True)
    if display_digest(source)!=verification.get('menu_sha256'):
        raise ValueError('Public build list changed after verification. Repeat versions_probe.py.')
    assert {p:len(rows) for p,rows in source.items()}==verification['per_model']
    keys=('label','version','build','channel','released')
    return {p:[{key:r[key] for key in keys} for r in rows] for p,rows in source.items()}

def check(source):
    if not __debug__:
        raise RuntimeError('Menu verification requires assertions')
    assert len(source)>=31 + len(TABLETS) and set(TABLETS) <= set(source)
    for product,rows in source.items():
        assert supported_product(product)
        assert 1<len(rows)==len({r['build'] for r in rows})
        for r in rows:
            assert re.fullmatch(r'[1-9][0-9]{0,2}(?:\.[0-9]{1,3}){1,3}',r['version'])
            assert int(r['version'].split('.')[0])>=18
            assert re.fullmatch(r'[0-9]{1,3}[A-Z][0-9]{1,6}[a-z]?',r['build'])
            channel=r['channel']
            assert channel in ('stable','rc','beta')
            seed=r'(?: [1-9][0-9]{0,2}(?:\.[0-9]{1,3})?)?'
            suffix={'stable':'','rc':' RC'+seed,'beta':' beta'+seed}[channel]
            assert re.fullmatch(re.escape(r['version'])+suffix+r'(?: · OTA)?',r['label'])
            assert r['released']=='' or date.fromisoformat(r['released']).isoformat()==r['released']
            assert set(r)=={'label','version','build','channel','released'}
            assert r['label'] and not any(k in r['label'] for k in ('/',':','\\','@','\n','\r'))
    print('PASS public version labels',len(source),'model identifiers',sum(map(len,source.values())),'choices')

def replace_menu(rows,path):
    check(rows)
    previous=json.loads(path.read_bytes())
    # A short HTTP 200 or accidental filtering can erase history even when
    # every model still has a plausible list of builds.
    for model,older in previous.items():
        now={(v['version'],v['build']) for v in rows.get(model,())}
        missing={(v['version'],v['build']) for v in older}-now
        if missing:
            raise ValueError('Review missing releases for '+model+': '+str(len(missing)))
    def compact(x):return json.dumps(x,ensure_ascii=False,separators=(',',':'))
    chunks=[f'  {compact(p)}: [\n    '+',\n    '.join(map(compact,data))+'\n  ]'
            for p,data in sorted(rows.items())]
    payload=("{\n"+",\n".join(chunks)+"\n}\n").encode()
    if json.loads(payload)!=rows:raise ValueError('Menu data changed during serialization')
    with tempfile.NamedTemporaryFile(dir=path.parent,delete=False) as handle:
        temp=Path(handle.name)
        try:
            handle.write(payload)
            handle.flush()
            os.fsync(handle.fileno())
        except BaseException:
            handle.close()
            temp.unlink(missing_ok=True)
            raise
    try:
        os.replace(temp,path)
    finally:
        temp.unlink(missing_ok=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--live-proof',type=Path)
    parser.add_argument('--refresh',action='store_true')
    args=parser.parse_args()
    if args.refresh:
        rows=menu(args.live_proof.resolve(strict=True))
        replace_menu(rows,asset)
    payload=json.loads(asset.read_bytes())
    check(payload)
    if args.live_proof:
        assert payload==menu(args.live_proof.resolve(strict=True))
        print('PASS embedded menus equal the verified online directory')
