"""Long portable data paths and Windows 8.3 directory aliases on local volumes.
Only the supplied standalone executable is copied. The user profile, work
folder and temporary runtime belong to a throwaway test tree. No USB.
"""
from pathlib import Path
import ctypes
import os
import shutil
import subprocess
import sys
import tempfile
import _winapi

from client import ROOT,sha,Client,t
from portable import launch_env,selftest


def units(path):
    return len(str(path).encode("utf-16le"))//2


def short_name(path):
    dest=ctypes.create_unicode_buffer(32768)
    count=ctypes.windll.kernel32.GetShortPathNameW(str(path),dest,len(dest))
    if not 0<count<len(dest):return None
    short=Path(dest.value)
    assert short.is_absolute() and short.samefile(path)
    return short


def check_exe(source,root):
    work=root/"work"
    work.mkdir()
    temp=root/"временные файлы"
    temp.mkdir()
    suffix="Профили 📶 с пробелами и кириллицей"
    deep=root/suffix/("тест 藍 и ёж "*7+"путь")/("供"*102)/("Москва "*10+"копия")
    deep.mkdir(parents=True)
    alias=short_name(deep)
    if not alias or units(alias/source.name)>=260 or units(alias)>=units(deep):
        print("SKIP volume does not supply usable 8.3 names")
        return
    local=deep/source.name
    shutil.copyfile(source,local)
    short=alias/source.name
    assert units(local)>320 and short.samefile(local)
    first=selftest(short,temp,work)
    data=deep/"Data"
    assert (alias/"Data").samefile(data)
    files=[f for f in (data/"Profiles").rglob("*") if f.is_file()]
    assert len(files)==161 and max(map(units,files))>360
    stamp=data/"example.txt"
    stamp.write_bytes(b"do not replace")
    temp_alias=short_name(temp)
    assert selftest(short,temp_alias or temp,work)==first
    assert stamp.read_bytes()==b"do not replace"
    print("PASS same portable tree",units(local),max(map(units,files)),len(files),flush=True)
    catalog=data/"Profiles/catalog.json"
    initial=sha(catalog)
    link=root/"private"
    os.link(catalog,link)
    try:
        selftest(short,temp,work,False,"redirect")
        assert sha(link)==initial
    finally:
        link.unlink()
    outside=root/"outside"
    outside.mkdir()
    saved=root/"saved"
    data.rename(saved)
    _winapi.CreateJunction(str(outside),str(alias/"Data"))
    try:
        assert data.is_junction()
        selftest(short,temp,work,False,"redirect")
        assert not list(outside.iterdir())
    finally:
        data.rmdir()
        saved.rename(data)
    assert selftest(short,temp,work)==first and sha(catalog)==initial
    assert not list(work.iterdir()) and stamp.read_bytes()==b"do not replace"
    print("PASS alias rejects redirected data and duplicate names, healthy restart")


def check_temp(source,root):
    exe=root/source.name
    shutil.copyfile(source,exe)
    home=root/"short"
    original=os.environ.get("TMP"),os.environ.get("TEMP")
    def probe(path,name,good):
        env=launch_env(home)
        if name=="TEMP":env.pop("TMP",None)
        env[name]=str(path)
        result=subprocess.run([exe,"--self-test"],cwd=root,env=env,capture_output=True,
                              timeout=38,creationflags=subprocess.CREATE_NO_WINDOW)
        if good:
            assert result.returncode==0 and b'"filesOnly":true' in result.stdout,result.stderr[:80]
        else:
            assert result.returncode==2 and result.stderr.strip()==b"CarrierPrism/temp-path",result.stderr[:100]
            assert not result.stdout
        assert original==(os.environ.get("TMP"),os.environ.get("TEMP"))
    suffix=Path("Путь к временным данным "+("ч"*78))/("临"*103)/("д"*74)
    long=root/suffix
    long.mkdir(parents=True)
    alias=short_name(long)
    assert units(long)>300
    ok=alias is not None and units(alias)<259
    probe(long,"TMP",ok)
    probe(long,"TEMP",ok)
    probe(long/"missing","TMP",False)
    assert not (long/"missing").exists()
    link=root/"alias"
    outside=root/"other"
    (outside/suffix).mkdir(parents=True)
    _winapi.CreateJunction(str(outside),str(link))
    try:
        assert link.is_junction()
        probe(link/suffix,"TMP",False)
        assert not list((outside/suffix).iterdir())
    finally:
        link.rmdir()
    print("PASS isolated TEMP and TMP",units(long),"alias" if ok else "unavailable",
          "missing and redirected stopped")


