"""Verify the standalone test worker never extracts into the operator's TEMP."""
from pathlib import Path
import os,sys,tempfile
from unittest.mock import patch
import psutil
from client import ROOT,Client,isolate,sha


def check_shared_setup(base):
    from concurrent.futures import ThreadPoolExecutor
    from threading import Barrier
    with ThreadPoolExecutor(max_workers=2) as pool:
        for index in range(24):
            gate=Barrier(2)
            here=base/f'pair-{index}'
            target=here/'shared'
            def prepare(slot):
                gate.wait(timeout=10)
                return isolate(here/str(slot),runtime=target)
            first,second=pool.map(prepare,(1,2))
            assert first['CS_QA_HOME']!=second['CS_QA_HOME']
            assert first['TMP']==second['TMP']==str(target)
            assert target.resolve(strict=True)==target
            assert (target/'bundles').resolve(strict=True)==target/'bundles'
    print('PASS 24 concurrent scratch directory initializations')

def check_fresh_setup(base):
    # Resolving a non-existent child on Windows can leave an extended path
    # prefix when another process creates its parent during the lookup.
    import _winapi
    from temp_alias import short_name
    home=base/'independent'
    root=base/'Shared runtime paths'
    target=root/'bundles'
    original=Path.resolve
    def resolve(path,*args,**kwargs):
        if path in (root,target):
            assert path.is_dir() and kwargs.get('strict') is True
        return original(path,*args,**kwargs)
    with patch.object(Path,'resolve',resolve):
        env=isolate(home,runtime=root)
    assert Path(env['DOTNET_BUNDLE_EXTRACT_BASE_DIR']).samefile(target)
    alias=short_name(root)
    if alias:
        short=isolate(home,runtime=alias)
        assert short['TEMP']==short['TMP']==str(alias)
        assert short['DOTNET_BUNDLE_EXTRACT_BASE_DIR']==str(alias/'bundles')
    other=base/'untouched'
    other.mkdir()
    link=base/'redirected'
    _winapi.CreateJunction(str(other),str(link))
    try:
        for path in (link,link/'nested'):
            try:isolate(home,runtime=path)
            except ValueError:pass
            else:raise AssertionError('Refuse a redirected runtime directory')
        assert not list(other.iterdir())
    finally:
        assert link.is_junction()
        link.rmdir()
    print('PASS fresh test runtime and rejected junctions')

def check(exe):
    exe=exe.resolve(strict=True)
    assert exe==ROOT/'artifacts/rebuilt/CarrierPrism.exe'
    with tempfile.TemporaryDirectory(prefix='isolated-',dir=ROOT/'tmp')as name:
        base=Path(name)
        check_fresh_setup(base)
        check_shared_setup(base)
        foreign=base/'reserved'
        foreign.mkdir()
        (foreign/'keep').write_bytes(b'unrelated files')
        env=dict(TEMP=str(foreign),TMP=str(foreign),
                 DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(foreign/'net'),
                 _CARRIERPRISM_SHORT_LAUNCH='1',COREHOST_TRACEFILE=str(foreign/'trace'))
        with patch.dict(os.environ,env):
            initial=sha(exe)
            for i in range(2):
                profile=base/f'person-{i}'
                with Client(profile,exe=exe)as cli:
                    assert cli.command('health')['filesOnly']
                    rows=cli.command('hello')
                    assert rows['settings']['theme']=='system'
                    pid=cli.p.pid
                    images=[Path(m.path).resolve() for m in psutil.Process(pid).memory_maps()
                            if Path(m.path).name.lower()=='python315.dll']
                    assert len(images)==1
                    library=images[0]
                    if not i:
                        first=library
                        cli.command('settings',**(rows['settings']|dict(theme='dark')))
                    else:
                        assert library.samefile(first)
                    assert cli.exe.parent==profile and sha(cli.exe)==initial
                assert not psutil.pid_exists(pid)
                config=isolate(profile)
                print('worker',i,'shared runtime in reserved folder',library.is_relative_to(foreign),flush=True)
                assert not library.is_relative_to(foreign)
                assert library.is_relative_to(ROOT/'tmp')
                assert not set(config).intersection(('_CARRIERPRISM_SHORT_LAUNCH','COREHOST_TRACEFILE'))
                assert config['TMP']==config['TEMP'] and Path(config['TMP']).resolve().is_relative_to(ROOT/'tmp')
                assert config['USBMUXD_SOCKET_ADDRESS']=='127.0.0.1:0' and config['CARRIER_CDN_OFFLINE']=='1'
                assert 'CARRIER_CDN_OFFLINE' not in isolate(profile,True)
                assert os.environ.items()>=env.items()
            assert [v.name for v in foreign.iterdir()]==['keep']
            assert (foreign/'keep').read_bytes()==b'unrelated files'
            assert sha(exe)==initial
            try:isolate(base,runtime=ROOT/'artifacts')
            except ValueError:pass
            else:raise AssertionError('Refuse implicit or explicit runtime outside temporary area')
            print('PASS two independent preference sets, one private runtime, parent environment unchanged')

if __name__=='__main__':check(Path(sys.argv[1]))
