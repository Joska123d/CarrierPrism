"""Opt-in QA. Collect public verification metadata for additional Apple images.

Requires an existing QA release directory and the pre-built product to list
supported model/board pairs without USB. All content is independently read
from Apple over the same authenticated channel as QA/resurvey. Never loads
carrier files or a trust decision from a user data folder. No app is updated.
Repeat in a new directory and compare results before compiling references.
"""
import argparse
import json
from pathlib import Path
import re
import tempfile
import time
from client import Client, ROOT
from resurvey import survey, snapshot
from carrier_cdn.util import board_component
from carrier_cdn.discovery import Discovery


def targets(index,build,wanted):
    versions=json.loads((ROOT/'app/Assets/Builds.json').read_bytes())
    directory=Discovery(index)
    data=directory.load(offline=True)
    with tempfile.TemporaryDirectory(dir=ROOT/'tmp',prefix='survey-read-') as name:
        with Client(Path(name),False,ROOT/'artifacts/rebuilt/CarrierPrism.exe') as app:
            assert app.command('health')['filesOnly']
            models={r['product']:r['hardware'] for r in app.command('hello')['models']}
    if not set(wanted)<=models.keys():
        raise ValueError('Unknown model')
    for device in wanted or sorted(models):
        choices={x['version'] for x in versions[device] if x['build']==build}
        board=board_component(models[device])
        if not choices or snapshot.catalog(device,build,board) is not None:
            continue
        if len(choices)!=1:
            raise ValueError('Ambiguous version')
        version=choices.pop()
        rows=[r for r in Discovery.records(data,device) if r['build']==build]
        if len(rows)!=1 or len(rows[0]['urls'])!=1:
            raise ValueError('No unique source for '+device)
        name=device+'_'+board+'_'+build
        yield name,(rows[0]['urls'][0],device,board,build,version)


def collect(job):
    name,details,directory=job
    started=time.monotonic()
    report=survey(name,details,None)
    if report['errors'] or not 3<=report['count']<=2500:
        raise ValueError('Incomplete survey')
    with (directory/(name+'.json')).open('x',encoding='utf-8') as out:
        json.dump(report,out,sort_keys=True)
    return name,report['count'],round(time.monotonic()-started,2)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--index',type=Path,required=True,help='QA metadata directory under tmp, never read end-user Data')
    parser.add_argument('--product',action='append',default=[])
    parser.add_argument('--build',required=True)
    parser.add_argument('--out',type=Path,help='New directory under tmp. Omit to list only.')
    parser.add_argument('--workers',type=int,choices=(1,2,3),default=1)
    args=parser.parse_args()
    base=(ROOT/'tmp').resolve(strict=True)
    if not args.index.resolve(strict=True).is_relative_to(base) or not re.fullmatch(r'[0-9]+[A-Z][0-9]+[a-z]?',args.build):
        parser.error('Invalid QA folder or build')
    todo=dict(targets(args.index,args.build,list(dict.fromkeys(args.product))))
    if args.out is None:
        print('\n'.join(todo))
        print(len(todo),'new source directories, no downloads')
        return
    if not todo or not args.out.resolve().is_relative_to(base):
        parser.error('No new products or not a QA folder')
    from concurrent.futures import ProcessPoolExecutor,as_completed
    args.out.mkdir(exist_ok=False)
    problems=[]
    print('Independent Apple reads',len(todo),flush=True)
    with ProcessPoolExecutor(max_workers=args.workers) as pool:
        running={pool.submit(collect,(name,item,args.out)):name for name,item in todo.items()}
        for i,job in enumerate(as_completed(running),1):
            try:
                name,total,seconds=job.result()
                print(i,'/',len(todo),name,total,'profiles',seconds,'s',flush=True)
            except Exception as exc:
                name=running[job]
                print('Incomplete',name,type(exc).__name__,str(exc)[:180],flush=True)
                problems.append(name)
    if problems:
        raise SystemExit('Retry in a separate folder after checking the cause: '+', '.join(problems))
    print('PASS',len(todo),'new Apple reference directories verified')


if __name__=='__main__':
    main()