def check_full_path(source,root):
    """Ask CreateProcess for an explicit EXE path (available before a GUI).
    An implicit command may be rejected by Windows before reaching Main.
    """
    home=root/"parent"
    deep=root/"Длинный путь ①📶"/("имя папки "*9+"а")/("сеть "*20+"б")/("ё"*82)
    deep.mkdir(parents=True)
    full=deep/source.name
    shutil.copyfile(source,full)
    assert units(full)>300
    alias=short_name(deep)
    def call(flags,extra=None):
        env=launch_env(home)
        if extra:env.update(extra)
        return subprocess.run([full,*flags],executable=full,cwd=root,env=env,capture_output=True,
                              timeout=38,creationflags=subprocess.CREATE_NO_WINDOW)
    assert call(["--not-a-real-argument"]).returncode==64
    guarded=call(["--self-test"],{"_CARRIERPRISM_SHORT_LAUNCH":"1"})
    assert guarded.returncode==2 and guarded.stderr.strip()==b"CarrierPrism/path",guarded.stderr[:100]
    assert not (deep/"Data").exists()
    if not alias or units(alias/source.name)>=260:
        result=call(["--self-test"])
        assert result.returncode==2 and result.stderr.strip()==b"CarrierPrism/path"
        print("SKIP long handoff unavailable on this volume")
        return
    duplicate=root/"other-name.exe"
    os.link(full,duplicate)
    try:
        error=call(["--self-test"])
        assert error.returncode==2 and error.stderr.strip()==b"CarrierPrism/redirect",error.stderr[:99]
        assert not (deep/"Data").exists()
    finally:duplicate.unlink()
    ok=call(["--self-test"])
    assert ok.returncode==0 and b'"filesOnly":true' in ok.stdout,ok.stderr[:88]
    assert len([p for p in (deep/"Data/Profiles").rglob("*") if p.is_file()])==161
    assert not (root/"Data").exists()
    print("PASS explicit long path",units(full),"hardened handoff, loop guard and no duplicate names")
    from desktop import run
    report=root/"long-window.log"
    env=launch_env(home)
    env.update(PATH=os.environ["PATH"],PYTHONUTF8="1",PYTHONIOENCODING="utf-8")
    code=run([sys.executable,"-B",__file__,"window",full,root,report],root,env,110)
    assert code==0 and report.is_file(),(code,report.read_text("utf-8")[-350:] if report.exists() else "")
    assert report.read_text("utf-8").endswith("PASS\n")
    print("PASS long path WPF, GUI and adapter closed")


