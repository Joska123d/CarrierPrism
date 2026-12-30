"""Offline release logic, integrity & cross-copy regression tests. No USB calls."""
from pathlib import Path
import contextlib,os,sys,json,subprocess,unittest,ssl,tempfile,types,plistlib
from datetime import datetime,timezone,timedelta
from unittest.mock import patch,Mock
from urllib.error import URLError
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
from carrier_cdn import apple_feed, download_retry as retry
from carrier_cdn.discovery import Discovery
from carrier_cdn.errors import NetworkError,IntegrityError
import cs_operations as op,cs_packages as packs,cs_releases as nw,cs_verification as obs
import storage_safety as st
from cs_status import source_problem
from gui_polish import read_settings,write_settings
from types import SimpleNamespace
MODEL='iPhone18,1'
APPLE=dict(version='27.2.1',build='24B156',url='https://updates.cdn-apple.com/2026FallFCS/3940ea4c-2d34-40fb-8b5e-1cce1534a75b/iPhone18,1_27.2.1_24B156_Restore.ipsw')
R1=dict(build='24B156',version='27.2.1',released='2026-11-09',channel='stable')
R2=dict(build='24C65',version='27.3 RC',released='2026-12-07',channel='rc')
R3=dict(build='24C65',version='27.3',released='',channel='stable')
def unused(*a,**kw):raise AssertionError('No real device or network operations in this test')
def req():return SimpleNamespace(stopped=lambda:False,log=Mock(),meter=Mock(),received=Mock(),amount=0,item=Mock())

# Only this synthetic pair contends. Assert the production name before
# translating it to a unique real Windows mutex shared by parent and child.
def test_pair(pair):
    import uuid
    if str(uuid.UUID(pair))!=pair:
        raise ValueError('bad pair id')
    original=st.session_mutex
    def named(name,*args,**kwargs):
        if name!=r'Local\CarrierSelector.Portable.Usb':
            raise AssertionError('unexpected session scope')
        return original(name+'.QA.'+pair,*args,**kwargs)
    return patch.object(st,'session_mutex',named)

class Session(unittest.TestCase):
    def test_mutex_new_process_and_released_after_exception(self):
        import uuid
        pair=str(uuid.uuid4())
        self.enterContext(test_pair(pair))
        def other():
            p=subprocess.run([sys.executable,'-B',__file__,'--compete',pair],capture_output=True,timeout=30,creationflags=subprocess.CREATE_NO_WINDOW)
            self.assertEqual(p.returncode,0,p.stderr[-300:])
            return p.stdout.strip()
        with self.assertRaisesRegex(RuntimeError,'local'):
            with obs.device_session(op.core):
                self.assertEqual(other(),b'busy')
                raise RuntimeError('local')
        self.assertEqual(other(),b'free')
    def test_files_only_never_touches_usb(self):
        with patch.object(op,'read_usb_ids',unused),patch.object(op,'device_session',unused):
            w=op.Workspace(files_only=True,engine=Mock())
            for method in op.DEVICE|{'probe'}:
                with self.assertRaises(op.core.BuildError):w.execute(method,{},req())
    def test_device_mutex_for_every_phone_method_only(self):
        w=op.Workspace(files_only=False,engine=Mock())
        with patch.object(op,'device_session',side_effect=lambda core:contextlib.nullcontext()) as guard,patch.object(w,'_execute') as run:
            for m in op.DEVICE:w.execute(m,{},None)
            self.assertEqual(guard.call_count,len(op.DEVICE))
            for m in ('inventory','hello','journal','news','versions','changes','download','catalog','settings','disk','probe','app_release'):
                w.execute(m,{},None)
            self.assertEqual(guard.call_count,len(op.DEVICE))

