"""Reproduce the installed handbook examples in a new QA directory.

Lists known read-only targets by default. An explicit index enables the
network scan of that one release. This never updates production examples.
"""
import argparse
import json
import re
from pathlib import Path

from client import ROOT, save
from survey_guide import survey


def sources():
    assets = ROOT / 'app/Assets'
    base = json.loads((assets / 'GuideExamples.json').read_bytes())['snapshots']
    extra = [json.loads(p.read_bytes()) for p in sorted((assets / 'Guides').glob('*.json'))]
    return base + extra


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--index', type=int)
    parser.add_argument('--folder', default='guide_survey')
    parser.add_argument('--exe', type=Path, default=ROOT/'artifacts/rebuilt/CarrierPrism.exe')
    args = parser.parse_args()
    collection = sources()
    if args.index is None:
        for i, example in enumerate(collection):
            print(i, example['target'],len(example['files']))
        return
    if not 0 <= args.index < len(collection) or not re.fullmatch('[a-z0-9_]+',args.folder):
        parser.error('Invalid QA folder or index')
    example = collection[args.index]
    name = f'{args.index:02}'
    work = ROOT / 'tmp' / args.folder
    work.mkdir(parents=True,exist_ok=True)
    if work.resolve().parent != (ROOT/'tmp').resolve():
        parser.error('Unexpected directory')
    source = work / (name+'.json')
    if source.exists() or (work / name).exists():
        parser.error('Use a new folder for a new scan')
    save(source, {'target':example['target']})
    survey(source, work / name, args.exe, include_bundled=any(x['bundled'] for x in example['files']))


if __name__ == '__main__':
    main()