def hidden(full,root,report):
    import time
    import psutil
    import win32gui,win32con,win32process
    import traceback
    assert root.resolve().parent==ROOT/"tmp" and full.resolve().is_relative_to(root.resolve())
    assert report==root/"long-window.log"
    parent=None
    with report.open("x",encoding="utf-8") as output:
        try:
            flags=["--no-device-window","--software","--offline"]
            parent=subprocess.Popen([full,*flags],executable=full,cwd=root,env=launch_env(root/"parent"),
                                    stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,
                                    creationflags=subprocess.CREATE_NO_WINDOW)
            assert parent.wait(20)==0
            matches=[]
            def collect(handle,_):
                if not win32gui.IsWindowVisible(handle):return True
                if not win32gui.GetClassName(handle).startswith("HwndWrapper"):return True
                _,pid=win32process.GetWindowThreadProcessId(handle)
                try:
                    app=psutil.Process(pid)
                    if Path(app.exe()).samefile(full):matches.append((app,handle))
                except psutil.NoSuchProcess:pass
                return True
            until=time.monotonic()+34
            while time.monotonic()<until:
                win32gui.EnumWindows(collect,None)
                if matches:break
                time.sleep(.085)
            assert len(matches)==1
            app,h=matches[0]
            assert win32gui.GetClassName(h).startswith("HwndWrapper")
            assert win32gui.GetWindowText(h)=="CarrierPrism · Автономный режим"
            assert app.cmdline()[1:]==flags
            children=[]
            while time.monotonic()<until:
                children=app.children()
                if children:break
                time.sleep(.1)
            assert len(children)==1 and Path(children[0].exe()).samefile(full)
            assert children[0].cmdline()[1:]==["--adapter-files"]
            time.sleep(2.5)
            win32gui.SendMessageTimeout(h,win32con.WM_NULL,0,0,win32con.SMTO_ABORTIFHUNG,3000)
            assert win32gui.GetClientRect(h)[2]>320 and children[0].is_running()
            win32gui.PostMessage(h,win32con.WM_CLOSE,0,0)
            app.wait(15)
            assert not children[0].is_running()
            output.write("PASS\n")
        except Exception:
            traceback.print_exc(file=output)
            raise
        finally:
            if parent is not None and parent.poll() is None:parent.kill();parent.wait(15)
            # A failed assertion about a window title must never orphan
            # this test's GUI. Only the exact private file is eligible.
            for proc in psutil.process_iter(["name"]):
                if (proc.info["name"] or "").casefold()!=full.name.casefold():continue
                try:
                    if not Path(proc.exe()).samefile(full):continue
                    if proc.cmdline()[1:] not in (flags,["--adapter-files"]):continue
                    proc.kill()
                    proc.wait(12)
                except (psutil.NoSuchProcess,psutil.AccessDenied,FileNotFoundError):pass


class LocalFiles(Client):
    approved=()
    def approve_deletion(self,keys):
        assert self.home.is_relative_to(ROOT/"tmp") and self.home.parent!=ROOT
        return bool(self.approved) and tuple(keys)==self.approved


