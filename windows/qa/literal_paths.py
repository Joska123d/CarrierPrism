"""Portable setup through CreateProcess in literal local Windows folders. No USB."""
from client import ROOT,sha
from portable import launch_env
from pathlib import Path
import ctypes,json,os,shutil,subprocess,sys,tempfile


def run(exe):
    exe=exe.resolve(strict=True)
    assert exe.parent==ROOT/'artifacts/rebuilt'
    expected=sha(exe)
    cases=['Профили + 你好 📶 %TEMP% ! [12] & # ^',
           "Test's (new) # %AppData% ё WΩ ❤️",
           'עברית • русский • 日本語 • USB Ⅲ',
           'Э́та папка №9, точка.и;продолжение']
    with tempfile.TemporaryDirectory(prefix='portable-',dir=ROOT/'tmp')as name:
        base=Path(name)
        other=base/'work'
        other.mkdir()
        home=base/'home'
        env=launch_env(home)
        env.update(DOTNET_DISABLE_GUI_ERRORS='1')
        base_data=other/'Data'
        sentinel=base_data/'keep'
        base_data.mkdir()
        sentinel.write_bytes(b'other current directory')
        previous=ctypes.windll.kernel32.SetErrorMode(0x8003)
        try:
            local=None
            bad=[]
            for number,folder in enumerate(cases,1):
                child=base/folder
                child.mkdir()
                target=child/exe.name
                if local is None:shutil.copyfile(exe,target)
                else:local.rename(target)
                local=target
                assert len(str(local).encode('utf-16le'))<518
                result=subprocess.run([target,'--self-test'],cwd=other,env=env,timeout=60,
                                      capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
                data=child/'Data/Profiles'
                count=sum(1 for p in data.rglob('*') if p.is_file())
                label=result.stderr.decode('utf-8','replace').strip()
                print('PATH',number,result.returncode,count,label.split('/')[-1][:40] if label.startswith("CarrierPrism/")else len(label),flush=True)
                if result.returncode or count!=161:bad.append(number)
                else:
                    assert json.loads(result.stdout)['filesOnly'] and not label
                    assert not list(data.rglob('*.part'))
                assert sentinel.read_bytes()==b'other current directory' and list(base_data.iterdir())==[sentinel]
            assert sha(local)==expected
            assert not bad,bad
            print('PASS literal EXE folders, UTF-16, punctuation and working-directory isolation')
            # Keep the application path fixed while varying the environment
            # used to extract the .NET runtime and the packaged module.
            for number in (0,3):
                temp=base/'private'/cases[number]
                isolated=launch_env(temp)
                isolated['DOTNET_DISABLE_GUI_ERRORS']='1'
                result=subprocess.run([local,'--self-test'],cwd=other,env=isolated,timeout=60,
                                      capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
                label=result.stderr.decode('utf-8','replace').strip()
                count=len(list(temp.rglob('CarrierEngine/Adapter.zip')))
                print('TEMP',number+1,result.returncode,count,label.split('/')[-1][:40] if label.startswith("CarrierPrism/")else len(label),flush=True)
                assert result.returncode==0 and count==1 and json.loads(result.stdout)['filesOnly']
                assert sentinel.read_bytes()==b'other current directory' and list(base_data.iterdir())==[sentinel]
            print('PASS literal runtime folders and isolated current directory')
            # Simulate the short-launch child receiving a still unusable
            # extraction base. It must not re-launch indefinitely or output a path.
            guarded=dict(isolated,_CARRIERPRISM_SHORT_LAUNCH='1')
            blocked=subprocess.run([local,'--self-test'],cwd=other,env=guarded,timeout=30,
                                   capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
            assert blocked.returncode==2 and blocked.stdout==b''
            assert blocked.stderr.strip()==b'CarrierPrism/temp-path'
            assert sentinel.read_bytes()==b'other current directory' and sha(local)==expected
            print('PASS relaunch limit and public diagnostic only')
            from temp_alias import short_name
            edge_count=0
            for idx,leaf in enumerate((';first','last;',';','two;;parts'),1):
                root=base/'private'/('edge'+str(idx))/leaf
                env=launch_env(root)
                env['DOTNET_DISABLE_GUI_ERRORS']='1'
                env.pop('_CARRIERPRISM_SHORT_LAUNCH',None)
                result=subprocess.run([local,'--self-test'],cwd=other,env=env,timeout=60,
                                      capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
                print('EDGE',idx,result.returncode,flush=True)
                alias=short_name(root/'bundles')
                if not alias or ';' in str(alias):
                    assert result.returncode==2 and result.stderr.strip()==b'CarrierPrism/temp-path'
                    print('Short name unavailable for edge case',idx,flush=True)
                    continue
                edge_count+=1
                assert result.returncode==0 and not result.stderr and json.loads(result.stdout)['filesOnly']
                assert len(list(root.rglob('CarrierEngine/Adapter.zip')))==1
                assert sentinel.read_bytes()==b'other current directory' and sha(local)==expected
            print('Verified extraction roots',edge_count,'unavailable aliases',4-edge_count)
            # A renamed EXE, unlike a renamed parent directory, changes the
            # subdirectory used by the single-file host for its runtime.
            env=launch_env(home)
            env['DOTNET_DISABLE_GUI_ERRORS']='1'
            for idx,name in enumerate(('CarrierPrism (1).exe','Копия;новая.exe',';профили.exe','Призма;.exe'),1):
                renamed=local.with_name(name)
                local.rename(renamed)
                local=renamed
                result=subprocess.run([local,'--self-test'],cwd=other,env=env,timeout=60,
                                      capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
                alias=short_name(local)
                if ';' in name and (not alias or ';' in alias.name):
                    assert result.returncode==2 and result.stderr.strip()==b'CarrierPrism/temp-path'
                else:
                    assert result.returncode==0 and not result.stderr and json.loads(result.stdout)['filesOnly']
                assert sha(local)==expected and sentinel.read_bytes()==b'other current directory'
                assert len([p for p in (local.parent/'Data/Profiles').rglob('*')if p.is_file()])==161
                print('RENAME',idx,result.returncode,flush=True)
        finally:ctypes.windll.kernel32.SetErrorMode(previous)


if __name__=='__main__':run(Path(sys.argv[1]))
