"""Verify the standalone test worker never extracts into the operator's TEMP."""
from pathlib import Path
import os,sys,tempfile
from unittest.mock import patch
import psutil
from client import ROOT,Client,isolate,sha


def check(exe):
    exe=exe.resolve(strict=True)
    assert exe==ROOT/'artifacts/rebuilt/CarrierPrism.exe'
    with tempfile.TemporaryDirectory(prefix='isolated-',dir=ROOT/'tmp')as name:
        base=Path(name)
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