def verify_profiles(source,fixture):
    # A portable, self-contained sandbox. The reader needs real immutable
    # profiles, never the active installation or a real user's folder.
    source=source.resolve(strict=True)
    assert source==ROOT/"artifacts/rebuilt/CarrierPrism.exe"
    fixture=fixture.resolve(strict=True)
    assert fixture.is_relative_to(ROOT/"tmp") and fixture.parts[-3:]==("removal-fixture","Data","cdn")
    expected={"MTN_cy","MobiCom_mn","MegaFon_ru","Tele2_ru"}
    def entries(path):
        return {q.name.removesuffix(".bundle.entry") for q in path.rglob("*.bundle.entry")}
    def snapshot(path):
        return {p.relative_to(path):sha(p) for p in path.rglob("*") if p.is_file()}
    assert entries(fixture)==expected
    initial=snapshot(fixture)
    with tempfile.TemporaryDirectory(prefix="data-",dir=ROOT/"tmp") as name:
        base=Path(name)
        deep=base/"Пакеты с телефона ① 💙 [1] %TEMP%"/("сеть "*23+"путь")/("новая версия "*9+"да")
        deep.mkdir(parents=True)
        alias=short_name(deep)
        if alias is None or units(alias/source.name)>=260:
            print("SKIP long alias not available, using longest compatible path")
            deep=base/("москва "*13+"тест")
            deep.mkdir(parents=True)
            alias=deep
        # Model a portable move after a real first run. The old copy must
        # survive deletions and settings changes in the copied tree.
        original=base/"Первая копия; локальная #1"
        data=original/"Data"
        cdn=data/"cdn"
        shutil.copytree(fixture,cdn)
        assert snapshot(cdn)==initial
        sensitive=data/"private"
        sensitive.mkdir()
        (sensitive/"keep.txt").write_bytes(b"untouched")
        untouched=snapshot(sensitive)
        def new(path=deep,directory=alias):
            return LocalFiles(path,False,source,directory=directory,runtime=base/'private-runtime')
        def reopen(cli,final):
            assert cli.command("health")["filesOnly"]
            settings=cli.command("hello")["settings"]
            rows=cli.command("disk",target=t)
            present={p["name"]:p for p in rows["rows"] if p["source"]=="apple" and p["state"]=="saved"}
            assert set(present)==final,(list(present),len(rows["rows"]))
            stock=cli.command("inventory")
            assert len(stock)==1 and stock[0]["count"]==stock[0]["matched"]==len(final)
            assert stock[0]["incomplete"]==0 and stock[0]["total"]==679
            return settings,present
        with new(original,original) as cli:
            prefs,rows=reopen(cli,expected)
            opts=prefs|dict(theme="dark",favorites=["MobiCom_mn","MTN_cy"],autoCheck=False)
            newer=cli.command("settings",**opts)
            assert newer==opts|dict(favorites=sorted(opts["favorites"]))
            opts=newer
        original_data=snapshot(data)
        previous={k:v['key'] for k,v in rows.items()}
        shutil.copytree(data,deep/'Data')
        data=deep/'Data'
        sensitive=data/'private'
        cdn=data/'cdn'
        assert snapshot(data)==original_data
        with new() as cli:
            copied,rows=reopen(cli,expected)
            assert copied==opts and previous=={k:v['key'] for k,v in rows.items()}
            opts=cli.command("settings",**(opts|dict(theme='light')))
            assert opts['theme']=='light' and opts['favorites']==newer['favorites']
            selected=[rows[n]["key"] for n in ("MobiCom_mn","MTN_cy")]
            saved=cli.command("download",target=t,mode="selection",keys=selected)
            assert (saved["status"],saved["fetched"],saved["existing"])==("verified",0,2)
            result=cli.command("delete_profiles",target=t,keys=selected)
            assert result["status"]=="cancelled" and entries(cdn)==expected
            assert snapshot(cdn)==initial
            cli.approved=tuple(selected)
            result=cli.command("delete_profiles",target=t,keys=selected)
            assert result["status"]=="verified" and len(result["items"])==2,result["status"]
            assert {p["key"] for p in result["items"]}==set(selected)
        kept=expected-{"MobiCom_mn","MTN_cy"}
        assert entries(cdn)==kept and snapshot(sensitive)==untouched
        with new() as cli:
            stored,current=reopen(cli,kept)
            assert stored==opts and all(rows[n]["key"]==current[n]["key"] for n in kept)
        assert snapshot(original/'Data')==original_data
        with new(original,original) as cli:
            unchanged,originals=reopen(cli,expected)
            assert unchanged==newer and previous=={k:v['key'] for k,v in originals.items()}
        assert snapshot(original/'Data')==original_data
        print("PASS original copy unchanged, transferred settings and stable profile keys",
              len(original_data),len(previous))
        assert snapshot(fixture)==initial
        # Both selected folders have gone, not just their rows in the UI.
        final=snapshot(cdn)
        for path,digest in initial.items():
            removed=any(f"{n}.bundle.entry" in path.parts for n in ("MobiCom_mn","MTN_cy"))
            if removed:assert path not in final
            else:assert final[path]==digest
        print("PASS signed samples, denied and confirmed deletion, cold restart, favorites",
              4,2,max(units(cdn/x) for x in initial))


def run(source):
    source=source.resolve(strict=True)
    assert source.parent==ROOT/"artifacts/rebuilt"
    with tempfile.TemporaryDirectory(prefix="deep-",dir=ROOT/"tmp") as name:
        check_full_path(source,Path(name))
        check_exe(source,Path(name))
        check_temp(source,Path(name))


if __name__=="__main__":
    if sys.argv[1]=="window":hidden(*map(Path,sys.argv[2:]))
    elif sys.argv[1]=="cache":verify_profiles(Path(sys.argv[2]).resolve(strict=True),Path(sys.argv[3]))
    else:run(Path(sys.argv[1]))
