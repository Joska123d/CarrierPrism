"""Black-box upgrade from the original public 8.4.2 portable archive.
No device access, downloaded code or real settings. Both ZIPs are supplied by the tester.
"""
import argparse
from pathlib import Path
import shutil
import uuid
import zipfile
from client import Client, ROOT, sha
from portable import unpack

OLD = 'bc99722d6203ee8463da13c7175b1a0f05a9bb724c6201a8ea1d34e005e3eea5'
OLD_EXE = 'be7a28edcc6cdf69cad78dd3091f9b75dffe3af46794c40c058554ad4ac9cf69'

def inventory(root):
    return {f.relative_to(root).as_posix():sha(f) for f in root.rglob('*') if f.is_file()}

def upgrade(old, new):
    if not __debug__ or sha(old)!=OLD:
        raise ValueError('Expected the verified v8.4.2 Windows ZIP and enabled assertions')
    if not new.resolve(strict=True).is_relative_to(ROOT/'artifacts'):
        raise ValueError('Use this build from artifacts/package')
    folder=ROOT/'tmp'/('upgrade_'+uuid.uuid4().hex)
    home=folder/'Проверка переноса'
    home.mkdir(exist_ok=False,parents=True)
    with zipfile.ZipFile(old) as src:
        assert len(src.namelist())==163 and not src.testzip()
        src.extractall(home)
    prev=home/'CarrierSelector.exe'
    assert sha(prev)==OLD_EXE
    data=home/'Data'
    with Client(home,False,prev) as app:
        initial=app.command('hello')
        config=initial['settings'] | dict(theme='dark',conserve=True,preview=True,autoCheck=False,
                    watchProduct='iPhone18,1',favorites=['MTN_cy','MobiCom_mn','Tele2_ru'])
        assert app.command('settings',**config)==config
    # Inert sentinels. Do not copy real subscriber records into any tests.
    for path in ('cdn/checks/keep.txt','state/keep.txt','Backups/keep.txt'):
        marker=data/path
        marker.parent.mkdir(exist_ok=True,parents=True)
        marker.write_text('fixture-'+path,encoding='utf-8')
    baseline=inventory(data)
    other=folder/'Чистая сборка'
    current=unpack(new,other)
    assert inventory(other/'Data/Profiles')==inventory(data/'Profiles')
    for f in (current,other/'README.txt'):
        shutil.copyfile(f,home/f.name)
    latest=home/current.name
    assert sha(latest)==sha(current) and sha(prev)==OLD_EXE
    for exe in (latest,prev,latest):
        with Client(home,False,exe) as app:
            assert app.command('hello')['settings']==config
        now=inventory(data)
        assert not {f for f,d in baseline.items() if now.get(f)!=d},'Original Data changed'
    print('PASS 8.4.2 -> 8.5.0 -> 8.4.2 -> 8.5.0, settings, favorites, 161 factory files, synthetic sentinels')
    print('Original file count',len(baseline),'unchanged')

if __name__=='__main__':
    args=argparse.ArgumentParser()
    args.add_argument('old',type=Path)
    args.add_argument('new',type=Path)
    opts=args.parse_args()
    upgrade(opts.old,opts.new)
