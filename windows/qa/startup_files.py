"""Cold-start race and crash recovery in isolated directories. No USB."""
from client import ROOT,sha
from portable import launch_env
import os,subprocess,sys,json,time,shutil,tempfile,_winapi,zipfile
from pathlib import Path


def run(exe,interrupt=False):
    exe=exe.resolve(strict=True)
    assert exe.parent==ROOT/'artifacts/rebuilt'
    pins=json.loads((ROOT/'artifacts/portable/engine.json').read_bytes())
    # No shell, no GUI and no shared temporary directory.
    with tempfile.TemporaryDirectory(prefix='first-',dir=ROOT/'tmp') as tmp:
        base=Path(tmp)
        local=base/exe.name
        shutil.copyfile(exe,local)
        env=launch_env(base/'home')
        cache=base/'home/bundles/CarrierPrism'
        def begin(mode='--self-test'):
            return subprocess.Popen([local,mode],cwd=base,env=env,stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                                    stderr=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW)
        def end(task,code=0):
            with task:
                try:
                    out,err=task.communicate(timeout=90)
                except subprocess.TimeoutExpired:
                    task.kill()
                    raise
                assert task.returncode==code,(task.returncode,err[:80])
                if code==0:assert json.loads(out)['filesOnly']
                return err.strip()
        if interrupt:
            with begin('--adapter-files') as task:
                try:
                    until=time.monotonic()+70
                    while time.monotonic()<until:
                        entries=list(cache.glob('*/.cp-preparing/*'))
                        if entries:
                            assert task.poll() is None
                            task.kill()
                            task.communicate(timeout=8)
                            break
                        time.sleep(.002)
                    else:raise AssertionError('Did not see staging folder')
                finally:
                    if task.poll() is None:task.kill()
            print('PASS stopped isolated worker with incomplete extraction')
        else:
            # Prime only the native .NET host. The next steps create a
            # realistic interrupted extraction with a truncated known file.
            assert end(begin('--unsupported'),64)==b''
        host,=[f for f in cache.iterdir() if f.is_dir()]
        assert not (host/'CarrierEngine').exists()
        stage=host/'.cp-preparing'
        stage.mkdir(exist_ok=True)
        (stage/'Adapter.zip').write_bytes(b'truncated')
        marker=stage/'unrelated.txt'
        marker.write_text('leave me','utf-8')
        assert end(begin(),2)==b'CarrierPrism/integrity'
        assert marker.read_bytes()==b'leave me'
        marker.unlink()
        elsewhere=base/'elsewhere'
        elsewhere.mkdir()
        (elsewhere/'sentinel').write_bytes(b'local')
        link=stage/'probe-link'
        _winapi.CreateJunction(str(elsewhere),str(link))
        try:
            assert end(begin(),2)==b'CarrierPrism/redirect'
            assert (elsewhere/'sentinel').read_bytes()==b'local'
        finally:link.rmdir()
        print('PASS no deletion of unrelated files or redirected staging folders')
        # A known name alone does not establish that the object belongs
        # to this interrupted extraction. Keep the entire stage on conflict.
        original=elsewhere/'user-copy'
        original.write_bytes(b'other data')
        alias=stage/'python315.dll'
        if alias.exists():alias.unlink()
        os.link(original,alias)
        pending=stage/'Adapter.zip'
        try:
            assert end(begin(),2)==b'CarrierPrism/redirect'
            assert alias.samefile(original) and pending.read_bytes()==b'truncated'
            assert not (host/'CarrierEngine').exists() and original.read_bytes()==b'other data'
        finally:
            alias.unlink(missing_ok=True)
        print('PASS entire interrupted stage preserved on duplicate file name')
        # A scanner or ongoing copy can keep just one entry busy. Test it
        # last, with another cleanup candidate already visible to the app.
        import stat
        alias.write_bytes(b'copy in progress')
        for case,expected in [('locked',b'file-busy'),('read-only',b'access')]:
            if case=='locked':
                with alias.open('rb') as current:
                    actual=end(begin(),2)
                    assert current.read()==b'copy in progress'
            else:
                try:
                    alias.chmod(stat.S_IREAD)
                    actual=end(begin(),2)
                finally:alias.chmod(stat.S_IREAD|stat.S_IWRITE)
            print('STAGE',case,actual.decode(),flush=True)
            assert actual==b'CarrierPrism/'+expected
            assert alias.read_bytes()==b'copy in progress' and pending.read_bytes()==b'truncated'
            assert not (host/'CarrierEngine').exists() and original.read_bytes()==b'other data'
        print('PASS locked and read-only stage retained without partial cleanup')
        tasks=[begin() for _ in range(4)]
        try:
            for task in tasks:end(task)
        finally:
            for task in tasks:
                if task.poll() is None:task.kill();task.wait(timeout=10)
        assert not stage.exists()
        engine=host/'CarrierEngine'
        actual={x.relative_to(engine).as_posix():sha(x) for x in engine.rglob('*') if x.is_file()}
        assert pins==actual
        profiles=base/'Data/Profiles'
        assert len([x for x in profiles.rglob('*') if x.is_file()])==161
        assert not list(profiles.rglob('*.part'))
        print('PASS four independent launches, one runtime, all',len(actual),'file hashes match')
        # A redirect of a known directory must be refused even if the
        # directory was empty or a previous attempt left a dangling link.
        original_dir=next(entry for entry in profiles.iterdir() if entry.is_dir())
        moved=base/'saved-profile'
        original_dir.rename(moved)
        try:
            for dangling in (False,True):
                target=base/'isolated'
                target.mkdir()
                _winapi.CreateJunction(str(target),str(original_dir))
                try:
                    if dangling:target.rmdir()
                    assert end(begin(),2)==b'CarrierPrism/redirect'
                    assert not target.exists() if dangling else not list(target.iterdir())
                finally:
                    if original_dir.is_junction():original_dir.rmdir()
                    if target.is_dir():target.rmdir()
        finally:
            moved.rename(original_dir)
        print('PASS missing and existing redirected profile locations refused')
        # A partial manual update must fail without creating a mix of two
        # releases. Only restore missing entries if all existing files match.
        with zipfile.ZipFile(ROOT/'artifacts/portable/profiles.zip')as stock:
            keys=stock.namelist()
        missing,changed=profiles/keys[0],profiles/keys[-1]
        original=changed.read_bytes()
        expected_first=sha(missing)
        missing.unlink()
        changed.write_bytes(b'changed test fixture')
        assert end(begin(),2)==b'CarrierPrism/integrity'
        assert changed.read_bytes()==b'changed test fixture'
        assert not missing.exists(),'partial repair of conflicting profile set'
        changed.write_bytes(original)
        end(begin())
        assert sha(missing)==expected_first
        assert not list(profiles.rglob('*.part'))
        print('PASS preflight before repair and exact restoration of the missing profile')
        # A local duplicate name must not let a personal file participate
        # in runtime loading or template validation.
        alias=elsewhere/'duplicate'
        for item in (engine/'Adapter.zip',next(x for x in profiles.rglob('*') if x.is_file())):
            original=sha(item)
            os.link(item,alias)
            try:
                assert end(begin(),2)==b'CarrierPrism/redirect'
                assert sha(alias)==original
            finally:alias.unlink()
        empty=engine/'unlisted'
        empty.mkdir()
        try:
            assert end(begin(),2)==b'CarrierPrism/integrity'
            assert empty.is_dir()
        finally:empty.rmdir()
        end(begin())
        print('PASS unexpected runtime directories and duplicate names rejected, clean launch restored')


if __name__=='__main__':
    run(Path(sys.argv[1]),'--interrupt' in sys.argv)
