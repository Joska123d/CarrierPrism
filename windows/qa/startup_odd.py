from portable import launch_env,windows
from pathlib import Path
import tempfile,sys,shutil,json,time,subprocess,os
import win32api,win32gui,win32process,win32con,psutil,ctypes
from desktop import run
from client import ROOT,sha

def visible_failure(path,work,env,note):
    profile=path.parent/'Data'/'preserve.flag'
    profile.parent.mkdir(exist_ok=True)
    profile.write_bytes(b'owner')
    cfg=dict(env,_CARRIERPRISM_SHORT_LAUNCH='1')
    child=subprocess.Popen([path,'--offline','--software'],cwd=work,env=cfg,
         creationflags=subprocess.CREATE_NO_WINDOW,stdin=subprocess.DEVNULL,
         stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
    try:
        until=time.monotonic()+15
        found=[]
        while child.poll() is None and time.monotonic()<until:
            win32api.SetLastError(0)
            try:
                found=[h for h in windows(child.pid) if win32gui.GetClassName(h)=='#32770']
            except win32gui.error as ex:
                if ex.winerror not in (0,2,1400):raise
            if found:break
            time.sleep(.11)
        note(('warning dialogs',len(found),'exit',child.poll()))
        assert len(found)==1 and win32gui.GetWindowText(found[0])=='CarrierPrism'
        dialog=found[0]
        texts=[]
        def read(h,unused):
            if win32gui.GetClassName(h)=='Static':
                value=ctypes.create_unicode_buffer(3072)
                result=ctypes.c_size_t()
                if ctypes.windll.user32.SendMessageTimeoutW(ctypes.c_void_p(h),win32con.WM_GETTEXT,len(value),value,
                        win32con.SMTO_ABORTIFHUNG,2500,ctypes.byref(result)):
                    texts.append(value.value)
            return True
        win32gui.EnumChildWindows(dialog,read,None)
        win32gui.PostMessage(dialog,win32con.WM_CLOSE,0,0)
        code=child.wait(timeout=10)
        value=' '.join(texts)
        assert code==2 and all(s in value for s in ('временн','TEMP','TMP','Data','DOTNET_BUNDLE_EXTRACT_BASE_DIR'))
        assert not any(s in value for s in (str(path.parent),'runtime;data','\\','%TEMP%'))
        assert profile.read_bytes()==b'owner' and list(profile.parent.iterdir())==[profile]
        note('PASS readable Windows dialog, exit code 2, no paths and no Data changes')
    finally:
        if child.poll() is None:child.kill();child.wait(8)


def child(path):
    directory=path.parent
    env=launch_env(directory/'runtime;data'/'Профили + 你好 📶 %TEMP% ! [12] & # ^')
    env['DOTNET_DISABLE_GUI_ERRORS']='1'
    # Deliberately create a valid directory at the short prefix. It must not be used.
    prefix=directory/'runtime';prefix.mkdir()
    (prefix/'example.txt').write_bytes(b'other contents')
    work=directory/'work'
    work.mkdir()
    log=directory/'state.log'
    previous=ctypes.windll.kernel32.SetErrorMode(0x8003)
    with log.open('w',encoding='utf-8')as writer:
        def note(v):print(v,file=writer,flush=True)
        started=time.monotonic();step='launch'
        own=[]
        def seen(pid):
            try:return Path(psutil.Process(pid).exe()).samefile(path)
            except (OSError,psutil.NoSuchProcess):return False
        def ours():return [q for q in psutil.process_iter(['name'])if q.info['name']=='CarrierPrism.exe' and seen(q.pid)]
        try:
            from temp_alias import short_name
            step='guard'
            visible_failure(path,work,env,note)
            alias=short_name(Path(env['DOTNET_BUNDLE_EXTRACT_BASE_DIR']))
            if not alias or ';' in str(alias):
                note('Missing short name on this volume, guarded dialog only')
                return
            step='launch'
            env.pop('_CARRIERPRISM_SHORT_LAUNCH',None)
            parent=subprocess.Popen([path,'--offline','--software'],cwd=work,env=env,creationflags=subprocess.CREATE_NO_WINDOW,
                            stdin=subprocess.DEVNULL,stderr=subprocess.DEVNULL,stdout=subprocess.DEVNULL)
            step='wait'
            until=started+22
            while time.monotonic()<until:
                own=ours()
                win32api.SetLastError(0)
                try:handles=[(proc,h)for proc in own for h in windows(proc.pid)]
                except win32gui.error as ex:
                    if ex.winerror not in (0,2,1400):raise
                    handles=[]
                matches=[(proc,h)for proc,h in handles if win32gui.GetClassName(h).startswith('HwndWrapper')]
                if matches:break
                if any(win32gui.GetClassName(h)=='#32770' for proc,h in handles):
                    note(('native dialog before WPF',[(win32gui.GetWindowText(h)=='CarrierPrism',len(win32gui.GetWindowText(h))) for proc,h in handles]))
                    break
                if not own and parent.poll() is not None:break
                time.sleep(.15)
            note(('parent',parent.poll(),'processes',len(own),'windows',len(matches),'dialogs',len(handles)-len(matches)))
            assert len(matches)==1
            main,h=matches[0]
            assert win32gui.GetWindowText(h)=='CarrierPrism · Автономный режим'
            step='adapter'
            time.sleep(3.2)
            others=main.children()
            assert len(others)==1 and others[0].cmdline()[1:]==['--adapter-files'] and seen(others[0].pid)
            win32gui.SendMessageTimeout(h,win32con.WM_NULL,0,0,win32con.SMTO_ABORTIFHUNG,2500)
            assert win32gui.GetClientRect(h)[2]>320 and others[0].is_running()
            libs={'wpfgfx_cor3.dll','presentationnative_cor3.dll','python315.dll'}
            found=[Path(f.path) for m in [main,*others] for f in m.memory_maps() if Path(f.path).name.lower() in libs]
            assert {p.name.lower()for p in found}==libs
            assert all(p.resolve().is_relative_to((directory/'runtime;data').resolve()) for p in found)
            assert [p.name for p in prefix.iterdir()]==['example.txt'] and (prefix/'example.txt').read_bytes()==b'other contents'
            step='exit'
            win32gui.PostMessage(h,win32con.WM_CLOSE,0,0)
            main.wait(14)
            assert not others[0].is_running() and not ours()
            assert (directory/'Data/preserve.flag').read_bytes()==b'owner'
            note('PASS private offline WPF window, portable runtime, separate adapter, clean exit')
        except Exception as exc:
            import traceback
            note((step,type(exc).__name__,getattr(exc,'winerror',None),[(Path(c.filename).name,c.lineno) for c in traceback.extract_tb(exc.__traceback__)]))
            raise
        finally:
            for proc in ours():
                if seen(proc.pid):
                    try:proc.kill();proc.wait(8)
                    except psutil.NoSuchProcess:pass
            ctypes.windll.kernel32.SetErrorMode(previous)

def check(exe):
    exe=exe.resolve(strict=True)
    assert exe.parent==ROOT/'artifacts/rebuilt'
    with tempfile.TemporaryDirectory(prefix='glass-',dir=ROOT/'tmp')as name:
        base=Path(name)
        local=base/exe.name
        shutil.copyfile(exe,local)
        assert sha(local)==sha(exe)
        env=dict(os.environ,DOTNET_DISABLE_GUI_ERRORS='1',PYTHONUTF8='1',PYTHONIOENCODING='utf-8')
        code=run([sys.executable,'-B',__file__,'child',local],ROOT,env,88)
        report=(base/'state.log').read_text('utf-8')
        print('code',code,report,flush=True)
        assert not code and 'no Data changes' in report
        if report.endswith('guarded dialog only\n'):
            print('SKIP normal launch with semicolon, NTFS short name unavailable')
            return
        assert report.endswith('clean exit\n')

if __name__=='__main__':
    if sys.argv[1]=='child':child(Path(sys.argv[2]))
    else:check(Path(sys.argv[1]))
