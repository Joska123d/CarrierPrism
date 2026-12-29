"""Compare a standalone offline start with an optional public metadata refresh.

Only the process in a throwaway folder on a private QA desktop is observed.
Neither mode enables the device adapter. Pass --online for the public feed.
"""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import traceback
import zipfile

import psutil
import win32con
import win32gui

import desktop
from portable import ROOT,launch_env,windows


def observe(folder,mode,duration,*,software=False):
    exe=folder/'CarrierPrism.exe'
    assert exe.parent.parent==ROOT/'tmp' and exe.is_file()
    options=launch_env(folder/'system')
    args=[exe,mode]+(['--software'] if software else [])
    with subprocess.Popen(args,cwd=folder,env=options,
                          stdin=subprocess.DEVNULL,stdout=subprocess.DEVNULL,
                          stderr=subprocess.DEVNULL,creationflags=subprocess.CREATE_NO_WINDOW)as proc:
        parent=psutil.Process(proc.pid)
        seen=set()
        samples=[]
        stable=[]
        first_worker=None
        title='CarrierPrism · Автономный режим' if mode=='--offline' else 'CarrierPrism'
        start=time.perf_counter()
        visible=None
        try:
            while True:
                assert proc.poll() is None
                stamp=time.perf_counter()
                if (visible is None and stamp-start>40) or (visible is not None and stamp-visible>duration+8):
                    raise TimeoutError('No responsive window')
                handles=[h for h in windows(proc.pid)
                         if win32gui.GetWindowText(h)==title
                         and win32gui.GetClassName(h).startswith('HwndWrapper')]
                if not handles:
                    time.sleep(.04)
                    continue
                window=handles[0]
                win32gui.SendMessageTimeout(window,win32con.WM_NULL,0,0,win32con.SMTO_ABORTIFHUNG,3000)
                if visible is None:visible=stamp
                children=parent.children()
                total=parent.memory_info().private
                gui_private=total
                descriptors=parent.num_handles()
                threads=parent.num_threads()
                cpu=sum(parent.cpu_times()[:2])
                count=0
                for worker in children:
                    try:
                        assert Path(worker.exe()).samefile(exe)
                        assert worker.cmdline()[1:]==['--adapter-files']
                        total+=worker.memory_info().private
                        descriptors+=worker.num_handles()
                        threads+=worker.num_threads()
                        cpu+=sum(worker.cpu_times()[:2])
                        seen.add(worker)
                        count+=1
                        if first_worker is None:first_worker=stamp
                    except psutil.NoSuchProcess:pass
                samples.append((round(stamp-visible,2),count,round(total/1048576,1),threads,descriptors,
                                round(gui_private/1048576,1),round((total-gui_private)/1048576,1)))
                if mode=='--offline' and count==1 and stamp-visible>=duration/2:
                    stable.append((stamp,cpu))
                if stamp-visible>=duration:break
                time.sleep(.12)
            started=time.perf_counter()
            win32gui.PostMessage(window,win32con.WM_CLOSE,0,0)
            assert proc.wait(12)==0
            elapsed=time.perf_counter()-started
            assert all(not worker.is_running() for worker in seen)
            peak=max(s[1] for s in samples)
            assert 1<=peak<=(1 if mode=='--offline' else 2),peak
            if mode=='--offline':
                assert len(seen)==1 and samples[-1][1]==1, 'Local worker ended while idle'
                assert len(stable)>1 and stable[-1][0]>stable[0][0]
            assert first_worker is not None
            result=dict(mode=mode,software=software,workers=len(seen),peak=peak,close=round(elapsed,3),
                        visible=round(visible-start,3),peak_mib=max(s[2]for s in samples),
                        first_worker=round(first_worker-start,3),
                        peak_threads=max(s[3]for s in samples),peak_handles=max(s[4]for s in samples),
                        at_end=samples[-1][:3],last_threads=samples[-1][3],last_handles=samples[-1][4],
                        gui_mib=samples[-1][5],workers_mib=samples[-1][6],
                        live_after_exit=0)
            if stable:
                # Processes are unchanged throughout this offline interval.
                # Report one-core utilization, never divide by CPU count.
                delta=stable[-1][0]-stable[0][0]
                result.update(quiet_seconds=round(delta,3),
                              quiet_core_pct=round(100*(stable[-1][1]-stable[0][1])/delta,3))
            print(json.dumps(result),flush=True)
            return result
        finally:
            if proc.poll() is None:
                proc.kill()
                proc.wait(10)


def child(folder,online):
    sys.stdout=sys.stderr=(folder/'run.log').open('x',encoding='utf-8',buffering=1)
    try:
        assert folder.parent==ROOT/'tmp'
        observe(folder,'--offline',5)
        if online:
            observe(folder,'--no-device-window',2)
            observe(folder,'--no-device-window',21)
        observe(folder,'--offline',4,software=True)
    except Exception:
        traceback.print_exc()
        return 1
    return 0


def main(online=False):
    with tempfile.TemporaryDirectory(prefix='idle-',dir=ROOT/'tmp')as temp:
        folder=Path(temp)
        shutil.copyfile(ROOT/'artifacts/rebuilt/CarrierPrism.exe',folder/'CarrierPrism.exe')
        with zipfile.ZipFile(ROOT/'artifacts/portable/profiles.zip')as stock:
            out=folder/'Data/Profiles'
            assert all((out/k).resolve().is_relative_to(out)for k in stock.namelist())
            stock.extractall(out)
        env=launch_env(folder/'launcher')
        env.update(PATH=os.environ['PATH'],PYTHONIOENCODING='utf-8')
        options=['--online'] if online else []
        status=desktop.run([sys.executable,'-B','-u',__file__,'inner',*options],folder,env,260)
        print((folder/'run.log').read_text('utf-8')[-2100:])
        return status


if __name__=='__main__':
    permitted='--online' in sys.argv
    sys.exit(child(Path.cwd(),permitted) if 'inner'in sys.argv else main(permitted))
