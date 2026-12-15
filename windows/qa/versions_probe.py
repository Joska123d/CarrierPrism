"""Verify all model-specific menus against Discovery using a disposable Data directory."""
from client import Client,ROOT,sha,save
from pathlib import Path
import argparse,collections,shutil,sys,re,json,time
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
import cs_releases as nw

def expected(folder,models):
    reader=nw.Discovery(folder)
    index=reader.load(offline=True)
    apple,_=nw.apple_feed.cached(reader)
    return {p:nw._merged(reader.records(index,p),nw.apple_feed.record(apple.get(p),p)) for p in models}

def verify(config):
    assert re.fullmatch('[a-z0-9_]+',config.tag)
    home=ROOT/'tmp'/config.tag
    home.mkdir(exist_ok=False)
    directory=home/'Data/cdn/metadata'
    if config.cache:
        directory.mkdir(parents=True)
        for name in ('ios-index.json','apple-releases.json','http-state.json'):
            file=config.cache/name
            if file.is_file():shutil.copyfile(file,directory/name)
    result={}
    def hashes():
        return {p.name:sha(p) for p in directory.glob('*.json')}
    with Client(home,config.online,config.exe) as client:
        before=hashes()
        client.command('health')
        start=time.perf_counter()
        hello=client.command('hello',includeVersions=True)
        result['initial_ms']=round(1000*(time.perf_counter()-start))
        assert before==hashes()
        products=[model['product'] for model in hello['models']]
        assert len(products)==len(set(products))==65 and sum(p.startswith("iPad") for p in products)==34
        if config.cache:
            assert hello['versionLists']==expected(directory,products)
            print('PASS cached menu on first hello, all',len(products),'products')
        else:
            assert not hello['versionLists']
            print('PASS clean startup does not fetch metadata')
        response=client.command('news',allModels=True,product='iPhone18,1',preview=False,force=True)
        print('Directory response',response['apple'],response['archive'])
        if config.online:
            assert response['archive']=='live' and response['fresh'],response.get('warning')
        else:
            assert not response['fresh'] and not response['newer'] and before==hashes()
            assert response['versionLists']==hello['versionLists']
        table=response['versionLists']
        assert table==expected(directory,products)
        assert not any((directory.parent).rglob('*.bundle.entry'))
        assert not any((directory.parent).rglob('*.ipsw'))
        assert not any((directory.parent).rglob('*.zip'))
        for p,rows in table.items():
            assert rows and len({(x['version'],x['build']) for x in rows})==len(rows)
        phone=table['iPhone18,1']
        assert phone==response['versions'] and any(x['build']=='24B156' for x in phone)
        distribution=collections.Counter(x['channel'] for x in phone)
        result.update(sha256=sha(client.exe),apple=response['apple'],archive=response['archive'],
                      per_model={k:len(v) for k,v in table.items()},sample=dict(distribution),
                      ios_numbers=len({x['version'] for x in phone}),sample_builds=len({x['build'] for x in phone}))
        print('PASS all-model equivalence, no packages, no USB',len(table),sum(len(z) for z in table.values()),dict(distribution))
    with Client(home,False,config.exe) as restarted:
        seen=restarted.command('hello',includeVersions=True)
        assert seen['versionLists']==table
        print('PASS offline restart shows the full list for each model')
    save(home/'version-proof.json',result)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('tag')
    parser.add_argument('--exe',type=lambda x:Path(x).resolve(strict=True))
    parser.add_argument('--cache',type=lambda x:Path(x).resolve(strict=True))
    parser.add_argument('--online',action='store_true')
    verify(parser.parse_args())
