"""Launch QA on another invisible desktop owned solely by this test, never switching to it."""
from client import *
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
def main(tag,mode='screens'):
    assert re.fullmatch('[a-z0-9_]+',tag)
    folder=ROOT/'tmp'/tag
    folder.mkdir(exist_ok=False)
    print(tag,mode,flush=True)
    env=isolate(folder/'home')
    if mode in ('virtual','reference','speedold'):
        env.update({k:v for k,v in os.environ.items() if k.startswith(('PYTHON','CS_')) or k=='PATH'})
        cmd=[sys.executable,'-B','-u',ROOT/('qa/virtual.py' if mode=='virtual' else 'qa/reference.py'),folder, *(['speed'] if mode=='speedold' else [])]
    else:
        env['TEST_MODE']=mode
        if not mode.startswith('actual') and mode!='usbbench':
            from sample_views import populate
            env['CS_FIXTURE']=str(populate(folder,partial=mode=='compareprofiles'))
        if os.environ.get('CS_QA_WINDOWS_BUILD'):
            env['CS_QA_WINDOWS_BUILD']=os.environ['CS_QA_WINDOWS_BUILD']
        if mode=='usbbench':
            env['LAB_PYTHON']=sys.executable
            env['LAB_DIR']=str(ROOT)
            env['LAB_PATH']=os.environ['PATH']
        if mode in ('actualcompat','actualdesktop','actualfirstlaunch','actualclean','actualcleanweb','actualdiscovery','actualreleaseweb','actualreleaseoffline'):
            assert not (folder/'home/Data').exists()
            if mode in ('actualcleanweb','actualdiscovery','actualreleaseweb'):env.pop('CARRIER_CDN_OFFLINE',None)
        elif mode=='actualtablet':
            source=ROOT/'tmp/ipad/ios83/Data/cdn'
            dest=folder/'home/Data/cdn'
            for name in ('metadata','indexes','iPad17,2','iPad11,7'):
                shutil.copytree(source/name,dest/name)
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
            if mode in ('actualtransfer','actualqueue','actualstop'):env.pop('CARRIER_CDN_OFFLINE',None)
        lab=os.environ.get('CS_LAB','modern')
        assert re.fullmatch('[a-z0-9_]+',lab)
        cmd=[ROOT/'tmp'/lab/'CarrierPrism.exe','--lab',folder]
    if mode=='motiongpu' and os.environ.get('CS_QA_VISIBLE')=='1':
        # An occluded desktop may advance directly to the final WPF keyframe.
        # This is opt-in and limited to the lab window with the demo adapter.
        assert env['CARRIER_CDN_OFFLINE']=='1' and env['USBMUXD_SOCKET_ADDRESS']=='127.0.0.1:0'
        rc=subprocess.run(cmd,cwd=folder,env=env,creationflags=subprocess.CREATE_NO_WINDOW,timeout=100).returncode
    else:
        rc=run(cmd,folder,env,seconds=700 if mode=="actualdiscovery" else 300)
    print('result',rc)
    if (folder/'lab.log').is_file():print((folder/'lab.log').read_text('utf-8')[-2700:])
    return rc
if __name__=='__main__':sys.exit(main(*sys.argv[1:]))
