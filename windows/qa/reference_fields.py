"""Export an explicit set of bounded, public facts. No device or session state."""
import re


_NUMBER = r'[0-9]{1,3}(?:\.[0-9]{1,2})?'
_FORMATS = {
    'band': r'nb|wb|swb|fb|nb-(?:wb|swb|fb)|wb-(?:swb|fb)|swb-fb',
    'rate': rf'{_NUMBER}(?:-{_NUMBER})?',
    'receive': r'-1|[02357]',
}


def check_complete(proof, total):
    """Only for the offline UI examples, following the adapter's full scan."""
    ota = proof.get('state') == 'ota'
    if (type(total) is not int or total < 1 or
            proof.get('state') not in ('ready','rotated','adapted','ota') or
            any(type(proof.get(key)) is not int or proof[key] != total
                for key in ('verified', 'total')) or
            type(proof.get('allGroups')) is not int or proof['allGroups'] < total or
            (ota and (type(proof.get('checked')) is not int or proof['checked'] != total)) or
            proof.get('unverified') or proof.get('unverifiedBundles') or
            not isinstance(proof.get('fingerprint'),str) or
            not re.fullmatch(r'[0-9a-f]{64}',proof['fingerprint'])):
        raise ValueError('Incomplete survey')


def public_details(row):
    """Revalidate the QA adapter's format before including a public sample."""
    device = row.get('deviceEvidence')
    if (type(device) is not dict or set(device) != {'list', 'scope', 'exact', 'conditions'} or
            device['list'] not in ('listed', 'outside', 'none', 'unknown', 'literal-in', 'literal-out') or
            device['list'] in ('literal-in', 'literal-out') and (not device['exact'] or device['conditions']) or
            device['scope'] not in ('board', 'common', 'other') or
            type(device['exact']) is not bool or type(device['conditions']) is not bool):
        raise ValueError('Missing or malformed device evidence')
    result = {'deviceEvidence': {k: device[k] for k in ('list', 'scope', 'exact', 'conditions')}}
    audio = row.get('voiceModes')
    if audio is None:
        return result
    if type(audio) is not list or not 1 <= len(audio) <= 8:
        raise ValueError('Invalid EVS record count')
    checked = []
    for mode in audio:
        if type(mode) is not dict or mode.keys() != _FORMATS.keys():
            raise ValueError('Unknown EVS fields')
        for field, regex in _FORMATS.items():
            value = mode[field]
            if value is not None and (type(value) is not str or len(value) > 13 or
                                      (value != '?' and re.fullmatch(regex, value) is None)):
                raise ValueError('Invalid EVS parameter')
        if mode in checked:
            raise ValueError('Repeated EVS record')
        checked.append({k: mode[k] for k in _FORMATS})
    result['voiceModes'] = checked
    return result
