"""Flatten only public, read-only operator fields from isolated --adapter-files runs."""
from pathlib import Path
import json
import sys
import re
root=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(root/'qa'))
from reference_fields import public_details
def main(path,tablet):
    runs=json.loads(path.read_bytes())
    columns=list(next(iter(runs["24B156"]["rows"].values()))['features'])
    assert len(columns)==len(set(columns))==31
    snapshots=[]
    names=set()
    for build,phone,label,total in [
        ('24B156','iPhone 17 Pro','27.2.1',681),
        ('24C69','iPhone 17 Pro','27.3',684),
        ('22H124','iPhone 13 Pro','18.7.2',684)]:
        data=runs[build];target=data['target']; rows=data['rows']
        assert len(rows)==total and target['build']==build
        assert data['stats']['errors']==data['stats']['missing']==0
        clean=[]
        for key,row in sorted(rows.items()):
            assert row['state'] in ('included','saved') and key==row['name']+'@'+row['version']
            assert list(row['features'])==columns
            values=list(row['features'].values())
            assert all(isinstance(s,str) and len(s)<115 and not re.search(r'https?://|[A-Za-z]:[\\/]|[\r\n\x00]',s) for s in values),key
            clean.append(dict(name=row['name'],version=row['version'],bundled=row['source']=='app',international=row['globalFlag'],values=values,**public_details(row)))
            names.add(row['name'])
        snapshots.append(dict(target=target,title=f"{phone} · iOS {label} ({build})",files=clean))
    pad=json.loads(tablet.read_bytes())
    assert pad['target']==dict(product='iPad17,2',hardware='J818AP',version='27.3',build='24C69')
    assert pad['ready'] and pad['summary']==dict(total=315,cached=315,missing=0,errors=0)
    clean=[]
    for row in sorted(pad['rows'],key=lambda x:x['name']+'@'+x['version']):
        assert row['state']=='saved' and row['source']=='apple' and list(row['features'])==columns
        values=list(row['features'].values())
        assert all(isinstance(s,str) and len(s)<115 and not re.search(r'https?://|[A-Za-z]:[\\/]|[\r\n\x00]',s) for s in values)
        clean.append(dict(name=row['name'],version=row['version'],bundled=False,international=row['globalFlag'],values=values,**public_details(row)))
        names.add(row['name'])
    assert len(clean)==315
    snapshots.append(dict(target=pad['target'],title="iPad Pro 11″ (M5) · iPadOS 27.3 (24C69)",files=clean))
    packed=dict(fields=columns,snapshots=snapshots)
    raw=json.dumps(packed,ensure_ascii=False,separators=(',',':'))+'\n'
    assert all(k not in raw for k in ['"session"','"udid"','"path"','"operator"','"serial"','"iccid"'])
    out=root/'app/Assets/GuideExamples.json'
    out.write_bytes(raw.encode('utf-8'))
    print('PASS',len(names),'unique profiles,',sum(len(s['files']) for s in snapshots),'versions,',len(columns),'columns',out.stat().st_size)
if __name__=='__main__':main(Path(sys.argv[1]),Path(sys.argv[2]))
