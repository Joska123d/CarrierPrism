"""Build the aircraft-mode reference from two independent QA voice surveys.

Each survey checks all signatures and every original guide value. Generation
requires full agreement, not a row count. Never accept another board or build.
"""
import argparse
import json
from pathlib import Path
import sys
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'qa'))
from guide_details import roster
from guide_rescan import sources
from resurvey import snapshot
from carrier_cdn.util import board_component
from storage_safety import private_bytes, json_object


def collect(example, catalog, proof):
    rows = example['files']
    archive = proof.get('packages')
    if not isinstance(archive, dict) or proof.get('target') != example['target']:
        raise ValueError('Mismatched guide')
    names = {r['name']+'.bundle' for r in rows if not r['bundled']}
    if (len(names) != sum(not r['bundled'] for r in rows) or not names or
            not catalog or names != archive.keys() or names != catalog.keys()):
        raise ValueError('Mismatched package roster')
    states = [[], []]
    for i, row in enumerate(rows):
        if row['bundled']:
            continue
        name = row['name'] + '.bundle'
        source = archive[name]
        if (type(source) is not dict or set(source) != {'version','fingerprint','signed','airplane'} or
                source['version'] != row['version'] or source['fingerprint'] != catalog[name].hex() or
                type(source['signed']) is not int or source['signed'] <= 0):
            raise ValueError('Incompatible source')
        flag = source['airplane']
        if flag is not None:
            if type(flag) is not bool:
                raise ValueError('Not a boolean')
            states[int(flag)].append(i)
    return dict(target=example['target'], roster=roster(rows), blocked=states[0], permitted=states[1])


def same_readings(first, second, key):
    if first.samefile(second):
        raise ValueError('Use two independent surveys')
    one, two = (private_bytes(p, 1024*1024) for p in (first,second))
    if not one or one != two:
        raise ValueError('Different or missing voice readings')
    data = json_object(one)
    if type(data) is not dict or data.get('key') != key:
        raise ValueError('Unexpected survey identity')
    return data


def generate(first, second):
    sets = []
    for sample in sources():
        t = sample['target']
        if not t['product'].startswith('iPhone'):
            continue
        board = board_component(t['hardware'])
        key = '_'.join([t['product'], board, t['build']])
        record = same_readings(first/(key+'.json'), second/(key+'.json'), key)
        catalog = snapshot.catalog(t['product'],t['build'],board)
        sets.append(collect(sample,catalog,record))
    return dict(schema=1, sets=sets)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('first', type=Path)
    parser.add_argument('second', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    result = generate(args.first, args.second)
    with args.output.open('x',encoding='utf-8',newline='\n') as f:
        f.write(json.dumps(result,ensure_ascii=False,separators=(',',':'))+'\n')
    print('PASS', len(result['sets']), sum(len(s['blocked']) for s in result['sets']),
          sum(len(s['permitted']) for s in result['sets']))


if __name__ == '__main__':
    main()
