"""Reproduce the exact published exclusion in one historical iPad survey.

Maintainer tooling only. This record never supplies a verification key, a
package hash for installation or a substitute for checking each signature.
"""
import hashlib
import json

TARGET = 'iPad13,2_j308_22C5125e'
REJECTED = dict(reason='UnrecognizedSigner',
                fingerprint='0761247efeb5f73c7fdbd45f9370eb8334768071a20de92e47d12c184b3f3b47')
TRANSCRIPT = '3ef2faedea3ffc263b707a06ef2fddabfec25f6db3f8cb857f20dc2a5f8b4001'


def denied_for(target):
    return {'MySIM.bundle'} if target == TARGET else set()


def check_survey(data, target):
    if target != TARGET:
        if data['errors'] or data['count'] != len(data['packages']):
            raise ValueError('Incomplete survey for '+target)
        return
    raw = json.dumps(data, sort_keys=True, separators=(',', ':'), ensure_ascii=True).encode()
    if (data['count'] != 305 or len(data['packages']) != 304
            or denied_for(target).intersection(data['packages'])
            or data['errors'] != {'MySIM.bundle': REJECTED}
            or hashlib.sha256(raw).hexdigest() != TRANSCRIPT):
        raise ValueError('Historical iPad survey differs from the audited transcript')