class Disk(unittest.TestCase):
    def setUp(self):
        t=tempfile.TemporaryDirectory(dir=ROOT/'tmp')
        self.addCleanup(t.cleanup)
        self.d=Path(t.name)
        self.f=self.d/'gui-settings.json'
        base=patch.object(op.core,'state_root',return_value=self.d)
        base.start();self.addCleanup(base.stop)
    def test_default_motion_and_conserve_opt_in(self):
        for raw in ({},{'memory_saver':None},{'memory_saver':'true'},{'memory_saver':1}):
            self.assertFalse(op.options(raw)['conserve'])
            self.assertTrue(op.options(raw)['animations'])
        self.assertFalse(op.options(op.preferences()[0])['conserve'])
        opts=dict(theme='system',favorites=[])
        self.assertFalse(op.save_options(opts)['conserve'])
        self.assertTrue(op.save_options(opts|dict(conserve=True))['conserve'])
        self.assertTrue(op.save_options(opts)['conserve'])
        self.assertTrue(op.options(op.preferences()[0])['conserve'])
        self.assertFalse(op.save_options(opts|dict(conserve=False))['conserve'])
        self.assertFalse(op.options(op.preferences()[0])['conserve'])
    def test_partial_save_preserves_the_other_choices(self):
        stored=dict(theme='dark',compact=True,animations=False,conserve=True,
                    autoProgramCheck=False,notifyProgramUpdate=False,language='en',
                    autoCheck=False,preview=True,betas=True,autoPackages=False,forceOffline=True,
                    watchProduct=MODEL,favorites=['MTN_cy'])
        self.assertEqual(op.save_options(stored),stored)
        patch={'theme':'light','favorites':['MobiCom_mn']}
        self.assertEqual(op.save_options(patch), stored|patch)
        self.assertEqual(op.options(op.preferences()[0]),stored|patch)
        self.assertEqual(op.save_options(patch|{'watchProduct':''})['watchProduct'],'')
    def test_program_preferences_independent_of_firmware_and_offline(self):
        state=op.options({})
        self.assertEqual('ru',state['language'])
        self.assertIs(state['autoProgramCheck'],True)
        self.assertIs(state['notifyProgramUpdate'],True)
        local=op.save_options(state|dict(forceOffline=True,language='en',autoCheck=False,original=state))
        self.assertTrue(local['autoProgramCheck'] and local['notifyProgramUpdate'])
        other=op.save_options(state|dict(autoProgramCheck=False,original=state))
        self.assertNotEqual(other['autoProgramCheck'],local['autoProgramCheck'])
        self.assertFalse(other['autoCheck'])
        self.assertTrue(other['forceOffline'] and other['notifyProgramUpdate'])
        self.assertEqual(other['language'],'en')
        saved=op.save_options(local|dict(notifyProgramUpdate=False,original=local))
        self.assertEqual(saved,other|dict(notifyProgramUpdate=False))
        self.assertEqual(op.options(op.preferences()[0]),saved)
        self.assertEqual(op.save_options(saved|dict(language='ru',original=saved))['language'],'ru')
    def test_malformed_program_settings_cannot_enable_checks(self):
        for value in (None,1,'true',[],{}):
            with self.subTest(value=value):
                raw=dict(program_auto=value,program_notify=value,language=value)
                write_settings(self.f,raw)
                opts=op.options(op.preferences()[0])
                self.assertIs(opts['autoProgramCheck'],False)
                self.assertIs(opts['notifyProgramUpdate'],False)
                self.assertEqual(opts['language'],'ru')
                op.save_options(opts|dict(theme='dark',original=opts))
                for k,v in raw.items():self.assertEqual(read_settings(self.f)[k],v)
    def test_external_edit_before_settings_replace_is_not_lost(self):
        opts=dict(theme='light',favorites=['MTN_cy'],autoCheck=True)
        old=b'{"theme":"dark","ios_auto":false,"extra":"A"}'
        other=old.replace(b'"A"',b'"B"')
        sync=os.fsync
        pairs=[(old,other),(old,None),(old,b'{"settings_schema":9}'),(None,other),(old,old+b' ')]
        for i,(before,after) in enumerate(pairs):
            with self.subTest(case=i):
                if before is None:self.f.unlink(missing_ok=True)
                else:self.f.write_bytes(before)
                def edit(fd):
                    sync(fd)
                    if after is None:self.f.unlink()
                    else:self.f.write_bytes(after)
                with patch.object(os,'fsync',side_effect=edit),self.assertRaises(op.SettingsConflict) as fail:
                    op.save_options(opts)
                self.assertNotIn(str(self.f),str(fail.exception))
                self.assertIn('изменил',str(fail.exception))
                self.assertFalse(any(self.d.glob('.tmp-*')))
                if after is None:self.assertFalse(self.f.exists())
                else:self.assertEqual(self.f.read_bytes(),after)
        self.f.write_bytes(other)
        self.assertEqual(op.save_options(opts)['theme'],'light')
        self.assertEqual(read_settings(self.f)['extra'],'B')

    def test_two_windows_merge_changes_only(self):
        baseline=op.save_options(dict(theme='dark',favorites=['x','y'],autoCheck=True))
        first=baseline|dict(theme='light',autoCheck=False,forceOffline=True,watchProduct=MODEL,favorites=['x','z'])
        second=baseline|dict(conserve=True,betas=True,favorites=['Y','n'])
        for a,b in ((first,second),(second,first)):
            op.save_options(baseline)
            op.save_options(a|{'original':baseline})
            saved=op.save_options(b|{'original':baseline})
            self.assertEqual(saved,first|dict(conserve=True,betas=True,favorites=['n','z']))
            self.assertEqual(saved,op.options(op.preferences()[0]))
            self.assertNotIn('original',read_settings(self.f))
    def test_conflicting_model_and_theme_require_an_explicit_retry(self):
        for field,base,first,second in (('watchProduct','',MODEL,'iPad13,2'),
                                        ('theme','system','light','dark')):
            with self.subTest(field=field):
                initial=op.save_options(dict(theme='system',favorites=[],watchProduct='')|{field:base})
                other=initial|{field:first,'original':initial,'favorites':['MTN_cy']}
                later=initial|{field:second,'original':initial,'favorites':['MobiCom_mn']}
                op.save_options(other)
                stable=self.f.read_bytes()
                with self.assertRaises(op.SettingsConflict):
                    op.save_options(later)
                self.assertEqual(self.f.read_bytes(),stable)
                with self.assertRaises((ValueError,op.core.BuildError)):
                    op.save_options(later|dict(retryPreferenceSave='true'))
                self.assertEqual(self.f.read_bytes(),stable)
                actual=op.save_options(later|dict(retryPreferenceSave=True))
                self.assertEqual(actual[field],second)
                self.assertCountEqual(actual['favorites'],['MTN_cy','MobiCom_mn'])
                self.assertNotIn('retryPreferenceSave',read_settings(self.f))
                self.assertEqual(op.save_options(later),actual)
    def test_preference_delta_does_not_trim_unseen_favorites(self):
        names=[f'Carrier{n}' for n in range(2092)]
        for raw in (names,names[:2]+[False,{},None,'x\ny'],{'future':'choice'},['b','B','a']):
            with self.subTest(length=len(raw)):
                write_settings(self.f,{'starred_profiles':raw,'extra':[42]})
                patch={'theme':'light','favorites':[], 'original':{'theme':'system','favorites':[]}}
                self.assertEqual(op.save_options(patch)['theme'],'light')
                self.assertEqual(read_settings(self.f)['starred_profiles'],raw)
                self.assertEqual(read_settings(self.f)['extra'],[42])

    def test_repeated_favorites_do_not_hide_or_replace_unrelated_older_entries(self):
        unknown={'later':42}
        stars=['MobiCom_mn','MOBICOM_MN']*1090+[unknown,'MTN_cy','Straße','Strasse']
        write_settings(self.f,{'starred_profiles':stars})
        original=self.f.read_bytes()
        shown=op.options(op.preferences()[0])
        self.assertEqual(shown['favorites'],['MobiCom_mn','MTN_cy','Straße','Strasse'])
        self.assertEqual(self.f.read_bytes(),original)
        patch={'theme':'system','favorites':['Ncell_np'],'original':{'theme':'system','favorites':['mtn_CY']}}
        op.save_options(patch)
        saved=read_settings(self.f)['starred_profiles']
        self.assertCountEqual(saved,[x for x in stars if x!='MTN_cy']+['Ncell_np'])
        patch['favorites']=[]
        patch['original']['favorites']=['mobicom_mn']
        op.save_options(patch)
        self.assertCountEqual(read_settings(self.f)['starred_profiles'],[unknown,'Ncell_np','Straße','Strasse'])

    def test_delta_removal_with_a_longer_record_keeps_the_rest(self):
        names=[f'Carrier{n:04}' for n in range(2092)]
        write_settings(self.f,{'starred_profiles':names})
        remove={'theme':'system','favorites':[], 'original':{'theme':'system','favorites':['carrier0007']}}
        result=op.save_options(remove)
        remaining=names[:7]+names[8:]
        self.assertEqual(read_settings(self.f)['starred_profiles'],remaining)
        self.assertEqual(result['favorites'],remaining[:2000])
        before=self.f.read_bytes()
        for change in (remove|dict(favorites=['New']),dict(theme='dark',favorites=['a'])):
            with self.assertRaises((ValueError,op.core.BuildError,op.SettingsUnreadable)):
                op.save_options(change)
            self.assertEqual(self.f.read_bytes(),before)

    def test_preserve_extensions_and_deny_unknown_favorite_formats(self):
        unknown=[False,{'future':3},'line\nbreak']
        raw=['Old',*unknown,'Keep']
        write_settings(self.f,{'starred_profiles':raw})
        patch={'theme':'dark','favorites':['New'],'original':{'theme':'dark','favorites':['Old']}}
        self.assertEqual(op.save_options(patch)['favorites'],['Keep','New'])
        self.assertEqual(read_settings(self.f)['starred_profiles'],['Keep','New',*unknown])
        write_settings(self.f,{'starred_profiles':{'another':'format'}})
        before=self.f.read_bytes()
        with self.assertRaises(op.SettingsUnreadable):op.save_options(patch)
        self.assertEqual(before,self.f.read_bytes())

    def test_settings_serialize_between_processes(self):
        def acquire(path):
            p=subprocess.run([sys.executable,'-B',__file__,'--folder',str(path)],capture_output=True,
                             timeout=20,creationflags=subprocess.CREATE_NO_WINDOW)
            self.assertEqual(p.returncode,0,p.stderr[-300:])
            return p.stdout.strip()
        with st.data_lock(self.d,'settings',0) as state:
            self.assertEqual(state,'ok')
            self.assertEqual(acquire(self.d),b'busy')
            self.assertEqual(acquire(self.d/'independent'),b'ok')
        # Windows realpath deliberately preserves the extended-length
        # prefix. Both spellings refer to the same folder and mutex.
        extended=Path('\\\\?\\'+str(self.d.resolve()))
        self.assertTrue(extended.samefile(self.d))
        with st.data_lock(self.d,'settings',0) as state:
            self.assertEqual(state,'ok')
            self.assertEqual(acquire(extended),b'busy')
            self.assertEqual(acquire(extended/'independent'),b'ok')
        with st.data_lock(extended,'settings',0) as state:
            self.assertEqual(state,'ok')
            self.assertEqual(acquire(self.d),b'busy')
            with st.data_lock(self.d,'ReleaseDirectory',0) as other:
                self.assertEqual(other,'ok')
        self.assertEqual(acquire(extended),b'ok')
        self.assertEqual(acquire(self.d),b'ok')
        self.assertFalse(list(self.d.iterdir()))
    def test_invalid_values_do_not_opt_in_or_clear_model(self):
        args=dict(theme='system',favorites=[],autoCheck=False,watchProduct=MODEL)
        op.save_options(args)
        saved=self.f.read_bytes()
        for key,bad in (('autoCheck','false'),('animations',0),('conserve',[]),('betas',None),
                        ('autoProgramCheck',1),('notifyProgramUpdate','true'),('language','de'),('language',None),
                        ('forceOffline',1),('forceOffline',None),('forceOffline','true'),
                        ('watchProduct','../../'),('autoPackages',2),('compact','yes'),('preview',{})):
            with self.subTest(field=key):
                with self.assertRaises((ValueError,op.core.BuildError)):
                    op.save_options(args|{key:bad})
                self.assertEqual(self.f.read_bytes(),saved)
    def test_legacy_and_later_schema(self):
        data=dict(theme='dark',starred_profiles=['MobiCom_mn'],other={'k':'v'})
        write_settings(self.f,data)
        self.assertEqual(op.options(op.preferences()[0])['theme'],'dark')
        op.save_options(dict(theme='light',favorites=['MobiCom_mn']))
        self.assertEqual(read_settings(self.f)['other'],data['other'])
        for version in (3, '3', True, None, -1):
            write_settings(self.f,data|dict(settings_schema=version))
            before=self.f.read_bytes()
            with self.assertRaises(op.SettingsUnreadable):
                op.save_options(dict(theme='dark',favorites=[]))
            self.assertEqual(self.f.read_bytes(),before)
            intro=op.Workspace(True,SimpleNamespace(device_models=lambda:[])).intro()
            self.assertFalse(intro['settings']['autoCheck'] or intro['settings']['autoPackages'])
            if version==3:self.assertIn('более новой',intro['warning'])
    def test_stored_invalid_switch_never_enables_network_or_loses_other_options(self):
        start=op.Workspace(True,SimpleNamespace(device_models=lambda:[])).intro
        for field,key in (('ios_auto','autoCheck'),('ios_packages','autoPackages')):
            for value in (0,1,'false','true',None,[],{'v':0}):
                with self.subTest(field=field,value=value):
                    write_settings(self.f,{field:value,'theme':'dark','starred_profiles':['Keep'],
                                           'other_field':'unchanged'})
                    before=self.f.read_bytes()
                    loaded=start()['settings']
                    self.assertIs(loaded[key],False)
                    self.assertEqual((loaded['theme'],loaded['favorites']),('dark',['Keep']))
                    self.assertEqual(self.f.read_bytes(),before)
                    op.save_options(loaded|dict(theme='light',original=loaded))
                    saved=read_settings(self.f)
                    self.assertIs(type(saved[field]),type(value))
                    self.assertEqual(saved[field],value)
                    self.assertEqual(saved['other_field'],'unchanged')
                    self.assertFalse(start()['settings'][key])
                    op.save_options(loaded|{key:True,'original':loaded})
                    self.assertIs(read_settings(self.f)[field],True)
            for value in (True,False):
                write_settings(self.f,{field:value})
                self.assertIs(start()['settings'][key],value)
        write_settings(self.f,{'theme':'light'})
        loaded=start()['settings']
        self.assertTrue(loaded['autoCheck'] and loaded['autoPackages'])

    def test_force_offline_on_disk_and_in_old_settings(self):
        start=op.Workspace(True,SimpleNamespace(device_models=lambda:[])).intro
        self.assertIs(start()['settings']['forceOffline'],False)
        write_settings(self.f,{'theme':'dark','ios_auto':True,'ios_packages':True})
        initial=start()['settings']
        self.assertIs(initial['forceOffline'],False)
        saved=op.save_options(initial|dict(forceOffline=True,original=initial))
        self.assertIs(read_settings(self.f)['force_offline'],True)
        self.assertNotIn('forceOffline',read_settings(self.f))
        self.assertTrue(saved['autoCheck'] and saved['autoPackages'])
        self.assertEqual(start()['settings'],saved)
        self.assertEqual(op.save_options(saved|dict(forceOffline=False,original=saved)),initial)
        self.assertIs(read_settings(self.f)['force_offline'],False)
        for bad in (0,1,'true','false',None,[],{}):
            with self.subTest(bad=bad):
                write_settings(self.f,{'force_offline':bad,'theme':'dark'})
                before=self.f.read_bytes()
                loaded=start()['settings']
                self.assertIs(loaded['forceOffline'],True)
                self.assertEqual(self.f.read_bytes(),before)
                op.save_options(loaded|dict(theme='light',original=loaded))
                self.assertIs(type(read_settings(self.f)['force_offline']),type(bad))
                self.assertEqual(read_settings(self.f)['force_offline'],bad)
                op.save_options(loaded|dict(forceOffline=False,original=loaded))
                self.assertIs(read_settings(self.f)['force_offline'],False)

    def test_inaccessible_does_not_count_as_first_use(self):
        intro=op.Workspace(True,SimpleNamespace(device_models=lambda:[])).intro
        fresh=intro()
        self.assertTrue(fresh['settings']['autoCheck'] and fresh['settings']['autoPackages'])
        self.assertFalse(fresh['warning'])
        write_settings(self.f,{'ios_auto':False,'ios_packages':False,'extra':[42]})
        before=self.f.read_bytes()
        exists,stat=Path.exists,Path.stat
        for reason in (PermissionError,NotADirectoryError,OSError):
            def hidden(path,*a,**kw):
                if path==self.f:return False
                return exists(path,*a,**kw)
            def denied(path,*a,**kw):
                if path==self.f:raise reason('private directory name')
                return stat(path,*a,**kw)
            with self.subTest(reason=reason.__name__),patch.object(Path,'exists',hidden),patch.object(Path,'stat',denied):
                state=intro()
                self.assertFalse(state['settings']['autoCheck'] or state['settings']['autoPackages'])
                self.assertFalse(state['settings']['autoProgramCheck'] or state['settings']['notifyProgramUpdate'])
                self.assertIs(state['settings']['forceOffline'],True)
                self.assertTrue(state['warning'])
                self.assertNotIn('private directory name',state['warning'])
                with self.assertRaises(OSError):op.save_options(dict(theme='light',favorites=[]))
            self.assertEqual(self.f.read_bytes(),before)
        self.assertFalse(intro()['warning'])

    def test_invalid_syntax_unknown_root_not_overwritten(self):
        for bad in (b'{',b'[1,2]',b'null',b'false',b'1',b'['*1800+b']'*1800,b'\xff',b'{'*2100000):
            self.f.write_bytes(bad)
            with self.assertRaises((ValueError,OSError)):op.save_options(dict(theme='light',favorites=[]))
            self.assertEqual(self.f.read_bytes(),bad)
            self.assertTrue(op.Workspace(True,SimpleNamespace(device_models=lambda:[])).intro()['warning'])
    def test_duplicates_and_bom(self):
        utf8=b'\xef\xbb\xbf'
        self.f.write_bytes(utf8+'{"settings_schema":2,"theme":"dark","keep":"Ёж"}'.encode('utf-8'))
        self.assertEqual(op.preferences()[0]['keep'],'Ёж')
        # A settings BOM must not relax the separate receipt format.
        with self.assertRaises(ValueError):st.receipt(self.f)
        for bad in (b'{"theme":"dark","theme":"light"}',
                    b'{"a":{"b":1,"\\u0062":2}}',utf8+b'{"a":1,"a":2}'):
            self.f.write_bytes(bad)
            with self.assertRaises(op.SettingsUnreadable):
                op.save_options(dict(theme='dark',favorites=[]))
            self.assertEqual(self.f.read_bytes(),bad)
    def test_growth_cannot_create_unreadable_settings(self):
        # Just inside the byte budget, not the character count.
        raw=('{"keep":"'+'Я'*((1<<20)-25)+'"}').encode()
        self.f.write_bytes(raw)
        self.assertIn('keep',op.preferences()[0])
        with self.assertRaises(op.SettingsUnreadable):
            op.save_options(dict(theme='light',favorites=['Мой профиль' * 10]))
        self.assertEqual(self.f.read_bytes(),raw)
        self.assertFalse(any(self.d.glob('.tmp-*')))
    def test_invalid_numbers_unicode_and_errors_do_not_leak_into_ui(self):
        from cs_service import Request
        for bad in (b'{"raw":"\\uD800"}', b'{"a":NaN}', b'{"a":1e9999}', b'{"t":', b'null', b'\xff', b'{'*2100000):
            with self.subTest(sample=bad[:12]):
                self.f.write_bytes(bad)
                ws=op.Workspace(True,SimpleNamespace(device_models=lambda:[],callbacks=lambda *args:contextlib.nullcontext()))
                with patch.object(op.core,'log'):
                    r=Request(4,'settings',ws,Mock()).execute(dict(theme='dark',favorites=[]))
                self.assertFalse(r['success'])
                self.assertEqual('SettingsUnreadable',r['code'])
                self.assertIn('README.txt',r['message'])
                self.assertNotIn('Error',r['message'])
                self.assertNotIn(str(self.d),r['message'])
                self.assertEqual(bad,self.f.read_bytes())
    def test_invalid_preferences_fallback_keep_unknown_key(self):
        data={'settings_schema':2,'starred_profiles':['ok','no\n',False,0],'ios_model':'x'*1500,'theme':['dark'],'keep':{'custom':10}}
        write_settings(self.f,data)
        p=op.options(op.preferences()[0])
        self.assertEqual((p['favorites'],p['watchProduct'],p['theme']),(['ok'],'','system'))
        op.save_options(dict(theme='dark',favorites=['c','a','c'],watchProduct=MODEL))
        v=read_settings(self.f)
        self.assertEqual((v['keep'],v['ios_model'],v['starred_profiles']),(data['keep'],MODEL,['a','c']))
    def test_hardlink_rejected_for_settings_and_receipts(self):
        out=self.d/'outside'
        out.write_bytes(b'{"keep":42}')
        os.link(out,self.f)
        self.assertFalse(st.private_file(self.f))
        for func in (lambda:st.receipt(self.f),lambda:read_settings(self.f),lambda:write_settings(self.f,{})):
            with self.assertRaises(OSError):func()
        self.assertEqual(out.read_bytes(),b'{"keep":42}')
    def test_redirected_parent_and_subdirectory_rejected(self):
        import _winapi
        out=self.d/'outside';out.mkdir()
        (out/'data').write_bytes(b'{"ok":1}')
        cache=self.d/'cache';cache.mkdir()
        link=cache/'j'
        _winapi.CreateJunction(str(out),str(link))
        try:
            self.assertTrue(link.is_junction())
            self.assertFalse(st.local_tree(link/'missing'))
            with self.assertRaises(OSError):st.check_subtree(cache)
            with self.assertRaises(OSError):st.receipt(link/'data')
            with self.assertRaises(OSError):write_settings(link/'data',{})
            self.assertEqual((out/'data').read_bytes(),b'{"ok":1}')
        finally:
            if link.is_junction():link.rmdir()
    @patch.object(apple_feed,'network_disabled',new=lambda:False)
    def test_apple_cache_limit_for_auto_and_manual(self):
        d=Discovery(self.d)
        with patch.object(apple_feed,'_fetch',return_value={MODEL:APPLE}) as fetch:
            self.assertEqual(apple_feed.lookup(d)[2],'live')
            self.assertEqual(apple_feed.lookup(d)[2],'recent')
            self.assertEqual(fetch.call_count,1)
            self.assertEqual(apple_feed.lookup(d,force=True)[2],'live')
            self.assertEqual(fetch.call_count,2)
            path=d.index_path.with_name('apple-releases.json')
            v=json.loads(path.read_bytes())
            v['checked']=(datetime.now(timezone.utc)-timedelta(hours=4,seconds=5)).isoformat()
            path.write_text(json.dumps(v))
            self.assertEqual(apple_feed.lookup(d)[2],'live')
            self.assertEqual(fetch.call_count,3)
            fetch.side_effect=NetworkError('network')
            rows,_,state=apple_feed.lookup(d,force=True)
            self.assertEqual((state,rows),('offline',{MODEL:APPLE}))
            self.assertEqual(apple_feed.lookup(d,force=True,offline=True)[2],'offline')
            self.assertEqual(fetch.call_count,4)
        self.assertEqual(apple_feed.cached(d)[0][MODEL]['url'],APPLE['url'])
    @patch.object(apple_feed,'network_disabled',new=lambda:False)
    def test_bad_apple_xml_retains_history_and_does_not_consume_fake_level(self):
        def entry(m):
            payload=dict(ProductVersion=m['version'],BuildVersion=m['build'],FirmwareURL=m['url'])
            return dict(MobileDeviceSoftwareVersions={MODEL:{'Unknown':{'Universal':{'Restore':payload}}}})
        def encode(levels):
            return plistlib.dumps(dict(MobileDeviceSoftwareVersionsByVersion=levels))
        invalid=('release','0' * 6000,'٠٧')
        for label in invalid:
            with self.assertRaises(ValueError):
                apple_feed.parse(encode({label:entry(APPLE)}))
        self.assertEqual(apple_feed.parse(encode({'18':entry(APPLE),invalid[1]:entry(APPLE)})),{MODEL:APPLE})
        d=Discovery(self.d)
        with patch.object(apple_feed,'_fetch',return_value={MODEL:APPLE}):
            apple_feed.lookup(d,force=True)
        source=d.index_path.with_name('apple-releases.json')
        copy=source.read_bytes()
        malformed=[encode({'18':entry(APPLE)})[:-30],b'<?xml version="1.0"?><plist><dict></plist>',
                   encode({'18':entry(APPLE)}).replace(b'<key>18</key>',b'<key>18</key><dict/><key>18</key>')]
        for raw in malformed:
            with patch.object(apple_feed,'_fetch',side_effect=lambda:apple_feed.parse(raw)):
                rows,_,state=apple_feed.lookup(d,force=True)
                self.assertEqual(state,'offline')
                self.assertEqual(rows,{MODEL:APPLE})
                self.assertEqual(source.read_bytes(),copy)
    def test_bulletin_does_not_claim_an_update_from_stale_records(self):
        d=Discovery(self.d)
        records=[R1,R2]
        engine=SimpleNamespace(device_models=lambda:[(MODEL,'V53AP')],validate_target=Mock())
        args=dict(product=MODEL,force=True,preview=True,baseline=dict(product=MODEL,hardware='V53AP',version='27.2.1',build='24B156'))
        with (patch.object(nw,'Discovery',return_value=d),patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=True)),
              patch.object(apple_feed,'lookup',return_value=({MODEL:APPLE},None,'offline')),patch.object(d,'load',return_value='cached') as cached,
              patch.object(d,'records',return_value=records)):
            b=nw.bulletin(engine,args,req())
            cached.assert_called_once_with(offline=True)
            self.assertEqual((b['fresh'],b['newer'],b['latest']['build']),(False,False,R2['build']))
            self.assertIn('сохранённые',b['warning'])
            args['preview']=False
            self.assertEqual(nw.bulletin(engine,args,req())['latest']['build'],R1['build'])

