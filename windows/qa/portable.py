"""Black-box portable checks. Only private desktop, no connected-device calls."""
from client import *
from desktop import run
from pathlib import PurePosixPath
import tempfile,shutil,hashlib,zipfile,traceback,_winapi
from collections import Counter
import win32gui,win32con,win32process,psutil,ctypes

def unpack(source,folder):
    folder.mkdir(exist_ok=False,parents=True)
    file=folder/'CarrierPrism.exe'
    if source.suffix.lower()=='.zip':
        with zipfile.ZipFile(source) as payload:
            assert not payload.testzip()
            entries=[key for key in payload.namelist() if not key.endswith('/')]
            assert {k.split('/')[0] for k in entries}=={'CarrierPrism.exe','Data','README.txt'}
            assert len(entries)==163 and len(entries)==len(set(k.lower() for k in entries))
            for key in entries:
                assert key in ('CarrierPrism.exe','README.txt') or key.startswith('Data/Profiles/')
                assert (folder/key).resolve().is_relative_to(folder) and ':' not in key and '\\' not in key
            payload.extractall(folder)
    else:
        shutil.copyfile(source,file)
    return file

def launch_env(home):
    opts=isolate(home)
    opts.update(TEMP=str(home),TMP=str(home),DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(home/'bundles'))
    for key in ('DOTNET_ROOT','DOTNET_ROOT_X64','DOTNET_HOST_PATH','DOTNET_ADDITIONAL_DEPS','DOTNET_SHARED_STORE'):
        opts.pop(key,None)
    return opts

def windows(pid):
    result=[]
    def visit(h,*a):
        if win32process.GetWindowThreadProcessId(h)[1]==pid and win32gui.IsWindowVisible(h):result.append(h)
        return True
    win32gui.EnumWindows(visit,None)
    return result

