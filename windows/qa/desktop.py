"""Launch QA on another invisible desktop owned solely by this test, never switching to it."""
from client import *
from desktop_matrix import NETWORK, USB_SIMULATOR, VARIANTS, validate
import uuid,shutil
import win32service as svc,win32con as wc,win32process as process,win32event as evt
def run(args,cwd,env,seconds=300):
    name="CarrierPrism_Lab_"+uuid.uuid4().hex
    rights=wc.DESKTOP_READOBJECTS|wc.DESKTOP_WRITEOBJECTS|wc.DESKTOP_CREATEWINDOW|wc.DESKTOP_CREATEMENU|wc.DESKTOP_ENUMERATE
    desk=svc.CreateDesktop(name,0,rights,None)
    try:
        start=process.STARTUPINFO()
        start.lpDesktop=name
        command=subprocess.list2cmdline([str(x) for x in args])
        proc,th,pid,_=process.CreateProcess(str(args[0]),command,None,None,False,wc.CREATE_NO_WINDOW,env,str(cwd),start)
        th.Close()
        try:
            if evt.WaitForSingleObject(proc,seconds*1000)!=evt.WAIT_OBJECT_0:
                process.TerminateProcess(proc,87)
                raise TimeoutError('QA isolated process timed out')
            return process.GetExitCodeProcess(proc)
        finally:proc.Close()
    finally:desk.CloseDesktop()
def require_result(folder, mode):
    validate((folder/'lab.log').read_text('utf-8-sig').splitlines(),mode)


def _wire_capture(tmp,name,expected):
    """Pin one fresh, complete simulator capture before starting the desktop."""
    if not re.fullmatch(r'[A-Za-z0-9_-]{1,90}\.ndjson',name):
        raise ValueError('Expected a local simulator capture in tmp')
    source=tmp/name
    limit=8*1024*1024
    if source.resolve(strict=True)!=source.absolute() or not source.is_file() or source.stat().st_size>limit:
        raise ValueError('Unexpected simulator capture')
    with source.open('rb') as f:
        raw=f.read(limit+1)
    if len(raw)>limit or not raw.strip():
        raise ValueError('Missing or oversized simulator data')
    rows=raw.decode('utf-8-sig').splitlines()
    if expected is not None and (not re.fullmatch('[1-9][0-9]{0,5}',expected) or len(rows)!=int(expected)):
        raise ValueError('Unexpected simulator message count')
    return raw,[json.loads(line) for line in rows]


def prompt_fixture(tmp,name,expected=None):
    raw,rows=_wire_capture(tmp,name,expected)
    for event in rows:
        if not isinstance(event,dict) or event.get('type')!='confirm':
            raise ValueError('Expected a confirmation from the simulator')
    return raw,len(rows)


def return_fixture(tmp,name,expected=None):
    raw,rows=_wire_capture(tmp,name,expected)
    for event in rows:
        lines=event.get('lines') if isinstance(event,dict) else None
        if (not isinstance(lines,dict) or not lines or set(event)!={'lines'} or
                not set(lines)<={'kOne','kTwo'} or not all(isinstance(item,dict) for item in lines.values())):
            raise ValueError('Expected return facts from the simulator')
    return raw,len(rows)


def capture(folder,env,key,filename,raw,count):
    with (folder/filename).open('xb') as f:
        f.write(raw)
    digest=hashlib.sha256(raw).hexdigest()
    print(key.title(),'fixture',count,digest,flush=True)
    prefix='CS_QA_'+key+'_'
    env.update({prefix+'COUNT':str(count),prefix+'HASH':digest})


def stage_wire(folder,env,mode):
    check,key,source,filename=(
        (prompt_fixture,'PROMPT','CS_QA_PROMPTS','prompts.ndjson') if mode=='confirmwire' else
        (return_fixture,'RETURN','CS_QA_RETURNS','return-inventory.ndjson'))
    prefix='CS_QA_'+key+'_'
    raw,count=check(ROOT/'tmp',os.environ.get(source,filename),os.environ.get(prefix+'COUNT'))
    capture(folder,env,key,filename,raw,count)