class Versions(unittest.TestCase):
    def test_promotion_same_build(self):
        items=nw._merged([R1,R2],R3.copy())
        self.assertEqual([(i['build'],i['channel']) for i in items],[('24C65','stable'),('24B156','stable')])
        self.assertFalse(nw._is_new(items[0],R2,items,official_live=True))
        self.assertTrue(nw._is_new(items[0],R1,items,official_live=True))
        self.assertFalse(nw._is_new(items[1],R3,items))
    def test_reissue_with_same_version(self):
        candidate=dict(R1,build='24B12',released='2026-11-23')
        items=nw._merged([R1,candidate],dict(candidate,released=''))
        self.assertTrue(nw._is_new(items[0],R1,items))
        self.assertFalse(nw._is_new(items[1],items[0],items))
        unknown=dict(candidate,released='')
        self.assertFalse(nw._is_new(unknown,R1,items))
        self.assertTrue(nw._is_new(unknown,R1,items,official_live=True))
    def test_diff_added_changed_removed_numeric_order(self):
        def catalog(d):
            return dict(profiles={k+'.bundle':dict(identifier='com.apple.'+k,version=v) for k,v in d.items()})
        before=catalog(dict(A='73.9',B='73.0',C='73.8',D='80'))
        after=catalog(dict(A='73.10',B='73.0',C='73.7',E='4.0'))
        d=nw.compare(before,after)
        self.assertEqual([(i['name'],i['state']) for i in d['items']],[('A','newer'),('C','changed'),('D','absent'),('E','added')])
        self.assertTrue(all(i['state']=='catalog' for i in nw.compare(None,after)['items']))
    def test_partial_ota_does_not_turn_an_unknown_package_into_a_withdrawal(self):
        from carrier_cdn.index import validate_index
        from carrier_cdn.errors import DynamicError
        def part(excluded):
            profiles={"Apple_" + name+".bundle":dict(identifier='com.apple.'+name,version="72.1")
                      for name in ("TestUS","Other","Russia") if name!=excluded}
            d=dict(format=1,device=MODEL,build='24B156',hardware='v53',ios='27.2.1',profiles=profiles,
                   excluded={'Apple_'+excluded+'.bundle':'unsupported_resource'})
            return validate_index(d)
        a,b=part("Russia"),part("TestUS")
        for earlier,later in ((a,b),(b,a)):
            diff=nw.compare(earlier,later)
            self.assertEqual([x["state"] for x in diff["items"]],["unresolved","unresolved"])
            self.assertEqual(diff["previousExcluded"],1)
            self.assertEqual(diff["filesUnknown"],1)
        for excluded in ([],{"Apple_Other.bundle":"unsupported_resource"},
                         {"bad/name":"unsupported_resource"},{"Good.bundle":42}):
            with self.assertRaises(DynamicError):validate_index(dict(a,excluded=excluded))
    def test_apple_feed_does_not_accept_wrong_model_build_or_host(self):
        self.assertTrue(apple_feed.valid(APPLE,MODEL))
        self.assertFalse(apple_feed.valid(APPLE,'iPhone17,1'))
        self.assertFalse(apple_feed.valid(dict(APPLE,build='24B600'),MODEL))
        for u in (APPLE['url'].replace('apple.com','example.org'),APPLE['url'].replace('https','http'),APPLE['url']+'?q=1'):
            self.assertFalse(apple_feed.valid(dict(APPLE,url=u),MODEL))
        with self.assertRaises((ValueError,plistlib.InvalidFileException)):apple_feed.parse(b'not a list')
    def test_future_release_does_not_require_new_binary(self):
        v=dict(APPLE,version='28.1.1',build='25B111',url=APPLE['url'].replace('27.2.1_24B156','28.1.1_25B111'))
        r=dict(ProductVersion=v['version'],BuildVersion=v['build'],FirmwareURL=v['url'])
        data={'MobileDeviceSoftwareVersionsByVersion':{'12':{'MobileDeviceSoftwareVersions':{MODEL:{'Unknown':{'Universal':{'Restore':r}}}}}}}
        parsed=apple_feed.parse(plistlib.dumps(data))
        candidate=nw._merged([R1],apple_feed.record(parsed[MODEL],MODEL))[0]
        self.assertTrue(nw._is_new(candidate,R1,[R1,candidate]))

