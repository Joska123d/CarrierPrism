"""Discover named WPF runs and verify their receipts against one build.

The default command only prints the plan. It never grants network access or
opens a device. The desktop driver imports the same transport policy.
"""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re

HERE = Path(__file__).resolve().parent
NETWORK = frozenset({
    'actualprojectweb', 'actualstopweb', 'actualcleanweb', 'actualdiscovery',
    'actualreleaseweb', 'actualofflinepair', 'actualtransfer', 'actualqueue',
    'actualstop', 'actualoffline',
})
USB_SIMULATOR = frozenset({'usbbench','usbguard','usbupdate','usbpad','usbpadx','usbpad5'})
TIMING = frozenset({'cpucontrol','cpulegacy','cpuscalar','motionsoft','motiongpu','themeperf','idleviews'})
KINDS = ('screen','offline','simulator','network','timing','soak')
VARIANTS = frozenset({'virtual','reference','speedold'})


def group(mode):
    if mode in NETWORK:
        return 'network'
    if mode in USB_SIMULATOR:
        return 'simulator'
    if mode.startswith('actual') or mode == 'adapterlife':
        return 'offline'
    if mode.startswith('perf') or mode in TIMING:
        return 'timing'
    return 'soak' if mode == 'soak' else 'screen'


def declared(source):
    """Only literal routes after the entry point, including multiline C# patterns."""
    body=source.split('public static int Run(string dir)',1)
    if len(body)!=2:
        raise ValueError('Missing desktop dispatcher')
    names=set()
    # Do not silently include a commented-out test or a mere renderer exclusion.
    code=re.sub(r'/\*.*?\*/|(?m:^\s*//[^\n]*)','',body[1],flags=re.S)
    code=re.sub(r'\bmode\s+is\s+not\s+\([^)]*\)','',code)
    for branch in re.finditer(r'\bmode\s*(?:==\s*("[^"]+")|is\s+\(?\s*("[^"]+"(?:\s+or\s+"[^"]+")*))',code):
        for name in re.findall(r'"([^"]+)"',branch[1] or branch[2]):
            if not re.fullmatch('[a-z0-9_]+',name):
                raise ValueError('Unsupported desktop route '+name)
            names.add(name)
    return names


def inventory(here=HERE):
    """Seed each case once, keeping network-dependent and synthetic USB tests separate."""
    lab=here/'Lab.cs'
    blob=lab.read_bytes()
    names=declared(blob.decode('utf-8-sig'))
    if len(names)<300 or not {'screens','soak','adapterlife','confirmwire','promptparser',
                             'returnwire','returnparser','returnshift','archivehistory'}<=names:
        raise ValueError('Incomplete desktop inventory')
    if NETWORK & USB_SIMULATOR or (NETWORK|USB_SIMULATOR|TIMING)-names or VARIANTS&names:
        raise ValueError('Conflicting or obsolete desktop policy')
    if {m for m in names if m.startswith('usb')}!=USB_SIMULATOR or not all(m.startswith('actual') for m in NETWORK):
        raise ValueError('Unknown transport route')
    groups={kind:sorted(m for m in names if group(m)==kind) for kind in KINDS}
    if not all(groups.values()) or sum(map(len,groups.values()))!=len(names):
        raise ValueError('Route grouping mismatch')
    return {'router':hashlib.sha256(blob).hexdigest(),'groups':groups}


def required(plan, groups=KINDS):
    if not groups or len(groups)!=len(set(groups)) or not set(groups)<=set(plan['groups']):
        raise ValueError('Choose distinct, known desktop groups')
    names=[mode for kind in groups for mode in plan['groups'][kind]]
    if not names or len(set(names))!=len(names):
        raise ValueError('Empty or repeated desktop test')
    return names


def settings(mode):
    """Named hardware fallback tests must actually turn off the requested paths."""
    if mode=='cpulegacy':
        return {'DOTNET_Enable'+flag:'0' for flag in 'SSE3 SSSE3 SSE41 SSE42 AVX AVX2 POPCNT'.split()}
    if mode=='cpuscalar':
        return {'DOTNET_EnableHWIntrinsic':'0','DOTNET_ReadyToRun':'0'}
    if mode=='projectcheck':
        return {'CS_QA_ARCHIVES':'1'}
    return {}


def verify(plan,rows,build,groups=KINDS):
    """Recheck the exit status, exact markers, binary and trace of every supplied run."""
    expected=required(plan,groups)
    if not re.fullmatch('[0-9a-f]{64}',build):
        raise ValueError('Expected SHA-256 of CarrierPrism.dll')
    if Counter(r['mode'] for r in rows)!=Counter(expected):
        raise ValueError('Missing, duplicate or unrequested tests')
    seen=set()
    for r in rows:
        mode=r['mode']
        if (r['router']!=plan['router'] or r['build']!=build or type(r['exit']) is not int or
                r['exit']!=0 or r['status']!='PASS'):
            raise ValueError('Unconfirmed or mixed result '+mode)
        path=Path(r['trace'])
        if path.resolve(strict=True) in seen or path.is_symlink() or not path.is_file():
            raise ValueError('Reused or missing desktop trace '+mode)
        seen.add(path.resolve())
        data=path.read_bytes()
        if hashlib.sha256(data).hexdigest()!=r['sha256']:
            raise ValueError('Changed desktop trace '+mode)
        lines=data.decode('utf-8-sig').splitlines()
        validate(lines,mode)
        if mode=='projectcheck':
            from archive_history import prism
            count=len(prism())
            if (lines.count(f'OK published archive set · {count}')!=1 or
                sum(s.startswith('OK published ZIP matches ') for s in lines)!=count or
                sum(s.startswith('OK exact GitHub asset URL ') for s in lines)!=count):
                raise ValueError('Missing published archive replay')
        if mode=='archivehistory':
            from archive_history import history
            if lines.count('OK identified complete archive history · '+str(len(history())))!=1:
                raise ValueError('Incomplete offline release catalogue')
    return len(expected)


def validate(lines,mode):
    markers=[row for row in lines if row.startswith(('START ','PASS ','Unhandled ','Dispatcher error '))]
    if markers!=['START '+mode,'PASS '+mode] or lines[0]!=markers[0] or lines[-1]!=markers[-1]:
        raise RuntimeError(f'No complete result for desktop test {mode}')


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--groups',nargs='+',choices=KINDS,default=KINDS)
    parser.add_argument('--verify',type=Path,help='JSON file with build and rows for the selected groups')
    args=parser.parse_args()
    plan=inventory()
    if args.verify:
        batch=json.loads(args.verify.read_bytes())
        count=verify(plan,batch['rows'],batch['build'],args.groups)
        print('Desktop tests verified:',count)
    else:
        print(json.dumps({'router':plan['router'],'modes':required(plan,args.groups),
                          'groups':{k:plan['groups'][k] for k in args.groups}},indent=2))


if __name__=='__main__':
    main()
