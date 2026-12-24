"""Rebuild the tiny read-only companion to the 31-column examples.

Run qa/guide_rescan.py for every index into a fresh shared QA folder.
Pass that folder and the executable used for those runs. Only after every
source agrees with the existing table will this write a new companion.
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'qa'))
from guide_manifest import reconcile
from guide_rescan import sources
from reference_fields import public_details


def roster(files):
    data='\n'.join(f"{r['name']}@{r['version']}|{int(r['bundled'])}" for r in files)
    return hashlib.sha256(data.encode('utf-8')).hexdigest()


def generate(folders,binary):
    kinds, identities, catalogs=[],{},[]
    collection=sources()
    if len(collection)!=len(folders):
        raise ValueError('Missing source')
    for example,folder in zip(collection,folders,strict=True):
        rows,proof=reconcile(example,folder,binary)
        if proof['changes']:
            raise ValueError('Base columns differ. Review the reference first.')
        ids=[]
        for row in rows:
            facts=public_details(row)
            key=json.dumps(facts,sort_keys=True)
            if key not in identities:
                identities[key]=len(kinds)
                kinds.append(facts)
            ids.append(identities[key])
        catalogs.append(dict(target=example['target'],roster=roster(rows),indices=ids))
    return dict(schema=1,sets=catalogs,kinds=kinds)


def write_index(output,data):
    pending=output.with_suffix('.json.pending')
    payload=(json.dumps(data,ensure_ascii=False,separators=(',',':'))+'\n').encode()
    with pending.open('xb') as stream:
        stream.write(payload)
    pending.replace(output)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('binary',type=Path)
    args=parser.parse_args()
    result=generate([args.folder/f'{i:02}' for i in range(len(sources()))],args.binary)
    write_index(ROOT/'app/Assets/GuideDetails.json',result)