class Downloads(unittest.TestCase):
    def test_transient_socket_and_archive_retry_only(self):
        for exc in (URLError(ssl.SSLEOFError('dropped')),retry.IncompleteDirectory('zip'),TimeoutError()):
            get=Mock(side_effect=[exc,'ok'])
            with retry.firmware_download(lambda:False,Mock()),patch.object(retry,'_pause'):
                self.assertEqual(retry.read_firmware(get),'ok')
                self.assertEqual(get.call_count,2)
    def test_no_retry_on_auth_or_signature_failure(self):
        for exc in (ssl.SSLCertVerificationError('bad certificate'),URLError(ssl.SSLCertVerificationError('bad')),IntegrityError('Apple signature'),ssl.SSLError('bad')):
            get=Mock(side_effect=exc)
            with retry.firmware_download(lambda:False,Mock()),patch.object(retry,'_pause',unused):
                with self.assertRaises(type(exc)):retry.read_firmware(get)
            self.assertEqual(get.call_count,1)
    def test_retry_limit(self):
        get=Mock(side_effect=TimeoutError())
        with retry.firmware_download(lambda:False,Mock()),patch.object(retry,'_pause'):
            with self.assertRaises(retry.FirmwareUnavailable):retry.read_firmware(get)
        self.assertEqual(get.call_count,3)
    def test_bad_source_ends_queue_once(self):
        p=Mock()
        p.fetcher=None
        p.profiles.return_value=[dict(label=str(i)) for i in range(679)]
        p.materialize.side_effect=packs.BatchSourceProblem('File is not a zip file')
        with (patch.object(packs,'public_id',side_effect=lambda r:r['label']),patch.object(packs.integration,'provider',return_value=p),
              patch.object(packs,'batch_bundle_fetcher',return_value=contextlib.nullcontext()),
              patch.object(packs.core,'device_operation_lock',return_value=contextlib.nullcontext())):
            result=packs.download(Mock(),{},dict(mode='all',keys=[]),req())
        self.assertEqual(p.materialize.call_count,1)
        self.assertEqual((result['status'],result['saved'],result['total'],len(result['issues'])),('interrupted',0,679,1))
        self.assertIn('архива',result['interruption'])

    def test_common_source_stops_queue_and_keeps_exact_reason(self):
        for kind,fragment in [('timeout','не ответил'),('changed','изменился'),('range','часть архива'),('limit','число запросов')]:
            for count,retained in ((0,0),(2,2),(2,1)):
                p=Mock()
                p.fetcher=None
                p.profiles.return_value=[dict(label=str(i)) for i in range(679)]
                p.materialize.side_effect=[None]*count+[retry.FirmwareUnavailable(kind)]
                p.display_snapshot.side_effect=contextlib.nullcontext
                engine=Mock()
                engine.cache_status.side_effect=['Проверен']*retained+['Ошибка']*(count-retained)
                with (self.subTest(kind=kind,count=count,retained=retained),
                      patch.object(packs,'public_id',side_effect=lambda r:r['label']),
                      patch.object(packs.integration,'provider',return_value=p),
                      patch.object(packs,'single_status',side_effect=lambda owner,target,row:dict(key=row['label'])),
                      patch.object(packs,'batch_bundle_fetcher',return_value=contextlib.nullcontext()),
                      patch.object(packs.core,'device_operation_lock',return_value=contextlib.nullcontext())):
                    result=packs.download(engine,{},dict(mode='all',keys=[]),req())
                    self.assertEqual(p.materialize.call_count,count+1)
                    self.assertEqual((result['status'],result['saved'],result['total'],len(result['issues'])),
                                     ('interrupted',retained,679,1+count-retained))
                    self.assertEqual(result['interruption'],result['issues'][0]['reason'])
                    self.assertEqual([x['key'] for x in result['items']],[str(i) for i in range(retained)])
                    self.assertIn(fragment,result['interruption'])
                    self.assertEqual('source-'+kind,result['issues'][0]['kind'])


