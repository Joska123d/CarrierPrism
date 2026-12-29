"""Capture actual offline transfer events from the public 24B156 test cache.

Use only a private copy. Interrupt the stream just before, at and after
the worker batch boundary, and damage a file before final verification.
"""
from pathlib import Path
import json
import os
import re
import shutil
import sys
import tempfile
import zipfile


def local_only(event,_):
    if event in ('socket.connect','socket.getaddrinfo','socket.sendto','socket.gethostbyname'):
        raise AssertionError('Network access in the offline transfer test')


def capture(cache,output):
    assert __debug__ and sys.flags.dont_write_bytecode
    root=Path(__file__).resolve().parents[1]
    assert output.resolve()==output and output.is_relative_to(root/'tmp')
    assert cache.resolve()==cache and cache.is_relative_to(root/'tmp') and cache.is_dir()
    assert all(f.resolve()==f and not f.is_junction() and not f.is_symlink() for f in cache.rglob('*'))
    sys.addaudithook(local_only)
    sys.path[:0]=[str(root/'engine'),str(root/'engine/lib')]
    with tempfile.TemporaryDirectory(prefix='profile-check-',dir=output) as temp:
        data=Path(temp)/'Data'
        disk=data/'cdn'
        shutil.copytree(cache,disk)
        profiles=data/'Profiles'
        with zipfile.ZipFile(root/'artifacts/portable/profiles.zip') as archive:
            assert all((profiles/name).resolve().is_relative_to(profiles) for name in archive.namelist())
            archive.extractall(profiles)
        sys._carrier_home=data
        sys.frozen=True
        for key in ('HOME','USERPROFILE','LOCALAPPDATA','APPDATA'):
            os.environ[key]=temp
        os.environ.update(CARRIER_CDN_DISABLE="0",CARRIER_CDN_OFFLINE="1",CARRIER_CDN_BUNDLE_ROOT="",
            CARRIER_CDN_INDEX_ROOT=str(disk/'indexes'),CARRIER_CDN_CACHE_ROOT=str(disk),
            CARRIER_CDN_METADATA_ROOT=str(disk/'metadata'),USBMUXD_SOCKET_ADDRESS='127.0.0.1:0')
        import carrier_app
        import cs_packages
        import gui_backend
        from cs_service import Request
        from carrier_cdn import integration

        provider=integration.provider()
        assert provider.offline and provider.cache.root==disk
        target=dict(product='iPhone18,1',hardware='V53AP',version='27.2.1',build='24B156')
        rows=provider.profiles(target)
        reference=next(x for x in rows if x['cdn']['bundle']=='MTS_ru.bundle')
        keys=[cs_packages.public_id(reference)]+[cs_packages.public_id(x) for x in rows if x is not reference]
        assert len(keys)==len(set(keys))==679
        first=disk/'iPhone18,1/24B156/v53/73.0/MTS_ru.bundle.entry/MTS_ru.bundle/Info.plist'
        original=cache/first.relative_to(disk)
        assert not first.samefile(original) and first.resolve(strict=True)==first and first.stat().st_nlink==1

        class Session:
            engine=gui_backend.Engine(carrier_app)

            def execute(self,method,args,req):
                assert method=='download'
                return cs_packages.download(self.engine,target,args,req)

        class Worker(Request):
            def item(self,item):
                super().item(item)
                self.count+=1
                if self.count==self.limit:
                    self.stop.set()

            def meter(self,phase,position,*args,**kw):
                if phase=='disk' and position==0 and self.damage:
                    assert first.read_bytes()==original.read_bytes() and first.stat().st_nlink==1
                    first.write_bytes(b'damaged QA copy')
                    self.damage=False
                return super().meter(phase,position,*args,**kw)

        scenarios=[(1,None,False),(17,None,False),(18,None,False),(19,None,False),
                   (63,17,False),(64,18,False),(65,19,False),(65,64,True),(66,None,True),(679,None,False)]
        session=Session()
        with (output/'expected-keys.json').open('x',encoding='utf-8') as f:
            json.dump(keys,f)
        with (output/'transfer.ndjson').open('x',encoding='utf-8',newline='\n') as stream:
            def write(entry):
                data=json.dumps(entry,ensure_ascii=False,separators=(',',':'),allow_nan=False)
                assert json.dumps(temp)[1:-1].casefold() not in data.casefold()
                if entry['type']=='items':
                    assert 0<len(entry['items'])<=18
                    assert all(set(item)=={'key','state'} for item in entry['items'])
                stream.write(data+'\n')

            for i,(total,limit,damage) in enumerate(scenarios,1):
                req=Worker(i,'download',session,write)
                req.count,req.limit,req.damage=0,limit,damage
                try:
                    answer=req.execute(dict(mode='selection',keys=keys[:total]))
                    assert answer['success'] and not req.queue and not req.damage
                    result=answer['data']
                    assert result['status']==('cancelled' if limit else 'failed' if damage else 'verified')
                    assert result['total']==total and not result['fetched'] and not result['bytes']
                    assert [x['key'] for x in result['items']]==keys[int(damage):limit or total]
                    req.send('final',**answer)
                finally:
                    if damage:
                        assert first.resolve()==first and first.stat().st_nlink==1
                        first.write_bytes(original.read_bytes())
        assert first.read_bytes()==original.read_bytes()


if __name__=='__main__':
    fixture,name=sys.argv[1:]
    if not re.fullmatch('[a-z0-9_-]+',fixture) or not re.fullmatch('[a-z0-9_]+',name):
        raise ValueError('Expected QA folder names')
    tmp=Path(__file__).resolve().parents[1]/'tmp'
    capture(tmp/fixture/'Data/cdn',tmp/name)
