"""Freeze only public display fields, never package URLs, paths or installability."""
from pathlib import Path
import argparse,json,re
from versions_probe import ROOT,expected
from carrier_cdn.tablets import TABLETS, supported_product

asset=ROOT/'app/Assets/Builds.json'

def menu(folder):
    verification=json.loads((folder/'version-proof.json').read_bytes())
    assert verification['archive']==verification['apple']=='live'
    source=expected(folder/'Data/cdn/metadata',verification['per_model'])
    assert {p:len(rows) for p,rows in source.items()}==verification['per_model']
    keys=('label','version','build','channel','released')
    return {p:[{key:r[key] for key in keys} for r in rows] for p,rows in source.items()}

def check(source):
    assert len(source)>=31 + len(TABLETS) and set(TABLETS) <= set(source)
    for product,rows in source.items():
        assert supported_product(product)
        assert 1<len(rows)==len({(r['version'],r['build']) for r in rows})
        for r in rows:
            assert re.fullmatch(r'[0-9.]+',r['version'])
            assert re.fullmatch(r'[A-Za-z0-9]+',r['build'])
            assert r['channel'] in {'stable','rc','beta'}
            assert re.fullmatch(r'[0-9-]*',r['released'])
            assert set(r)=={'label','version','build','channel','released'}
            assert r['label'] and not any(k in r['label'] for k in ('/',':','\\','@','\n','\r'))
    print('PASS public version labels',len(source),'model identifiers',sum(map(len,source.values())),'choices')

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--live-proof',type=Path)
    parser.add_argument('--refresh',action='store_true')
    args=parser.parse_args()
    if args.refresh:
        rows=menu(args.live_proof.resolve(strict=True))
        check(rows)
        def compact(x):return json.dumps(x,ensure_ascii=False,separators=(',',':'))
        chunks=[f'  {compact(p)}: [\n    '+',\n    '.join(map(compact,data))+'\n  ]'
                for p,data in sorted(rows.items())]
        asset.write_bytes(("{\n"+",\n".join(chunks)+"\n}\n").encode())
    payload=json.loads(asset.read_bytes())
    check(payload)
    if args.live_proof:
        assert payload==menu(args.live_proof.resolve(strict=True))
        print('PASS embedded menus equal the verified online directory')
