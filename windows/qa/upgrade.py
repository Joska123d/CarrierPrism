"""Black-box upgrade from the public 8.4.2 / 8.5.0 / 8.6.0 / 8.6.1 / 8.6.2 / 8.6.3 / 8.6.4 / 8.6.5 / 8.7.0 / 8.8.0 portable archives.
No device access, downloaded code or real settings. Both ZIPs are supplied by the tester.
"""
import argparse
from pathlib import Path
import shutil
import time
import uuid
import zipfile
from client import Client, ROOT, sha
from portable import unpack

KNOWN = {
    '9efe9ac39fc59fff905e2ea21bf79404dab8610504f3e6b12222f527d4f45f1a':
        ('8.8.0', 'CarrierPrism.exe', '72ed0238139ce3fe1adf5b5beca74585b170ae13957b3429ac845828925806cf'),
    '3d3af1f14ea163c300b5ef3b132b9d88493fb603d1cde7238554aa677fe50bb3':
        ('8.7.0', 'CarrierPrism.exe', '81cab9a01b150743ad44d8fb48d5e19f6464b99153574d362b294580db97cc22'),
    '7e1ce70f1265786bdaed4bbcae8437ffc36b0ea477cf0fdd19b9b4431fce2b77':
        ('8.6.5','CarrierPrism.exe','c066c56d3ea62a5a50107a4b4be5b1f91a0bd8eb13018a461319ab15111d2767'),
    'de9ee0fdf826c06bc71367612518f757656ba8a044b3a2da263ab6c7fc16c05c':
        ('8.6.4','CarrierPrism.exe','675b4a8bf0563e01fc8c1947f0a1413a583b8b33987c87cf4818b1a84711235d'),
    '96dfce0f34025b592c9461b9b32e34274734b73d6bc9bfb9444245311b2dd389':
        ('8.6.3','CarrierPrism.exe','75cd4a046e274a7caca6056cd4bdf520d7b731229336241d76ef6ce79fa7a6d2'),
    '1b939354118ba06f46b5813961b59af89bb7a09a9df440851079608819d228df':
        ('8.6.2','CarrierPrism.exe','4dba55ecab91a8cddbcfcb974b95f9f407b33936bca77225f4a29a90bbfc5b36'),
    'ab089fada16f028da115cffe9d1d2211adae1af0665046629805fad5cb3e595b':
        ('8.6.1','CarrierPrism.exe','0cf12c585256ed6e369c268af608c0ad40ca9816b9fc90346a84a13b28a8bdbf'),
    'ec6969c3defce0dd81cfe5fa416a4817c9188eaca07e1e41f384dcf0330a67ef':
        ('8.6.1 r2','CarrierPrism.exe','0cf12c585256ed6e369c268af608c0ad40ca9816b9fc90346a84a13b28a8bdbf'),
    'cd9a814d6965b15e364687c1eda184e7a6d74ff5876b58371795f5f8df54412f':
        ('8.6.0','CarrierPrism.exe','17c1ca86a08bfb45401bc4660be92f12544bdfc30c563eec3cdbdf4cd157f909'),
    'bc99722d6203ee8463da13c7175b1a0f05a9bb724c6201a8ea1d34e005e3eea5':
        ('8.4.2','CarrierSelector.exe','be7a28edcc6cdf69cad78dd3091f9b75dffe3af46794c40c058554ad4ac9cf69'),
    '77a3b1e38c4015cf07f6efcf7a538b4b7478e994316904a1355de60a43d33286':
        ('8.5.0','CarrierPrism.exe','661aeea291edbb06067f15dbc54acf5d72279ef3c1609713e005f118680fac02'),
}

def inventory(root):
    return {f.relative_to(root).as_posix():sha(f) for f in root.rglob('*') if f.is_file()}

def replace_test_exe(src, dest):
    # The previous process has exited, but Windows may briefly keep the
    # executable mapped. Stage the next test copy before the atomic exchange.
    temporary=dest.with_suffix('.next')
    shutil.copyfile(src,temporary)
    assert sha(temporary)==sha(src)
    deadline=time.monotonic()+6
    while True:
        try:
            temporary.replace(dest)
            return
        except PermissionError:
            if time.monotonic()>=deadline:
                raise
            time.sleep(.2)


def upgrade(old, new):
    reference=KNOWN.get(sha(old))
    if not __debug__ or not reference:
        raise ValueError('Expected a verified v8.4.2/v8.5.0/v8.6.0/v8.6.1/v8.6.2/v8.6.3/v8.6.4/v8.6.5/v8.7.0/v8.8.0 Windows ZIP and enabled assertions')
    version,filename,digest=reference
    if not new.resolve(strict=True).is_relative_to(ROOT/'artifacts'):
        raise ValueError('Use this build from artifacts/package')
    folder=ROOT/'tmp'/('upgrade_'+uuid.uuid4().hex)
    home=folder/'Проверка переноса'
    home.mkdir(exist_ok=False,parents=True)
    with zipfile.ZipFile(old) as src:
        assert len(src.namelist())==163 and not src.testzip()
        src.extractall(home)
    prev=home/filename
    assert sha(prev)==digest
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
    kept=folder/prev.name
    shutil.copyfile(prev,kept)
    assert sha(kept)==digest
    new_settings=config | dict(betas=False,autoPackages=True)
    for exe in (current,kept,current):
        target=home/exe.name
        replace_test_exe(exe,target)
        if exe==current:
            shutil.copyfile(other/'README.txt',home/'README.txt')
        assert sha(target)==sha(exe)
        with Client(home,False,target) as app:
            assert app.command('hello')['settings']==(new_settings if exe==current else config)
        now=inventory(data)
        assert not {f for f,d in baseline.items() if now.get(f)!=d},'Original Data changed'
    print(f'PASS {version} -> 8.9.0 -> {version} -> 8.9.0, settings, favorites, 161 factory files, synthetic sentinels')
    # Save the two new settings and check that an older app still sees all
    # of its own preferences. Older builds must preserve the newer fields.
    extra=new_settings | dict(betas=True, autoPackages=False)
    with Client(home,False,home/current.name) as app:
        assert app.command('settings',**extra)==extra
    for exe,options in ((kept,extra if 'autoPackages' in config else config),(current,extra)):
        replace_test_exe(exe,home/exe.name)
        with Client(home,False,home/exe.name) as app:
            assert app.command('hello')['settings']==options
            assert app.command('settings',**options)==options
    print('PASS preferences round trip')
    print('Original file count',len(baseline),'unchanged')

if __name__=='__main__':
    args=argparse.ArgumentParser()
    args.add_argument('old',type=Path)
    args.add_argument('new',type=Path)
    opts=args.parse_args()
    upgrade(opts.old,opts.new)