def main(tag,mode='screens'):
    if not __debug__ or not all(re.fullmatch('[a-z0-9_]+', key) for key in (tag, mode)):
        raise ValueError('Invalid desktop test or assertions disabled')
    folder=ROOT/'tmp'/tag
    folder.mkdir(exist_ok=False)
    print(tag,mode,flush=True)
    env=isolate(folder/'home')
    if mode in VARIANTS:
        env.update({k:v for k,v in os.environ.items() if k.startswith(('PYTHON','CS_')) or k=='PATH'})
        cmd=[sys.executable,'-B','-u',ROOT/('qa/virtual.py' if mode=='virtual' else 'qa/reference.py'),folder, *(['speed'] if mode=='speedold' else [])]
    else:
        env['TEST_MODE']=mode
        if mode in ('confirmwire','returnwire'):
            stage_wire(folder,env,mode)
        if mode=='transferwire':
            subprocess.run([sys.executable,'-B',ROOT/'qa/transfer_stream.py',
                            os.environ.get('CS_FULL_SET','full81m'),tag],
                           cwd=ROOT,env=env,check=True,timeout=240)
            for name in ('transfer.ndjson','expected-keys.json'):
                print('Transfer input',name,sha(folder/name),flush=True)
        if mode.startswith('perftrace') and os.environ.get('CS_QA_TRACE_UI')=='1':
            env['CS_QA_TRACE_UI']='1'
        if mode=='soak':
            minutes=int(os.environ.get('CS_QA_SOAK_MINUTES','0'))
            if not 0<=minutes<=120:
                raise ValueError('CS_QA_SOAK_MINUTES must be 0..120')
            env['CS_QA_SOAK_MINUTES']=str(minutes)
        if not mode.startswith('actual') and mode not in USB_SIMULATOR and mode!='adapterlife':
            from sample_views import populate
            env['CS_FIXTURE']=str(populate(folder,partial=mode=='compareprofiles'))
        if os.environ.get('CS_QA_WINDOWS_BUILD'):
            env['CS_QA_WINDOWS_BUILD']=os.environ['CS_QA_WINDOWS_BUILD']
        if mode in ('archivehistory','archivestory') or (mode=='projectcheck' and os.environ.get('CS_QA_ARCHIVES')=='1'):
            from archive_history import history,prism,validate_set
            src=ROOT/'tmp/archive-real'
            rows=prism() if mode=='projectcheck' else history()
            assert src.resolve()==src.absolute()
            # WPF reads and hashes every archive. The expected values come
            # from an independent release history, never from that folder.
            count=validate_set(src,rows,hashes=False)
            raw=b''.join(json.dumps(row).encode()+b'\n' for row in rows)
            capture(folder,env,'ARCHIVE','archives.ndjson',raw,count)
            # Digest tests open the selected release files read-only.
            env['CS_ARCHIVE_REF']=str(src)
        if mode in USB_SIMULATOR:
            env['LAB_PYTHON']=sys.executable
            env['LAB_DIR']=str(ROOT)
            env['LAB_PATH']=os.environ['PATH']
            # Only the synthetic phone is imported from the fork's test fixtures.
            phone=Path(os.environ.get("CS_LAB_ORIGINAL",ROOT.parent))/"legacy_fixtures/fake_phone.py"
            assert phone.is_file() and not phone.is_symlink()
            simulator=folder/'simulator/legacy_fixtures'
            simulator.mkdir(parents=True)
            shutil.copyfile(phone,simulator/'fake_phone.py')
            (simulator/'__init__.py').touch()
            source=ROOT/'tmp'/('removal-fixture' if mode in ('usbbench','usbguard') else 'virtual-update')/'Data/cdn'
            if mode.startswith('usbpad'):
                tag={'usbpad':'m1','usbpadx':'m1x','usbpad5':'m5'}[mode]
                source=ROOT/'tmp'/('tablet-catalog-'+tag+'-signed')/'Data/cdn'
            assert source.resolve().is_relative_to(ROOT/'tmp') and source.is_dir()
            if mode.startswith('usbpad'):
                assert len(list(source.rglob('*.bundle.entry')))==8
            elif mode in ('usbbench','usbguard'):
                assert len(list(source.rglob('*.bundle.entry')))==4
            else:
                assert {p.parent.parent.name for p in source.rglob('MobiCom_mn.bundle')}=={'73.0','74.0'}
            shutil.copytree(source,folder/'home/Data/cdn')
        if mode in ('actualprefbad','actualprefnew'):
            prefs=folder/'home/Data/gui-settings.json'
            prefs.parent.mkdir()
            prefs.write_bytes(b'{"theme":"dark",' if mode=='actualprefbad' else b'{"settings_schema":9,"ios_auto":false}')
        elif mode in ('actualprojectweb','actualprojectoffline'):
            assert not (folder/'home/Data').exists() and env['USBMUXD_SOCKET_ADDRESS']=='127.0.0.1:0'
        elif mode in ('actualwizardwelcome','actualcompat','actualarchiverows','actualarchiveall','actualarchiveviews','actualdesktop','actualfirstlaunch','actualclean','actualstopweb','actualcleanweb','actualdiscovery','actualreleaseweb','actualreleaseoffline','actualprefs','actualprefretry','actualmodelpicker','actualpadpicker','actualmodelsize'):
            assert not (folder/'home/Data').exists()
        elif mode in ('actualhistory','actualofflinepair'):
            src=ROOT/'tmp/history-pair/Data/cdn/indexes'
            dest=folder/'home/Data/cdn/indexes'
            dest.mkdir(parents=True,exist_ok=True)
            for name in ('iPad13,2_22A5282m_j308.json','iPad13,2_22A5297f_j308.json'):
                shutil.copyfile(src/name,dest/name)
            assert env['CARRIER_CDN_OFFLINE']=='1'
        elif mode=='actualtablet':
            source=ROOT/'tmp/ipad/ios83/Data/cdn'
            dest=folder/'home/Data/cdn'
            for name in ('metadata','indexes','iPad17,2','iPad11,7'):
                shutil.copytree(source/name,dest/name)
        elif mode in ('actualtransfer','actualqueue','actualstop'):
            source=ROOT/'tmp/removal-fixture/Data/cdn'
            dest=folder/'home/Data/cdn'
            assert source.is_dir() and len(list(source.rglob('*.bundle.entry')))==4
            shutil.copytree(source,dest,ignore=shutil.ignore_patterns('MTN_cy.bundle.entry'))
            assert {p.name for p in dest.rglob('*.bundle.entry')}=={
                'MegaFon_ru.bundle.entry','Tele2_ru.bundle.entry','MobiCom_mn.bundle.entry'}
            assert env['USBMUXD_SOCKET_ADDRESS']=='127.0.0.1:0'
        elif mode=='actualcachebank':
            dest=folder/'home/Data/cdn'
            for name in ('removal-fixture','tablet-catalog-m1-signed','tablet-catalog-m1x-signed'):
                source=ROOT/'tmp'/name/'Data/cdn'
                shutil.copytree(source,dest,dirs_exist_ok=True)
            assert len(list((dest/'indexes').glob('*.json')))==3
            assert len(list(dest.rglob('*.bundle.entry')))==20
            assert env['CARRIER_CDN_OFFLINE']=='1'
        elif mode in ('actualremove','actualclear','actualoffline'):
            source=ROOT/'tmp/removal-fixture/Data/cdn'
            assert source.is_dir() and len(list(source.rglob('*.bundle.entry')))==4
            shutil.copytree(source,folder/'home/Data/cdn')
            assert env['CARRIER_CDN_OFFLINE']=='1'
        elif mode in ('actualcounts','actualversions'):
            source=ROOT/'tmp/virtual2/fs/cdn'
            dest=folder/'home/Data/cdn'
            shutil.copytree(source/'indexes',dest/'indexes')
            one=Path('iPhone18,1/24B156/v53/73.0/1and1_de.bundle.entry')
            shutil.copytree(source/one,dest/one)
            if mode=='actualversions':
                cached=(ROOT/'tmp'/os.environ.get('CS_VERSION_SET','ios_lists01')/'Data/cdn/metadata').resolve(strict=True)
                assert cached.is_relative_to(ROOT/'tmp')
                (dest/'metadata').mkdir()
                for name in ('apple-releases.json','ios-index.json','http-state.json'):
                    if (cached/name).is_file():shutil.copyfile(cached/name,dest/'metadata'/name)
            assert env['CARRIER_CDN_OFFLINE']=='1'
        elif mode in ('actualmotion','actualpreviewstop','actualpickerchange','actualguide'):
            source=(ROOT/'tmp'/os.environ.get('CS_FULL_SET','full81m' if mode=='actualguide' else 'full81c')/'Data/cdn').resolve()
            assert source.is_relative_to(ROOT/'tmp') and len(list(source.rglob('*.bundle.entry')))==679
            shutil.copytree(source,folder/'home/Data/cdn')
        elif mode.startswith('actual'):
            source=ROOT/'tmp/select1/CarrierSelector/cdn'
            assert source.is_dir()
            shutil.copytree(source,folder/'home/Data/cdn')
        # Network access is restricted to the same cases advertised by the matrix.
        if mode in NETWORK:
            assert mode not in USB_SIMULATOR and env['USBMUXD_SOCKET_ADDRESS']=='127.0.0.1:0'
            env.pop('CARRIER_CDN_OFFLINE')
        lab=os.environ.get('CS_LAB','modern')
        assert re.fullmatch('[a-z0-9_]+',lab)
        cmd=[ROOT/'tmp'/lab/'CarrierPrism.exe','--lab',folder]
    if mode=='motiongpu' and os.environ.get('CS_QA_VISIBLE')=='1':
        # An occluded desktop may advance directly to the final WPF keyframe.
        # This is opt-in and limited to the lab window with the demo adapter.
        assert env['CARRIER_CDN_OFFLINE']=='1' and env['USBMUXD_SOCKET_ADDRESS']=='127.0.0.1:0'
        rc=subprocess.run(cmd,cwd=folder,env=env,creationflags=subprocess.CREATE_NO_WINDOW,
                          timeout=1800 if mode=='actualarchiveall' else 100).returncode
    else:
        # Inner watchdogs fail a transfer without progress much sooner.
        # These wall limits include opening a fresh isolated session.
        limit={'actualdiscovery':14600,'actualreleaseweb':12800,'actualcleanweb':1620,
               'actualqueue':8500,'actualtransfer':4300}.get(mode,300)
        if mode=='soak':limit+=minutes*60
        rc=run(cmd,folder,env,seconds=limit)
    print('result',rc)
    if (folder/'lab.log').is_file():print((folder/'lab.log').read_text('utf-8')[-2700:])
    if rc == 0 and mode not in VARIANTS:
        require_result(folder, mode)
    if mode.startswith('usbpad') and rc==0:
        assert (folder/'transfers.txt').read_text('ascii').strip()=='0 0'
        print('OK 0 USB packages and 0 restarts')
    if mode=='usbbench' and rc==0:
        assert (folder/'transfers.txt').read_text('ascii').strip()=='2 4','unexpected simulated restart or package count'
        print('OK 2 virtual restarts and 4 sends, including declined dialog')
    if mode=='usbguard' and rc==0:
        assert (folder/'transfers.txt').read_text('ascii').strip()=='1 1'
        assert (folder/'home/Data/second-offline.json').is_file()
        print('OK backup disappeared after first virtual transfer, only one sent')
    if mode=='usbupdate' and rc==0:
        assert (folder/'transfers.txt').read_text('ascii').strip()=='3 3 2 2 2','unexpected SIM or transfer count'
        print('OK line 2 only, 3 virtual restarts and 3 sends, including rollback')
    return rc
if __name__=='__main__':sys.exit(main(*sys.argv[1:]))
