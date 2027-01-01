from pathlib import Path
import os,json,subprocess,sys,socket,time,threading,hashlib,queue,re
ROOT=Path(__file__).resolve().parents[1]
def sha(p):
    with open(p,'rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
t=dict(product='iPhone18,1',hardware='V53AP',version='27.2.1',build='24B156')
# Concurrent WPF tests share a first-use directory. On Windows resolving a
# missing child while another thread creates its parent can yield a transient
# non-canonical path. Serialize only test environment setup, not the workers.
_isolation_lock=threading.Lock()
def isolate(home,online=False,*,runtime=None):
    with _isolation_lock:
        return _isolated_environment(home,online,runtime=runtime)

def _isolated_environment(home,online=False,*,runtime=None):
    home=home.resolve()
    assert home.is_relative_to(ROOT/'tmp')
    home.mkdir(exist_ok=True,parents=True)
    # Keep test-only extractions out of the signed-in user's .net tree.
    # One component cache per checkout is enough, even with many clients.
    runtime=ROOT/'tmp'/'client-runtime' if runtime is None else Path(runtime)
    # A different process can create the parent of a missing path while
    # Windows resolves it. Build one level at a time and resolve only existing
    # directories. Keep the requested 8.3 spelling for check_release.py.
    tmp=ROOT/'tmp'
    depth=len(tmp.parts)
    error='Expected test runtime inside tmp'
    if (not runtime.is_absolute() or '..' in runtime.parts
            or runtime.drive.casefold()!=tmp.drive.casefold() or len(runtime.parts)<depth):
        raise ValueError(error)
    path=Path(*runtime.parts[:depth])
    if (path.is_symlink() or path.is_junction() or not path.is_dir()
            or path.resolve(strict=True)!=tmp):
        raise ValueError(error)
    for name in (*runtime.parts[depth:],'bundles'):
        path=path/name
        if path.is_symlink() or path.is_junction():
            raise ValueError(error)
        if not path.is_dir():
            path.mkdir(exist_ok=True)
        if (path.is_symlink() or path.is_junction()
                or not path.resolve(strict=True).is_relative_to(tmp)):
            raise ValueError(error)
    env={k:v for k,v in os.environ.items() if not k.startswith(('CARRIER_','PYTHON','CS_','_CARRIERPRISM_',
              'COREHOST_TRACE','DOTNET_HOST_TRACE','DOTNET_ROOT','DOTNET_HOST_PATH','DOTNET_ADDITIONAL_DEPS',
              'DOTNET_SHARED_STORE','DOTNET_STARTUP_HOOKS'))}
    env.update(TEMP=str(runtime),TMP=str(runtime),DOTNET_BUNDLE_EXTRACT_BASE_DIR=str(runtime/'bundles'))
    for key in ('APPDATA','LOCALAPPDATA','HOME','USERPROFILE'):env[key]=str(home)
    env['CS_QA_HOME']=str(home)
    env['PATH']=os.environ['SystemRoot']+'\\System32;'+os.environ['SystemRoot']
    if not online:env['CARRIER_CDN_OFFLINE']='1'
    env['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
    return env
class Client:
    def approve_deletion(self,keys):return False
    def __init__(self,home,online=False,exe=None,directory=None,*,runtime=None):
        self.home=home.resolve()
        self.exe=(exe or ROOT/'tmp/modern/CarrierPrism.exe').resolve()
        assert self.exe.is_relative_to(ROOT/'tmp') or self.exe.is_relative_to(ROOT/'artifacts')
        if exe and not (self.exe.parent/'CarrierPrism.dll').exists():
            import shutil
            assert self.home.is_relative_to(ROOT/'tmp')
            self.home.mkdir(exist_ok=True,parents=True)
            dest=self.home/self.exe.name
            if not dest.exists():shutil.copyfile(self.exe,dest)
            assert sha(self.exe)==sha(dest)
            self.exe=dest
        if directory is not None:
            spelled=directory/self.exe.name
            assert not online and directory.resolve(strict=True)==self.home==self.exe.parent and spelled.samefile(self.exe)
            self.exe=spelled
        self.p=subprocess.Popen([str(self.exe),'--adapter-files'],cwd=self.home.parent,creationflags=subprocess.CREATE_NO_WINDOW,
            env=isolate(self.home,online,runtime=runtime),stdout=subprocess.PIPE,stdin=subprocess.PIPE,stderr=subprocess.PIPE,bufsize=-1)
        self.answers=queue.Queue();self.events=[];self.errors=[];self.count=0
        def listen():
            for line in self.p.stdout:
                try:record=json.loads(line)
                except Exception as e:self.errors.append(str(e));continue
                self.answers.put(record)
            self.answers.put(None)
        def read_errors():
            for line in self.p.stderr:self.errors.append(line.decode('utf-8','replace').strip()[:550])
        self.threads=[threading.Thread(target=x,daemon=True) for x in (listen,read_errors)]
        for th in self.threads:th.start()
    def __enter__(self):return self
    def send(self,name,args):
        self.p.stdin.write((json.dumps({'method':name,'id':self.count,'args':args},separators=(',',':'))+'\n').encode())
        self.p.stdin.flush()
    def command(self,name,*,interrupt=None,fail=False,silent=False,**args):
        self.count+=1
        self.send(name,args)
        t0=time.monotonic();last=0
        while True:
            msg=self.answers.get(timeout=280)
            if msg is None:raise RuntimeError(('Worker exited',self.p.wait(4),self.errors[-12:]))
            assert msg['id']==self.count
            if msg['type']=='final':
                if not silent:print(name,msg['success'],round(time.monotonic()-t0,2),'s',msg.get('message',''),flush=True)
                if fail:
                    assert not msg['success']
                    return msg
                assert msg['success'],msg
                return msg['data']
            if msg['type']=='confirm':
                approve=(name=='delete_profiles' and msg.get('kindName')=='DELETE_PROFILES' and
                         msg.get('profileKeys')==args.get('keys') and self.approve_deletion(args['keys']))
                self.send('answer',dict(approved=approve,nonce=msg['nonce']))
            if not silent and msg['type']=='progress' and time.monotonic()-last>8:
                print(msg['phase'],msg.get('label','')[:50],msg['done'],msg['total'],msg['bytes'],flush=True)
                last=time.monotonic()
            self.events.append(msg)
            if interrupt and interrupt(msg):
                self.send('stop',{})
                interrupt=None
    def __exit__(self,exc,error,tb):
        self.p.stdin.close()
        try:rc=self.p.wait(40)
        except subprocess.TimeoutExpired:
            self.p.kill()
            self.p.wait(10)
            raise
        for th in self.threads:th.join(2)
        if self.errors:print('stderr',self.errors[-10:])
        if not exc:assert rc==0 and not self.errors
    def files(self):
        folder=self.home/'Data/cdn'/t['product']/t['build']/'v53'
        return {p.name.removesuffix('.bundle.entry'):p for p in folder.glob('*/*.bundle.entry')}
def save(path,data):
    path.parent.mkdir(exist_ok=True,parents=True)
    path.write_text(json.dumps(data,ensure_ascii=False,indent=2),'utf-8')
if __name__=='__main__':
    with Client(ROOT/'tmp/initial') as app:
        h=app.command('health')
        print(h)
        assert h['filesOnly'] and not h['oldUi'] and h['models']==65
        print(app.command('hello')['models'][-5:])
        assert app.command('probe',fail=True)
        assert not app.command('disk',target=t)['ready']
