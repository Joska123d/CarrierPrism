"""Reopen copied, signed iPhone fixtures in a packaged, offline worker.

The only input data are the four test bundles under the isolated lab tree.
URL strings are inert metadata. Never use a user's cache for this test.
"""
import json
from pathlib import Path
import shutil
import sys
import tempfile

from client import Client, ROOT, sha, t


def snapshot(folder):
    return {f.relative_to(folder):sha(f) for f in folder.rglob('*') if f.is_file()}


def main(exe):
    fixture=ROOT/'tmp/removal-fixture/Data/cdn'
    assert not any(p.is_symlink() or p.is_junction() for p in fixture.rglob('*'))
    original=snapshot(fixture)
    with tempfile.TemporaryDirectory(dir=ROOT/'tmp',prefix='source-compat-') as name:
        target=Path(name)
        store=target/'Data/cdn'
        shutil.copytree(fixture,store)
        files=sorted(store.rglob('metadata.json'))
        assert len(files)==4
        index,=(store/'indexes').glob('*.json')
        source=json.loads(index.read_bytes())['source_url']
        assert source.startswith('https://updates.cdn-apple.com/')
        old={p:json.loads(p.read_bytes()) for p in files}
        assert all(m['format']==1 and m['source_url']=='' for m in old.values())
        previous=None
        with Client(target,exe=exe) as app:
            assert app.command('health')['filesOnly']
            app.command('hello')
            for case in ['empty','populated','mixed','no-address','foreign','future','repaired']:
                for i,path in enumerate(files):
                    metadata=dict(old[path])
                    if case=='populated' or case=='mixed' and i%2:metadata['source_url']=source
                    if case=='no-address':del metadata['source_url']
                    if case=='foreign':metadata['source_url']='https://example.invalid/private-source'
                    if case=='future' and i==0:metadata['format']=21
                    path.write_text(json.dumps(metadata),encoding='utf-8')
                start=snapshot(store)
                result=app.command('disk',target=t,silent=True)
                assert result['ready']
                assert 'private-source' not in str(result) and 'private-source' not in str(app.events)
                rows={p['name']:p for p in result['rows'] if p['source']=='apple' and p['state']!='cloud'}
                assert set(rows)=={'MegaFon_ru','MobiCom_mn','MTN_cy','Tele2_ru'},sorted(rows)
                states=[p['state'] for p in rows.values()]
                print(case,states,flush=True)
                if case=='future':
                    assert states.count('error')==1 and states.count('saved')==3
                    assert rows['MegaFon_ru']['state']=='error'
                else:
                    assert states==['saved']*4
                    assert previous is None or rows==previous
                    previous=rows
                assert snapshot(store)==start
        assert snapshot(fixture)==original
        print('PASS 7 variants, 4 signed profiles, no cache mutations')


if __name__=='__main__':
    main(Path(sys.argv[1]))
