"""Generate the public SHA-256 reference resource from a completed release survey.

A maintainer tool, never used by the app. No app cache, cert store, device,
or signing credential is read. Review the survey outputs before committing.
"""
import argparse
from pathlib import Path
import hashlib
import io
import json
import re
import struct
import sys
import tempfile
import zipfile

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
from carrier_cdn.util import board_component,device_component,build_component
from carrier_cdn.reference import _official
from carrier_cdn.discovery import valid_ota_url, supported_ota_release
from storage_safety import private_bytes,json_object
from tools.read_phone_carrier_state import profile_version
from tools.build_selector_ipcc import APPLE_24D_P384,APPLE_PRODUCTION_P384
from partial_survey import check_survey

def sha(data):
    return hashlib.sha256(data).hexdigest()

def compile_rows(paths):
    return pack_catalogs(_read_reports(paths))


def _read_reports(paths, *, transcript=None, identities=None):
    data={}
    allowed={sha(APPLE_PRODUCTION_P384),sha(APPLE_24D_P384)}
    for directory in paths:
        reports=sorted(directory.glob('*.json'))
        if not reports:
            raise ValueError('No survey reports in '+directory.name)
        for path in reports:
            current=json_object(private_bytes(path,16<<20))
            record=current['record']
            if (not isinstance(record,dict) or not isinstance(current['packages'],dict)
                    or not isinstance(current['errors'],dict) or type(current['count']) is not int
                    or not 3<=current['count']<=2500 or not isinstance(record['urls'],list)
                    or len(record['urls'])!=1 or not isinstance(record['urls'][0],str)):
                raise ValueError('Invalid survey metadata: '+path.name)
            product=device_component(record['device'])
            code=build_component(record['build'])
            version=record['version']
            if (not isinstance(version,str) or not re.fullmatch(r'[0-9]{1,3}(?:\.[0-9]{1,4}){1,3}',version)
                    or not isinstance(current['board'],str)
                    or not re.fullmatch(r'[A-Za-z][0-9][A-Za-z0-9]{0,30}',current['board'])):
                raise ValueError('Invalid survey version or board: '+path.name)
            board=board_component(current['board'])
            url=record['urls'][0]
            if not _official(url,product,code,version) and not (valid_ota_url(url) and supported_ota_release(version,code)):
                raise ValueError('Unverified source: '+path.name)
            target=f'{product}_{board}_{code}'
            check_survey(current,target)
            hashes={}
            for name,p in current['packages'].items():
                if (not re.fullmatch(r'[A-Za-z0-9+_.-]+\.bundle',name) or not isinstance(p,dict)
                     or not isinstance(p.get('hash'),str) or not re.fullmatch('[a-f0-9]{64}',p['hash'])
                     or not isinstance(p.get('signer'),str) or p['signer'] not in allowed
                     or not profile_version(p.get('version'))
                     or type(p.get('groups')) is not int or not 1<=p['groups']<=4096):
                    raise ValueError([target,name])
                hashes[name]=p['hash']
            if len({n.casefold() for n in hashes})!=len(hashes):
                raise ValueError('Ambiguous profile names for '+target)
            entry=(url,hashes)
            if target in data and data[target]!=entry:
                raise ValueError('Different originals for '+target)
            if transcript is not None:
                # The destination table does not retain signer, group count
                # or per-bundle version. Compare the entire evidence first.
                if target in data or path.name!=target+'.json':
                    raise ValueError('Duplicate or mislabeled survey for '+target)
                st=path.stat()
                identity=(st.st_dev,st.st_ino)
                if identity in identities:
                    raise ValueError('Reused survey file for '+target)
                identities.add(identity)
                digest=sha(json.dumps(current,sort_keys=True,separators=(',',':'),allow_nan=False).encode())
                transcript[target]=(version,digest)
            data[target]=entry
    if not data:
        raise ValueError('No verified images')
    return data


