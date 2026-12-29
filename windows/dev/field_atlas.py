"""Reproduce the read-only origin map for the guide. Never writes to Data.

No arguments lists known targets. --fetch explicitly requests a target from
Apple. --combine takes two separately collected sets and a NEW output path.
The application reads only the resulting reviewable embedded JSON, never
this program, analysis files, credentials, or an external policy service.
"""
from pathlib import Path
import argparse
import hashlib
import json
import sys
import zipfile

ROOT=Path(__file__).resolve().parents[1]
ASSETS=ROOT/'app/Assets'
sys.path[:0]=[str(ROOT/'dev'),str(ROOT/'qa')]
from guide_details import roster as roster_hash
from guide_matches import identity, examples, table_hash
from resurvey import roster, snapshot, origin, reference, checks, firmware_download, _verify_identity, denied_for
from carrier_cdn import catalog_facts
from profile_info import profile_details, describe


def read(path):
    return json.loads(path.read_bytes())


def save(path,data):
    with path.open('xb') as f:
        f.write((json.dumps(data,ensure_ascii=False,separators=(',',':'))+'\n').encode())


def targets():
    sources={identity(s['target']):s for s in examples()}
    variants={identity(m['target']):m for m in read(ASSETS/'GuideMatches.json')}
    systems={key:g['target'] for key,g in {**sources,**variants}.items()}
    public=dict(roster())
    # Additional real-world cases examined independently of the bundled examples.
    for key in ('iPhone14,8_d28_24D5036l','iPhone18,3_v57_24C101','iPhone16,2_d84_24C101'):
        _,product,board,code,version=public[key]
        systems.setdefault(key,dict(product=product,hardware=board.upper()+'AP',build=code,version=version))
    return sources,variants,systems


def basis(files,board,device,template):
    effective,facts=profile_details(files,board,device)
    if [v for k,v in describe(effective)]!=template['values'] or not facts.get('fieldBasis'):
        raise ValueError('Values differ. Review '+template['name']+' before generating the index')
    return facts['fieldBasis']


def included(entry,device,board,archive):
    name=entry['name']+' '+entry['version']
    with zipfile.ZipFile(archive)as z:
        catalog=json.loads(z.read('catalog.json'))
        family,=[f for f in catalog['families']if device in f['products']]
        source,=[s for s in [*family['donors'],catalog['revert']] if s['label']==name]
        prefix=source['path']+'/'
        files={n[len(prefix):]:z.read(n) for n in z.namelist() if n.startswith(prefix) and not n.endswith('/')}
    if not checks.verify_apple_signatures(files):
        raise ValueError('Missing signed groups in '+name)
    return basis(files,board,device,entry)


def complete(key,rows,separate,digest,archive):
    sources,variants,systems=targets()
    device,board,code=key.split('_')
    target=systems[key]
    expected={n:d.hex() for n,d in snapshot.catalog(device,code,board).items()}
    if expected!={n:r['proof']for n,r in rows.items()} or denied_for(key):
        raise ValueError('Incorrect or partial file set')
    versions={n:r['version']for n,r in rows.items()}
    roster=table_hash(expected,versions)
    if key in variants and roster!=variants[key]['fingerprint']:
        raise ValueError('Cross-reference differs')
    result={'target':target,'comparison':roster,'firmware':digest,'policy':separate}
    if key in sources:
        frames=sources[key]['files']
        def bound(entry):
            if entry['bundled']:
                return included(entry,device,board,archive)
            row=rows[entry['name']+'.bundle']
            if row['version']!=entry['version']:
                raise ValueError('Unexpected version')
            return row['basis']
        result.update(roster=roster_hash(frames),items=[bound(entry) for entry in frames])
    return result


def fetch(key,archive):
    sources,_,systems=targets()
    if key not in systems:
        raise ValueError('Unexpected source')
    url,device,board,code,version=dict(roster())[key]
    expected=snapshot.catalog(device,code,board)
    if systems[key]['version']!=version or not expected or denied_for(key):
        raise ValueError('Review required for this target')
    old={x['name']+'.bundle':x for x in sources.get(key,{}).get('files',[]) if not x['bundled']}
    rows={}
    fingerprint=hashlib.sha256()
    with firmware_download(lambda:False,lambda msg:None), \
         origin.apple_image(url,device,board.upper()+'AP',code,version,repeat=True)as(image,reader):
        data=image.index()
        if (data['device'],data['hardware'],data['build'],data['ios'],data['source_url'])!=(
                device,board,code,version,url) or data['profiles'].keys()!=expected.keys():
            raise ValueError('Wrong image or inventory')
        for name in sorted(expected):
            files=image.reference_files(name) if reader is not None else image._tree[name]
            meta=data['profiles'][name]
            _verify_identity(files,meta)
            proof=reference.fingerprint(files)
            if (proof!=expected[name] or origin.witness(device,code,board,name,files)!=proof
                    or not checks.verify_apple_signatures(files)):
                raise ValueError('Invalid Apple profile '+name)
            fingerprint.update(name.encode()+b'\0'+proof)
            item=rows[name]={'version':str(meta['version']),'proof':proof.hex()}
            if old:
                item['basis']=basis(files,board,device,old[name])
        policy=catalog_facts.read_layers(image,data)
        if not policy:
            raise ValueError('No system data, retry or review')
    return complete(key,rows,policy,fingerprint.hexdigest(),archive)


def generate(first,second):
    sources,variants,systems=targets()
    fields=read(ASSETS/'GuideExamples.json')['fields']
    tables=[]
    layers=[]
    book={}
    for key,target in sorted(systems.items()):
        source=first/(key+'.json')
        check=second/source.name
        row=read(source)
        if source.samefile(check) or row!=read(check) or row['target']!=target:
            raise ValueError('Independent reads needed for '+key)
        if key in sources:
            frames=sources[key]['files']
            if row['roster']!=roster_hash(frames)or len(row['items'])!=len(frames):
                raise ValueError('Invalid example order')
            tables.append(dict(target=target,roster=row['roster'],
                               indices=[book.setdefault(s,len(book)) for s in row['items']]))
        if key in variants and row['comparison']!=variants[key]['fingerprint']:
            raise ValueError('Unexpected reference')
        if row['policy']:
            layers.append(dict(target=target,policy=row['policy']))
    return dict(schema=1,fields=fields,kinds=list(book),sets=tables,layers=layers)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    mode=parser.add_mutually_exclusive_group()
    mode.add_argument('--fetch',metavar='TARGET')
    mode.add_argument('--combine',nargs=2,type=Path,metavar=('FIRST','SECOND'))
    parser.add_argument('--profiles',type=Path,default=ROOT/'artifacts/portable/profiles.zip')
    parser.add_argument('--output',type=Path)
    args=parser.parse_args()
    if args.fetch:
        if not args.output or not args.output.is_dir():parser.error('Provide an existing empty working directory')
        result=fetch(args.fetch,args.profiles)
        save(args.output/(args.fetch+'.json'),result)
    elif args.combine:
        if not args.output:parser.error('Select a new JSON file')
        save(args.output,generate(*args.combine))
    else:
        for name in sorted(targets()[2]):print(name)
