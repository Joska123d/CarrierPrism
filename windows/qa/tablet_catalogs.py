"""Reproduce the two M1 iPad Pro 11 variants and an M5 using actual catalogs.

Run on the isolated build with --online to create the three fixtures. Without
that option all reads are offline. No user folder or USB connection is used.
"""
import argparse
from client import Client, ROOT

TABLETS={
    'iPad13,6':('J518AP','m1'),
    'iPad13,7':('J518xAP','m1x'),
    'iPad17,2':('J818AP','m5'),
}
NAMES=('MegaFon_ru','MobiCom_mn','MTS_ru')


def selected(app,target,method):
    catalog=app.command(method,target=target)
    rows=[row for row in catalog['rows'] if row['source']=='apple' and row['name'] in NAMES]
    assert catalog['ready'] and len(rows)==len(NAMES) and {r['name'] for r in rows}==set(NAMES)
    return {r['name']:r for r in rows}


def inspect(rows):
    return {name:(r['version'],r['state'],r['eligible'],r.get('deviceEvidence')) for name,r in rows.items()}


def check(product,online,*,compare=True):
    board,tag=TABLETS[product]
    folder=ROOT/'tmp'/('tablet-catalog-'+tag)
    target=dict(product=product,hardware=board,build='24C69',version='27.3')
    assert folder.resolve().parent==ROOT/'tmp'
    if online:
        with Client(folder,True) as app:
            assert app.command('health')['filesOnly']
            models=app.command('hello',includeVersions=True)['models']
            assert any(r['product']==product and r['hardware'].lower()==board.lower() for r in models)
            rows=selected(app,target,'catalog')
            print('before',product,inspect(rows),flush=True)
            result=app.command('download',target=target,mode='selection',keys=[rows[n]['key'] for n in NAMES])
            assert result['status']=='verified' and not result['issues'],result['issues'][:1]
            assert result['saved']==result['fetched']+result['existing']==len(NAMES)
            assert not list(folder.rglob('*.ipsw'))
            if compare:
                for name in NAMES:
                    status=app.command('compare_original',target=target,key=rows[name]['key'])
                    from original_reader import original_reply
                    original_reply(status,target,rows[name])
                    assert status['signed'] and status['same'] and not status['changed']
            current=inspect({r['name']:r for r in result['items']})
            print('after',product,current,flush=True)
    assert (folder/'Data/cdn/indexes').is_dir()
    with Client(folder) as app:
        assert app.command('health')['filesOnly']
        app.command('hello')
        rows=selected(app,target,'disk')
        print('disk',product,inspect(rows),flush=True)
        if online:
            assert current==inspect(rows),'download receipt differs from a fresh read'
        assert all(r['state']=='saved' and r['version']=='74.0' for r in rows.values())
        # The 1/2 TB variant uses J518X. Some downloads contain an
        # override only for J518, even in a shared firmware image.
        assert rows['MobiCom_mn']['eligible']==(product!='iPad13,7')
        assert all(rows[name]['eligible']==(product=='iPad13,6') for name in ('MegaFon_ru','MTS_ru'))
        assert len({r['key'] for r in rows.values()})==len(rows)
        print('PASS',product,board,'signed, offline and eligible by hardware',flush=True)
        return {r['key'] for r in rows.values()}


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--online',action='store_true')
    parser.add_argument('--product',choices=TABLETS)
    opts=parser.parse_args()
    all_keys=set()
    for product in ([opts.product] if opts.product else TABLETS):
        keys=check(product,opts.online)
        assert not all_keys.intersection(keys)
        all_keys.update(keys)
