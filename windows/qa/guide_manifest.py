"""Reconcile trusted, locally generated guide_rescan output with a named example.

This only compares public, descriptive data. An audit result cannot grant
permission to install a package or update the trusted signature list.
"""
import json
import re
from pathlib import Path

from client import sha
from reference_fields import check_complete, public_details


_BASE = {'name','version','bundled','international','values'}


def _indexed(files, *, scanned):
    rows = {}
    for row in files:
        if not isinstance(row,dict) or not _BASE <= row.keys():
            raise ValueError('Missing reference fields')
        name, version = row['name'], row['version']
        if (not isinstance(name,str) or not re.fullmatch(r'[A-Za-z0-9._+-]{1,122}',name) or
                not isinstance(version,str) or not re.fullmatch(r'\d{1,4}(?:\.\d{1,4}){0,4}',version) or
                type(row['bundled']) is not bool or type(row['international']) not in (bool,type(None))):
            raise ValueError('Invalid package label')
        key = name, version, row['bundled']
        if key in rows:
            raise ValueError('Ambiguous package')
        values = row['values']
        if (type(values) is not list or len(values)!=31 or
                any(type(v) is not str or len(v)>=115 or
                    re.search(r'https?://|[A-Za-z]:[\\/]|[\r\n\x00]',v,re.I) for v in values)):
            raise ValueError('Invalid public fields')
        if scanned or set(row)-_BASE:
            if row.keys()-_BASE != public_details(row).keys():
                raise ValueError('Unexpected public fields')
        rows[key] = row
    return rows


def compare(example, reference, proof):
    if example['target']!=reference['target']:
        raise ValueError('Wrong device or release')
    expected = _indexed(example['files'],scanned=False)
    observed = _indexed(reference['files'],scanned=True)
    total = sum(not key[2] for key in expected)
    check_complete(proof,total)
    if observed.keys()!=expected.keys():
        raise ValueError('Package roster changed')
    # Do not silently rewrite an example if a value changed. Record the
    # names, versions and field numbers; inspect those differences separately.
    changes=[]
    ordered=[]
    for key, old in expected.items():
        new=observed[key]
        changed=[n for n,(a,b) in enumerate(zip(old['values'],new['values'])) if a!=b]
        if old['international'] != new['international']:
            changed.append('international')
        if 'deviceEvidence' in old and public_details(old)!=public_details(new):
            changed.append('details')
        if changed:
            changes.append((*key,changed))
        ordered.append(new)
    stats=dict(target=example['target'],apple=total,bundled=len(observed)-total,
               groups=proof['allGroups'],fingerprint=proof['fingerprint'],
               modes=sum(len(item.get('voiceModes',[])) for item in ordered),
               overrides=sum(item['deviceEvidence']['scope']=='board' for item in ordered),
               changes=changes)
    return ordered,stats


def reconcile(example, folder: Path, binary: Path):
    manifest=json.loads((folder/'proof.json').read_bytes())
    path=folder/'facts.json'
    if manifest['file']!=sha(path) or manifest['exe']!=sha(binary):
        raise ValueError('Mixed audit files')
    return compare(example,json.loads(path.read_bytes()),manifest['proof'])
