"""Verify the frozen public release set locally. Does not download or execute any file."""
import argparse
import hashlib
import json
from pathlib import Path
import re


ARCHIVES=Path(__file__).resolve().parents[1]/'app/Assets/PublishedArchives.json'
# Regression set up to and including 8.14.1. Publishing a later release
# must not silently remove or replace a member of the historical set.
PRISM='8.14.1 8.14.0 8.13.1 8.13.0 8.12.0 8.11.0 8.10.0 8.9.0 8.8.0 8.7.0 8.6.5 8.6.4 8.6.3 8.6.2 8.6.1 8.6.0 8.5.0'.split()
PREVIOUS='8.4.2 8.4.1 8.4.0 8.3.0'.split()
EXPECTED={(v,1) for v in PRISM+PREVIOUS}|{('8.6.1',2)}
URL='https://github.com/Joska123d/CarrierPrism/releases/download/v'


def history(items=None):
    if items is None:
        items=json.loads(ARCHIVES.read_bytes())
    if not isinstance(items,list) or len(items)!=len(EXPECTED):
        raise ValueError('Missing historical Windows releases')
    found=set()
    for row in items:
        if (not isinstance(row,dict) or set(row)!={'state','version','revision','size','sha256','url'}
                 or row['state']!='ready' or not isinstance(row['version'],str)
                 or type(row['revision']) is not int or type(row['size']) is not int or
                 not 0<row['size']<=2**31 or not isinstance(row['sha256'],str)
                 or not re.fullmatch('[a-f0-9]{64}',row['sha256'])):
            raise ValueError('Incomplete archive metadata')
        key=version,revision=row['version'],row['revision']
        if key not in EXPECTED or key in found:
            raise ValueError('Unknown or repeated release')
        found.add(key)
        name='CarrierPrism' if version in PRISM else 'CarrierSelector'
        suffix='' if revision==1 else f'-r{revision}'
        if row['url']!=f'{URL}{version}/{name}-{version}-Portable-Windows-x64{suffix}.zip':
            raise ValueError('Unexpected public link')
    return items


def prism():
    return [row for row in history() if row['version'] in PRISM]


def validate_set(folder,rows,*,tree=False,hashes=True):
    checked=0
    base=folder.resolve(strict=True)
    for row in rows:
        local=base
        if tree:
            local/=row['version']
            if row['revision']>1:
                local/='r'+str(row['revision'])
        path=local/row['url'].rsplit('/',1)[1]
        if (path.resolve(strict=True)!=path or not path.is_file() or
                path.stat().st_size!=row['size']):
            raise ValueError('Invalid historical release file: '+path.name)
        if hashes:
            with path.open('rb') as stream:
                if hashlib.file_digest(stream,'sha256').hexdigest()!=row['sha256']:
                    raise ValueError('Historical file mismatch: '+path.name)
        checked+=1
    if not checked:
        raise ValueError('Empty release set')
    return checked


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('--tree',action='store_true',help='Use version folders and the 8.6.1/r2 subfolder')
    parser.add_argument('--prism',action='store_true',help='Verify only ZIPs named CarrierPrism')
    args=parser.parse_args()
    count=validate_set(args.folder,prism() if args.prism else history(),tree=args.tree)
    print('Verified historical archives:',count)


if __name__=='__main__':
    main()
