"""Opt-in live test for a new Apple release. No USB, writes only in tmp/.
Example for iOS 27.4 beta 1 (24D5036h): python -B qa/check_release.py --product iPhone17,2 --build 24D5036h --bundle MTN_cy
"""
import argparse
import re
import time
from pathlib import Path
from client import ROOT, Client, save, sha


def run(args):
    exe = args.exe.resolve()
    assert exe.is_relative_to(ROOT/'artifacts') or exe.is_relative_to(ROOT/'tmp')
    assert re.fullmatch(r'i(?:Phone|Pad)[0-9]+,[0-9]+', args.product)
    assert re.fullmatch('[a-z0-9_]+', args.tag)
    folder = ROOT/'tmp'/args.tag
    assert not folder.exists(), 'Choose a new test folder'
    with Client(folder, True, exe) as app:
        details = app.command('health')
        assert details['filesOnly']
        hello = app.command('hello', includeVersions=True)
        device = next(x for x in hello['models'] if x['product'] == args.product)
        news = app.command('news', product=args.product, allModels=True, force=True,
                           preview=args.preview, betas=args.beta)
        assert news['fresh'] and news['latest'], news['warning']
        choice = (next(x for x in news['versions'] if x['build'] == args.build)
                  if args.build else news['latest'])
        target = dict(product=args.product, hardware=device['hardware'],
                      build=choice['build'], version=choice['version'])
        print('Apple catalog', target, 'current', news['latest']['label'], flush=True)
        diff=app.command('changes',target=target,autoPackages=True,favorites=args.bundle)
        proof=diff['sigcheck']
        assert proof['state'] in ('ready','rotated','adapted','ota'),proof
        if proof['state']!='ota':
            assert proof['checked']==3 and len(proof['analysis']['key'])==64
            assert proof['total']==proof['verified']==diff['total']
            assert proof['allGroups']>=proof['total'] and len(proof['fingerprint'])==64
            assert len(proof['analysis']['samples'])==3
        catalog = app.command('catalog', target=target)
        rows = [r for r in catalog['rows'] if r['source']=='apple']
        selected = [next(r for r in rows if r['name']==name) for name in args.bundle]
        assert selected and all(r['state']=='cloud' for r in selected)
        assert all(r.get('previewFacts') and len(r.get('features',{}))==30 and not r['original'] for r in selected)
        preview={r['key']:r['features'] for r in selected}
        assert not list(folder.rglob('*.bundle.entry'))
        assert set(diff['autoKeys'])=={r['key'] for r in selected}
        print(len(rows), [(r['name'],r['version']) for r in selected], flush=True)
        request = dict(target=target, mode='selection', keys=[r['key'] for r in selected])
        result = app.command('download', **request)
        assert result['status']=='verified' and not result['issues'], result['issues'][:1]
        assert result['saved']==result['fetched']==len(selected) and result['existing']==0
        assert all(r['state']=='saved' and len(r['features'])==30 for r in result['items'])
        assert all(not r.get('previewFacts') and preview[r['key']]==r['features'] for r in result['items'])
        original=app.command('compare_original',target=target,key=selected[0]['key'])
        assert original['same'] and original['signed'] and not original['changed'] and original['count']>=3
        assert not list(folder.rglob('*.ipsw'))
    with Client(folder, False, exe) as offline:
        assert offline.command('health')['filesOnly']
        restored = offline.command('hello',includeVersions=True)
        assert any(q['build']==choice['build'] for q in restored['versionLists'][args.product])
        repeat = offline.command('download', **request)
        assert repeat['status']=='verified' and repeat['fetched']==0 and not repeat['issues']
        assert repeat['existing']==repeat['saved']==len(selected)
        # Session witnesses never survive a restart. Exact matches may also
        # be confirmed by the immutable reference table for surveyed images.
        import zipfile
        board=target['hardware'].lower().removesuffix('ap')
        name=f"targets/{args.product}_{board}_{target['build']}.bin"
        with zipfile.ZipFile(ROOT/'engine/AppleCatalogs.zip') as refs:
            covered=name in refs.namelist()
        assert all(r['original'] for r in result['items'])
        assert all(r['original']==covered for r in repeat['items'])
        strip=lambda items:[{k:v for k,v in r.items() if k!='original'} for r in items]
        assert strip(repeat['items'])==strip(result['items'])
        disk = offline.command('disk', target=target)
        assert len([r for r in disk['rows'] if r['state']=='saved'])==len(selected)
        assert not list(folder.rglob('*.ipsw'))
    report = dict(sha256=sha(exe), target=target, latest=news['latest'], rows=len(rows),
                  packages=[dict(name=r['name'],version=r['version']) for r in selected],
                  first=result['fetched'], offline=repeat['existing'],proof=proof,original=original)
    save(folder/'check.json',report)
    print('PASS fresh release, verified packages and offline readback', report, flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--exe',type=Path,default=ROOT/'artifacts/rebuilt/CarrierPrism.exe')
    parser.add_argument('--tag',default='check_'+str(time.time_ns()))
    parser.add_argument('--product',required=True)
    parser.add_argument('--bundle',nargs='+',required=True)
    parser.add_argument('--build')
    parser.add_argument('--beta',action='store_true')
    parser.add_argument('--preview',action='store_true')
    run(parser.parse_args())