class TargetAgreement(unittest.TestCase):
    def test_requests_and_local_catalog_agree_for_each_supported_model(self):
        from gui_backend import Engine
        engine=Engine.__new__(Engine)
        engine.core=op.core
        models=engine.device_models()
        self.assertTrue(any(x.startswith('iPad') for x,_ in models))
        for product,board in models:
            for build,version in [('24D5036l','27.4'),('24D5036h','27.4'),('22A10','18.0.1')]:
                target=dict(product=product,hardware=board.lower(),build=build,version=version)
                self.assertEqual(packs.target(engine,dict(target=target),local=True),target)
            for key,invalid in [('build','٢٤C69'),('build','24C６9'),('build','12345A1'),
                                ('build','24A123456789'),('build','24C69\n'),('version','0'),
                                ('version','027.1'),('version','２７.３'),('version','27.12345'),
                                ('version','1000.5'),('version','27.4.0.0.0'),('hardware',board+'X')]:
                with self.subTest(product=product,field=key,value=invalid):
                    with self.assertRaises(op.core.BuildError):
                        packs.target(engine,dict(target={**target,key:invalid}),local=True)
        for invalid in (None,[],{'product':[]},{'product':MODEL,'hardware':'V53AP','build':'24B156','version':27.3}):
            with self.assertRaises(op.core.BuildError):engine.validate_target(invalid)