def window(folder,exe,home,wd,early,software=False):
    assert home.is_relative_to(folder) and exe.is_relative_to(folder)
    t0=time.perf_counter()
    p=subprocess.Popen([exe,'--no-device-window']+(['--software'] if software else []),cwd=wd,env=launch_env(home),stdin=subprocess.DEVNULL,
                       stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        until=time.monotonic()+42
        while time.monotonic()<until:
            assert p.poll() is None,('exited',p.returncode)
            hs=[h for h in windows(p.pid) if win32gui.GetWindowText(h)=='CarrierPrism'
                and win32gui.GetClassName(h).startswith('HwndWrapper')]
            if hs:
                h=hs[0]
                try:
                    win32gui.SendMessageTimeout(h,win32con.WM_NULL,0,0,win32con.SMTO_ABORTIFHUNG,3000)
                    if win32gui.GetClientRect(h)[2]>320:break
                except Exception:pass
            time.sleep(.015)
        else:raise RuntimeError('No responsive window in test desktop')
        ms=round((time.perf_counter()-t0)*1000,1)
        if not early:time.sleep(3.1)
        app=psutil.Process(p.pid)
        group=[app]+app.children(recursive=True)
        assert all(Path(c.exe()).samefile(exe) for c in group)
        result=dict(visible_ms=ms,early=early,software=software,processes=len(group),dpi=ctypes.windll.user32.GetDpiForWindow(h))
        if not early:
            win32gui.SendMessageTimeout(h,win32con.WM_NULL,0,0,win32con.SMTO_ABORTIFHUNG,3000)
            assert len(group)==2 and group[1].cmdline()[1:]==['--adapter-files']
            modules=[Path(item.path) for member in group for item in member.memory_maps()
                     if Path(item.path).suffix.lower() in ('.pyd','.dll','.exe','.zip')]
            names={f.name.casefold() for f in modules}
            essential={'python315.dll','wpfgfx_cor3.dll','presentationnative_cor3.dll'}
            # The runtime maps managed assemblies directly from the portable EXE.
            # Accept no additional managed runtime beside the portable app.
            assert 'carrierprism.exe' in names
            assert not {'carrierprism.dll','system.private.corelib.dll',
                        'directwriteforwarder.dll','presentationframework.dll'}&names
            assert not list((home/'bundles').rglob('CarrierPrism.dll'))
            assert not any(f.startswith(('_imaging.', '_avif.'))for f in names)
            assert essential.issubset(names) and not {'python314.dll','_tkinter.pyd'}&names,essential-names
            for file in modules:
                if file.name.casefold() in essential or file.suffix.lower()=='.pyd':assert file.is_relative_to(home/'bundles'),file
                assert not file.is_relative_to(exe.parent/'Data'),file
                assert not file.is_relative_to(ROOT/'tmp/kit315') and not file.is_relative_to(ROOT/'tmp/qa315')
                assert not file.is_relative_to(Path(os.environ['ProgramFiles'])/'dotnet')
            result['runtime']=sorted(essential)
            result['private_mib']=round(sum(m.memory_info().private for m in group)/1048576,1)
        win32gui.PostMessage(h,win32con.WM_CLOSE,0,0)
        code=p.wait(12)
        assert code==0,code
        for child in group[1:]:assert not child.is_running()
        return result
    finally:
        if p.poll() is None:
            owned=psutil.Process(p.pid)
            if Path(owned.exe()).samefile(exe):
                for child in owned.children():
                    if Path(child.exe()).samefile(exe):child.kill()
                p.kill();p.wait(15)

def selftest(path,home,cwd,good=True,expected="integrity"):
    env=launch_env(home)
    env.update(PYTHONHOME=str(cwd/'no such python'),PYTHONPATH=str(cwd/'no such path'),PYTHONUSERBASE=str(cwd/'user'))
    t0=time.perf_counter()
    check=subprocess.run([path,'--self-test'],cwd=cwd,env=env,capture_output=True,timeout=65,creationflags=subprocess.CREATE_NO_WINDOW)
    print('self',good,check.returncode,round(time.perf_counter()-t0,2),'s',check.stdout.decode(errors='replace')[:320],
          check.stderr.decode(errors='replace')[:150],flush=True)
    if not good:
        assert check.returncode==2
        assert check.stderr.strip()==("CarrierPrism/"+expected).encode("ascii")
        assert not check.stdout.strip()
        return
    assert check.returncode==0
    data=json.loads(check.stdout)
    assert data['models']==65 and data['filesOnly'] and not data['oldUi'] and data['release']=='8.10.0'
    assert data['python']=='3.15.3' and data['transport']=='11.80.0' and data['cryptography']=='51.0.1'
    return data

def child(path):
    sys.stdout=sys.stderr=(path/'report.log').open('x',encoding='utf-8',buffering=1)
    with (path/'test.json').open(encoding='utf-8') as f:args=json.load(f)
    base=path/'Звонки по Wi-Fi ①'/'Проверка 8.2'
    exe=unpack(Path(args['src']),base)
    work=path/'Другая текущая папка';work.mkdir()
    home=path/'Другой пользователь'
    expected={'CarrierPrism.exe','Data'}|({'README.txt'} if (base/'README.txt').is_file() else set())
    data=selftest(exe,home,work)
    # Force the bundled CPython runtime past MAX_PATH, without changing
    # machine policy or the location of the user-facing portable EXE.
    prefix=path/'Проверка длинного пути'
    deep=prefix/('x'*max(1,220-len(str(prefix))-1))
    assert len(str(deep/'bundles'/'CarrierPrism'/'CarrierEngine'/'python315.dll'))>=260
    assert selftest(exe,deep,work)==data
    print('PASS native libraries loaded past MAX_PATH')
    assert not list(work.iterdir())
    assert {p.name for p in base.iterdir()}==expected
    assert not any((home/name).exists() for name in ('CarrierSelector','CarrierPrism'))
    assert len([p for p in (base/'Data/Profiles').rglob('*') if p.is_file()])==161
    assert selftest(exe,home,work)==data
    print('standalone runtime, no local Python or .NET dependency')
    # Settings changed only in this throwaway copy of Data.
    with Client(base,False,exe) as app:
        assert app.command('health',checkZones=True)['zoneOffsets']==[0,10800,10800,-18000]
        print('PASS time zone data including nested IANA region')
        initial=app.command('hello')
        assert initial['settings']['theme']=='system' and not initial['settings']['preview']
        assert initial['settings']['conserve'] is False and initial['settings']['animations'] is True
        print('PASS defaults use automatic rendering and motion')
        cfg=initial['settings']|dict(theme='dark',autoCheck=False,watchProduct='iPhone18,1',conserve=True,
           favorites=['MTN_cy','Tele2_ru'],preview=True)
        assert app.command('settings',**cfg)==cfg
        assert app.command('probe',fail=True)['success']==False
    profile=base/'Data/Profiles/catalog.json'
    clean=profile.read_bytes()
    profile.write_bytes(clean+b' ')
    selftest(exe,home,work,False)
    selftest(exe,deep,work,False)
    assert profile.read_bytes()==clean+b' '
    profile.write_bytes(clean)
    missing=next((base/'Data/Profiles').rglob('Info.plist'))
    digest=sha(missing)
    missing.unlink()
    selftest(exe,home,work)
    assert sha(missing)==digest
    print('PASS protects replaced factory file, restores only missing file')
    other=path/'Съёмный носитель'/'Папка с пробелами'
    shutil.copytree(base,other)
    moved=other/exe.name
    assert sha(exe)==sha(moved)
    with Client(other,False,moved) as app:
        assert app.command('hello')['settings']==cfg
        # A partial update from another client must not reset an explicit choice.
        assert app.command('settings',**{k:v for k,v in cfg.items() if k!='conserve'})['conserve'] is True
        assert app.command('settings',**(cfg|dict(conserve=False)))['conserve'] is False
    with Client(other,False,moved) as app:
        assert app.command('hello')['settings']==cfg|dict(conserve=False)
    print('PASS both memory preferences persist across restarts')
    print('PASS copied preferences and favorites without registry settings')
    starts=[]
    for early,software in ((False,False),(True,False),(False,True),(False,False)):
        starts.append(window(path,moved,home,work,early,software))
        print('GUI',starts[-1])
    with Client(other,False,moved) as app:
        assert app.command('hello')['settings']['conserve'] is False
    print('PASS one-shot software rendering left preferences unchanged')
    assert not any((home/name).exists() for name in ('CarrierSelector','CarrierPrism')) and not list(work.iterdir())
    assert {p.name for p in other.iterdir()}==expected
    # NTFS junctions require no privilege changes. No files outside the fixture are used.
    rabbit=path/'outside';rabbit.mkdir()
    link=path/'junction guard';link.mkdir()
    guard=link/exe.name
    shutil.copyfile(exe,guard)
    _winapi.CreateJunction(str(rabbit),str(link/'Data'))
    assert (link/'Data').is_junction()
    try:
        selftest(guard,home,work,False,"redirect")
        assert not list(rabbit.iterdir())
    finally:
        (link/'Data').rmdir()
    print('PASS Data junction stopped without write')
    # Refuse substituted components even when the DLL name and package are unchanged.
    matches=list((home/'bundles').rglob('CarrierEngine/Adapter.zip'))
    assert len(matches)==1
    adapter=matches[0]
    import win32file
    handle=win32file.CreateFile(str(adapter),win32con.GENERIC_READ,0,None,win32con.OPEN_EXISTING,0,None)
    try:selftest(exe,home,work,False,"file-busy")
    finally:handle.Close()
    print('PASS file in use is distinct from a failed digest')
    content=adapter.read_bytes()
    try:
        adapter.write_bytes(content+b' ')
        selftest(exe,home,work,False)
    finally:adapter.write_bytes(content)
    selftest(exe,home,work)
    print('PASS runtime integrity')
    for key in ('--lab','--unsupported'):
        check=subprocess.run([exe,key,str(path/'invalid')],cwd=work,env=launch_env(home),
                            capture_output=True,timeout=15,creationflags=subprocess.CREATE_NO_WINDOW)
        assert check.returncode==64 and not (path/'invalid').exists()
    save(path/'pass.json',dict(versions=data,digest=sha(exe),starts=starts,junction=True,changed=True,
                              repaired=True,cyrillic=True,moved=True,lab=False))
    print('PASS portable')

def main(tag,source):
    if not __debug__ or not re.fullmatch('[a-z0-9_]+',tag):
        raise ValueError('Use a new label and enable Python assertions')
    source=Path(source).resolve(strict=True)
    path=ROOT/'tmp'/tag
    path.mkdir(exist_ok=False)
    # Test copies and unpacked runtime libraries can exceed 650 MiB. Keep
    # only the report and the signed-off test results after the child exits.
    with tempfile.TemporaryDirectory(prefix='run-', dir=path) as temp:
        sandbox=Path(temp)
        save(sandbox/'test.json',dict(src=str(source)))
        env=launch_env(sandbox/'launcher')
        env['PATH']=os.environ['PATH'];env['PYTHONUTF8']='1';env['PYTHONIOENCODING']='utf-8'
        try:
            status=run([sys.executable,'-B','-u',__file__,'child',sandbox],sandbox,env,230)
        finally:
            report=sandbox/'report.log'
            if report.is_file():
                shutil.copyfile(report,path/'report.log')
                print(report.read_text('utf-8')[-2180:])
        if status:
            return status
        record=json.loads((sandbox/'pass.json').read_bytes())
        if report.read_text('utf-8').rstrip().splitlines()[-1]!='PASS portable' or len(record['starts'])!=4:
            raise RuntimeError('Incomplete desktop test')
        if source.suffix.lower()=='.zip':
            with zipfile.ZipFile(source) as bundle, bundle.open('CarrierPrism.exe') as payload:
                digest=hashlib.file_digest(payload,'sha256').hexdigest()
        else:
            digest=sha(source)
        if digest!=record['digest']:
            raise ValueError('Tested executable does not match the input')
    save(path/'pass.json',record)
    return 0
if __name__=='__main__':
    if sys.argv[1]=='child':child(Path(sys.argv[2]))
    else:sys.exit(main(*sys.argv[1:]))