def pack_catalogs(data):
    if not data:
        raise ValueError('No verified images')
    names=sorted({n for _,rows in data.values() for n in rows})
    values=sorted({v for _,rows in data.values() for v in rows.values()})
    name_id={name:n for n,name in enumerate(names)}
    item_id={item:n for n,item in enumerate(values)}
    raw=io.BytesIO()
    with zipfile.ZipFile(raw,'w') as archive:
        def add(name,value,compress=True):
            info=zipfile.ZipInfo(name,(2026,1,1,0,0,0))
            info.create_system=0
            info.external_attr=0o600<<16
            archive.writestr(info,value,compress_type=zipfile.ZIP_DEFLATED if compress else zipfile.ZIP_STORED)
        add('names.json',json.dumps(names,separators=(',',':')))
        add('hashes.bin',bytes.fromhex(''.join(values)),False)
        add('sources.json',json.dumps({k:v[0] for k,v in data.items()},sort_keys=True,indent=1))
        for target,(_,rows) in sorted(data.items()):
            content=b''.join(struct.pack('>HI',name_id[k],item_id[v]) for k,v in sorted(rows.items()))
            add('targets/'+target+'.bin',content)
    print(len(data),'catalogs',sum(len(q) for _,q in data.values()),'fingerprints',len(values),'unique originals')
    return raw.getvalue()

def _existing():
    from carrier_cdn import snapshot
    raw,paths,hashes,names=snapshot._load()  # check the existing build-time pin
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        sources=json.loads(z.read('sources.json'))
        expected={'names.json','hashes.bin','sources.json'}|{f'targets/{k}.bin' for k in sources}
        if paths!=expected or len(z.namelist())!=len(expected):
            raise ValueError('Unexpected entries in current reference table')
        digest=[hashes[i:i+32].hex() for i in range(0,len(hashes),32)]
        data={}
        for key,url in sources.items():
            buf=z.read('targets/'+key+'.bin')
            rows={names[n]:digest[k] for n,k in struct.iter_unpack('>HI',buf)}
            if not rows or len(rows)*6!=len(buf):
                raise ValueError('Empty or ambiguous reference for '+key)
            data[key]=(url,rows)
    return data


def save(paths, *, repeat=None, out=None):
    """Prepare a separate candidate after reviewing two independent runs."""
    if not paths or not repeat or out is None:
        raise ValueError('Two independent Apple surveys and a new directory are required')
    if out.exists() or out.is_symlink():
        raise FileExistsError(out)
    if not out.parent.resolve(strict=True).is_relative_to((ROOT/'tmp').resolve(strict=True)):
        raise ValueError('Prepare the candidate under tmp')
    first,second,seen={},{},set()
    extra=_read_reports(paths,transcript=first,identities=seen)
    again=_read_reports(repeat,transcript=second,identities=seen)
    if first!=second or extra!=again:
        raise ValueError('The two surveys differ')
    from carrier_cdn.tablets import catalog_models
    boards={product:board_component(board) for product,board in catalog_models()}
    versions=json.loads((ROOT/'app/Assets/Builds.json').read_bytes())
    for key,(version,_) in first.items():
        product,board,code=key.split('_')
        if boards.get(product)!=board or {v['version'] for v in versions.get(product,[]) if v['build']==code}!={version}:
            raise ValueError('Unknown board, build or version for '+key)
    data=_existing()
    for key,entry in extra.items():
        if key in data and data[key]!=entry:
            raise ValueError('Conflict with an existing reference for '+key)
        data[key]=entry
    raw=pack_catalogs(data)
    if len(raw)>32<<20:
        raise ValueError('Table exceeds the application limit')
    pin=('# Generated by qa/compile_catalogs.py\nSHA256 = "'+sha(raw)+'"\n').encode()
    with tempfile.TemporaryDirectory(dir=out.parent,prefix='prepare-') as name:
        ready=Path(name)/'candidate'
        ready.mkdir()
        for file,content in [('AppleCatalogs.zip',raw),('snapshot_id.py',pin)]:
            path=ready/file
            with path.open('xb') as f:
                f.write(content)
            if path.read_bytes()!=content:
                raise OSError('Candidate read-back failed for '+file)
        if out.exists() or out.is_symlink():
            raise FileExistsError(out)
        ready.rename(out)
    print(len(raw),'bytes',sha(raw))

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folders',type=Path,nargs='+')
    parser.add_argument('--repeat',type=Path,nargs='+',required=True)
    parser.add_argument('--out',type=Path,required=True,help='Fresh directory under tmp, never edits the source checkout')
    args=parser.parse_args()
    save(args.folders,repeat=args.repeat,out=args.out)
