"""Black-box upgrade from pinned portable releases and the local 8.9.1 maintenance build.
No device access, downloaded code or real settings. Both ZIPs are supplied by the tester.
"""
import argparse
import json
import hashlib
from pathlib import Path
import shutil
import time
import tempfile
import zipfile
from client import Client, ROOT, sha
from portable import unpack

KNOWN = {
    '9ba2606ddacb53f900c531fc9671c3413770b1769611cf2e072c536491cde353':
        ('8.14.1', 'CarrierPrism.exe', '8c6707ab5f7b8baba8616de67445392b2f4c9f26bfdbde2ef79f77f14cb6bfdc'),
    '8b73924ef968c6c5c9cbd9e301ea630f80f1e902240a58415914ca063410c41c':
        ('8.14.0', 'CarrierPrism.exe', '96f436b751505d935005f3c6f236bcdf41d8258ee7bb837a6f55c9a990b7e412'),
    'f045bf260d56c26cb8a905f7bb3ba604134e7743c67518cba0ad958ef50db888':
        ('8.13.1', 'CarrierPrism.exe', '6975ad263ab3daa981b40cf9a8d32f3a922c174d9f8704676b9df3d1c42166ce'),
    '36ab8e3af745ccb19aa80d42988de357ba3b2d435bb869f25d6c87518edc0e03':
        ('8.13.0', 'CarrierPrism.exe', '4ef83901beab304837d0313aebe6b7b639eaa091d71da87cecf59e6ebbfbfc06'),
    '087f70c0b6095b7c3ae9f748b9b162a1422622e1c6f565874a5c7b07cf6b242c':
        ('8.12.0', 'CarrierPrism.exe', '55d12590818a169dc4372137089596c69ad19bef11a48f681a9a6bf0a319bf39'),
    '0fe1cbe1d8eb7cf63082318b84b0ae7e6d594cfd09c9455244c7e68442f9d5d9':
        ('8.11.0', 'CarrierPrism.exe', 'a1a5e0c435e6dbc91b8a36441ad8993414ab743fa6ed1a6e3e13ae5b59e45c0e'),
    'd084ee7786a6911f43b57753ca38d19950c3fdbfd42b5ac5a7cbb6d1887bedb5':
        ('8.10.0', 'CarrierPrism.exe', 'ad19d58e15e21f58b764f088c63067291a72803946a835bdf4163046ab1bf7e5'),
    'b31414fb162ff122dac3b880f285a1c641fcf7e93d3394a00fd45df7196195fb':
        ('8.3.0', 'CarrierSelector.exe', '78e9d4adaaf5a557515473fcb053b918635a8fe8250d7547e66fca0d08a8783b'),
    '1c01819106b892fe290af94d792f93975b1c14a79f70408d21f3d148fbeb34ab':
        ('8.4.0', 'CarrierSelector.exe', '2036e7acee7e3982c737add24eeeb89ced3da8cdf64abfdd7ba94a4a1a9a8d20'),
    'f4159cf625eb1ee0825feab8a4815d6af3210e2d8f75fa318c15f9f66767789c':
        ('8.4.1', 'CarrierSelector.exe', '3ba3f612826cb5a52c9a5c3c86a60e57078719ccc2aa53c1a9c1130d3816075b'),
    'bc968a5aca7f2ba93d227ef37d86dad7451a7b30b310ee65b40054d8d4f63aa6':
        ('8.9.1', 'CarrierPrism.exe', 'fc740984c6f6d38acf4b33cce150f2dcd38e54be438fa3a8118c320a8ba85f0f'),
    '9a7df16c486aca352a9cf521fe540318b0b43a47e25fa1ba6a99bc0f78cac1d2':
        ('8.9.0', 'CarrierPrism.exe', '1649dd7730cd5a3acdac853bdbae82838c3e5751fe4ab9dac73a8fef1cd87bb4'),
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


def check_new(new):
    """Bind the copy used by the migration test to this build, not a filename."""
    archive=(ROOT/'artifacts/package').resolve(strict=True)
    if new.resolve(strict=True).parent!=archive:
        raise ValueError('Use this build from artifacts/package')
    receipt=json.loads((archive/'package.json').read_bytes())
    built=ROOT/'artifacts/rebuilt/CarrierPrism.exe'
    if (new.name!=receipt['package'] or sha(new)!=receipt['packageSha256']
            or sha(built)!=receipt['exeSha256']):
        raise ValueError('The archive no longer matches this build')
    with zipfile.ZipFile(new) as z, z.open('CarrierPrism.exe') as payload:
        if hashlib.file_digest(payload,'sha256').hexdigest()!=receipt['exeSha256']:
            raise ValueError('The packaged application differs from the tested build')
    return receipt


def upgrade(old, new):
    reference=KNOWN.get(sha(old))
    if not __debug__ or not reference:
        raise ValueError('Use a pinned portable archive and enable Python assertions')
    version,filename,digest=reference
    receipt=check_new(new)
    if digest==receipt['exeSha256']:
        raise ValueError('Cannot test an upgrade with two identical applications')
    with tempfile.TemporaryDirectory(dir=ROOT/'tmp',prefix='upgrade_') as folder:
        roundtrip(old,new,Path(folder),version,filename,digest,receipt)


def roundtrip(old,new,folder,version,filename,digest,receipt):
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
    for path in ('cdn/checks/keep.txt','state/keep.txt','Backups/keep.txt',
                 'Originals/Сохранённый архив.zip','state/Журнал профилей/проверка № 1.txt'):
        marker=data/path
        marker.parent.mkdir(exist_ok=True,parents=True)
        marker.write_text('fixture-'+path,encoding='utf-8')
    baseline=inventory(data)
    other=folder/'Чистая сборка'
    current=unpack(new,other)
    assert sha(current)==receipt['exeSha256']
    assert sha(other/'README.txt')==receipt['readmeSha256']
    assert inventory(other/'Data/Profiles')==inventory(data/'Profiles')
    kept=folder/prev.name
    shutil.copyfile(prev,kept)
    assert sha(kept)==digest
    new_settings=config | dict(betas=False,autoPackages=True,forceOffline=False,
                               autoProgramCheck=True,notifyProgramUpdate=True,language="ru")
    for exe in (current,kept,current):
        target=home/exe.name
        replace_test_exe(exe,target)
        if exe==current:
            shutil.copyfile(other/'README.txt',home/'README.txt')
        assert sha(target)==sha(exe)
        with Client(home,False,target) as app:
            assert app.command('hello')['settings']==(new_settings if exe==current else config)
            if exe==current:assert app.command('health')['release']=='8.14.2'
        now=inventory(data)
        assert not {f for f,d in baseline.items() if now.get(f)!=d},'Original Data changed'
    print(f'PASS {version} -> 8.14.2 -> {version} -> 8.14.2, settings, favorites, 161 factory files, synthetic sentinels')
    # Save the new settings and check that an older app still sees all
    # of its own preferences. Older builds must preserve the newer fields.
    extra=new_settings | dict(betas=True, autoPackages=False, forceOffline=True,
                              autoProgramCheck=False,notifyProgramUpdate=False,language="en")
    with Client(home,False,home/current.name) as app:
        assert app.command('settings',**extra)==extra
    for exe,options in ((kept,{k:extra[k] for k in config}),(current,extra)):
        replace_test_exe(exe,home/exe.name)
        with Client(home,False,home/exe.name) as app:
            assert app.command('hello')['settings']==options
            assert app.command('settings',**options)==options
    print('PASS preferences round trip')
    final=inventory(data)
    sentinel={name:h for name,h in baseline.items() if name.startswith('Profiles/') or
              name.endswith('keep.txt') or name in ('Originals/Сохранённый архив.zip',
                                                   'state/Журнал профилей/проверка № 1.txt')}
    assert len(sentinel)==166 and all(final.get(name)==h for name,h in sentinel.items())
    assert sha(home/'README.txt')==receipt['readmeSha256']
    assert sha(home/current.name)==receipt['exeSha256']
    print('PASS 161 profile files and 5 sentinels unchanged after preference writes')
    print('PASS distinct archived executables',digest[:12],receipt['exeSha256'][:12])

if __name__=='__main__':
    args=argparse.ArgumentParser()
    args.add_argument('old',type=Path)
    args.add_argument('new',type=Path)
    opts=args.parse_args()
    upgrade(opts.old,opts.new)