class CatalogInventory(unittest.TestCase):
    def setUp(self):
        from carrier_cdn.provider import DynamicProvider
        from carrier_cdn.cache import BundleCache
        p = self.provider = DynamicProvider.__new__(DynamicProvider)
        p.cache = BundleCache.__new__(BundleCache)
        self.rows = [dict(path=f'cdn/test/{i}', cdn={'build':'24B156'}) for i in range(140)]
        p._rows = {r['path']:r for r in self.rows}
        p.fetcher = Mock(side_effect=AssertionError('unexpected network'))
        self.calls = []
        def read(k, *, strict=False, display=None):
            self.calls.append((k,strict))
            return Path(k)
        p._cached_bundle = read

    def tearDown(self):
        import threading
        self.provider.fetcher.assert_not_called()
        self.assertFalse(any(t.name.startswith('CatalogRead') for t in threading.enumerate()))

    def test_sparse_catalog_skips_worker_threads_even_for_a_cluster_of_files(self):
        import threading
        p = self.provider
        for saved in (set(), set(range(12)), set(range(0,120,10))):
            with self.subTest(saved=len(saved)):
                hits = {self.rows[i]['path'] for i in saved}
                probes = []
                def read(k, *, strict=False, display=None):
                    probes.append((k,threading.current_thread()))
                    return Path(k) if k in hits else None
                p._cached_bundle = read
                with p.display_snapshot(self.rows, single_pass=True) as stream:
                    self.assertEqual(list(stream), self.rows)
                self.assertEqual(len(probes),len(self.rows))
                self.assertTrue(all(thread is threading.current_thread() for _,thread in probes))
                self.assertEqual([k for k,_ in probes],[r['path'] for r in self.rows])

    def test_lazy_catalog_reads_each_sparse_row_once_and_misses_stay_live(self):
        import threading
        p=self.provider
        for size in (0,5,14,15,16,140):
            with self.subTest(size=size):
                reads=[]
                present={row['path'] for row in self.rows[:size]}
                def read(k, *, strict=False, display=None):
                    reads.append((k,threading.current_thread().name))
                    return Path(k) if k in present else None
                p._cached_bundle=read
                with p.display_snapshot(self.rows,single_pass=True,local_listing=True) as stream:
                    for i,row in enumerate(stream):
                        key=row['path']
                        self.assertIs(row,self.rows[i])
                        self.assertEqual(p.cached_bundle(key,strict=True),Path(key) if i<size else None)
                        if size<15 and i==42:
                            present.add(key)
                            self.assertEqual(p.cached_bundle(key,strict=True),Path(key))
                if size<16:
                    self.assertEqual(len(reads),len(self.rows)+int(size<15))
                    self.assertFalse(any(t.startswith('CatalogRead') for k,t in reads))
                else:
                    self.assertTrue(any(t.startswith('CatalogRead') for k,t in reads))
                if size==len(self.rows):
                    self.assertEqual(len(reads),len(self.rows))

    def test_listing_can_leave_and_reenter_parallel_mode_without_dropping_rows(self):
        import threading
        p=self.provider
        rows=[dict(path=f'cdn/test/{i}',cdn={'build':'24B156'})for i in range(680)]
        p._rows={r['path']:r for r in rows}
        for density in (range(0,480,10),range(48),[*range(24),*range(260,284)],range(680)):
            with self.subTest(sample=tuple(density)[-1]):
                local=set(density)
                calls=[]
                def read(k,*,strict=False,display=None):
                    i=int(k.rsplit('/',1)[1])
                    calls.append((i,threading.current_thread().name.startswith('CatalogRead')))
                    return Path(k) if i in local else None
                p._cached_bundle=read
                with patch('time.monotonic',new=lambda:1.0), p.display_snapshot(
                        rows,single_pass=True,local_listing=True) as ready:
                    for i,row in enumerate(ready):
                        self.assertIs(rows[i],row)
                        key=row['path']
                        self.assertEqual(p.cached_bundle(key,strict=True),Path(key) if i in local else None)
                    self.assertEqual(i,len(rows)-1)
                self.assertEqual(sorted(i for i,_ in calls if i in local),sorted(local))
                pool={i for i,worker in calls if worker}
                if 1 not in local:
                    self.assertFalse(pool)
                    self.assertEqual(len(calls),len(rows))
                elif len(local)==len(rows):
                    self.assertGreater(len(pool),600)
                    self.assertEqual(len(calls),len(rows))
                else:
                    self.assertTrue(pool.intersection(range(16,24)))
                    if 260 in local:self.assertTrue(pool.intersection(range(276,284)))
                    self.assertLessEqual(len(calls)-len(rows),72)
                    self.assertFalse(pool.intersection(range(400,680)))

    def test_lazy_listing_measures_storage_wait_only(self):
        import threading
        p=self.provider
        for delay in (0,0.008):
            with self.subTest(delay=delay):
                tracks=[]
                clock=0.0
                def read(k,*,strict=False,display=None):
                    nonlocal clock
                    tracks.append(threading.current_thread().name)
                    clock+=delay
                p._cached_bundle=read
                with patch('time.monotonic',new=lambda:clock), p.display_snapshot(
                        self.rows,single_pass=True,local_listing=True) as rows:
                    for row in rows:
                        clock+=7.0
                        self.assertIsNone(p.cached_bundle(row['path'],strict=True))
                self.assertEqual(any(t.startswith('CatalogRead') for t in tracks),bool(delay))

    def test_parallel_reads_are_reserved_for_dense_or_slow_storage(self):
        import threading
        p = self.provider
        for dense,delay,parallel in ((True,0,True),(False,0.008,True),(False,0,False)):
            with self.subTest(dense=dense,delay=delay):
                probes=[]
                clock=0.0
                def read(k, *, strict=False, display=None):
                    nonlocal clock
                    probes.append((k,threading.current_thread()))
                    clock+=delay
                    return Path(k) if dense else None
                p._cached_bundle = read
                with patch('time.monotonic',new=lambda:clock), p.display_snapshot(self.rows) as stream:
                    returned=[]
                    for row in stream:
                        returned.append(row)
                        clock+=0.8 # UI time must never count as a slow disk.
                    self.assertEqual(returned,self.rows)
                self.assertEqual(sorted(k for k,_ in probes),sorted(r['path'] for r in self.rows))
                self.assertEqual(any(t.name.startswith('CatalogRead')for _,t in probes),parallel)
                self.assertIs(probes[0][1],threading.current_thread())

    def test_queue_responds_to_io_wait_but_not_to_slow_consumers(self):
        from carrier_cdn.provider import _local_reads
        from concurrent.futures import Future
        from types import SimpleNamespace
        def trial(limit,slow):
            c=SimpleNamespace(clock=0.0,pending=0)
            outstanding=[]
            class Pool:
                def submit(self,fn,n):
                    c.pending+=1
                    class Read(Future):
                        def result(self):
                            if slow and n<32:c.clock+=0.010
                            outstanding.append(c.pending)
                            c.pending-=1
                            return fn(n)
                    return Read()
            with patch('time.monotonic',side_effect=lambda:c.clock):
                actual=[]
                for x in _local_reads(Pool(),lambda x:x,range(120),limit):
                    actual.append(x)
                    c.clock+=0.1  # slow download or a pause in the foreground
            self.assertEqual(list(range(120)),actual)
            self.assertEqual(0,c.pending)
            self.assertEqual(max(outstanding[:32]),4)
            self.assertEqual(max(outstanding),limit if slow else 4)
            self.assertLessEqual(max(outstanding[80:]),4)
        for limit in (4,6,12):
            trial(limit,False)
            trial(limit,True)

    def test_exact_order_and_no_snapshot_across_passes(self):
        p = self.provider
        with p.display_snapshot(self.rows) as checked:
            seen = []
            for item in checked:
                seen.append(item)
                self.assertEqual(p.cached_bundle(item['path'],strict=True),Path(item['path']))
            self.assertEqual(seen,self.rows)
        self.assertEqual(len(self.calls),len(self.rows))
        self.assertTrue(all(strict for k,strict in self.calls))
        p.cached_bundle(self.rows[0]['path'],strict=True)
        self.assertEqual(len(self.calls),len(self.rows)+1)

    def test_single_pass_never_accumulates_or_reuses_receipts(self):
        from carrier_cdn.provider import _inventory
        p = self.provider
        for count in (4,63,64,140):
            with self.subTest(count=count):
                self.calls.clear()
                with p.display_snapshot(self.rows[:count],single_pass=True) as checked:
                    active = _inventory.get()[1]
                    for row in checked:
                        key=row['path']
                        self.assertEqual(p.cached_bundle(key,strict=True),Path(key))
                        self.assertEqual(p.cached_bundle(key),Path(key))
                        self.assertEqual(list(active.items),[key])
                    self.assertFalse(active.items)
                    self.assertEqual(len(self.calls),count)
                    p.cached_bundle(key,strict=True)
                    self.assertEqual(len(self.calls),count+1)
                self.assertIsNone(_inventory.get())
                self.assertFalse(active.items)

    def test_abort_stream_preserves_the_outer_device_view(self):
        from carrier_cdn.provider import _inventory
        p = self.provider
        with p.display_snapshot() as outer:
            key=self.rows[0]['path']
            p.cached_bundle(key)
            saved=_inventory.get()[1]
            with self.assertRaises(retry.ReadStopped):
                with p.display_snapshot(self.rows,single_pass=True) as stream:
                    next(stream)
                    partial=_inventory.get()[1]
                    self.assertTrue(partial.items)
                    raise retry.ReadStopped('cancel')
            self.assertFalse(partial.items)
            self.assertIs(_inventory.get()[1],saved)
            self.assertEqual(list(saved.items),[key])
        self.assertIsNone(_inventory.get())

    def test_error_or_missing_file_not_published_or_cached(self):
        p = self.provider
        key = self.rows[0]['path']
        other = self.rows[1]['path']
        def damaged(k, *, strict=False, display=None):
            if k == key: raise IntegrityError('bad')
            return None
        p._cached_bundle = damaged
        with p.display_snapshot(self.rows) as checked:
            list(checked)
            with self.assertRaises(IntegrityError):p.cached_bundle(key,strict=True)
            self.assertIsNone(p.cached_bundle(other))
            p._cached_bundle = lambda k,strict=False, display=None: Path('repaired')
            self.assertEqual(p.cached_bundle(other),Path('repaired'))
            self.assertEqual(p.cached_bundle(key),Path('repaired'))

    def test_catalog_row_replaced_while_running_is_reverified(self):
        p = self.provider
        key = self.rows[0]['path']
        def replace(k, *, strict=False, display=None):
            if k == key:
                p._rows[k] = dict(p._rows[k])
            return Path('previous-entry')
        p._cached_bundle = replace
        with p.display_snapshot(self.rows) as checked:
            list(checked)
            p._cached_bundle = lambda k,strict=False, display=None: Path('current-entry')
            self.assertEqual(p.cached_bundle(key),Path('current-entry'))

    def test_cancel_stops_scheduling_and_cleans_up(self):
        import threading
        stop = threading.Event()
        with self.assertRaises(retry.ReadStopped):
            with self.provider.display_snapshot(self.rows,stopped=stop.is_set) as checked:
                next(checked)
                stop.set()
                raise retry.ReadStopped('cancel')
        self.assertLessEqual(len(self.calls),17)
        self.calls.clear()
        with self.provider.display_snapshot(self.rows,stopped=stop.is_set) as checked:
            list(checked)
        self.assertFalse(self.calls)

    def test_previous_display_does_not_conceal_damage(self):
        p = self.provider
        key = self.rows[2]['path']
        with p.display_snapshot(self.rows) as checked:
            list(checked)
            self.assertEqual(p.cached_bundle(key),Path(key))
        p._cached_bundle = Mock(side_effect=IntegrityError('file replaced'))
        with p.display_snapshot(self.rows) as checked:
            list(checked)
            with self.assertRaises(IntegrityError):p.cached_bundle(key,strict=True)

