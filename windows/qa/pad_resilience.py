"""Verify an isolated Apple iPadOS 27.3 download, then interrupt individual files.

First populate tmp/tablet-catalog-m5 with tablet_catalogs.py --online
--product iPad17,2. Only a temporary copy is changed, with networking off.
"""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import tempfile

from client import Client, ROOT
from resurvey import checks, reference, snapshot, _verify_identity
from tablet_catalogs import NAMES, selected


def verify(tree):
    root=tree/'Data/cdn'
    index=json.loads((root/'indexes/iPad17,2_24C69_j818.json').read_bytes())
    assert index['device']=='iPad17,2' and index['build']=='24C69' and index['hardware'].lower()=='j818'
    assert index['ios']=='27.3' and index['catalogReview']==1
    print('profiles',len(index['profiles']),'aliases',len(index['aliases']),
          'bytes',index['downloaded_bytes'],'requests',index['http_requests'])
    records=[]
    for name in NAMES:
        key=name+'.bundle'
        entry=root/'iPad17,2/24C69/j818/74.0'/(key+'.entry')
        metadata=json.loads((entry/'metadata.json').read_bytes())
        assert metadata['bundle']==key and metadata['source_url']==index['source_url']
        data={p.relative_to(entry/key).as_posix():p.read_bytes() for p in (entry/key).rglob('*') if p.is_file()}
        assert {k.replace('\\','/'):v for k,v in metadata['files'].items()}=={
            k:hashlib.sha256(v).hexdigest() for k,v in data.items()}
        _verify_identity(data,index['profiles'][key])
        assert 'common' in checks.verify_apple_signatures(data)
        digest=reference.fingerprint(data)
        assert digest==snapshot.lookup('iPad17,2','24C69','J818AP',key)
        print('verified',name,len(data),digest.hex())
        for path,body in data.items():
            assert body
            records.append((name,(entry/key/path).relative_to(tree),body))
    return records


def test(folder):
    tmp=(ROOT/'tmp').resolve(strict=True)
    home=(tmp/folder).resolve(strict=True)
    assert home.parent==tmp and home.name==folder
    source=verify(home)
    target=dict(product='iPad17,2',hardware='J818AP',version='27.3',build='24C69')
    with tempfile.TemporaryDirectory(dir=tmp,prefix='test-tablet-') as scratch:
        work=Path(scratch)
        shutil.copytree(home/'Data',work/'Data')
        with Client(work) as app:
            assert app.command('health',silent=True)['filesOnly']
            app.command('hello',silent=True)
            def read():
                return selected(app,target,'disk')
            def clean(rows):
                return {n:(r['state'],r['eligible'])for n,r in rows.items()}
            valid=read()
            base=clean(valid)
            assert base=={n:('saved',n=='MobiCom_mn')for n in NAMES}
            assert all(row['original'] and row['features'] and row['deviceEvidence'] for row in valid.values())
            failures=restored=0
            for name,path,blob in source:
                # Exercise a mid-write interruption and an absent file on the same worker.
                for missing in (False,True):
                    local=work/path
                    assert local.resolve().is_relative_to(work) and local.read_bytes()==blob
                    if missing:
                        local.unlink()
                    else:
                        local.write_bytes(blob[:len(blob)//2])
                    try:
                        fresh=read()
                        current=clean(fresh)
                        assert current[name][0]=='error',(name,path.name,current)
                        assert not any(fresh[name].get(k)for k in ('original','features','deviceEvidence','previewFacts'))
                        assert all(current[n]==base[n] for n in NAMES if n!=name)
                        assert all(fresh[n]['features']==valid[n]['features'] and fresh[n]['original']
                                   for n in NAMES if n!=name)
                        failures+=1
                    finally:
                        local.write_bytes(blob)
                    recovered=read()
                    assert clean(recovered)==base and recovered[name]['features']==valid[name]['features']
                    assert recovered[name]['original'] and recovered[name]['deviceEvidence']==valid[name]['deviceEvidence']
                    restored+=1
            assert not list(work.rglob('*.ipsw'))
        assert all((home/path).read_bytes()==blob for _,path,blob in source)
        print('PASS isolated files',len(source),'rejected',failures,'restored',restored)


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--fixture',choices=['tablet-catalog-m5','tablet-catalog-m5-improved'],
                        default='tablet-catalog-m5')
    test(parser.parse_args().fixture)
