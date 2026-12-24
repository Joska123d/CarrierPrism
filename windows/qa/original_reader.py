"""Reconcile local, live and post-restart profile evidence in isolated files-only mode.

Use only a previously captured QA fixture under tmp. No USB operations, no
installed application folder, no extraction of a complete firmware image.
"""
import argparse
import hashlib
import json
import shutil
import tempfile
import time
from pathlib import Path

from client import Client, ROOT, sha


def snapshot(folder):
    """Derive a comparison value independently from the packaged module."""
    data={p.relative_to(folder).as_posix():sha(p) for p in folder.rglob('*') if p.is_file()}
    record=hashlib.sha256()
    for path in sorted(data):
        blob=path.encode('utf-8')
        record.update(len(blob).to_bytes(4,'big')+blob+bytes.fromhex(data[path]))
    return data,record.hexdigest()


def original_reply(status,target,requested):
    item=status['item']
    assert status['target']==target and status['key']==requested['key']
    assert status['same'] and status['signed'] and status['changed']==0 and status['count']>0
    assert item['state']=='saved' and item['original'] and not item['previewFacts']
    assert all(item[field]==requested[field] for field in ('key','name','version','source'))
    assert item['source']=='apple' and item['features']
    return item


def inspect(exe,fixture,release_index,online=False,negative=False):
    root=fixture.resolve(strict=True)
    cdn=root/'Data/cdn'
    assert root.is_relative_to(ROOT/'tmp') and release_index.resolve().is_relative_to(ROOT/'tmp')
    (index,)=list((cdn/'indexes').glob('*.json'))
    data=json.loads(index.read_bytes())
    model=data['device']
    value=json.loads(release_index.read_bytes())['models'][model]
    assert data['source_url']==value['url'] and value['build']==data['build']
    target=dict(product=model,hardware=data['hardware'].upper().removesuffix('AP')+'AP',
                build=value['build'],version=value['version'])
    (entry,)=list((cdn/model/target['build']).rglob('MobiCom_mn.bundle.entry'))
    assert entry.resolve().is_relative_to(cdn)
    info=entry/'metadata.json'
    payload=entry/'MobiCom_mn.bundle'
    _,initial=snapshot(entry)
    names,digest=snapshot(payload)
    assert names and names=={k.replace('\\','/'):v for k,v in json.loads(info.read_bytes())['files'].items()}
    print('fixture',target,len(names),digest,'exe',sha(exe),flush=True)
    with tempfile.TemporaryDirectory(dir=ROOT/'tmp',prefix='Сверка Apple ') as work:
        home=Path(work)/'Проверка кеша'
        output=home/'Data/cdn'
        local=output/entry.relative_to(cdn)
        shutil.copytree(entry,local)
        for src,where in [(index,'indexes'),(release_index,'metadata')]:
            (output/where).mkdir()
            shutil.copyfile(src,output/where/src.name)
        record=local/'metadata.json'
        before=record.read_bytes()
        def verify_disk(app,valid):
            rows=app.command('disk',target=target)['rows']
            (row,)=[p for p in rows if p['name']=='MobiCom_mn']
            if valid:
                assert row['state']=='saved' and row['original'] and row['features']
            else:
                assert row['state']=='error' and not row['original'] and not row['features']
            return row
        with Client(home,online,exe) as app:
            assert app.command('health')['filesOnly']
            app.command('hello')
            row=verify_disk(app,True)
            for kind in (['valid','metadata'] if negative else ['valid']):
                if kind=='metadata':
                    record.write_bytes(before[:len(before)//2])
                    verify_disk(app,False)
                expected=snapshot(local)[1]
                if online:
                    started=time.monotonic()
                    result=app.command('compare_original',target=target,key=row['key'])
                    assert result['same'] and result['signed'] and result['fingerprint']==digest
                    assert result['count']==len(names) and not result['changed']
                    assert result['target']==target and result['key']==row['key']
                    if kind=='valid':
                        item=original_reply(result,target,row)
                        for k in ('features','deviceEvidence','voiceModes','globalFlag'):
                            assert item.get(k)==row.get(k),k
                    else:
                        assert result['item'] is None
                    print('network',kind,round(time.monotonic()-started,2),digest,flush=True)
                else:
                    # The cache can prove an archived match offline but must
                    # never pretend to have refreshed its independent source.
                    error=app.command('compare_original',target=target,key=row['key'],fail=True)
                    assert not error.get('data')
                assert snapshot(local)[1]==expected
                if kind=='metadata':
                    verify_disk(app,False)
                    record.write_bytes(before)
                    assert verify_disk(app,True)['features']==row['features']
            assert all(e.get('type')!='confirm' for e in app.events)
        with Client(home,False,exe) as offline:
            assert offline.command('health')['filesOnly']
            offline.command('hello')
            current=verify_disk(offline,True)
            assert current['key']==row['key'] and current['features']==row['features']
        assert snapshot(local)[1]==initial==snapshot(entry)[1]
        assert not list(home.rglob('*.ipsw'))
        print('PASS',model,'online' if online else 'offline','negative',negative,
              'restart',row['version'],len(row['features']),'features',flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('exe',type=Path)
    parser.add_argument('fixture',type=Path)
    parser.add_argument('index',type=Path)
    parser.add_argument('--online',action='store_true')
    parser.add_argument('--negative',action='store_true')
    args=parser.parse_args()
    inspect(args.exe.resolve(),args.fixture,args.index,args.online,args.negative)