class RestoreTargets(unittest.TestCase):
    def selected(self,product=MODEL,hardware='v53AP',products=None,changes=None,extra=(),path='main.dmg.aea'):
        from carrier_cdn import ipsw
        entry={'Info':dict(DeviceClass=hardware,BuildNumber='24B156',Variant='Customer Upgrade Install (IPSW)',
                           RestoreBehavior='Update')|(changes or {}),
               'Manifest':{'OS':{'Info':{'Path':path}}}}
        manifest=dict(ProductBuildVersion='24B156',ProductVersion='27.2.1',
                      SupportedProductTypes=[product] if products is None else products,
                      BuildIdentities=[entry,*extra])
        return ipsw.select_image(manifest, product,hardware,'24B156')

    def test_exact_restore_device_and_manifest_lists(self):
        from carrier_cdn.errors import DynamicError
        self.assertEqual(self.selected()['os_path'],'main.dmg.aea')
        for models in (MODEL,MODEL+'9',[MODEL,MODEL],[MODEL,True],{'bad':1, MODEL:2}):
            with self.subTest(models=models),self.assertRaises(DynamicError):
                self.selected(products=models)
        for settings in (dict(hardware='V54AP'),dict(changes={'BuildNumber':'24B157'}),
                         dict(changes={'Variant':['Customer Install']}),
                         dict(changes={'DeviceClass':'v53apap'}),
                         dict(changes={'RestoreBehavior':None}),
                         dict(extra=[{'Info':{},'Manifest':None}]),dict(extra=[b'x']),
                         dict(extra=[{'Info':{'DeviceClass':'v53ap'},'Manifest':{'OS':[]}}])):
            with self.subTest(criteria=settings),self.assertRaises(DynamicError):
                self.selected(**settings)
        for path in ('Main//File.dmg','./File.dmg','x/\n.dmg',' main.dmg'):
            with self.subTest(path=path),self.assertRaises(DynamicError):
                self.selected(path=path)

    def test_known_phone_tablets_and_future_phone(self):
        from carrier_cdn.tablets import PHONE_BOARDS,TABLETS
        for model,hardware in (*PHONE_BOARDS.items(),*((k,v[0]) for k,v in TABLETS.items()),
                               ('iPhone42,1','X99AP')):
            with self.subTest(product=model):
                self.assertEqual(self.selected(model,hardware)['product'],model)


