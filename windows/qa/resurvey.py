"""Reproduce the portable app's public reference data from Apple servers.

No USB access, customer Data, Apple IDs or publisher keys. Listing is offline.
An explicit --target or --all authorizes a network read. These checks cover
only the exact targets recorded in this executable's reference resource.
They never import firmware or signatures into the source tree.
"""
from pathlib import Path
import argparse
import io
import json
import os
import sys
import time
import zipfile

from compile_catalogs import ROOT, sha, compile_rows
from partial_survey import check_survey, denied_for

os.environ['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
from carrier_cdn import origin, snapshot, reference
from carrier_cdn.discovery import valid_ota_url, supported_ota_release
from carrier_cdn.download_retry import firmware_download
from carrier_cdn.probe import _verify_identity
from tools import build_selector_ipcc as checks


def roster():
    raw=snapshot._load()[0]
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        records=json.loads(z.read('sources.json'))
    versions=json.loads((ROOT/'app/Assets/Builds.json').read_bytes())
    for target,url in sorted(records.items()):
        device,board,code=target.split('_')
        candidates={r['version'] for r in versions[device] if r['build']==code}
        if len(candidates)!=1:
            raise ValueError('Ambiguous version for '+target)
        yield target,(url,device,board,code,candidates.pop())


def audit(target,details):
    url,device,board,code,version=details
    expected=snapshot.catalog(device,code,board)
    if not expected:
        raise ValueError('No snapshot for '+target)
    return survey(target,details,expected)


def survey(target,details,expected):
    # Shared authenticated read. Existing reference checks always require the
    # full expected set. The opt-in collection tool can survey a NEW IPSW or full OTA
    # when no reference exists. It cannot update the app or the trust store.
    url,device,board,code,version=details
    if expected is None:
        if snapshot.catalog(device,code,board) is not None:
            raise ValueError('Already covered, use audit() for '+target)
        restorable=reference._official(url,device,code,version)
        full_ota=valid_ota_url(url) and supported_ota_release(version,code)
        if not (restorable or full_ota):
            raise ValueError('Expected an exact Apple restore archive or full OTA')
    packages,errors={},{}
    denied=denied_for(target)
    with firmware_download(lambda:False,lambda msg:None), \
         origin.apple_image(url,device,board.upper()+'AP',code,version,repeat=True) as (image,reader):
        data=image.index()
        if (data['device'],data['hardware'],data['build'],data['ios'],data['source_url'])!=(
                device,board,code,version,url):
            raise ValueError('Firmware identity changed for '+target)
        if valid_ota_url(url) and (reader is not None or data.get('source_type')!='ota' or
                                      not all(row.get('apple_signatures_verified') is True for row in data['profiles'].values())):
            raise ValueError('An OTA profile has not passed verification for '+target)
        if expected is not None and set(data['profiles'])!=expected.keys()|denied:
            raise ValueError('Directory changed for '+target)
        for name,meta in sorted(data['profiles'].items()):
            files=image.reference_files(name) if reader is not None else image._tree[name]
            _verify_identity(files,meta)
            digest=reference.fingerprint(files)
            if name in denied:
                # Never add this item to the trusted set, even in this process.
                try:
                    checks.verify_apple_signatures(files)
                except checks.UnrecognizedSigner:
                    errors[name]=dict(reason='UnrecognizedSigner',fingerprint=digest.hex())
                    continue
                raise ValueError('Previously excluded profile needs manual review')
            if expected is not None and digest!=expected[name]:
                raise ValueError('Apple content differs for '+target+' / '+name)
            origin.witness(device,code,board,name,files)
            verified=checks.verify_apple_signatures(files)
            # Verify against the original two pinned keys independently.
            # No dynamic key or previous report may enter the offline survey.
            points=(checks.APPLE_PRODUCTION_P384,checks.APPLE_24D_P384)
            for group,sig,value in checks.signature_material(files):
                public=checks._verify_group(points,sig,value)
                points=(public,)
                if verified.get(group)!=value.hex():
                    raise ValueError('Invalid signed group '+group)
            packages[name]=dict(version=meta['version'],hash=digest.hex(),
                                groups=len(verified),signer=sha(public))
    result=dict(record=dict(device=device,version=version,build=code,urls=[url]),
                board=board,packages=packages,errors=errors,count=len(data['profiles']))
    check_survey(result,target)
    return result


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    mode=parser.add_mutually_exclusive_group()
    mode.add_argument('--target',action='append',help='exact ID from the offline list, repeatable')
    mode.add_argument('--all',action='store_true',help='all recorded originals, many GB of network traffic')
    parser.add_argument('--save',type=Path,help='write metadata to a new directory, without carrier files')
    args=parser.parse_args()
    targets=dict(roster())
    if not args.all and not args.target:
        print('\n'.join(targets))
        print(len(targets),'reference catalogs. Listing only.')
        return
    selected=list(targets) if args.all else list(dict.fromkeys(args.target))
    if not set(selected).issubset(targets):
        parser.error('Unknown target. Run without options to see the offline list.')
    if args.save:
        args.save.mkdir(parents=True,exist_ok=False)
    for i,name in enumerate(selected,1):
        t=time.monotonic()
        result=audit(name,targets[name])
        if args.save:
            with (args.save/(name+'.json')).open('x',encoding='utf-8') as f:
                json.dump(result,f,sort_keys=True)
        print(f'{i}/{len(selected)} {name} {len(result["packages"])} verified, '
              f'{len(result["errors"])} excluded in {time.monotonic()-t:.1f} s',
              flush=True)
    if args.save and set(selected)==set(targets):
        if compile_rows([args.save])!=snapshot._load()[0]:
            raise ValueError('Recompiled resource differs. Check compression library and inputs.')
        print('Reconstructed AppleCatalogs.zip is identical.')


if __name__=='__main__':
    main()