class ImageOwnership(unittest.TestCase):
    def setUp(self):
        from carrier_cdn import ipsw
        self.api = ipsw
        self.stream = Mock()
        self.image = Mock()
        self.params = (APPLE['url'], MODEL, 'V53AP', '24B156', '27.2.1')

    def test_failed_manifest_releases_remote(self):
        with patch.object(self.api,'RemoteRange',return_value=self.stream), \
             patch.object(self.api,'checked_zip',side_effect=ValueError('bad manifest')):
            with self.assertRaises(ValueError):
                with self.api.open_image(*self.params):
                    self.fail('unexpected image')
        self.stream.close.assert_called_once()

    def test_only_one_complete_copy_of_selected_ipsw_members(self):
        import io, warnings, zipfile
        from carrier_cdn.errors import DynamicError
        data=dict(ProductBuildVersion='24B156',ProductVersion='27.2.1',SupportedProductTypes=[MODEL],
                  BuildIdentities=[{'Info':dict(DeviceClass='V53AP',Variant='Customer Upgrade Install',
                                                RestoreBehavior='Update'),
                                    'Manifest':{'OS':{'Info':{'Path':'main.dmg.aea'}}}}])
        parts={'BuildManifest.plist':plistlib.dumps(data),'main.dmg.aea':b'data'}
        for defect in ('','no manifest','no image','manifest twice','image twice','shadow','empty'):
            with self.subTest(defect=defect),io.BytesIO() as raw:
                with warnings.catch_warnings(),zipfile.ZipFile(raw,'w') as archive:
                    warnings.simplefilter('ignore',UserWarning)
                    for name,buf in parts.items():
                        kind='manifest' if name.endswith('.plist') else 'image'
                        if defect=='no '+kind:continue
                        archive.writestr(name,b'' if defect=='empty' and kind=='image' else buf)
                        if defect==kind+' twice':archive.writestr(name,buf)
                        if defect=='shadow':archive.writestr(name.upper(),buf)
                with patch.object(self.api,'RemoteRange',return_value=raw):
                    if not defect:
                        resp,meta,info=self.api._remote_and_manifest(*self.params)
                        self.assertEqual((meta['hardware'],info.filename),('v53','main.dmg.aea'))
                        self.assertIs(resp,raw)
                    else:
                        with self.assertRaises(DynamicError):
                            self.api._remote_and_manifest(*self.params)
                        self.assertTrue(raw.closed)

    def test_failed_constructor_releases_remote(self):
        with patch.object(self.api,'_remote_and_manifest',return_value=(self.stream,{},None)), \
             patch.object(self.api,'AEAImage',side_effect=ValueError('bad header')):
            with self.assertRaises(ValueError):
                with self.api.open_image(*self.params):
                    self.fail('unexpected image')
        self.stream.close.assert_called_once()

    def test_failed_single_extraction_clears_and_closes(self):
        with patch.object(self.api,'_remote_and_manifest',return_value=(self.stream,{},None)), \
             patch.object(self.api,'AEAImage',return_value=self.image):
            with self.assertRaises(retry.ReadStopped):
                with self.api.open_image(*self.params) as (image,stream):
                    self.assertIs(stream,self.stream)
                    self.assertIs(image,self.image)
                    raise retry.ReadStopped('cancel')
        self.stream.close.assert_called_once()
        self.image._segment.cache_clear.assert_called_once()

    def test_reference_requires_its_own_authenticated_connection(self):
        from carrier_cdn.reference import _archive
        self.stream.url=APPLE['url']
        self.image.manifest={'hardware':'v53'}
        # The offline reader did not negotiate TLS. Even a matching URL and
        # model are insufficient for it to be an independent reference.
        with patch.object(self.api,'_remote_and_manifest',return_value=(self.stream,{},None)), \
             patch.object(self.api,'AEAImage',return_value=self.image):
            with self.assertRaises(IntegrityError):
                with _archive(APPLE['url'],MODEL,'V53AP','27.2.1','24B156'):
                    self.fail('unexpected image')
        self.stream.close.assert_called_once()
        self.image._segment.cache_clear.assert_called_once()

    @patch('carrier_cdn.ipsw.network_disabled',new=lambda:False)
    @patch('carrier_cdn.reference.reference_session',side_effect=lambda:contextlib.nullcontext({'connections':1}))
    def test_normal_index_releases_segments_and_source(self,_tls):
        self.stream.url=APPLE['url']
        self.image.manifest={'hardware':'v53'}
        self.image.index.return_value = dict(total=679,device=MODEL,build='24B156',hardware='v53',ios='27.2.1',profiles={})
        with patch.object(self.api,'Discovery') as discovery, \
             patch.object(self.api,'_remote_and_manifest',return_value=(self.stream,{},None)), \
             patch.object(self.api,'AEAImage',return_value=self.image):
            discovery.return_value.find.return_value = dict(urls=[APPLE['url']])
            data=self.api.fetch_index(device=MODEL,build='24B156',version='27.2.1',hardware='V53AP')
        self.assertEqual(data['total'],679)
        self.stream.close.assert_called_once()
        self.image._segment.cache_clear.assert_called_once()

    def test_in_memory_ota_has_no_reader_to_close(self):
        with patch.object(self.api,'valid_ota_url',return_value=True), \
             patch('carrier_cdn.ota.open_ota',return_value=self.image):
            with self.api.open_image(*self.params) as (image,stream):
                self.assertIsNone(stream)
                self.assertIs(image,self.image)
        self.image.close.assert_not_called()


class ReturnReference(unittest.TestCase):
    def setUp(self):
        self.old = dict(bundle_identifier='com.apple.A',bundle_version='71.0')
        self.before = dict(bundle_identifier='com.apple.B',bundle_version='73.0')
        self.item = dict(state=dict(self.before,slot='kOne',mcc='250',mnc='20'),digest='owner',
                         expected_live=self.before,rollback_original=self.old.copy())
        self.changed = dict(self.item['state'],bundle_identifier='com.apple.A',bundle_version='72.0')

    def seen(self, **updates):
        with patch.object(op.core,'valid_line',return_value=True), \
             patch.object(op.core,'selector_digest',side_effect=lambda row:row.get('owner','owner')), \
             patch.object(op.core,'load_baseline',return_value=self.old):
            return op.core._observed_return(dict(self.changed,**updates),self.item)

    def test_last_known_original_after_ios_update_only(self):
        self.assertTrue(self.seen())
        self.item.pop('rollback_original')
        self.assertFalse(self.seen())
        self.assertTrue(self.seen(bundle_version='71.0'))

    def test_no_inference_from_different_or_stale_phone_information(self):
        for p in (dict(owner='different'),dict(slot='kTwo'),dict(bundle_identifier='com.apple.other'),
                  dict(bundle_identifier='com.apple.B'),dict(bundle_version='70.0'),
                  dict(mnc='01'),dict(bundle_version='unknown')):
            with self.subTest(p=p):self.assertFalse(self.seen(**p))
        self.old['bundle_version']='72.0'
        self.assertFalse(self.seen())

    def test_matching_catalog_always_wins_over_history(self):
        self.item['expected']=dict(bundle_identifier='com.apple.C',bundle_version='73.0')
        self.assertFalse(self.seen())
        self.assertTrue(self.seen(bundle_identifier='com.apple.C',bundle_version='73.1'))

    def test_no_known_source_stays_unconfirmed(self):
        self.old=None
        self.assertFalse(self.seen())
        self.item.pop('rollback_original')
        self.assertFalse(self.seen())

if __name__=='__main__':
    if sys.argv[1:2]==['--folder']:
        with st.data_lock(Path(sys.argv[2]),'settings',0) as status:print(status)
    elif sys.argv[1:2]==['--compete'] and len(sys.argv)==3:
        try:
            with test_pair(sys.argv[2]),obs.device_session(op.core):print('free')
        except op.core.BuildError as exc:
            if 'другая копия' not in str(exc):raise
            print('busy')
    else:
        unittest.main(verbosity=2)
