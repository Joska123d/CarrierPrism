"""Offline inventory, file lifetime and transactional download regressions."""
import json
import os
from pathlib import Path
import plistlib
import sys
import tempfile
import unittest
from unittest.mock import patch, Mock

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ.update(USBMUXD_SOCKET_ADDRESS='127.0.0.1:0', CARRIER_CDN_OFFLINE='1')
from carrier_cdn import cache, provider, integration
from carrier_cdn.errors import DynamicError, IntegrityError, SignatureError
from tools import build_selector_ipcc as apple
import carrier_app as core


class LocalFiles(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root=Path(tmp.name)
        self.src=self.root/'profile.bundle'
        (self.src/'signatures').mkdir(parents=True)
        self.ident='com.apple.Offline_test'
        self.args=('iPhone18,1','24B156','73.0','Offline_test.bundle',self.ident)
        self.board='v53'
        self.disk=cache.BundleCache(self.root/'cache')
        (self.src/'Info.plist').write_bytes(plistlib.dumps(dict(CFBundleIdentifier=self.ident,CFBundleVersion='73.0')))
        (self.src/'carrier.plist').write_bytes(plistlib.dumps({'Label':'First'}))
        (self.src/'signatures/common.plist').write_bytes(b'test fixture')
        # These tests count reads and error propagation. Production signatures
        # are checked in signatures.py and on the complete catalogue fixture.
        self.verify=self.enterContext(patch.object(apple,'verify_apple_signatures',return_value={'common':'test'}))

    def put(self):
        return self.disk.put(self.src,*self.args,'',hardware=self.board)

    def get(self):
        return self.disk.get(*self.args,hardware=self.board)

    def test_lookup_rechecks_full_path_in_one_walk(self):
        dest=self.put()
        with patch.object(cache,'safe_child',wraps=cache.safe_child) as walk:
            self.assertEqual(self.get(),dest)
            walk.assert_called_once()
            self.assertEqual(walk.call_args.args[0],self.disk.root)
            self.assertEqual(walk.call_args.args[-2:],(dest.name+'.entry',dest.name))
            from carrier_cdn import util
            redirect=util.redirected
            for folder in (dest,dest.parent,dest.parents[2]):
                with self.subTest(folder=folder.name), patch.object(util,'redirected',
                        side_effect=lambda part:part==folder or redirect(part)), self.assertRaises(DynamicError):
                    self.get()
            self.assertEqual(self.get(),dest)

    def scoped(self):
        return self.disk.find_identities(self.ident,self.args[2],device=self.args[0],hardware=self.board)

    def test_receipt_compatibility_and_structure_across_all_readers(self):
        dest=self.put()
        meta=dest.parent/'metadata.json'
        original=json.loads(meta.read_bytes())
        def shape():
            return cache.inspect_entry(dest.parent,self.args[0],self.args[1],self.board,self.args[2])[0]
        for value in ('','https://updates.cdn-apple.com/old','https://source.invalid/private',None):
            with self.subTest(source=value):
                row=dict(original,source_url=value)
                if value is None:
                    del row['source_url'],row['format']
                meta.write_text(json.dumps(row),encoding='utf-8')
                before=meta.read_bytes()
                with patch('socket.create_connection',side_effect=AssertionError('unexpected network')):
                    self.assertTrue(shape())
                    self.assertEqual(self.get(),dest)
                    self.assertEqual(self.scoped(),[dest])
                self.assertEqual(before,meta.read_bytes())
        for row in [dict(original,format=n) for n in (False,True,None,1.0,2,'1')]+[
                dict(original,source_url=n) for n in (['url'],{},True)]:
            with self.subTest(format=repr(row['format']),address=row['source_url']):
                meta.write_text(json.dumps(row),encoding='utf-8')
                before=meta.read_bytes()
                self.assertFalse(shape())
                with self.assertRaises(IntegrityError):self.get()
                with self.assertRaises(IntegrityError):self.scoped()
                self.assertEqual(before,meta.read_bytes())

    def test_duplicate_or_excessive_metadata_is_invalid(self):
        dest=self.put()
        meta=dest.parent/'metadata.json'
        valid=meta.read_text(encoding='utf-8')
        for label,text in (
                ('duplicate','{"identifier":"somethingElse",'+valid[1:]),
                ('nested','{"test":'+'['*2000+']'*2000+','+valid[1:]),
                ('number','{"test":'+'9'*8000+','+valid[1:]),
                ('nonfinite','{"test":NaN,'+valid[1:]),
                ('size',' '*(8<<20)+valid)):
            meta.write_text(text,encoding='utf-8')
            with self.subTest(case=label,lookup='normal'),self.assertRaises(IntegrityError):
                self.get()
            with self.subTest(case=label,lookup='rollback'),self.assertRaises(IntegrityError):
                self.scoped()
        meta.write_text(valid,encoding='utf-8')
        self.assertEqual(self.scoped(),[dest])

    def test_bad_metadata_for_unrelated_operator_does_not_block_recovery(self):
        dest=self.put()
        other=dest.parent.parent/'Other.bundle.entry'
        other.mkdir()
        for bad in ('['*2000+']'*2000,'{"count":'+'7'*8000+'}'):
            (other/'metadata.json').write_text(bad,encoding='utf-8')
            self.assertEqual(self.scoped(),[dest])
            self.assertEqual(self.disk.find_identities(self.ident,self.args[2]),[dest])

    def test_rollback_does_not_guess_when_directory_cannot_be_listed(self):
        dest=self.put()
        scan=os.scandir
        for suspect in (dest.parents[4],dest.parents[1]):
            def inaccessible(path):
                if not isinstance(path,int) and Path(path)==suspect:
                    raise PermissionError('workspace in use')
                return scan(path)
            with self.subTest(path=suspect.name),patch.object(os,'scandir',side_effect=inaccessible):
                with self.assertRaises(IntegrityError):
                    self.scoped()
        self.assertEqual(self.scoped(),[dest])
        self.assertEqual(self.disk.find_identities(self.ident,'74.0',device=self.args[0],hardware=self.board),[])
        self.assertEqual(self.disk.find_identities(self.ident,self.args[2],device=self.args[0],hardware='V54AP'),[])

    @unittest.skipUnless(os.name=='nt','Windows name matching')
    def test_rollback_recognises_case_variant_with_missing_record(self):
        dest=self.put()
        (dest.parent/'metadata.json').unlink()
        alt=dest.parent.with_name(dest.parent.name.lower())
        dest.parent.rename(alt)
        with self.assertRaises(IntegrityError):
            self.scoped()

    def test_inventory_measures_real_bytes_and_keeps_incomplete_separate(self):
        from gui_polish import cache_inventory
        dest=self.put()
        def inventory():
            self.verify.reset_mock()
            rows=cache_inventory(self.disk.root,self.root/'indexes',[(self.args[0],self.board)])
            self.assertEqual(len(rows),1)
            self.verify.assert_not_called()
            return rows[0]
        size=lambda:sum(x.stat().st_size for x in dest.parent.rglob('*') if x.is_file())
        item=inventory()
        self.assertEqual((item['count'],item['incomplete'],item['bytes']),(1,0,size()))
        extra=dest/'extra.bin'
        extra.write_bytes(b'unknown')
        self.assertEqual(inventory()['incomplete'],1)
        extra.unlink()
        (dest/'carrier.plist').unlink()
        item=inventory()
        self.assertEqual((item['count'],item['incomplete'],item['bytes']),(0,1,size()))
        self.assertIn('неполных',item['note'])
        (dest.parent/'metadata.json').write_bytes(b'{')
        self.assertEqual(inventory()['incomplete'],1)
        scan=os.scandir
        def unreadable(path):
            if not isinstance(path,int) and Path(path)==dest:raise PermissionError('occupied')
            return scan(path)
        with patch.object(os,'scandir',side_effect=unreadable):
            item=inventory()
            self.assertEqual((item['count'],item['incomplete'],item['bytes']),(0,1,None))

    def test_inventory_detects_structural_faults_without_claiming_signature_checks(self):
        from gui_polish import cache_inventory
        dest=self.put()
        meta=dest.parent/'metadata.json'
        original=json.loads(meta.read_bytes())
        self.verify.reset_mock()
        def check(broken):
            item,=cache_inventory(self.disk.root,self.root/'indexes',[(self.args[0],self.board)])
            self.assertEqual((item['count'],item['incomplete']),(0,1) if broken else (1,0))
            self.assertGreater(item['bytes'],0)
            self.verify.assert_not_called()
        for val in [None,False,0,42,'','0'*63,'F'*64,'x'*64,'00'*33]:
            with self.subTest(digest=val):
                row=dict(original,files=dict(original['files'],**{'carrier.plist':val}))
                meta.write_text(json.dumps(row),encoding='utf-8')
                check(True)
        for ident in [None,'','com.apple.bad/field',251]:
            with self.subTest(identifier=ident):
                meta.write_text(json.dumps(dict(original,identifier=ident)),encoding='utf-8')
                check(True)
        meta.write_text(json.dumps(original),encoding='utf-8')
        for name in ['Info.plist','carrier.plist','signatures/common.plist']:
            path=dest/name
            data=path.read_bytes()
            with self.subTest(empty=name):
                path.write_bytes(b'')
                try:check(True)
                finally:path.write_bytes(data)
        with patch.object(cache,'MAX_TOTAL',16):check(True)
        check(False)

    def test_inventory_index_identity_is_not_just_name_and_version(self):
        from gui_polish import cache_inventory
        dest=self.put()
        indexes=self.root/'indexes'
        indexes.mkdir()
        (indexes/'iPhone18,1_24B156_v53.json').touch()
        def read(name):
            data=dict(device=self.args[0],hardware=self.board,build=self.args[1],ios='27.2.1',
                      profiles={self.args[3]:dict(version='73.0',identifier=name)})
            with patch('carrier_cdn.index.load_index',return_value=data):
                row,=cache_inventory(self.disk.root,indexes,[(self.args[0],self.board)])
                return row['total'],row['count'],row['matched'],row['outside'],row['incomplete']
        self.assertEqual(read(self.ident),(1,1,1,0,0))
        self.assertEqual(read('com.apple.Other'),(1,0,0,0,1))
        self.assertTrue((dest/'carrier.plist').is_file())

    def test_preserved_data_is_discoverable_but_never_counted_as_active_or_opened(self):
        from gui_polish import cache_inventory
        import storage_safety as st
        dest=self.put()
        models=[(self.args[0],self.board)]
        root=self.disk.root.resolve()
        saved=dest.parents[1]/('.previous-'+'b'*32)
        saved.mkdir()
        note=saved/'личное.txt'
        note.write_bytes(b'owner')
        (saved.parent/'.previous-unknown').mkdir()
        normal=os.scandir
        def guarded(folder):
            if not isinstance(folder,int) and Path(folder).is_relative_to(saved):
                raise AssertionError('unmanaged data opened')
            return normal(folder)
        with patch.object(os,'scandir',side_effect=guarded):
            row,=cache_inventory(root,self.root/'indexes',models)
            self.assertEqual((row['count'],row['incomplete'],row.get('preserved')),(1,0,1))
            st.remove_selection(root,models,st.cache_selection(root,models))
            row,=cache_inventory(root,self.root/'indexes',models)
            self.assertEqual((row['count'],row['incomplete'],row['bytes'],row['preserved']),(0,0,0,1))
            self.assertNotIn(str(saved),str(row))
            self.assertFalse(st.cache_selection(root,models))
        self.assertEqual(note.read_bytes(),b'owner')

    def test_manual_policy_never_reenables_an_older_removed_profile(self):
        import storage_safety as st
        root=self.disk.root
        def slot(n):
            return root/'iPhone18,1'/'24B156'/self.board/'73.0'/f'Test{n}.bundle.entry'
        def automatic(n):
            return st.automatic_allowed(st.manual_only(root),dict(
                device='iPhone18,1',build='24B156',hardware=self.board,bundle=f'Test{n}.bundle'))
        st.remember_manual(root,map(slot,range(16384)))
        self.assertFalse(automatic(0))
        st.remember_manual(root,[slot(16384),slot(1)])
        self.assertFalse(automatic(0))
        self.assertFalse(automatic(16384))
        self.assertTrue(automatic(16385))
        self.assertEqual(len(st.manual_only(root)),16385)
        with patch.object(st,"_MANUAL_LIMIT",16386):
            st.remember_manual(root,[slot(16385),slot(16386)])
            with self.assertRaises(st.ManualStateError):
                st.manual_only(root)
            keep=(root/'metadata'/'manual-only.json').read_bytes()
            st.remember_manual(root,[slot(16387)])
            self.assertEqual((root/'metadata'/'manual-only.json').read_bytes(),keep)
            self.assertNotIn(b'Test0',keep)

    def test_external_manual_history_during_flush(self):
        import storage_safety as st
        root=self.disk.root
        def slot(n):
            return root/'iPhone18,1'/'24B156'/self.board/'73.0'/f'Test{n}.bundle.entry'
        path=root/'metadata'/'manual-only.json'
        path.parent.mkdir(parents=True,exist_ok=True)
        first,pending=[st._manual_token('iPhone18,1','24B156',self.board,f'Test{n}.bundle') for n in (1,2)]
        outer='a'*32
        def write_current(tags):
            path.write_bytes(json.dumps(dict(format=1,excluded=tags)).encode())
        flush=os.fsync
        for scenario in ('append','appeared','restored','damaged','repeated','full'):
            with self.subTest(scenario=scenario):
                if scenario=='appeared':path.unlink(missing_ok=True)
                else:write_current([first])
                writes=[]
                def race(fd):
                    flush(fd)
                    if writes and scenario!='repeated':return
                    if scenario=='damaged':path.write_bytes(b'unknown data')
                    elif scenario=='repeated':write_current([f'{len(writes):032x}'])
                    elif scenario=='append':write_current([first,outer])
                    else:write_current([outer])
                    writes.append(path.read_bytes())
                    self.assertLessEqual(len(writes),3)
                with patch.object(os,'fsync',race),patch.object(st,'_MANUAL_LIMIT',2 if scenario=='full' else 128):
                    if scenario in ('damaged','repeated'):
                        with self.assertRaises(st.ManualStateError):st.remember_manual(root,[slot(2)])
                        self.assertEqual(path.read_bytes(),writes[-1])
                    else:
                        st.remember_manual(root,[slot(2)])
                        if scenario=='full':
                            with self.assertRaises(st.ManualStateError):st.manual_only(root)
                            self.assertIn(outer,st._manual_history(root))
                        else:
                            self.assertEqual(st.manual_only(root),{outer,pending}|({first} if scenario!='appeared' else set()))
                self.assertTrue(writes)
                self.assertFalse(list(path.parent.glob('.tmp-*')))

    def test_selective_cache_removal_ignores_neighbours_and_denies_races(self):
        import storage_safety as st
        dest=self.put()
        root=self.disk.root.resolve()
        self.assertTrue(root.is_relative_to(self.root.resolve()))
        models=[(self.args[0],self.board)]
        board=dest.parents[2]
        neighbours=[root/'indexes'/'test.json',board/'file.txt',dest.parent.parent/'personal.zip',
                    root/'metadata'/'releases.json',root/'recovery'/'receipt.json']
        for f in neighbours:
            f.parent.mkdir(exist_ok=True,parents=True)
            f.write_bytes(b'owner')
        def check_neighbours():
            self.assertTrue(all(f.read_bytes()==b'owner' for f in neighbours))
        selection=st.cache_selection(root,models,board)
        self.assertEqual(list(selection),[dest.parent])
        self.assertIn('— 1',st.selection_summary(selection))
        other=self.disk.put(self.src,self.args[0],'24B157',*self.args[2:],'',hardware=self.board)
        self.assertEqual(len(st.cache_selection(root,models)),2)
        with self.assertRaises(OSError):
            st.remove_selection(root,models,selection)
        self.assertTrue(dest.is_dir() and other.is_dir())
        loose=dest.parent/'other.txt'
        loose.write_bytes(b'personal')
        with self.assertRaises(OSError):
            st.remove_selection(root,models,selection,board)
        self.assertTrue(dest.is_dir() and loose.is_file())
        loose.unlink()
        refresh=st.cache_selection(root,models,board)
        (dest/'carrier.plist').write_bytes(b'changed')
        with self.assertRaises(OSError):
            st.remove_selection(root,models,refresh,board)
        check_neighbours()
        self.assertFalse(st.manual_only(root))
        refresh=st.cache_selection(root,models,board)
        self.assertEqual(st.remove_selection(root,models,refresh,board),1)
        self.assertEqual(len(st.manual_only(root)),1)
        self.assertFalse(dest.exists())
        self.assertTrue(other.is_dir())
        self.assertEqual(st.remove_selection(root,models,st.cache_selection(root,models)),1)
        self.assertFalse(other.exists())
        self.assertEqual(len(st.manual_only(root)),2)
        meta=(root/'metadata'/'manual-only.json').read_bytes()
        self.assertFalse(any(value in meta for value in (b'iPhone',b'24B157',b'.bundle')))
        check_neighbours()

    def test_bulk_selection_excludes_unowned_payload_and_mismatched_metadata(self):
        import storage_safety as st
        dest=self.put()
        root=self.disk.root.resolve()
        models=[(self.args[0],self.board)]
        for item in (dest/'моя заметка.txt',dest/'signatures'/'other.zip',dest/'empty'):
            if item.name=='empty':item.mkdir()
            else:item.write_bytes(b'owner')
            with self.subTest(item=item.name),self.assertRaises(OSError):
                st.cache_selection(root,models)
            self.assertTrue(item.exists())
            item.rmdir() if item.is_dir() else item.unlink()
        meta=dest.parent/'metadata.json'
        original=meta.read_bytes()
        for payload in (b'{',json.dumps(dict(json.loads(original),build='99Z100')).encode()):
            meta.write_bytes(payload)
            with self.assertRaises(OSError):st.cache_selection(root,models)
        meta.write_bytes(original)
        unrelated=self.root/'owner.plist'
        os.link(dest/'carrier.plist',unrelated)
        with self.assertRaises(OSError):st.cache_selection(root,models)
        self.assertTrue(unrelated.is_file())
        unrelated.unlink()
        self.assertEqual(len(st.cache_selection(root,models)),1)
        locale=dest/'es_419.lproj'
        locale.mkdir()
        self.assertEqual(len(st.cache_selection(root,models)),1)
        (locale/'документ.txt').write_bytes(b'owner')
        with self.assertRaises(OSError):st.cache_selection(root,models)

    def test_cache_approval_binds_same_size_same_time_files(self):
        import storage_safety as st
        dest=self.put()
        root=self.disk.root.resolve()
        models=[(self.args[0],self.board)]
        original=st.cache_selection(root,models)
        old=dest/'carrier.plist'
        saved=old.stat()
        data=old.read_bytes().replace(b'First',b'Other')
        self.assertNotEqual(data,old.read_bytes())
        old.write_bytes(data)
        os.utime(old,ns=(saved.st_atime_ns,saved.st_mtime_ns))
        with self.assertRaises(OSError):st.remove_selection(root,models,original)
        self.assertEqual(old.read_bytes(),data)
        current=st.cache_selection(root,models)
        self.assertEqual(st.remove_selection(root,models,current),1)
        self.assertFalse(dest.exists())

    def test_clear_never_requests_a_phone_or_removes_model_contents(self):
        from gui_backend import Engine
        from carrier_cdn import paths
        from contextlib import nullcontext
        dest=self.put()
        root=self.disk.root.resolve()
        assert root.is_relative_to(self.root.resolve())
        personal=(root/self.args[0]/'отчёт.txt')
        personal.write_bytes(b'owner')
        self.enterContext(patch.object(paths,'cdn_cache_root',return_value=root))
        self.enterContext(patch.object(paths,'cdn_data_root',return_value=root))
        self.enterContext(patch.object(core,'device_operation_lock',return_value=nullcontext()))
        usb=self.enterContext(patch.object(core,'read_states',return_value=None))
        self.enterContext(patch.object(core,'log'))
        self.enterContext(patch.object(core,'print',create=True))
        self.enterContext(patch.dict(os.environ,dict(CARRIER_CDN_CACHE_ROOT='',CARRIER_CDN_METADATA_ROOT='',
                          CARRIER_CDN_INDEX_ROOT='',CARRIER_CDN_BUNDLE_ROOT='')))
        self.enterContext(patch.object(integration,'provider',return_value=Mock(cache=self.disk)))
        self.enterContext(patch.object(integration,'reset_provider'))
        gui=Engine.__new__(Engine)
        gui.core=core
        gui.device_models=lambda:[(self.args[0],self.board)]
        gui.ask=Mock(return_value=False)
        self.assertEqual(gui.clear_cache().status,'cancelled')
        self.assertTrue(dest.exists())
        gui.ask.return_value=True
        self.assertEqual(gui.clear_cache().status,'verified')
        self.assertEqual(gui.ask.call_count,2)
        self.assertFalse(dest.exists())
        self.assertTrue(personal.exists())
        self.assertEqual(personal.read_bytes(),b'owner')
        usb.assert_not_called()

    def test_gui_cache_confirmation_covers_every_removal(self):
        from gui_backend import Engine
        from carrier_cdn import paths
        from contextlib import nullcontext
        import storage_safety as st
        dest=self.put()
        root=self.disk.root.resolve()
        self.assertTrue(root.is_relative_to(self.root.resolve()))
        gui=Engine.__new__(Engine)
        gui.core=core
        gui.device_models=lambda:[(self.args[0],self.board)]
        gui.ask=Mock(return_value=False)
        target=dict(product=self.args[0],hardware=self.board,build=self.args[1],version='27.2.1')
        with (patch.object(paths,'cdn_cache_root',return_value=root),
              patch.object(core,'device_operation_lock',return_value=nullcontext()),
              patch.object(integration,'provider',return_value=Mock(cache=self.disk)),
              patch.object(integration,'reset_provider'),
              patch.dict(os.environ,dict(CARRIER_CDN_CACHE_ROOT='',CARRIER_CDN_METADATA_ROOT='',CARRIER_CDN_INDEX_ROOT=''))):
            self.assertEqual(gui.delete_cache_set(target).status,'cancelled')
            self.assertEqual(gui.ask.call_args.args[0],'DELETE_CACHE')
            self.assertEqual(gui.ask.call_args.kwargs['cache_target'],target)
            self.assertIn('iPhone 17 Pro',gui.ask.call_args.args[1])
            self.assertIn('Папок пакетов — 1',gui.ask.call_args.args[1])
            self.assertNotIn('можно будет скачать',gui.ask.call_args.args[1])
            self.assertIn('доступности',gui.ask.call_args.args[1])
            self.assertEqual(gui.clear_cache().status,'cancelled')
            self.assertEqual(gui.ask.call_args.args[0],'CLEAR')
            self.assertTrue(dest.exists())
            gui.ask.return_value=True
            self.assertEqual(gui.delete_cache_set(target).status,'verified')
            self.assertFalse(dest.exists())
            self.put()
            self.assertEqual(gui.clear_cache().status,'verified')
            self.assertFalse(dest.exists())
            self.assertEqual(gui.ask.call_count,4)
            self.put()
            gui.ask.return_value=False
            self.assertEqual(gui.clear_cache_after_prompt().status,'cancelled')
            self.assertEqual(gui.ask.call_count,5)
            self.assertTrue(dest.exists())
            gui.ask.return_value=True
            with patch.object(st,'remove_selection',side_effect=PermissionError('locked file')):
                for action in (gui.clear_cache,lambda:gui.delete_cache_set(target)):
                    result=action()
                    self.assertEqual(result.status,'changed')
                    self.assertNotIn(str(root),result.message)
                    self.assertIn('файл',result.message)
                    self.assertTrue(dest.exists())

    def selection_fixture(self):
        from contextlib import nullcontext
        from carrier_cdn import paths,index
        from cs_operations import Workspace
        from cs_packages import public_id
        from gui_backend import Engine
        dest=self.put()
        sibling=self.disk.put(self.src,self.args[0],'24B157',*self.args[2:],'',hardware=self.board)
        other=self.root/'second.bundle'
        import shutil
        shutil.copytree(self.src,other)
        second='com.apple.Other_test'
        (other/'Info.plist').write_bytes(plistlib.dumps(dict(CFBundleIdentifier=second,CFBundleVersion='73.0')))
        other=self.disk.put(other,*self.args[:3],'Other_test.bundle',second,'',hardware=self.board)
        root=self.disk.root.resolve()
        self.assertTrue(root.is_relative_to(self.root.resolve()))
        board=self.board
        t=dict(product=self.args[0],hardware=board,build=self.args[1],version='27.2.1')
        data=dict(format=1,device=t['product'],build=t['build'],hardware=board,ios=t['version'],
                  profiles={self.args[3]:dict(identifier=self.ident,version='73.0'),
                            'Other_test.bundle':dict(identifier=second,version='73.0')})
        manifest=root/'indexes'/'iPhone18,1_24B156_v53.json'
        manifest.parent.mkdir()
        manifest.write_text(json.dumps(data),encoding='utf-8')
        keys=[public_id(r) for r in index.profile_rows(data,t)]
        gui=Engine.__new__(Engine)
        gui.core=core
        gui.device_models=lambda:[(self.args[0],board)]
        self.enterContext(patch.object(paths,'cdn_cache_root',return_value=root))
        self.enterContext(patch.object(paths,'cdn_data_root',return_value=root))
        self.enterContext(patch.object(core,'device_operation_lock',return_value=nullcontext()))
        self.enterContext(patch.dict(os.environ,dict(CARRIER_CDN_CACHE_ROOT='',CARRIER_CDN_METADATA_ROOT='',
                          CARRIER_CDN_INDEX_ROOT='',CARRIER_CDN_BUNDLE_ROOT='')))
        wk=Workspace(files_only=True,engine=gui)
        req=Mock()
        req.ask.return_value=True
        def run(picks=None,**extra):
            return wk.execute('delete_profiles',dict(target=t,keys=keys if picks is None else picks,**extra),req)
        return dest,other,sibling,manifest,keys,req,run

    def test_single_profile_cancel_then_delete_never_touches_siblings(self):
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        guard=[self.root/'recovery'/'receipt.json',self.root/'Originals'/'sample.zip',
               self.root/'gui-settings.json',self.disk.root/'metadata'/'releases.json']
        for path in guard:
            path.parent.mkdir(exist_ok=True)
            path.write_bytes(b'owner')
        req.ask.return_value=False
        self.assertEqual(run([keys[0]])['status'],'cancelled')
        self.assertTrue(dest.exists() and other.exists())
        self.assertEqual(req.ask.call_args.args[0],'DELETE_PROFILES')
        self.assertIn('27.2.1 (24B156)',req.ask.call_args.args[1])
        self.assertEqual(req.ask.call_args.kwargs['profile_keys'],[keys[0]])
        self.assertEqual(req.ask.call_args.kwargs['cache_target']['build'],self.args[1])
        self.assertNotIn('можно будет скачать',req.ask.call_args.args[1])
        self.assertIn('доступности',req.ask.call_args.args[1])
        req.ask.return_value=True
        result=run([keys[0]])
        self.assertEqual(result['status'],'verified')
        self.assertEqual([(i['key'],i['state']) for i in result['items']],[(keys[0],'cloud')])
        self.assertFalse(dest.parent.exists())
        self.assertTrue(other.is_dir() and sibling.is_dir() and manifest.is_file())
        self.assertTrue(all(path.read_bytes()==b'owner' for path in guard))
        self.assertEqual(run([keys[0]])['status'],'changed')
        self.assertEqual(req.ask.call_count,2)
        self.assertTrue(self.put().is_dir())
        self.assertEqual(self.get(),dest)

    def test_exact_batch_and_nothing_else(self):
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        result=run(keys[::-1])
        self.assertEqual(result['status'],'verified')
        self.assertEqual([i['key'] for i in result['items']],keys[::-1])
        self.assertIn('2 профиля · ',req.ask.call_args.args[1])
        self.assertEqual(req.ask.call_count,1)
        self.assertFalse(dest.parent.exists() or other.parent.exists())
        self.assertTrue(sibling.exists() and manifest.exists())

    def test_no_fallback_to_clearing_or_network(self):
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        for picks in ([],['0'*32],[keys[0],keys[0]],['../x'],[''],[None],[keys[0],'/'],keys[0]):
            with self.subTest(picks=picks),self.assertRaises(core.BuildError):run(picks)
        with self.assertRaises(core.BuildError):run(keys,all=True)
        with patch.dict(os.environ,{'CARRIER_CDN_INDEX_ROOT':str(self.root)}),self.assertRaises(core.BuildError):
            run(keys)
        manifest.unlink()
        with patch('carrier_cdn.ipsw.fetch_index',side_effect=AssertionError('network')),self.assertRaises(core.BuildError):
            run(keys)
        req.ask.assert_not_called()
        self.assertTrue(dest.exists() and other.exists() and sibling.exists())

    def test_recheck_all_before_first_removal(self):
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        def change(*a,**kw):
            (other/'carrier.plist').write_bytes(b'changed during prompt')
            return True
        req.ask.side_effect=change
        result=run()
        self.assertEqual(result['status'],'changed')
        self.assertEqual([(i['key'],i['state']) for i in result['items']],[(keys[1],'error')])
        self.assertTrue(dest.exists() and other.exists() and sibling.exists())
        self.assertEqual(req.ask.call_count,1)

    def test_unrelated_files_and_redirects_block_target_only(self):
        import storage_safety as st
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        stranger=dest.parent/'личный файл.txt'
        stranger.write_bytes(b'personal')
        self.assertEqual(run()['status'],'changed')
        req.ask.assert_not_called()
        self.assertTrue(dest.exists() and other.exists())
        stranger.unlink()
        check=st.redirected
        with patch.object(st,'redirected',side_effect=lambda x:x==dest.parent or check(x)):
            self.assertEqual(run()['status'],'changed')
            req.ask.assert_not_called()
        self.assertTrue(dest.exists() and other.exists() and sibling.exists())

    def test_late_files_and_late_replacements_are_not_removed(self):
        import storage_safety as st
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        root=self.disk.root.resolve()
        read=st._entry_identity
        for folder,relative in [(dest,'мой файл.txt'),(other,'signatures/common.plist')]:
            board=folder.parents[2]
            approved=st.profile_selection(root,board,[folder.parent])
            observed=[]
            path=folder/relative
            def after_scan(target,entry):
                result=read(target,entry)
                observed.append(entry)
                if len(observed)==2:path.write_bytes(b'changed after confirmation')
                return result
            with self.subTest(relative=relative),patch.object(st,'_entry_identity',side_effect=after_scan):
                with self.assertRaises(OSError):st.remove_profiles(root,board,approved)
                self.assertEqual(path.read_bytes(),b'changed after confirmation')
                self.assertTrue((folder.parent/'metadata.json').is_file())
        self.assertTrue(sibling.exists() and manifest.exists())

    @unittest.skipUnless(os.name=='nt','Windows file sharing')
    def test_busy_or_read_only_final_file_prevents_the_entire_batch(self):
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        def contents():
            return {f:f.read_bytes() for root in (dest.parent,other.parent,sibling.parent)
                    for f in root.rglob('*') if f.is_file()}
        signed=contents()
        last=other.parent/'metadata.json'
        with last.open('rb') as reader:
            result=run()
            self.assertEqual(result['status'],'changed')
            self.assertEqual(reader.read(),signed[last])
            self.assertEqual(contents(),signed)
        import stat
        last.chmod(stat.S_IREAD)
        try:
            result=run()
            self.assertEqual(result['status'],'changed')
            self.assertEqual(contents(),signed)
            self.assertTrue(last.stat().st_file_attributes & stat.FILE_ATTRIBUTE_READONLY)
        finally:
            last.chmod(stat.S_IWRITE)
        self.assertEqual(run()['status'],'verified')
        self.assertTrue(sibling.exists() and manifest.exists())

    def test_interrupted_removal_reports_only_missing_rows(self):
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        original=Path.unlink
        def block(path):
            if path.is_relative_to(other):raise PermissionError('busy')
            return original(path)
        with patch.object(Path,'unlink',block):
            result=run()
        self.assertIn('1 из 2',result['message'])
        self.assertIn('Проверьте кеш',result['message'])
        self.assertEqual(result['status'],'changed')
        self.assertEqual([(i['key'],i['state']) for i in result['items']],[(keys[0],'cloud')])
        self.assertFalse(dest.exists())
        self.assertTrue(other.exists() and sibling.exists())

    def test_policy_failure_during_partial_removal_counts_only_complete_entries(self):
        import storage_safety as st
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        original=Path.unlink
        def block(path):
            if path.is_relative_to(other):raise PermissionError('busy')
            return original(path)
        with patch.object(Path,'unlink',block),patch.object(st,'remember_manual',side_effect=OSError('private-file')):
            result=run()
        self.assertFalse(dest.exists())
        self.assertTrue(other.is_dir() and sibling.is_dir())
        self.assertEqual(result['status'],'changed')
        self.assertIn('1 из 2',result['message'])
        self.assertIn('автозагруз',result['message'])
        self.assertNotIn('private-file',result['message'])
        self.assertEqual([(i['key'],i['state']) for i in result['items']],[(keys[0],'cloud')])

    def test_policy_failure_after_complete_removal_never_requests_another_delete(self):
        import storage_safety as st
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        with patch.object(st,'remember_manual',side_effect=OSError('private-file')):
            result=run()
        self.assertFalse(dest.exists() or other.exists())
        self.assertTrue(sibling.is_dir() and manifest.is_file())
        self.assertEqual(result['status'],'changed')
        self.assertIn('2 из 2',result['message'])
        self.assertIn('автозагруз',result['message'])
        self.assertNotIn('private-file',result['message'])
        self.assertCountEqual([row['key'] for row in result['items']],keys)

    def test_storage_batch_counts_complete_copies_on_late_io_failure(self):
        import storage_safety as st
        from gui_backend import Engine
        from types import SimpleNamespace
        dest,other,sibling,manifest,keys,req,run=self.selection_fixture()
        root=self.disk.root.resolve()
        models=[(self.args[0],self.board)]
        folder=dest.parents[2]
        pairs=st.cache_selection(root,models,folder)
        self.assertEqual(len(pairs),2)
        prepare=SimpleNamespace(core=core,device_models=lambda:models)
        actual=st._remove_recorded
        def partial(item,stamp):
            if item==list(pairs)[1]:raise OSError('private-file')
            actual(item,stamp)
        with patch.object(st,'_remove_recorded',partial):
            result=Engine._remove_local_packages(prepare,root,pairs,folder)
        self.assertEqual(result.status,'changed')
        self.assertIn('1 из 2',result.message)
        self.assertNotIn('private-file',result.message)
        self.assertTrue(sibling.is_dir() and manifest.is_file())
        self.assertEqual(len(st.manual_only(root)),1)

    def test_repair_keeps_unrelated_files_out_of_the_active_directory(self):
        from carrier_cdn.download_retry import firmware_download
        dest=self.put()
        extra=dest/'signatures'/'новое.txt'
        extra.write_bytes(b'owner')
        (dest/'carrier.plist').write_bytes(b'damaged')
        notices=[]
        with firmware_download(lambda:False,notices.append):
            self.assertEqual(self.put(),dest)
        self.assertEqual(self.get(),dest)
        self.assertFalse(extra.exists())
        kept=list(dest.parent.parent.glob('.previous-*'))
        self.assertEqual(len(kept),1)
        self.assertEqual((kept[0]/dest.name/'signatures'/extra.name).read_bytes(),b'owner')
        self.assertIn('сохранена отдельно',' '.join(notices))
        self.assertNotIn(str(self.root),' '.join(notices))
        (dest/'carrier.plist').write_bytes(b'damaged')
        self.assertEqual(self.put(),dest)
        self.assertEqual(list(dest.parent.parent.glob('.previous-*')),kept)

    def test_invalidate_never_sweeps_unrecognized_entries(self):
        dest=self.put()
        extra=dest.parent/'мои данные.txt'
        extra.write_bytes(b'owner')
        self.assertFalse(self.disk.invalidate(*self.args[:4],hardware=self.board))
        self.assertEqual(extra.read_bytes(),b'owner')
        extra.unlink()
        (dest/'carrier.plist').write_bytes(b'bad')
        self.assertTrue(self.disk.invalidate(*self.args[:4],hardware=self.board))
        self.assertFalse(dest.exists())

    def test_hash_and_verifier_see_same_bytes_once(self):
        dest=self.put()
        self.verify.reset_mock()
        old=Path.open
        reads=[]
        def seen(path,*args,**kw):
            if path.is_relative_to(dest):
                reads.append(path.relative_to(dest).as_posix())
            return old(path,*args,**kw)
        with patch.object(Path,'open',seen):
            self.assertEqual(self.get(),dest)
        self.assertCountEqual(reads,['Info.plist','carrier.plist','signatures/common.plist'])
        self.verify.assert_called_once()
        self.assertEqual(set(reads),set(self.verify.call_args.args[0]))
        (dest/'carrier.plist').write_bytes(b'changed after first check')
        with self.assertRaises(IntegrityError):
            self.get()
        self.verify.assert_called_once()

    def test_signature_and_hash_are_both_required(self):
        self.put()
        self.verify.side_effect=ValueError('bad signature')
        with self.assertRaises(SignatureError):
            self.get()

    def test_limits_apply_while_reading(self):
        with patch.object(cache,'MAX_TOTAL',20),self.assertRaises(DynamicError):
            cache._files(self.src,collect={})
        with patch.object(cache,'MAX_FILES',1),self.assertRaises(DynamicError):
            cache._files(self.src,collect={})

    def test_finder_and_windows_metadata_excluded_only_from_payload(self):
        (self.src/'.DS_Store').write_bytes(b'metadata')
        dest=self.put()
        self.get()
        self.assertNotIn('.DS_Store',self.verify.call_args.args[0])
        (dest/'.DS_Store').write_bytes(b'different')
        with self.assertRaises(IntegrityError):
            self.get()


    def test_only_current_verified_bytes_feed_the_board_view(self):
        (self.src/'overrides_V53_V54.plist').write_bytes(plistlib.dumps({'Label':'Board'}))
        (self.src/'signatures/overrides_V53_V54.plist').write_bytes(b'test fixture')
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        device,build,version,bundle,ident=self.args
        key='cdn/test'
        item=dict(path=key,identifier=ident,cdn=dict(device=device,build=build,version=version,
                                                    hardware=self.board,bundle=bundle))
        prov._rows[key]=item
        self.addCleanup(core.bundle_settings.cache_clear)
        core.bundle_settings.cache_clear()
        with patch.object(integration,'_PROVIDER',prov),prov.display_snapshot([item]) as rows:
            self.assertIs(next(rows),item)
            self.assertEqual(prov.cached_bundle(key),dest)
            (dest/'carrier.plist').write_bytes(plistlib.dumps({'Label':'Changed'}))
            self.assertEqual(core.bundle_settings(key,'V53')['Label'],'Board')
            self.assertEqual(core.bundle_settings(key,'V57')['Label'],'First')
            self.assertNotIn('signatures/common.plist',provider.displayed_plists(key,dest))
            self.assertIsNone(provider.displayed_plists(key,self.src))
            prov._rows[key]=item.copy()
            self.assertIsNone(provider.displayed_plists(key,dest))
        self.assertIsNone(provider.displayed_plists(key,dest))
        with self.assertRaises(IntegrityError):
            prov.cached_bundle(key,strict=True)

    def display_item(self, prov):
        device,build,version,bundle,ident=self.args
        item=dict(path='cdn/verified-test',identifier=ident,version=version,label='Test',
                  cdn=dict(device=device,build=build,version=version,ios_version='27.2.1',
                           hardware=self.board,bundle=bundle))
        prov._rows[item['path']]=item
        return item

    def test_batch_receipt_is_local_and_single_use(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        key=item['path']
        self.verify.reset_mock()
        with prov.display_snapshot():
            self.assertEqual(prov.transfer_for_display(item),dest)
            self.assertEqual(prov.cached_bundle(key,strict=True),dest)
            data=provider.displayed_plists(key,dest)
            self.assertEqual(set(data),{'carrier.plist'})
            self.assertEqual(plistlib.loads(data['carrier.plist'])['Label'],'First')
            self.assertEqual(self.verify.call_count,1)
        self.assertIsNone(provider.displayed_plists(key,dest))
        self.assertEqual(prov.cached_bundle(key,strict=True),dest)
        self.assertEqual(self.verify.call_count,2)

    def test_display_receipt_never_authorizes_prepare(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        with prov.display_snapshot():
            prov.transfer_for_display(item)
            (dest/'carrier.plist').write_bytes(b'changed after progress')
            # The preview can still show the exact immutable prior bytes. A
            # device operation or final check has to reopen the actual files.
            self.assertEqual(prov.cached_bundle(item['path'],strict=True),dest)
            with self.assertRaises(IntegrityError):
                prov.materialize(item)
        with self.assertRaises(IntegrityError):
            prov.cached_bundle(item['path'],strict=True)

    def test_same_object_cannot_reuse_old_settings_after_edit(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        for parallel in (True,False):
            for field in ('identifier','hardware','version','build','device','bundle'):
                with self.subTest(field=field,parallel=parallel):
                    item=self.display_item(prov)
                    key=item['path']
                    with prov.display_snapshot([item]+[{}]*63 if parallel else [item]) as rows:
                        self.assertIs(next(rows),item)
                        self.assertEqual(prov.cached_bundle(key,strict=True),dest)
                        self.assertTrue(provider.displayed_plists(key,dest))
                        target=item if field=='identifier' else item['cdn']
                        target[field]={'identifier':'com.apple.Other','hardware':'V58','version':'71.0',
                                       'build':'24C69','device':'iPhone18,2','bundle':'Other.bundle'}[field]
                        self.assertIsNone(provider.displayed_plists(key,dest))
                        self.assertIsNone(prov.cached_bundle(key))

    def test_receipt_rechecks_the_visible_firmware_and_selection(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        for field,new in [('key','cdn-other'),('ios','27.3'),('build','24C69')]:
            for count in (1,64):
                with self.subTest(field=field,count=count):
                    row=self.display_item(prov)
                    cdn=row['cdn']
                    cdn.update(index_ios='27.2.1')
                    path=provider.index_module._virtual_path(cdn,cdn['bundle'],cdn['version'])
                    row.update(path=path,key=provider.index_module._selection_key(path),
                               ios=cdn['index_ios'],build=cdn['build'])
                    prov._rows[path]=row
                    with prov.display_snapshot([row]+[{}]*(count-1),single_pass=True) as rows:
                        self.assertIs(next(rows),row)
                        self.assertEqual(prov.cached_bundle(path,strict=True),dest)
                        self.assertTrue(provider.displayed_plists(path,dest))
                        old=row[field]
                        row[field]=new
                        self.assertIsNone(provider.displayed_plists(path,dest))
                        self.assertIsNone(prov.cached_bundle(path))
                        with self.assertRaises(DynamicError):
                            prov.cached_bundle(path,strict=True)
                        row[field]=old
                        self.assertEqual(prov.cached_bundle(path,strict=True),dest)

    def test_batch_receipt_not_reused_by_another_row(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        key=item['path']
        with prov.display_snapshot():
            prov.transfer_for_display(item)
            prov._rows[key]=dict(item)
            self.assertIsNone(provider.displayed_plists(key,dest))
            (dest/'Info.plist').unlink()
            with self.assertRaises(IntegrityError):
                prov.cached_bundle(key,strict=True)

    def test_scope_and_provider_isolation(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        second=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        other=self.display_item(second)
        with prov.display_snapshot():
            second.transfer_for_display(other)
            self.assertIsNone(provider.displayed_plists(item['path'],dest))
            prov.transfer_for_display(item)
            self.assertIsNotNone(provider.displayed_plists(item['path'],dest))
            with second.display_snapshot():
                self.assertIsNone(provider.displayed_plists(item['path'],dest))
            self.assertIsNotNone(provider.displayed_plists(item['path'],dest))
        self.assertIsNone(provider.displayed_plists(item['path'],dest))

    def test_failed_validation_never_creates_receipt(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        with prov.display_snapshot():
            self.verify.side_effect=ValueError('bad test input')
            with self.assertRaises(SignatureError):
                prov.transfer_for_display(item)
            self.assertIsNone(provider.displayed_plists(item['path'],dest))

    def test_parallel_preview_verified_once_then_read_back_again(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        rows=[dict(item,path='cdn/batch/'+str(i)) for i in range(72)]
        for row in rows:
            prov._rows[row['path']]=row
        self.verify.reset_mock()
        with prov.display_snapshot(rows,single_pass=True) as ready:
            for i,row in enumerate(ready):
                self.assertIs(row,rows[i])
                self.assertEqual(prov.transfer_for_display(row),dest)
                self.assertEqual(prov.cached_bundle(row['path'],strict=True),dest)
        self.assertEqual(self.verify.call_count,len(rows))
        (dest/'carrier.plist').write_bytes(b'changed between passes')
        with self.assertRaises(IntegrityError):
            prov.materialize(item)
        with prov.display_snapshot(rows,single_pass=True,include_settings=False) as fresh:
            for row in fresh:
                with self.assertRaises(IntegrityError):
                    prov.cached_bundle(row['path'],strict=True)

    def test_parallel_preview_expires_after_one_row(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        with prov.display_snapshot([item]+[{} for _ in range(63)],single_pass=True) as ready:
            row=next(ready)
            self.assertEqual(prov.transfer_for_display(row),dest)
            (dest/'Info.plist').unlink()
            with self.assertRaises(IntegrityError):
                prov.transfer_for_display(row)
        self.assertIsNone(provider._inventory.get())

    def test_parallel_preview_cannot_cross_identity_or_board(self):
        self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        for key in ('identifier','hardware','version'):
            with self.subTest(key=key):
                row=dict(item,cdn=dict(item['cdn']))
                prov._rows[row['path']]=row
                with prov.display_snapshot([row]+[{} for _ in range(63)],single_pass=True) as ready:
                    self.assertIs(next(ready),row)
                    container=row if key=='identifier' else row['cdn']
                    container[key]='V58' if key=='hardware' else '72.5'
                    with self.assertRaises(DynamicError):
                        prov.transfer_for_display(row)

    def test_independent_parallel_readback_preserves_order(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        rows=[dict(item,path='cdn/check/'+str(i)) for i in range(70)]
        for row in rows:
            prov._rows[row['path']]=row
        self.verify.reset_mock()
        with prov.display_snapshot(rows,include_settings=False) as verified:
            for i,row in enumerate(verified):
                self.assertIs(row,rows[i])
                self.assertEqual(prov.cached_bundle(row['path'],strict=True),dest)
                self.assertIsNone(provider.displayed_plists(row['path'],dest))
        self.assertEqual(self.verify.call_count,len(rows))
        self.assertIsNone(provider._inventory.get())

    def test_independent_readback_detects_damage_before_pass(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        with prov.display_snapshot():
            prov.transfer_for_display(item)
        (dest/'Info.plist').write_bytes(b'changed before final batch')
        with prov.display_snapshot([item]*64,include_settings=False) as verified:
            for row in verified:
                with self.assertRaises(IntegrityError):
                    prov.cached_bundle(row['path'],strict=True)
        self.assertIsNone(provider._inventory.get())

    def test_early_close_clears_batch_receipts(self):
        dest=self.put()
        prov=provider.DynamicProvider(cache_root=self.disk.root,offline=True)
        item=self.display_item(prov)
        with self.assertRaisesRegex(RuntimeError,'interrupted'):
            with prov.display_snapshot([item]*64) as verified:
                self.assertIs(next(verified),item)
                self.assertIsNotNone(provider.displayed_plists(item['path'],dest))
                raise RuntimeError('interrupted')
        self.assertIsNone(provider._inventory.get())
        self.assertIsNone(provider.displayed_plists(item['path'],dest))

    def test_windows_path_checks_do_not_remember_ancestors(self):
        import storage_safety as st
        from types import SimpleNamespace
        if os.name!='nt':
            self.skipTest('Windows')
        folder=Path(self.root)
        def info(tag):
            return SimpleNamespace(st_mode=0o040755,st_reparse_tag=tag)
        with patch.object(os,'lstat',side_effect=[info(0),info(0xA0000003),info(0xA000000C),info(0),FileNotFoundError(),PermissionError()]) as stat:
            self.assertFalse(st.redirected(folder))
            self.assertTrue(st.redirected(folder))
            self.assertTrue(st.redirected(folder))
            self.assertFalse(st.redirected(folder))
            self.assertFalse(st.redirected(folder))
            with self.assertRaises(PermissionError):
                st.redirected(folder)
            self.assertEqual(stat.call_count,6)

    def test_recent_parameters_are_shared_but_old_rows_are_released(self):
        # The GUI reuses the same row for two SIM cards. It never needs a
        # complete parsed catalogue after delivering the table.
        core.bundle_settings.cache_clear()
        self.addCleanup(core.bundle_settings.cache_clear)
        with patch.object(core,'bundle_path',return_value=self.src) as lookup:
            for i in range(90):
                key=f'example-{i}.bundle'
                raw, evidence=core.profile_snapshot(key,'V53')
                self.assertEqual(raw['Label'],'First')
                self.assertIs(core.bundle_settings(key,'V53'),raw)
                self.assertIsNot(core.bundle_settings(key,'V57'),raw)
            self.assertEqual(lookup.call_count,180)
            self.assertLessEqual(core.profile_snapshot.cache_info().currsize,32)
            (self.src/'carrier.plist').write_bytes(plistlib.dumps({'Label':'Again'}))
            self.assertEqual(core.bundle_settings('example-0.bundle','V53')['Label'],'Again')
            self.assertEqual(lookup.call_count,181)
            core.bundle_settings.cache_clear()
            self.assertEqual(core.bundle_settings('example-89.bundle','V53')['Label'],'Again')

    def test_display_budget(self):
        display=provider._Display()
        display.remaining=12
        display.remember('a',{},self.src,{'carrier.plist':b'confirmed'},provider._display_identity({}))
        display.remember('b',{},self.src,{'carrier.plist':b'too big'},provider._display_identity({}))
        self.assertEqual(display.remaining,3)
        self.assertEqual(display.items['b'][2],{})

    def test_incomplete_listing_never_publishes_a_package(self):
        dest=self.put()
        denied=dest/'unreadable'
        denied.mkdir()
        original=os.scandir
        def list_files(path):
            if Path(path)==denied:
                raise PermissionError('simulated unreadable directory')
            return original(path)
        with patch.object(os,'scandir',list_files),self.assertRaises(PermissionError):
            self.get()

    def test_nested_inventory_is_bounded_and_preserves_relative_paths(self):
        extra=self.src/'en.lproj'
        extra.mkdir()
        (extra/'note').write_bytes(b'resource')
        files={}
        recorded=cache._files(self.src,collect=files)
        self.assertIn(str(Path('en.lproj/note')),recorded)
        self.assertEqual(files['en.lproj/note'],b'resource')
        with patch.object(cache,'MAX_FILES',1),self.assertRaises(DynamicError):
            list(cache._regular_files(self.src))

    def test_same_size_boundary_for_loaded_cached_and_recovery_files(self):
        from carrier_semantics import bundle_digest
        import shutil
        first=self.src/'extra'
        other=self.src/'second'
        readers=[apple.read_bundle,cache._files,bundle_digest]
        for case in ('one','sum','depth','link'):
            if case in ('one','sum'):
                with first.open('wb') as h:h.truncate(cache.MAX_FILE+(case=='one'))
                if case=='sum':
                    with other.open('wb') as h:h.truncate(cache.MAX_FILE)
            elif case=='depth':
                directory=first.joinpath(*['d']*16)
                directory.mkdir(parents=True)
                (directory/'extension').write_bytes(b'data')
            elif case=='link':os.link(self.src/'carrier.plist',first)
            for fn in readers:
                with self.subTest(case=case,reader=fn.__name__):
                    with self.assertRaises((OSError,ValueError,DynamicError)):
                        fn(self.src)
            if first.is_dir():shutil.rmtree(first)
            else:first.unlink()
            other.unlink(missing_ok=True)
        with first.open('wb') as h:h.truncate(cache.MAX_FILE)
        files,_=apple.read_bundle(self.src)
        self.assertEqual(len(files['extra']),cache.MAX_FILE)
        self.assertEqual(len(cache._files(self.src)),4)
        self.assertEqual(len(bundle_digest(self.src)),64)

class ReadbackTotals(unittest.TestCase):
    def simulate(self, missing, fetched):
        import contextlib
        import cs_packages as packs
        source=Mock(fetcher=Mock())
        source.display_snapshot.side_effect=contextlib.nullcontext
        source.profiles.return_value=[dict(label=k, key=k*32) for k in ('a','b','c')]
        def materialize(item):
            if item['label'] in fetched:
                source.fetcher()
        source.materialize.side_effect=materialize
        client=Mock()
        client.cache_status.side_effect=lambda row:'Ошибка проверки' if row['label'] in missing else 'Проверен'
        req=Mock(amount=48)
        req.stopped.return_value=False
        with (patch.object(packs.integration,'provider',return_value=source),
              patch.object(packs,'public_id',side_effect=lambda row:row['key']),
              patch.object(packs,'batch_bundle_fetcher',return_value=contextlib.nullcontext()),
              patch.object(packs.core,'device_operation_lock',return_value=contextlib.nullcontext()),
              patch.object(packs,'single_status',side_effect=lambda engine,t,row:dict(key=row['key']))):
            return packs.download(client,{},dict(mode='all',keys=[]),req)

    def test_explicit_download_stops_during_listing_and_keeps_completed_rows(self):
        import contextlib,io
        from carrier_cdn import http
        from carrier_cdn.download_retry import check_read
        import cs_packages as packs
        for offset in range(3):
            with self.subTest(finished=offset):
                source=Mock(fetcher=Mock())
                source.display_snapshot.side_effect=contextlib.nullcontext
                rows=[dict(label=k,key=k*32) for k in ('a','b','c')]
                source.profiles.return_value=rows
                class Parts(io.BytesIO):
                    def read1(self,limit):
                        return super().read(min(limit,3))
                stream=Parts(b'{"firmwares":[]}')
                stream.headers={}
                saved=[]
                def materialize(item):
                    if item==rows[offset]:
                        http._bounded_response(stream,100,'Apple catalog',allow_gzip=True)
                    saved.append(item)
                source.materialize.side_effect=materialize
                client=Mock()
                def checked(row):
                    # Only network reads may break mid-package. Verification
                    # of already committed rows must finish after Stop.
                    check_read()
                    return 'Проверен'
                client.cache_status.side_effect=checked
                req=Mock(amount=48)
                req.stopped.side_effect=lambda:stream.tell()>=3
                with (patch.object(packs.integration,'provider',return_value=source),
                      patch.object(packs,'public_id',side_effect=lambda row:row['key']),
                      patch.object(packs,'batch_bundle_fetcher',return_value=contextlib.nullcontext()),
                      patch.object(packs.core,'device_operation_lock',return_value=contextlib.nullcontext()),
                      patch.object(packs,'single_status',side_effect=lambda engine,t,row:dict(key=row['key']))):
                    result=packs.download(client,{},dict(mode='all',keys=[]),req)
                self.assertEqual((stream.tell(),saved),(3,rows[:offset]))
                self.assertEqual(('cancelled',[],offset,offset),
                                 (result['status'],result['issues'],result['saved'],client.cache_status.call_count))
                self.assertEqual(result['items'],[dict(key=r['key']) for r in rows[:offset]])

    def test_only_final_verified_files_are_counted(self):
        for missing in ('', 'a', 'b', 'ac', 'abc'):
            with self.subTest(missing=missing):
                result=self.simulate(missing,'ac')
                self.assertEqual(result['saved'],3-len(missing))
                self.assertEqual(result['fetched'],len(set('ac')-set(missing)))
                self.assertEqual(result['existing'],int('b' not in missing))
                self.assertEqual(result['existing']+result['fetched'],result['saved'])
                self.assertEqual(result['status'],'failed' if missing else 'verified')
                self.assertTrue(all(i['kind']=='readback' for i in result['issues']))


class ProjectRelease(unittest.TestCase):
    def setUp(self):
        import io
        from carrier_cdn import probe
        self.probe=probe
        self.enterContext(patch.object(probe, '_last_update', None))
        self.enterContext(patch.dict(os.environ, {'CARRIER_CDN_OFFLINE':'0'}))
        self.open=self.enterContext(patch.object(probe.urllib.request, 'build_opener')).return_value.open
        def serve():
            data=io.BytesIO(json.dumps(self.post).encode())
            data.headers={}
            return data
        self.open.side_effect=lambda *a, **k:serve()
        self.api='https://api.github.com/repos/Joska123d/CarrierPrism/releases/'
        self.asset=dict(name='CarrierPrism-8.10.2-Portable-Windows-x64.zip',state='uploaded',size=123,
                        id=19,url=self.api+'assets/19')
        self.post=dict(prerelease=False, draft=False, tag_name='v8.10.2', published_at='2026-01-01T10:00:00Z',
                       assets=[self.asset],body='Untrusted release notes',id=7,url=self.api+'7')

    def test_release_and_file_must_belong_to_the_expected_project(self):
        project='https://github.com/Joska123d/CarrierPrism/releases/'
        data=dict(self.asset,digest='sha256:'+'cd'*32,
                  browser_download_url=project+'download/v8.10.2/'+self.asset['name'])
        post=dict(self.post,html_url=project+'tag/v8.10.2',assets=[data])
        self.post=post
        self.assertEqual(self.probe.check_app_release()['state'],'ready')
        for field,value in [('url',self.api+'8'),('url',self.api.replace('Joska123d','Test')+'7'),
                ('id',True),('id',None),('html_url',project+'tag/v8.10.1'),
                ('published_at','2026-01-01x19:30:00Z')]:
            self.post=dict(post,**{field:value})
            with self.subTest(field=field,value=value):
                self.assertEqual(self.probe.check_app_release()['state'],'unavailable')
        for field,value in [('url',self.api+'assets/20'),('id',0),('id',True),
                ('browser_download_url','https://invalid.example/download.exe'),
                ('browser_download_url',data['browser_download_url']+'?other'),
                ('browser_download_url',data['browser_download_url'].replace('v8.10.2','v8.9.9'))]:
            self.post=dict(post,assets=[dict(data,**{field:value})])
            with self.subTest(field=field,value=value):
                self.assertEqual(self.probe.check_app_release()['state'],'unavailable')

    def test_valid_release_json_in_a_partial_or_ambiguous_response_is_not_a_release(self):
        import io
        payload=json.dumps(self.post).encode()
        for status,headers in [(206,{}),(200,{'Content-Range':'bytes 0-99/1000'}),
                (200,{'Transfer-Encoding':'chunked','Content-Length':str(len(payload))})]:
            with self.subTest(status=status,headers=headers):
                stream=io.BytesIO(payload)
                stream.status=status
                stream.headers=headers
                self.open.side_effect=lambda *a,**kw:stream
                self.assertEqual(self.probe.check_app_release()['state'],'unavailable')
                self.assertTrue(stream.closed)

    def test_cancelled_metadata_body_is_not_a_failed_update(self):
        import io
        from carrier_cdn.download_retry import ReadStopped,firmware_download
        class ShortReads(io.BytesIO):
            def read1(self,limit):
                return super().read1(min(limit,4))
        stream=ShortReads(json.dumps(self.post).encode())
        stream.headers={}
        self.open.side_effect=lambda *a,**kw:stream
        with firmware_download(lambda:stream.tell()>=8,self.fail),self.assertRaises(ReadStopped):
            self.probe.check_app_release()
        self.assertTrue(stream.closed)
        self.assertIsNone(self.probe._last_update)

    def test_profile_status_never_requests_an_app_update(self):
        for state in ('format','unconfirmed'):
            self.probe._last_update=None
            self.assertEqual(self.probe._status(state)['release'],'')
            info=dict(state='ready',version='8.10.2')
            with patch.object(self.probe.time,'monotonic',return_value=7200):
                self.probe._last_update=(3600,info)
                self.assertEqual(self.probe._status(state)['release'],'')
                self.probe._last_update=(7199,info)
                self.assertEqual(self.probe._status(state)['release'],'8.10.2')
                with patch.object(self.probe,'network_disabled',return_value=True):
                    self.assertEqual(self.probe._status(state)['release'],'')
        self.open.assert_not_called()

    def test_only_public_version_ever_returned(self):
        import cs_operations as op
        w=op.Workspace(files_only=True,engine=Mock())
        req=Mock()
        req.stopped.return_value=True
        with self.assertRaises(op.ReadStopped):
            w.execute('app_release',{},req)
        self.open.assert_not_called()
        req.stopped.return_value=False
        data=w.execute('app_release',{'token':'not-for-publication'},req)
        self.assertEqual(data,dict(state='ready',version='8.10.2'))
        data.clear()
        req,=self.open.call_args.args
        self.assertEqual(req.full_url,'https://api.github.com/repos/Joska123d/CarrierPrism/releases/latest')
        self.assertIsNone(req.data)
        self.assertEqual(set(k.lower() for k in req.headers),{'accept','user-agent'})
        self.assertEqual(self.probe._version_hint(),'8.10.2')
        self.assertEqual(self.open.call_count,1)
        self.probe.check_app_release()
        self.assertEqual(self.open.call_count,2)

    def test_rate_limit_is_not_a_missing_release_or_an_hour_long_outage(self):
        from urllib.error import HTTPError
        from email.message import Message
        import io
        clock=[1800000000]
        self.enterContext(patch.object(self.probe.time,'time',side_effect=lambda:clock[0]))
        for code,fields,wait in [
                (403,{'X-RateLimit-Remaining':'0','X-RateLimit-Reset':'1800000042'},42),
                (403,{'retry-after':'120'},120),
                (429,{'Retry-After':'12','x-ratelimit-remaining':'0','x-ratelimit-reset':'1800000042'},42),
                (429,{},60),(429,{'Retry-After':'-7'},60),(429,{'Retry-After':'8'*9000},60),
                (403,{'x-ratelimit-remaining':'12'},0),(404,{'Retry-After':'60'},0)]:
            with self.subTest(code=code,wait=wait):
                clock[0]=1800000000
                headers=Message()
                for k,v in fields.items():headers[k]=v
                failure=io.BytesIO(b'private diagnostic must not be copied')
                self.open.reset_mock()
                self.open.side_effect=HTTPError('https://api.github.com',code,'test',headers,failure)
                self.probe._last_update=None
                got=self.probe.check_app_release()
                expected=dict(state='limited',version='',retryAt=clock[0]+wait) if wait else dict(state='unavailable',version='')
                self.assertEqual(got,expected)
                self.assertTrue(failure.closed)
                if wait:
                    clock[0]+=wait-1
                    self.assertEqual(self.probe.check_app_release(),expected)
                    self.assertEqual(self.probe._version_hint(),'')
                    self.assertEqual(self.open.call_count,1)
                    self.open.side_effect=TimeoutError()
                    clock[0]+=1
                    self.assertEqual(self.probe.check_app_release(fresh=False)['state'],'unavailable')
                    self.assertEqual(self.open.call_count,2)

    def test_wait_for_a_server_supplied_http_date_without_leaking_it(self):
        from email.message import Message
        from email.utils import formatdate
        now=1800000000
        date=lambda delay:formatdate(now+delay,usegmt=True)
        with patch.object(self.probe.time,'time',return_value=now):
            for code,raw,reset,seconds in (
                (429,date(122),0,122),(403,date(122),0,122),
                (429,date(84),200,200),(429,date(180),67,180),
                (429,date(-21),0,60),(429,date(86401),0,60),
                (429,date(123)+' copy',0,60),(429,date(123).replace('GMT','PST'),0,60),
                (429,'a'*9000,0,60),(404,date(122),0,0),(403,'private',0,0)):
                msg=Message()
                msg['Retry-After']=raw
                if reset:
                    msg['X-RateLimit-Remaining']='0'
                    msg['X-RateLimit-Reset']=str(now+reset)
                expected=(dict(state='limited',version='',retryAt=now+seconds)
                          if seconds else dict(state='unavailable',version=''))
                self.assertEqual(self.probe._release_failure(code,msg),expected)

    def test_incomplete_upload_is_not_an_update(self):
        for attr in [dict(state='new'),dict(size=0),dict(size=True),dict(name='other.zip')]:
            with self.subTest(**attr):
                self.post['assets']=[dict(self.asset,**attr)]
                self.assertEqual(self.probe.check_app_release()['state'],'pending')
                self.assertEqual(self.probe._version_hint(),'')

    def test_exact_windows_file_and_numeric_revisions(self):
        tagged=dict(self.asset, digest='sha256:'+'5f'*32)
        name=tagged['name'][:-4]
        second=dict(tagged,name=name+'-r2.zip',size=304)
        tenth=dict(tagged,name=name+'-r10.zip',size=305,digest='sha256:'+'3e'*32)
        for items in ([tenth,second,tagged],[second,tagged,tenth],[tenth]):
            self.post['assets']=[*items,dict(tenth,name='../'+name+'-r11.zip'),
                                 dict(tenth,name=name+'-r12.zip.exe')]
            self.assertEqual(self.probe.check_app_release(),
                dict(state='ready',version='8.10.2',revision=10,size=305,sha256='3e'*32))
        self.post['assets']=[tagged,dict(second,state='new')]
        self.assertEqual(self.probe.check_app_release(),dict(state='pending',version='8.10.2'))
        self.post['assets']=[tagged,tagged]
        self.assertEqual(self.probe.check_app_release()['state'],'unavailable')

    def test_revision_notice_survives_a_missing_digest_but_cannot_supply_a_link(self):
        tagged=dict(self.asset,digest='sha256:'+'1b'*32)
        name=self.asset['name'][:-4]+'-r12.zip'
        for digest in (None, '', '2'*64, 'sha256:'+'a'*63):
            with self.subTest(digest=digest):
                update=dict(self.asset,id=108,url=self.api+'assets/108',name=name,digest=digest)
                self.post['assets']=[tagged,update]
                self.assertEqual(self.probe.check_app_release(),
                                 dict(state='ready',version='8.10.2',revision=12))
        self.post['assets']=[tagged,dict(update,state='new')]
        self.assertEqual(self.probe.check_app_release(),dict(state='pending',version='8.10.2'))

    def test_never_offer_an_ambiguous_digest(self):
        for digest in ('a'*64, 'sha256:'+'f'*63, 'sha512:'+'f'*128, 'sha256:'+'0'*64+'\n', 5,{},None):
            self.post['assets']=[dict(self.asset,digest=digest)]
            self.assertNotIn('sha256',self.probe.check_app_release())
        self.post['assets']=[dict(self.asset,digest='sha256:'+'a'*64)]
        for date in (True, 'not a date', '2026-02-29T05:10:50Z'):
            self.post['published_at']=date
            self.assertEqual(self.probe.check_app_release()['state'],'unavailable')
        import io
        response=io.BytesIO(('{"tag_name":"v3.3.3",'+
            json.dumps(dict(self.post,published_at='2026-03-10T00:00:00Z'))[1:]).encode())
        response.headers={}
        self.open.side_effect=lambda *a, **k:response
        self.assertEqual(self.probe.check_app_release()['state'],'unavailable')

    def test_invalid_or_unreachable_is_not_a_current_version(self):
        good=self.post
        for attr in [dict(draft=True),dict(prerelease=True),dict(tag_name='v8.02.1'),
                     dict(tag_name='https://invalid.example'),dict(tag_name='v8.2.1a'),
                     dict(tag_name=None),dict(body='x'*(193<<10)),dict(published_at=None)]:
            self.post=dict(good, **attr)
            self.assertEqual(self.probe.check_app_release(),dict(state='unavailable',version=''))
        self.open.side_effect=TimeoutError()
        self.assertEqual(self.probe.check_app_release()['state'],'unavailable')
        self.open.reset_mock()
        with patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'1'}):
            self.assertEqual(self.probe.check_app_release()['state'],'offline')
            self.open.assert_not_called()


class RecoveryReceipts(unittest.TestCase):
    def setUp(self):
        self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.enterContext(patch.object(core,'state_root',return_value=self.home))
        # A receipt writes both state and a diagnostic entry. Keep the actual
        # logger in the test, including fallback, without touching the source
        # tree or the operator's home directory on any supported test host.
        self.enterContext(patch.object(core,'program_root',return_value=self.home))
        self.enterContext(patch.object(Path,'home',return_value=self.home))
        self.enterContext(patch.object(core,'_LOG_DIRS',{}))
        self.enterContext(patch.object(core,'_LOG_UNUSABLE',set()))
        self.line=dict(imsi='001010000000001',iccid='890100000000000001')
        self.original=dict(bundle_identifier='com.apple.Example_xy',bundle_version='70.0')
        self.digest=core.selector_digest(self.line)

    def test_owner_is_checked_after_upgrade_without_saving_raw_serial(self):
        from gui_backend import Engine
        owner=dict(udid='00000000-0000000000AABBCC',product='iPhone18,1',hardware='V53AP',version='27.3',build='24C69')
        data=dict(device=owner)
        src=self.home/'example'
        src.mkdir()
        (src/'payload').write_bytes(b'local sample')
        core.save_recovery_bundle(self.line,src,'com.apple.Example_xy','70.0',pending=True,metadata=data)
        root=core.recovery_dir(self.line)
        def verify(record):
            self.assertEqual(record['format'],2)
            self.assertEqual(set(record['device']),{'proof'})
            self.assertEqual(record['device']['proof'],core.device_proof(owner))
            for value in (owner['udid'],self.line['imsi'],self.line['iccid']):
                self.assertNotIn(value,json.dumps(record))
            self.assertTrue(Engine._recovery_belongs_to_device(core,record,dict(owner,version='28.0',build='25A100')))
            for key,other in [('udid','other'),('hardware','V54AP'),('product','iPhone18,2'),('udid',None)]:
                self.assertFalse(Engine._recovery_belongs_to_device(core,record,{**owner,key:other}))
        before=core.load_pending_recovery_bundle(self.line)
        verify(before)
        self.assertIn('udid',data['device'])
        core.commit_recovery_bundle(self.line,expected=before)
        after=core.load_recovery_bundle(self.line)
        verify(after)
        for file in root.rglob('*.json'):
            self.assertNotIn(owner['udid'],file.read_text('utf-8'))
        for broken in (None,{},owner,{'proof':'a'*63},{'proof':'B'*64},{'proof':1234},
                       {'proof':core.device_proof(owner),'udid':'other'}):
            altered=dict(after,device=broken)
            self.assertEqual(core.recovery_owner(altered)[0],'damaged')
            self.assertFalse(Engine._recovery_belongs_to_device(core,altered,owner))
        missing=dict(after);missing.pop('device')
        self.assertEqual(core.recovery_owner(missing)[0],'damaged')
        self.assertEqual(core.recovery_owner(dict(after,format=1))[0],'damaged')
        legacy=dict(after,format=1,device=owner)
        old_line_only=dict(missing,format=1)
        self.assertEqual(core.recovery_owner(old_line_only)[0],"legacy")
        for connected in [owner,dict(owner,udid="different"),{},None]:
            self.assertFalse(Engine._recovery_belongs_to_device(core,old_line_only,connected))
        self.assertTrue(Engine._recovery_belongs_to_device(core,legacy,owner))
        self.assertFalse(Engine._recovery_belongs_to_device(core,legacy,dict(owner,udid='different')))
        core.write_receipt(root/'metadata.json',legacy)
        self.assertEqual(core.load_recovery_bundle(self.line)['format'],1)
        self.assertEqual(core.read_private_receipt(root/'metadata.json'),legacy)

    def test_identical_contents_do_not_make_foreign_pending_copies_reusable(self):
        source=self.home/'example'
        source.mkdir()
        (source/'payload').write_bytes(b'test')
        phone=dict(udid='device-one',product='iPhone18,1',hardware='V53AP',version='27.3',build='24C69')
        target=dict(identifier='com.apple.Example_xy',version='71.0',digest='c'*64)
        def save(device,goal):
            details={'preparation':'a'*32}
            if device is not None:details['device']=device
            if goal is not None:details['target']=goal
            return core.save_recovery_bundle(self.line,source,'com.apple.Example_xy','70.0',
                                             pending=True,metadata=details)
        path=save(phone,target)
        folder=core.recovery_dir(self.line)
        record=folder/'pending-metadata.json'
        start=record.read_bytes()
        saved=json.loads(start)
        for value in (None,'d'*63,'g'*64,False,333):
            entry=dict(saved,target=dict(saved['target'],digest=value))
            self.assertFalse(core._recovery_header(entry))
        omitted=dict(saved,target=dict(saved['target']))
        omitted['target'].pop('digest')
        self.assertFalse(core._recovery_header(omitted))
        for owner,goal in ((dict(phone,udid='device-two'),target),(None,target),
                           (phone,dict(target,version='72.0')),(phone,None),
                           (phone,dict(target,digest='e'*64)),
                           (phone,dict(target,identifier='com.apple.Other_xy'))):
            with self.subTest(case=str((owner,goal))):
                with self.assertRaises(core.BuildError):save(owner,goal)
                self.assertEqual(record.read_bytes(),start)
        self.assertEqual(save(dict(phone,version='28.0',build='25A123'),target),path)
        self.assertEqual(record.read_bytes(),start)
        old=dict(omitted,format=1,device=phone)
        core.write_receipt(record,old)
        previous=record.read_bytes()
        self.assertEqual(save(phone,target),path)
        with self.assertRaises(core.BuildError):save(dict(phone,hardware='V54AP'),target)
        self.assertEqual(record.read_bytes(),previous)
        self.assertEqual((self.home/path/'payload').read_bytes(),b'test')

    def _generation(self,phase,existing=True,same=False):
        root=core.recovery_dir(self.line)
        root.mkdir(parents=True,exist_ok=True)
        archive=root/'archive'/'70.0' if existing else None
        src=self.home/'example'
        src.mkdir(exist_ok=True)
        if existing:
            (src/'payload').write_bytes(b'old')
            core.save_recovery_bundle(self.line,src,'com.apple.Example_xy','70.0',metadata={'case':'older'})
        (src/'payload').write_bytes(b'old' if same else b'new')
        core.save_recovery_bundle(self.line,src,'com.apple.Example_xy','71.0',pending=True,metadata={'case':'newer'})
        if phase=='prepared':return root
        if archive:
            archive.parent.mkdir(parents=True)
            core._write_recovery_journal(root,'archiving',archive)
            if phase=='before-archive':return root
            (root/'bundle').rename(archive)
            if phase=='archived':return root
        core._write_recovery_journal(root,'pending-moved',archive)
        if phase=='before-move':return root
        (root/'pending').rename(root/'bundle')
        if phase=='moved':return root
        core._write_recovery_journal(root,'metadata-pending',archive)
        if phase=='before-write':return root
        meta=core.read_private_receipt(root/'pending-metadata.json')
        core.write_receipt(root/'metadata.json',dict(meta,bundle='recovery/'+self.digest+'/bundle'))
        if phase=='written':return root
        core._write_recovery_journal(root,'metadata-written',archive)
        if phase=='cleaned':(root/'pending-metadata.json').unlink()
        return root

    def _snapshot(self,path):
        return {f.relative_to(path).as_posix():f.read_bytes() for f in path.rglob('*') if f.is_file()}

    def test_future_point_is_preserved_and_explained_without_falling_back(self):
        root=self._generation('prepared')
        for pending in (True,False):
            path=root/('pending-metadata.json' if pending else 'metadata.json')
            original=core.read_private_receipt(path)
            core.write_receipt(path,dict(original,format=42))
            before=self._snapshot(root)
            reader=core.pending_recovery_bundle_state if pending else core.recovery_bundle_state
            with self.subTest(pending=pending):
                for check in (reader,core.commit_recovery_bundle):
                    with self.assertRaises(core.BuildError) as failure:
                        check(self.line)
                    text=core.explain_error(failure.exception)
                    self.assertIn('верси',text)
                    self.assertIn('CarrierPrism',text)
                    self.assertIn('Data',text)
                    self.assertNotIn('поврежд',text)
                    self.assertEqual(self._snapshot(root),before)
            core.write_receipt(path,original)
        self.assertEqual(core.load_pending_recovery_bundle(self.line)['version'],'71.0')
        self.assertEqual(core.load_recovery_bundle(self.line)['version'],'70.0')

    def test_receipt_identity_checked_at_load_repeat_and_commit(self):
        root=self._generation('prepared')
        path=root/'pending-metadata.json'
        info=core.read_private_receipt(path)
        for field,value in [('format',True),('format',2),('version','71..0'),
                            ('identifier','com.apple.'+self.line['iccid']),('device',{}),
                            ('source',{'identifier':'com.apple.Other','version':'71.0'}),
                            ('target',{'identifier':'com.apple.Ab','version':None}),
                            ('selector','different')]:
            with self.subTest(field=field):
                core.write_receipt(path,info|{field:value})
                snapshot=self._snapshot(root)
                self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'damaged')
                with self.assertRaises(core.BuildError):
                    core.save_recovery_bundle(self.line,self.home/'example',info['identifier'],info['version'],pending=True)
                with self.assertRaises(core.BuildError):core.commit_recovery_bundle(self.line)
                self.assertEqual(snapshot,self._snapshot(root))
        info.pop('format')
        core.write_receipt(path,info)
        self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'valid')
        core.commit_recovery_bundle(self.line)
        self.assertEqual(core.recovery_bundle_state(self.line)[1]['version'],'71.0')

    def test_invalid_ready_copy_never_promoted_to_pending(self):
        root=self._generation('prepared')
        ready=root/'.ready-pending'
        ready.mkdir()
        (root/'pending').rename(ready/'data')
        info=core.read_private_receipt(root/'pending-metadata.json')
        (root/'pending-metadata.json').unlink()
        core.write_receipt(ready/'record.json',dict(info,version='wrong'))
        snap=self._snapshot(root)
        with self.assertRaises((core.BuildError,OSError)):core.pending_recovery_bundle_state(self.line)
        self.assertEqual(snap,self._snapshot(root))
        core.write_receipt(ready/'record.json',info)
        self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'valid')
        self.assertFalse(ready.exists())

    def test_read_errors_cannot_hide_a_staged_point_or_overlapping_journal(self):
        # pathlib.exists() may report False on access errors. That is not
        # enough evidence to fall back to an older generation or resume it.
        for folder in ('pending','bundle'):
            for kind in ('stage','journal','payload','record','final'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(folder=folder,kind=kind),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared')
                    meta=root/('metadata.json' if folder=='bundle' else 'pending-metadata.json')
                    ready=root/('.ready-'+folder)
                    ready.mkdir()
                    (root/folder).rename(ready/'data')
                    meta.rename(ready/'record.json')
                    if kind=='journal':
                        core._write_recovery_journal(root,'archiving',root/'archive'/'70.0')
                    protected=dict(stage=ready,journal=core._recovery_journal(root),payload=ready/'data',
                                   record=ready/'record.json',final=root/folder)[kind]
                    snapshot=self._snapshot(root)
                    stat=Path.lstat
                    exists=Path.exists
                    def blocked(path,*a,**kw):
                        if path==protected:raise PermissionError('synthetic read error')
                        return stat(path,*a,**kw)
                    def masked(path,*a,**kw):
                        return False if path==protected else exists(path,*a,**kw)
                    with patch.object(Path,'lstat',blocked),patch.object(Path,'exists',masked):
                        with self.assertRaises((core.BuildError,OSError)):
                            core._recover_recovery_commit(root)
                    self.assertEqual(self._snapshot(root),snapshot)
                    if kind!='journal':
                        core._recover_recovery_commit(root)
                        self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'older')
                        self.assertEqual(core.pending_recovery_bundle_state(self.line)[1]['case'],'newer')

    def test_new_records_during_ready_validation_are_left_for_review(self):
        import storage_safety as st
        from carrier_semantics import bundle_digest
        for folder in ('pending','bundle'):
            for case in ('record','boolean','foreign','journal','second-stage','extra-target'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(case=case,folder=folder),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared')
                    meta=root/('metadata.json' if folder=='bundle' else 'pending-metadata.json')
                    ready=root/('.ready-'+folder)
                    ready.mkdir()
                    (root/folder).rename(ready/'data')
                    info=ready/'record.json'
                    meta.rename(info)
                    changed={}
                    def delayed(source):
                        digest=bundle_digest(source)
                        if case=='record':
                            core.write_receipt(info,dict(core.read_private_receipt(info),version='72.0'))
                        if case=='boolean':
                            core.write_receipt(info,dict(core.read_private_receipt(info),format=True))
                        if case=='foreign':(ready/'new.txt').write_bytes(b'not ours')
                        if case=='journal':core._write_recovery_journal(root,'archiving',root/'archive'/'70.0')
                        if case=='second-stage':
                            (root/('.ready-'+('pending' if folder=='bundle' else 'bundle'))).mkdir()
                        if case=='extra-target':meta.write_bytes(b'not ours')
                        changed.update(self._snapshot(root))
                        return digest
                    with self.assertRaises((core.BuildError,OSError)):
                        st.finish_save(root,folder,delayed,core._recovery_header)
                    self.assertTrue(changed)
                    self.assertEqual(self._snapshot(root),changed)
                    self.assertTrue(ready.is_dir() and not (root/folder).exists())

    def test_staged_copy_only_resumes_reachable_states(self):
        for folder in ('pending','bundle'):
            for case in ('initial','data-published','done','reversed','journal','both','foreign-entry'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(case=case,folder=folder),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared')
                    meta=root/('metadata.json' if folder=='bundle' else 'pending-metadata.json')
                    ready=root/('.ready-'+folder)
                    ready.mkdir()
                    if case not in ('data-published','done'):(root/folder).rename(ready/'data')
                    if case not in ('reversed','done'):meta.rename(ready/'record.json')
                    if case=='journal':core._write_recovery_journal(root,'archiving',root/'archive'/'70.0')
                    if case=='both':(root/('.ready-'+('pending' if folder=='bundle' else 'bundle'))).mkdir()
                    if case=='foreign-entry':(ready/'unexpected').write_text('keep')
                    if case in ('initial','data-published','done'):
                        core._recover_recovery_commit(root)
                        self.assertFalse(ready.exists())
                        self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'older')
                        self.assertEqual(core.pending_recovery_bundle_state(self.line)[1]['case'],'newer')
                    else:
                        snapshot=self._snapshot(root)
                        with self.assertRaises((core.BuildError,OSError)):core._recover_recovery_commit(root)
                        self.assertEqual(self._snapshot(root),snapshot)
                        self.assertTrue(ready.exists())

    def test_cancel_only_removes_the_preparation_that_was_checked(self):
        root=self._generation('prepared')
        previous=(root/'metadata.json').read_bytes()
        pending=core.load_pending_recovery_bundle(self.line)
        path=root/'pending-metadata.json'
        original=path.read_bytes()
        for event in ('same-content-different-preparation','different-owner','missing-metadata','payload-changed'):
            with self.subTest(event=event):
                if event=='same-content-different-preparation':
                    core.write_receipt(path,dict(core.read_private_receipt(path),preparation='b'*32))
                elif event=='different-owner':
                    core.write_receipt(path,dict(core.read_private_receipt(path),device=dict(udid='another',product='iPhone18,1',hardware='V53AP')))
                elif event=='missing-metadata':path.unlink()
                else:(root/'pending'/'payload').write_bytes(b'another package')
                snapshot=self._snapshot(root)
                with self.assertRaises(core.BuildError):core.discard_recovery_pending(self.line,expected=pending)
                self.assertEqual(self._snapshot(root),snapshot)
                path.write_bytes(original)
                (root/'pending'/'payload').write_bytes(b'new')
        core.discard_recovery_pending(self.line,expected=pending)
        self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'absent')
        self.assertEqual(previous,(root/'metadata.json').read_bytes())

    def test_cancel_and_restart_cannot_consume_a_replacement(self):
        for moment in ('checked-source','checked-held','restart'):
            for event in ('changed-record','journal','preparation','other-files'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(moment=moment,event=event),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared')
                    receipt=root/'pending-metadata.json'
                    expected=core.load_pending_recovery_bundle(self.line)
                    pending=root/'pending'
                    held=core._cancel_path(root,core.read_private_receipt(receipt))
                    if moment=='restart':pending.rename(held)
                    changed={}
                    original=core._matches_copy
                    def delayed(record,path):
                        result=original(record,path)
                        if path!=(pending if moment=='checked-source' else held) or changed:return result
                        if event=='journal':core._recovery_journal(root).write_bytes(b'other writer')
                        if event=='preparation':
                            p=root/'.ready-bundle'
                            p.mkdir()
                            (p/'user').write_bytes(b'keep')
                        if event=='changed-record':core.write_receipt(receipt,dict(core.read_private_receipt(receipt),case='another save'))
                        if event=='other-files':(path/'payload').write_bytes(b'other')
                        changed.update(self._snapshot(root))
                        return result
                    with patch.object(core,'_matches_copy',side_effect=delayed),self.assertRaises((core.BuildError,OSError)):
                        if moment=='restart':core._recover_recovery_commit(root)
                        else:core.discard_recovery_pending(self.line,expected=expected)
                    self.assertTrue(changed)
                    self.assertEqual(self._snapshot(root),changed)

    def test_discard_interrupted_before_or_after_logical_removal(self):
        for case in ('record-locked','failure-in-data','new-file'):
            self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
            with self.subTest(case=case),patch.object(core,'state_root',return_value=self.home):
                root=self._generation('prepared')
                expected=core.load_pending_recovery_bundle(self.line)
                previous=self._snapshot(root/'bundle')
                record=root/'pending-metadata.json'
                unlink=Path.unlink
                def intercepted(path,*args,**kwargs):
                    if path==record:
                        if case=='record-locked':raise OSError('metadata is locked')
                        if case=='new-file':
                            for item in root.iterdir():
                                if item.name.startswith('.cancel-'):(item/'user').write_bytes(b'keep')
                    if path.name=='payload' and case=='failure-in-data':raise OSError('busy')
                    return unlink(path,*args,**kwargs)
                with patch.object(Path,'unlink',intercepted):
                    try:core.discard_recovery_pending(self.line,expected=expected)
                    except OSError:pass
                self.assertEqual(self._snapshot(root/'bundle'),previous)
                stable=self._snapshot(root)
                # Inspection must not resume a cancelled preparation. Once
                # detached and unlinked, a leftover directory is not a draft.
                self.assertEqual(core.inspect_recovery_state(self.line,pending=True)[0],
                                 'interrupted' if case=='record-locked' else 'absent')
                self.assertEqual(self._snapshot(root),stable)
                self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'older')
                if case=='record-locked':
                    self.assertEqual(core.load_pending_recovery_bundle(self.line),expected)
                    core.discard_recovery_pending(self.line,expected=expected)
                self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'absent')
                if case=='new-file':self.assertEqual([p.read_bytes() for p in root.glob('.cancel-*/user')],[b'keep'])
                if case=='failure-in-data':
                    self.assertEqual([p.read_bytes() for p in root.glob('.cancel-*/payload')],[b'new'])
                if case=='record-locked':self.assertFalse(list(root.glob('.cancel-*')))

    @unittest.skipUnless(os.name=='nt','Windows file sharing semantics')
    def test_windows_lock_during_discard(self):
        src=self.home/'example'
        (src/'ru.lproj').mkdir(parents=True)
        (src/'en.lproj').mkdir()
        (src/'ru.lproj'/'names').write_bytes(b'test')
        (src/'metadata.json').write_bytes(b'sample')
        core.save_recovery_bundle(self.line,src,'com.apple.Example_xy','70.0',pending=True)
        root=core.recovery_dir(self.line)
        point=core.load_pending_recovery_bundle(self.line)
        tree=self._snapshot(root)
        for held in (root/'pending'/'ru.lproj'/'names',root/'pending-metadata.json'):
            with held.open('rb'),self.assertRaises(OSError):
                core.discard_recovery_pending(self.line,expected=point)
            self.assertEqual(core.load_pending_recovery_bundle(self.line),point)
            self.assertEqual(self._snapshot(root),tree)
        core.discard_recovery_pending(self.line,expected=point)
        self.assertFalse(list(root.iterdir()))

    def test_passive_inventory_never_repairs_files(self):
        inspect=core.inspect_recovery_state
        phases=('before-archive','archived','before-move','moved','before-write','written','journaled','cleaned')
        for phase in phases:
            with self.subTest(phase=phase),tempfile.TemporaryDirectory() as name,patch.object(core,'state_root',return_value=Path(name)):
                self.home=Path(name)
                root=self._generation(phase)
                before=self._snapshot(root)
                for pending in (False,True):
                    state,record,reason=inspect(self.line,pending=pending)
                    self.assertTrue(self._snapshot(root)==before,'inspection changed a recovery generation')
                    self.assertEqual((state,record),('interrupted',None))
                    self.assertTrue(reason)

    def test_passive_inventory_checks_stable_files_without_writing(self):
        inspect=core.inspect_recovery_state
        root=core.recovery_dir(self.line)
        self.assertEqual(inspect(self.line,pending=False),('absent',None,''))
        self.assertFalse(root.exists())
        root=self._generation('prepared')
        for pending,version in ((False,'70.0'),(True,'71.0')):
            before=self._snapshot(root)
            state,data,_=inspect(self.line,pending=pending)
            self.assertEqual((state,data['version']),('valid',version))
            self.assertEqual(before,self._snapshot(root))
        meta=root/'pending-metadata.json'
        original=meta.read_bytes()
        core.write_receipt(meta,dict(core.read_private_receipt(meta),format=3))
        before=self._snapshot(root)
        self.assertEqual(inspect(self.line,pending=True)[:2],('unsupported',None))
        self.assertEqual(before,self._snapshot(root))
        meta.write_bytes(original)
        (root/'pending'/'payload').write_bytes(b'changed')
        before=self._snapshot(root)
        self.assertEqual(inspect(self.line,pending=True)[:2],('damaged',None))
        self.assertEqual(before,self._snapshot(root))
        for stage in ('.ready-bundle','.ready-pending'):
            folder=root/stage
            folder.mkdir()
            self.assertEqual(inspect(self.line,pending=False)[:2],('interrupted',None))
            folder.rmdir()

    def test_ambiguous_absence_cannot_hide_active_or_unreadable_generation(self):
        root=self._generation('prepared')
        exists=Path.exists
        # A Windows access error or a transient descriptor problem can
        # produce False from both exists calls. A real open can still work.
        with patch.object(Path,'exists',lambda p: False if p.parent==root else exists(p)):
            self.assertEqual(core.inspect_recovery_state(self.line,pending=True)[0],'valid')
        root.joinpath('pending-metadata.json').unlink()
        original=Path.lstat
        def denied(p,*args,**kwargs):
            if p==root/'pending':raise PermissionError('occupied')
            return original(p,*args,**kwargs)
        with patch.object(Path,'lstat',denied):
            self.assertEqual(core.inspect_recovery_state(self.line,pending=True)[0],'damaged')
        self.assertEqual(core.inspect_recovery_state(self.line,pending=True)[0],'damaged')

    def test_active_and_passive_reads_never_return_stale_recovery(self):
        for passive in (False,True):
            for pending in (False,True):
                for event in ('record','bool','journal','preparation','removed','appeared'):
                    self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                    with self.subTest(readonly=passive,pending=pending,event=event),patch.object(core,'state_root',return_value=self.home):
                        root=self._generation('prepared')
                        path=root/('pending-metadata.json' if pending else 'metadata.json')
                        data=root/('pending' if pending else 'bundle')
                        if event=='appeared':
                            path.rename(root/'saved.json')
                            data.rename(root/'saved')
                        original=core._read_recovery_generation
                        changed={}
                        def delayed(*args):
                            result=original(*args)
                            if event=='record':core.write_receipt(path,dict(core.read_private_receipt(path),version='72.2'))
                            if event=='bool':core.write_receipt(path,dict(core.read_private_receipt(path),format=True))
                            if event=='journal':core._recovery_journal(root).write_bytes(b'another save')
                            if event=='preparation':(root/'.ready-bundle').mkdir()
                            if event=='removed':data.rename(root/'saved')
                            if event=='appeared':
                                (root/'saved.json').rename(path)
                                (root/'saved').rename(data)
                            changed.update(self._snapshot(root))
                            return result
                        method=core.inspect_recovery_state if passive else core._recovery_bundle_state
                        with patch.object(core,'_read_recovery_generation',side_effect=delayed):
                            status,received,_=method(self.line,pending=pending)
                        self.assertIn(status,('damaged','interrupted'))
                        self.assertIsNone(received)
                        self.assertEqual(self._snapshot(root),changed)

    def test_point_changes_during_passive_inspection(self):
        import carrier_semantics
        root=self._generation('prepared')
        digest=carrier_semantics.bundle_digest
        meta=root/'metadata.json'
        def replaced(path):
            calculated=digest(path)
            core.write_receipt(meta,dict(core.read_private_receipt(meta),version='72.0'))
            return calculated
        with patch.object(carrier_semantics,'bundle_digest',replaced):
            self.assertEqual(core.inspect_recovery_state(self.line,pending=False)[:2],('interrupted',None))
        self.assertEqual(core.read_private_receipt(meta)['version'],'72.0')

    def test_every_interrupted_publish_boundary(self):
        phases=('before-move','moved','before-write','written','journaled','cleaned')
        for existing in (True,False):
            for phase in (('before-archive','archived') if existing else ())+phases:
                for same in ((True,False) if existing else (False,)):
                    self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                    with self.subTest(phase=phase,previous=existing,same=same),patch.object(core,'state_root',return_value=self.home):
                        root=self._generation(phase,existing,same)
                        complete=phase in ('written','journaled','cleaned')
                        status,data,_=core.recovery_bundle_state(self.line)
                        self.assertEqual(status,'valid' if complete or existing else 'absent')
                        if data:self.assertEqual(data['case'],'newer' if complete else 'older')
                        self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'absent' if complete else 'valid')
                        self.assertFalse(core._recovery_journal(root).exists())
                        after=self._snapshot(root)
                        core._recover_recovery_commit(root)
                        self.assertEqual(self._snapshot(root),after)

    def test_missing_draft_does_not_commit_ambiguous_metadata(self):
        root=self._generation('before-write',same=True)
        (root/'pending-metadata.json').rename(root/'held-draft')
        before=self._snapshot(root)
        for _ in range(2):
            with self.assertRaises(core.BuildError):core._recover_recovery_commit(root)
            self.assertEqual(self._snapshot(root),before)
        (root/'held-draft').rename(root/'pending-metadata.json')
        self.assertFalse(core._recover_recovery_commit(root))
        self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'older')
        self.assertEqual(core.pending_recovery_bundle_state(self.line)[1]['case'],'newer')

    def test_finish_never_removes_an_unrelated_draft_or_journal(self):
        for mode in ('normal','repair'):
            for event in ('journal','different-draft','changed-active','new-data','foreign','archive','package'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(mode=mode,event=event),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared' if mode=='normal' else 'written')
                    journal=core._recovery_journal(root)
                    draft=root/'pending-metadata.json'
                    original=core.write_receipt
                    changed={}
                    def replacement(path,data):
                        original(path,data)
                        if path!=journal or data['state']!='metadata-written':return
                        if event=='journal':original(path,dict(data,other=True))
                        if event=='different-draft':original(draft,dict(core.read_private_receipt(draft),case='user data'))
                        if event=='changed-active':
                            p=root/'metadata.json'
                            original(p,dict(core.read_private_receipt(p),case='user data'))
                        if event=='new-data':
                            (root/'pending').mkdir()
                            (root/'pending'/'user.txt').write_bytes(b'keep')
                        if event=='foreign':(root/'.ready-bundle').mkdir()
                        if event=='archive':(root/'archive'/'70.0'/'payload').write_bytes(b'replaced')
                        if event=='package':(root/'bundle'/'payload').write_bytes(b'replaced')
                        changed.update(self._snapshot(root))
                    with patch.object(core,'write_receipt',side_effect=replacement),self.assertRaises((core.BuildError,OSError)):
                        if mode=='normal':core.commit_recovery_bundle(self.line)
                        else:core._recover_recovery_commit(root)
                    self.assertTrue(changed)
                    self.assertEqual(self._snapshot(root),changed)

    def test_publish_checks_current_receipts_across_each_rename_and_write(self):
        phases=('archiving','archived','pending-moved','moved','metadata-pending','written')
        for phase in phases:
            for event in ('changed-journal','changed-draft','changed-active','new-preparation'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(phase=phase,event=event),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared')
                    journal=core._recovery_journal(root)
                    draft=root/'pending-metadata.json'
                    meta=root/'metadata.json'
                    write,rename=core.write_receipt,Path.rename
                    changed={}
                    def interrupt(at):
                        if phase!=at or changed:return
                        if event=='new-preparation':
                            p=root/'.ready-pending'
                            p.mkdir()
                            (p/'user').write_bytes(b'different operation')
                        else:
                            p={'changed-journal':journal,'changed-draft':draft,'changed-active':meta}[event]
                            write(p,dict(core.read_private_receipt(p),case='another save'))
                        changed.update(self._snapshot(root))
                    def publish(path,data):
                        write(path,data)
                        if path in (journal,meta):interrupt(data['state'] if path==journal else 'written')
                    def move(path,to):
                        result=rename(path,to)
                        if path in (root/'bundle',root/'pending'):interrupt('archived' if path.name=='bundle' else 'moved')
                        return result
                    with patch.object(core,'write_receipt',side_effect=publish),patch.object(Path,'rename',move),\
                            self.assertRaises((core.BuildError,OSError)):
                        core.commit_recovery_bundle(self.line)
                    self.assertTrue(changed)
                    self.assertEqual(self._snapshot(root),changed)

    def test_undo_interrupted_publish_retains_journal_if_a_writer_intervenes(self):
        for at in ('digest','first-rename','last-rename'):
            for kind in ('new-journal','changed-old','changed-new','new-stage','new-payload','old-payload'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(moment=at,change=kind),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('before-write')
                    saved={}
                    journal=core._recovery_journal(root)
                    archive=root/'archive'/'70.0'
                    def interrupt(moment):
                        if moment!=at or saved:return
                        if kind=='new-stage':
                            p=root/'.ready-bundle'
                            p.mkdir()
                            (p/'save.json').write_bytes(b'another save')
                        elif kind=='new-payload':
                            ((root/'bundle' if moment=='digest' else root/'pending')/'payload').write_bytes(b'changed')
                        elif kind=='old-payload':
                            ((root/'bundle' if moment=='last-rename' else archive)/'payload').write_bytes(b'changed')
                        else:
                            p={'new-journal':journal,'changed-old':root/'metadata.json','changed-new':root/'pending-metadata.json'}[kind]
                            core.write_receipt(p,dict(core.read_private_receipt(p),case='another save'))
                        saved.update(self._snapshot(root))
                    check,rename=core._matches_copy,Path.rename
                    def after_digest(record,path):
                        valid=check(record,path)
                        if path==archive:interrupt('digest')
                        return valid
                    def moved(path,to):
                        result=rename(path,to)
                        if path==root/'bundle':interrupt('first-rename')
                        if path==archive:interrupt('last-rename')
                        return result
                    with patch.object(core,'_matches_copy',side_effect=after_digest),patch.object(Path,'rename',moved),\
                            self.assertRaises((core.BuildError,OSError)):
                        core._recover_recovery_commit(root)
                    self.assertTrue(saved)
                    self.assertEqual(self._snapshot(root),saved)

    def test_interruption_inside_repair_after_metadata_write(self):
        root=self._generation('written',same=True)
        journal=core._recovery_journal(root)
        unlink=Path.unlink
        def held(path,*args,**kwargs):
            if path==journal:raise OSError('busy')
            return unlink(path,*args,**kwargs)
        with patch.object(Path,'unlink',held),self.assertRaises(OSError):
            core._recover_recovery_commit(root)
        self.assertEqual(core.read_private_receipt(journal)['state'],'metadata-written')
        self.assertFalse((root/'pending-metadata.json').exists())
        self.assertTrue(core._recover_recovery_commit(root))
        self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'newer')
        self.assertEqual((root/'archive'/'70.0'/'payload').read_bytes(),b'old')
        self.assertFalse(journal.exists())

    def test_damaged_publish_does_not_consume_journal(self):
        for case in ('foreign','duplicate','changed','missing','other-draft','bad-journal'):
            self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
            with self.subTest(case=case),patch.object(core,'state_root',return_value=self.home):
                root=self._generation('journaled')
                meta=root/'metadata.json'
                if case=='foreign':
                    v=core.read_private_receipt(meta)
                    core.write_receipt(meta,dict(v,selector_sha256='different'))
                if case=='duplicate':
                    meta.write_bytes(b'{"digest":"not-valid",'+meta.read_bytes()[1:])
                if case=='changed':(root/'bundle'/'payload').write_bytes(b'changed')
                if case=='missing':meta.unlink()
                if case=='other-draft':
                    draft=root/'pending-metadata.json'
                    core.write_receipt(draft,dict(core.read_private_receipt(draft),case='unexpected'))
                if case=='bad-journal':
                    journal=core._recovery_journal(root)
                    core.write_receipt(journal,dict(core.read_private_receipt(journal),format=True))
                before=self._snapshot(root)
                with self.assertRaises((core.BuildError,OSError)):
                    core._recover_recovery_commit(root)
                self.assertEqual(self._snapshot(root),before)

    def test_repair_binds_both_generations_to_actual_interrupted_operation(self):
        cases=('metadata-pending','metadata-written','pending-moved','archiving')
        for phase in cases:
            for change in ('unchanged','archive','missing-field','different-draft','unexpected'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(phase=phase,change=change),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared')
                    journal=core._recovery_journal(root)
                    write=core.write_receipt
                    def until_cut(path,data):
                        write(path,data)
                        if path==journal and data['state']==phase:raise OSError('test crash')
                    with patch.object(core,'_recover_recovery_commit',return_value=False),\
                            patch.object(core,'write_receipt',side_effect=until_cut),self.assertRaises(OSError):
                        core.commit_recovery_bundle(self.line)
                    if change=='unchanged':
                        done=phase=='metadata-written'
                        self.assertEqual(core._recover_recovery_commit(root),done)
                        self.assertFalse(journal.exists())
                        self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'newer' if done else 'older')
                        continue
                    if change=='archive':
                        location=root/'archive'/'70.0'
                        if phase=='archiving':
                            write(journal,dict(core.read_private_receipt(journal),archive='archive/99.0'))
                        else:(location/'payload').write_bytes(b'wrong')
                    if change=='missing-field':
                        obj=core.read_private_receipt(journal)
                        obj.pop('archive')
                        write(journal,obj)
                    if change=='different-draft':
                        path=root/'pending-metadata.json'
                        write(path,dict(core.read_private_receipt(path),preparation='e'*32))
                    if change=='unexpected':
                        write(journal,dict(core.read_private_receipt(journal),vNext=True))
                    snapshot=self._snapshot(root)
                    with self.assertRaises((core.BuildError,OSError)):core._recover_recovery_commit(root)
                    self.assertEqual(snapshot,self._snapshot(root))

    def test_recheck_receipts_after_validation_before_first_move(self):
        for event in ('changed-pending','changed-active','missing','journal','preparation','other-card'):
            for step in ('pending','bundle'):
                self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
                with self.subTest(event=event,step=step),patch.object(core,'state_root',return_value=self.home):
                    root=self._generation('prepared')
                    before=core.load_pending_recovery_bundle(self.line)
                    check=core._matches_copy
                    pending=root/'pending-metadata.json'
                    actual={}
                    def delayed(record,path):
                        result=check(record,path)
                        if path.name==step and not actual:
                            if event=='preparation':(root/'.ready-pending').mkdir()
                            if event=='missing':pending.unlink()
                            if event=='journal':core._recovery_journal(root).write_bytes(b'other writer')
                            if event.startswith('changed-'):
                                target=pending if event.endswith('pending') else root/'metadata.json'
                                core.write_receipt(target,dict(core.read_private_receipt(target),case='another save'))
                            if event=='other-card':
                                core.write_receipt(pending,dict(core.read_private_receipt(pending),selector_sha256='0'*64))
                            actual.update(self._snapshot(root))
                        return result
                    with patch.object(core,'_matches_copy',side_effect=delayed),self.assertRaises((core.BuildError,OSError)):
                        core.commit_recovery_bundle(self.line,expected=before)
                    self.assertTrue(actual)
                    self.assertEqual(self._snapshot(root),actual)
                    self.assertEqual((root/'bundle'/'payload').read_bytes(),b'old')
                    self.assertEqual((root/'pending'/'payload').read_bytes(),b'new')

    def test_ordinary_commit_and_orphan_metadata(self):
        root=self._generation('prepared')
        old=(root/'bundle')
        old.rename(root/'missing-old')
        before=self._snapshot(root)
        with self.assertRaises(core.BuildError):core.commit_recovery_bundle(self.line)
        self.assertEqual(self._snapshot(root),before)
        (root/'missing-old').rename(old)
        core.commit_recovery_bundle(self.line)
        self.assertEqual(core.recovery_bundle_state(self.line)[1]['version'],'71.0')
        self.assertEqual((root/'archive'/'70.0'/'payload').read_bytes(),b'old')
        self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'absent')

    def test_publish_io_failure_at_each_write(self):
        for fail in range(1,6):
            self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
            with self.subTest(write=fail),patch.object(core,'state_root',return_value=self.home):
                root=self._generation('prepared')
                attempts=[]
                original=core.write_receipt
                def persist(path,data):
                    attempts.append(path.name)
                    if len(attempts)==fail:raise OSError("no space")
                    original(path,data)
                with patch.object(core,'write_receipt',side_effect=persist):
                    if fail<5:
                        with self.assertRaises(OSError):
                            core.commit_recovery_bundle(self.line)
                    else:
                        core.commit_recovery_bundle(self.line)
                self.assertEqual(len(attempts),fail+(fail==5))
                if fail==5:self.assertEqual(attempts[-2:],['commit-journal.json']*2)
                self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'older' if fail<5 else 'newer')
                self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'valid' if fail<5 else 'absent')
                self.assertFalse(core._recovery_journal(root).exists())

    def test_rollback_temp_lifetime_covers_every_preparation_step(self):
        from carrier_semantics import bundle_digest
        import shutil
        src=self.home/'prepared-source'
        src.mkdir()
        (src/'part').write_bytes(b'original')
        entry=dict(path='recovery/source',key='test',identifier='com.apple.A',
                   version='70.0',package_digest=bundle_digest(src))
        def partial(source,dest,**kwargs):
            dest.mkdir()
            (dest/'part').write_bytes(b'partial')
            raise OSError('disk full')
        with patch.object(tempfile,'tempdir',str(self.home)),patch.object(core,'bundle_path',return_value=src):
            with patch.object(shutil,'copytree',side_effect=partial),self.assertRaises(OSError):
                core.prepare_package(entry,self.line)
            self.assertFalse(list(self.home.glob('cs-rollback-*')))
            for damaged in (dict(entry,package_digest='e'*64),{k:v for k,v in entry.items() if k!='key'}):
                with self.assertRaises((core.BuildError,KeyError)):
                    core.prepare_package(damaged,self.line)
                self.assertFalse(list(self.home.glob('cs-rollback-*')))
            with patch.object(core,'package_cache_roots',return_value=[]),self.assertRaises(core.BuildError) as err:
                core.prepare_package(entry,self.line)
            self.assertNotIn('удалите',str(err.exception))
            self.assertNotIn(str(self.home),str(err.exception))
            self.assertFalse(list(self.home.glob('cs-rollback-*')))
        self.assertEqual((src/'part').read_bytes(),b'original')

    def test_digest_detects_a_new_file_under_the_same_name_and_time(self):
        from carrier_semantics import bundle_digest
        root=self.home/'folder'
        root.mkdir()
        item=root/'профиль'
        item.write_bytes(b'one')
        previous=bundle_digest(root)
        stamp=item.stat().st_mtime_ns
        other=self.home/'other'
        other.write_bytes(b'two')
        os.utime(other,ns=(stamp,stamp))
        self.assertEqual(item.stat().st_size,other.stat().st_size)
        self.assertEqual(item.stat().st_mtime_ns,other.stat().st_mtime_ns)
        self.assertFalse(item.samefile(other))
        open_file=Path.open
        def unexpected(path,*args,**kw):
            return open_file(other if path==item else path,*args,**kw)
        with self.subTest(case='open'),patch.object(Path,'open',unexpected),self.assertRaises(OSError):
            bundle_digest(root)
        self.assertEqual(bundle_digest(root),previous)
        scan=os.scandir
        visits=[]
        def replaced(path):
            if Path(path)==root:
                visits.append(True)
                if len(visits)==2:other.replace(item)
            return scan(path)
        with self.subTest(case='rescan'),patch.object(os,'scandir',replaced),self.assertRaises(OSError):
            bundle_digest(root)
        self.assertNotEqual(bundle_digest(root),previous)
        self.assertEqual(item.read_bytes(),b'two')

    def test_digest_keeps_legacy_order_and_does_not_skip_unreadable_files(self):
        import hashlib
        from carrier_semantics import bundle_digest
        root=self.home/'folder'
        root.mkdir()
        with self.assertRaises(OSError):bundle_digest(root)
        for key,data in [('a/инфо',b'one'),('b',b'x'*(300<<10)),('c/d',b''),('a/a',b'y')]:
            file=root/key
            file.parent.mkdir(parents=True,exist_ok=True)
            file.write_bytes(data)
        before=hashlib.sha256()
        for file in sorted(root.rglob('*')):
            if file.is_file():
                before.update(file.relative_to(root).as_posix().encode()+b'\0'+file.read_bytes())
        with patch.object(Path,'read_bytes',side_effect=AssertionError('unbounded read')):
            self.assertEqual(bundle_digest(root),before.hexdigest())
        scan=os.scandir
        passes=[]
        def changed(path):
            if Path(path)==root:
                passes.append(True)
                if len(passes)>1:(root/'extra').write_bytes(b'changed')
            return scan(path)
        with patch.object(os,'scandir',changed),self.assertRaises(OSError):bundle_digest(root)
        def blocked(path):
            if Path(path)==root/'a':raise PermissionError('denied')
            return scan(path)
        with patch.object(os,'scandir',blocked),self.assertRaises(PermissionError):bundle_digest(root)

    def test_unresolved_second_card_blocks_restore_before_either_baseline(self):
        first=dict(self.line,slot="kOne",imsi="001010000000002",iccid="890100000000000002")
        for product in ("iPhone18,4","iPad17,2"):
            pending=dict(self.line,slot="kTwo",product=product,**self.original)
            assert core.save_binding(pending,core.BINDING_PENDING,self.original,required=True)
            for selection in ([first,pending],[pending,first],[pending]):
                with patch.object(core,'remember_baseline',side_effect=AssertionError('early preparation')), \
                     self.assertRaisesRegex(core.BuildError,'SIM 2.*не подтверждена'):
                    core.build_restore_plan([],selection)

    def test_binding_and_evidence_are_always_checked(self):
        path=core.binding_path(self.line)
        path.parent.mkdir(parents=True)
        proof=core.evidence_path(self.line)
        for getter in (core.load_binding,core.load_verified_evidence):
            self.assertIsNone(getter(self.line))
        binding=dict(format=1,status='pending',selector_sha256=self.digest,attempt='case-1',identity=self.original)
        verified=dict(format=1,selector_sha256=self.digest,attempt='case-1',observed=self.original,phase=core.VERIFIED_PHASE)
        core.write_receipt(path,binding)
        self.assertTrue(core.has_unresolved_attempt(self.line))
        core.write_receipt(proof,verified)
        self.assertFalse(core.has_unresolved_attempt(self.line))
        for key,conflict,where,data,getter in (
            ('status','unbound',path,binding,core.load_binding),
            ('attempt','case-2',proof,verified,core.load_verified_evidence)):
            valid=json.dumps(data)
            for problem,body in (
                 ('conflict',json.dumps({key:conflict})[:-1]+','+valid[1:]),
                 ('deep','['*2100+']'*2100),
                 ('format',json.dumps(dict(data,format=True))),
                 ('other SIM',json.dumps(dict(data,selector_sha256='another'))),
                 ('invalid attempt',json.dumps(dict(data,attempt=11)))):
                with self.subTest(key=key,case=problem):
                    where.write_text(body,encoding='utf-8')
                    with self.assertRaises(core.BindingRecordError) as raised:getter(self.line)
                    self.assertNotIn('.bak',str(raised.exception))
                    self.assertNotIn(self.digest,str(raised.exception))
                    with self.assertRaises(core.BindingRecordError):core.has_unresolved_attempt(self.line)
                    self.assertEqual(where.read_text(encoding='utf-8'),body)
            core.write_receipt(where,data)
        core.write_receipt(proof,dict(verified,attempt="case-2"))
        self.assertTrue(core.has_unresolved_attempt(self.line))
        core.write_receipt(proof,dict(verified,observed=dict(self.original,bundle_identifier=None)))
        with self.assertRaises(core.BindingRecordError):core.load_verified_evidence(self.line)

    def test_new_binding_requires_exact_readback_but_old_optional_fields_stay_optional(self):
        target=core.binding_path(self.line)
        target.parent.mkdir(parents=True,exist_ok=True)
        old=dict(status=core.BINDING_PENDING,selector_sha256=self.digest,identity=self.original)
        core.write_receipt(target,old)
        self.assertEqual(core.load_binding(self.line),old)
        for field,value in (('device_proof','a'*63),('device_proof',False),('device_proof','G'*64),
                            ('reason',[]),('reason',{'name':'fake'})):
            with self.subTest(field=field,value=value):
                core.write_receipt(target,dict(old,**{field:value}))
                snap=target.read_bytes()
                with self.assertRaises(core.BindingRecordError):core.load_binding(self.line)
                self.assertEqual(target.read_bytes(),snap)
        write=core.write_receipt
        for after in (False,True):
            for alteration in ('reason','changed_utc','format','live_before','proof'):
                def revise(path,record):
                    copy=dict(record)
                    if alteration in ('changed_utc','format'):copy.pop(alteration)
                    elif alteration=='reason':copy['reason']='reset-confirmed'
                    elif alteration=='proof':copy['device_proof']='b'*64
                    else:copy['live_before']=self.original
                    write(path,copy)
                with self.subTest(after=after,field=alteration),patch.object(core,'write_receipt',side_effect=revise):
                    with self.assertRaises(core.BuildError) as failure:
                        core.save_binding(self.line,core.BINDING_BOUND,identity=self.original,reason='install-verified',
                                          required=True,after_send=after,attempt='case-1')
                    self.assertEqual('уже изменён' in str(failure.exception),after)
        for field in ('observed_utc','extra'):
            def observed(path,record):
                copy=dict(record)
                if field=='extra':copy['other']='old'
                else:copy.pop(field)
                write(path,copy)
            with self.subTest(field=field),patch.object(core,'write_receipt',side_effect=observed),\
                    self.assertRaises(core.BuildError):
                core.record_verified_evidence(self.line,self.original,attempt='case-1')
        self.assertTrue(core.save_binding(self.line,core.BINDING_PENDING,identity=self.original,
                         reason='install-started',required=True,attempt='case-2'))
        self.assertEqual(core.record_verified_evidence(self.line,self.original,attempt='case-2'),'case-2')
        log=core.log_path()
        self.assertTrue(log.is_relative_to(self.home.resolve()))
        entries=[json.loads(line) for path in log.parent.glob('*.log')
                 for line in path.read_text('utf-8').splitlines() if line.strip()]
        self.assertCountEqual([row['status'] for row in entries if row.get('event')=='binding'],
                              ['pending','verified-evidence'])
        for secret in self.line.values():
            self.assertNotIn(secret,json.dumps(entries))

    def test_unstarted_attempt_restores_only_its_own_predecessor(self):
        path=core.binding_path(self.line)
        path.parent.mkdir(parents=True,exist_ok=True)
        base=dict(format=1,selector_sha256=self.digest,identity=self.original)
        pending=dict(base,status=core.BINDING_PENDING,attempt='sent-by-this-plan',reason='reset-started')
        previous=dict(base,status=core.BINDING_UNBOUND,attempt='previous',reason='reset-confirmed',
                      changed_utc='2025-01-02T03:04:05+00:00',device_proof='a'*64)
        for predecessor in (previous,None):
            def rollback():return core.restore_binding(self.line,predecessor,attempt=pending['attempt'])
            for other in (dict(pending,attempt='different'),dict(pending,status=core.BINDING_BOUND),
                          dict(pending,selector_sha256='e'*64),dict(pending,attempt=3)):
                with self.subTest(previous=bool(predecessor),other=other['attempt'],status=other['status']):
                    core.write_receipt(path,other)
                    initial=path.read_bytes()
                    self.assertFalse(rollback())
                    self.assertTrue(path.is_file())
                    self.assertEqual(path.read_bytes(),initial)
            with self.subTest(restore=bool(predecessor)):
                core.write_receipt(path,pending)
                self.assertTrue(rollback())
                self.assertEqual(core.load_binding(self.line),predecessor)
                self.assertTrue(rollback())
                self.assertEqual(core.load_binding(self.line),predecessor)

    def test_two_identical_installs_during_one_clock_tick_have_distinct_history(self):
        key='c'*16
        old=self.home/(key+'-install-result.json')
        core.write_receipt(old,dict(attempt='old',started_utc='2025-01-01T10:00:00+00:00'))
        previous=old.read_bytes()
        from datetime import datetime,timezone
        fixed=datetime(2026,1,1,tzinfo=timezone.utc)
        with patch.object(core,'datetime') as clock:
            clock.now.return_value=fixed
            for attempt in range(5):
                path=core._reserve_receipt(key)
                core.write_receipt(path,dict(attempt=attempt,started_utc=f'2026-01-01T00:00:00.00000{attempt}+00:00'))
        self.assertEqual(len(list(self.home.glob('*-install-result.json'))),6)
        self.assertEqual(core.latest_receipt(key)['attempt'],4)
        self.assertEqual(previous,old.read_bytes())

    def test_marker_survives_collision_and_is_owned_by_only_one_attempt(self):
        path=self.home/'.install.once'
        first=core._reserve_marker(path)
        with self.assertRaises((core.BuildError,OSError)):core._reserve_marker(path)
        self.assertEqual(path.read_bytes(),first)
        path.write_bytes(b'other attempt')
        self.assertFalse(core._release_marker(path,first))
        self.assertEqual(path.read_bytes(),b'other attempt')
        os.link(path,self.home/'alias')
        self.assertFalse(core._release_marker(path,b'other attempt'))
        (self.home/'alias').unlink()
        self.assertTrue(core._release_marker(path,b'other attempt'))
        self.assertFalse(path.exists())
        with patch.object(os,'fsync',side_effect=OSError('full')),self.assertRaises(OSError):
            core._reserve_marker(path)
        self.assertFalse(path.exists())

    def test_read_snapshot_rejects_replaced_disappearing_and_relinked_files(self):
        from storage_safety import private_bytes
        from contextlib import contextmanager
        raw=b'{"version":"72.0"}'
        alt=raw.replace(b'72',b'73')
        saved=self.home/'a'
        for moment in ('open','close'):
            for event in ('replace','gone','alias','mtime'):
                with self.subTest(moment=moment,event=event):
                    folder=self.home/(moment+event)
                    folder.mkdir()
                    path=folder/'1'
                    path.write_bytes(raw)
                    def disturb():
                        st=path.stat()
                        if event=='gone':path.rename(folder/'old')
                        if event=='alias':os.link(path,folder/'alias')
                        if event=='replace':
                            saved.write_bytes(alt)
                            os.utime(saved,ns=(st.st_atime_ns,st.st_mtime_ns))
                            os.replace(saved,path)
                        if event=='mtime':
                            os.utime(path,ns=(st.st_atime_ns,st.st_mtime_ns+2_000_000_000))
                    original=Path.open
                    @contextmanager
                    def open_test(p,*args,**kwargs):
                        if p==path and moment=='open':disturb()
                        with original(p,*args,**kwargs) as stream:yield stream
                        if p==path and moment=='close':disturb()
                    with patch.object(Path,'open',open_test),self.assertRaises(OSError) as exc:
                        private_bytes(path,len(raw))
                    self.assertNotIsInstance(exc.exception,FileNotFoundError)
                    if event=='gone':
                        with self.assertRaises(FileNotFoundError):private_bytes(path,len(raw))
                    elif event!='alias':
                        self.assertEqual(private_bytes(path,len(raw)),alt if event=='replace' else raw)

    def test_receipt_publish_keeps_other_writers_and_checks_the_temp_file(self):
        from contextlib import contextmanager
        prior=b'{"version":"72.0"}'
        other=b'{"version":"73.0"}'
        for event in ('create','replace','delete','rewrite','alias','stage-changed','stage-replaced','stage-replaced-same'):
            with self.subTest(event=event):
                folder=self.home/event
                folder.mkdir()
                path=folder/'1.json'
                if event!='create':path.write_bytes(prior)
                expected={}
                factory=tempfile.NamedTemporaryFile
                @contextmanager
                def after_flush(*args,**kwargs):
                    with factory(*args,**kwargs) as stream:
                        draft=Path(stream.name)
                        yield stream
                    if event=='create':path.write_bytes(other)
                    if event=='delete':path.unlink()
                    if event in ('rewrite','replace'):
                        st=path.stat()
                        data=path if event=='rewrite' else folder/'other.json'
                        data.write_bytes(other)
                        os.utime(data,ns=(st.st_atime_ns,st.st_mtime_ns))
                        if event=='replace':os.replace(data,path)
                    if event=='alias':os.link(path,folder/'alias')
                    if event=='stage-changed':draft.write_bytes(other)
                    if event.startswith('stage-replaced'):
                        new=folder/'new'
                        new.write_bytes(draft.read_bytes() if event.endswith('-same') else other)
                        os.replace(new,draft)
                    expected.update(self._snapshot(folder))
                    if not event.startswith('stage-'):expected.pop(draft.name)
                with patch.object(tempfile,'NamedTemporaryFile',after_flush),self.assertRaises(OSError):
                    core.write_receipt(path,{'new':'data'})
                self.assertEqual(self._snapshot(folder),expected)

    def test_receipt_replace_cannot_make_current_data_unreadable(self):
        path=self.home/'тест записи.json'
        core.write_receipt(path,self.original)
        old=path.read_bytes()
        for value in (float('nan'),float('inf'),'\ud800','Ж'*(2<<20),{1:'integer key'}):
            with self.subTest(kind=type(value).__name__):
                with self.assertRaises(OSError):
                    core.write_receipt(path,{'extension':value})
                self.assertEqual(path.read_bytes(),old)
        for stage in ('fsync','replace'):
            with patch.object(os,stage,side_effect=OSError('aborted')),self.assertRaises(OSError):
                core.write_receipt(path,dict(self.original,extra='Ж'))
            self.assertEqual(path.read_bytes(),old)
            self.assertFalse(list(self.home.glob('.receipt-*')))
        os.link(path,self.home/'alias')
        with self.assertRaises(OSError):core.write_receipt(path,dict(self.original,extra='Ж'))
        self.assertEqual(path.read_bytes(),old)
        (self.home/'alias').unlink()
        valid=dict(self.original,extra='Ж'*128)
        core.write_receipt(path,valid)
        self.assertEqual(core.read_private_receipt(path),valid)

    def test_multi_name_records_not_replaced_or_unlinked(self):
        path=core.binding_path(self.line)
        path.parent.mkdir(parents=True)
        proof=core.evidence_path(self.line)
        for file in (path,proof):
            file.write_bytes(b'{}')
            os.link(file,self.home/file.name)
        self.assertFalse(core._write_binding_record(self.line,{'new':True}))
        with self.assertRaises(core.BuildError):
            core.record_verified_evidence(self.line,self.original,attempt='test')
        core.clear_binding(self.line)
        core.discard_verified_evidence(self.line)
        for file in (path,proof):
            self.assertEqual(file.read_bytes(),b'{}')
            self.assertEqual((self.home/file.name).read_bytes(),b'{}')

    def test_baseline_rejects_unknown_present_format(self):
        path=core.baseline_path(self.line)
        path.parent.mkdir(parents=True,exist_ok=True)
        for value in (True,False,1.0,2,None,'1',[]):
            with self.subTest(value=value):
                row=dict(selector_sha256=self.digest,original=self.original,format=value)
                path.write_text(json.dumps(row),encoding='utf-8')
                with self.assertRaises(core.BuildError):core.load_baseline(self.line)
                self.assertEqual(json.loads(path.read_text(encoding='utf-8')),row)

    def test_baseline_change_during_resolution_preserves_newer_record(self):
        path=core.baseline_path(self.line)
        path.parent.mkdir(parents=True,exist_ok=True)
        row=dict(format=1,selector_sha256=self.digest,original=self.original)
        changed=dict(row,original=dict(self.original,bundle_version='76.1'))
        def intervene(*_):
            core.write_receipt(path,changed)
            return '71.0'
        core.write_receipt(path,row)
        with patch.object(core,'native_firmware_version',intervene),patch.object(core,'log'),\
                self.assertRaises(core.BuildError):
            core.remember_baseline(self.line)
        self.assertEqual(core.read_private_receipt(path),changed)

    def test_baseline_upgrade_preserves_prior_evidence_once(self):
        path=core.baseline_path(self.line)
        path.parent.mkdir(parents=True,exist_ok=True)
        row=dict(format=1,selector_sha256=self.digest,original=self.original,
                 rollback=dict(self.original,package='packages/demo/'+self.digest[:16]))
        core.write_receipt(path,row)
        with patch.object(core,'native_firmware_version',return_value='72.0'),patch.object(core,'log'):
            for _ in range(2):
                self.assertEqual(core.remember_baseline(self.line)['bundle_version'],'72.0')
        self.assertNotIn('rollback',core.read_private_receipt(path))
        history=list((path.parent/'history'/path.stem).glob('*.json'))
        self.assertEqual(len(history),1)
        self.assertEqual(core.read_private_receipt(history[0]),row)

    def test_preserve_old_rollback_pointer_and_avoid_overwriting_concurrent_saves(self):
        for event in ('same','replace','validation','archive','unwritable','newer-baseline'):
            self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
            with self.subTest(case=event),patch.object(core,'state_root',return_value=self.home):
                path=core.baseline_path(self.line)
                path.parent.mkdir(parents=True,exist_ok=True)
                initial=dict(format=1,selector_sha256=self.digest,original=self.original,extra={'retain':17})
                core.write_receipt(path,initial)
                package=self.home/'packages'/'demo'/self.digest[:16]
                package.mkdir(parents=True)
                profile={'identifier':self.original['bundle_identifier'],'version':'70.0','label':'Example_xy'}
                core.save_rollback_package(self.line,self.original,profile,package)
                current=core.read_private_receipt(path)
                destination=self.home/'packages'/'demo2'/self.digest[:16]
                destination.mkdir(parents=True)
                if event=='same':
                    # A different version must not replace the only usable
                    # pointer, even when the numeric ordering key is equal.
                    original_bytes=path.read_bytes()
                    known=list(self.home.rglob('*'))
                    original_file=path.stat().st_ino
                    for name,v in [('Example_xy','69.9'),('Example_xy','70.0.0'),
                                   ('Example_xy','71.0'),('Example_xy','70.0b'),
                                   ('Other_xy','70.0'),('example_xy','70.0')]:
                        with self.subTest(donor=name,version=v):
                            alternate=dict(profile,identifier='com.apple.'+name,version=v,compatibility_score=400)
                            self.assertIsNone(core.exact_profile([alternate],self.original))
                            with self.assertRaises(core.BuildError):
                                core.save_rollback_package(self.line,self.original,alternate,destination)
                            self.assertEqual(path.read_bytes(),original_bytes)
                            self.assertEqual(path.stat().st_ino,original_file)
                            self.assertCountEqual(self.home.rglob('*'),known)
                    verified=dict(profile,compatibility_score=400)
                    incompatible=dict(verified,compatibility_score=0)
                    self.assertIsNone(core.exact_profile([incompatible],self.original))
                    self.assertEqual(core.exact_profile([incompatible,verified],self.original),verified)
                    for product in ('iPhone18,1','iPad13,2'):
                        for version in ('69.9','70.0','70.0.0','71.0','71.0b',None):
                            expected=(version=='70.0' or version=='71.0' and product.startswith('iPhone'))
                            with self.subTest(device=product,saved=version):
                                self.assertEqual(core._valid_baseline_package_version(dict(product=product),self.original,
                                    profile['identifier'],version,prepared=True),expected)
                applied=self.home/'packages'/'demo'/self.digest[:16] if event=='same' else destination
                modified=dict(current,extra={'retain':29})
                if event=='newer-baseline':modified['original']=dict(self.original,bundle_version='76.1')
                resolve,archive=core._saved_package_path,core._archive_baseline
                def check(*args):
                    target=resolve(*args)
                    if event in ('validation','newer-baseline'):core.write_receipt(path,modified)
                    return target
                def backup(*args):
                    if event=='unwritable':raise OSError('history full')
                    archive(*args)
                    if event=='archive':core.write_receipt(path,modified)
                before=path.stat().st_ino
                with patch.object(core,'_saved_package_path',check),patch.object(core,'_archive_baseline',backup):
                    if event in ('same','replace'):
                        core.save_rollback_package(self.line,self.original,profile,applied)
                        core.save_rollback_package(self.line,self.original,profile,applied)
                    else:
                        with self.assertRaises((core.BuildError,OSError)):
                            core.save_rollback_package(self.line,self.original,profile,applied)
                after=core.read_private_receipt(path)
                if event=='same':self.assertEqual(path.stat().st_ino,before)
                if event in ('same','unwritable'):self.assertEqual(after,current)
                elif event=='replace':
                    self.assertEqual(after['rollback']['package'],applied.relative_to(self.home).as_posix())
                    self.assertEqual(after['extra'],current['extra'])
                else:self.assertEqual(after,modified)
                backups=list((path.parent/'history'/path.stem).glob('*.json'))
                self.assertEqual([core.read_private_receipt(p) for p in backups],
                                 [current] if event in ('replace','archive') else [])

    def test_history_is_append_only_and_type_sensitive(self):
        for case in ('boolean','float','wrong-version','winner','missed-stat','identical'):
            self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
            with self.subTest(case=case),patch.object(core,'state_root',return_value=self.home):
                path=core.baseline_path(self.line)
                path.parent.mkdir(parents=True,exist_ok=True)
                row=dict(format=1,selector_sha256=self.digest,original=self.original,notes={'group':[1]})
                core.write_receipt(path,row)
                core._archive_baseline(path,row)
                archived,=(path.parent/'history'/path.stem).glob('*.json')
                original=archived.read_bytes()
                other=dict(row,notes={'group':[True if case=='boolean' else 1.0 if case=='float' else 57]})
                payload=json.dumps(other).encode()
                if case=='winner':archived.unlink()
                elif case!='identical':archived.write_bytes(payload)
                write=core.write_receipt
                exists=Path.exists
                def concurrent(p,*args,**kwargs):
                    if p==archived and case=='winner':p.write_bytes(payload)
                    return write(p,*args,**kwargs)
                def visible(p,*args,**kwargs):
                    return False if p==archived and case=='missed-stat' else exists(p,*args,**kwargs)
                with patch.object(core,'write_receipt',concurrent),patch.object(Path,'exists',visible),\
                        patch.object(core,'native_firmware_version',return_value='72.0'),patch.object(core,'log'):
                    if case=='identical':
                        core.remember_baseline(self.line)
                        self.assertEqual(archived.read_bytes(),original)
                    else:
                        with self.assertRaises((core.BuildError,OSError)):core.remember_baseline(self.line)
                        self.assertEqual(archived.read_bytes(),payload)
                        self.assertEqual(path.read_bytes(),original)

    def test_baseline_archive_unwritable_does_not_replace_active(self):
        path=core.baseline_path(self.line)
        path.parent.mkdir(parents=True,exist_ok=True)
        row=dict(format=1,selector_sha256=self.digest,original=self.original)
        core.write_receipt(path,row)
        previous=path.read_bytes()
        with patch.object(core,'native_firmware_version',return_value='72.0'),patch.object(core,'log'),\
                patch.object(core,'write_receipt',side_effect=OSError('no space left')),\
                self.assertRaises((core.BuildError,OSError)):
            core.remember_baseline(self.line)
        self.assertEqual(path.read_bytes(),previous)

    def test_baseline_never_uses_last_of_conflicting_fields(self):
        path=core.baseline_path(self.line)
        path.parent.mkdir(parents=True,exist_ok=True)
        body=json.dumps(dict(selector_sha256=self.digest,original=self.original))
        path.write_text(body,encoding='utf-8')
        self.assertEqual(core.load_baseline(self.line),self.original)
        for label,text in (
                ('owner','{"selector_sha256":"someone-else",'+body[1:]),
                ('nested',body.replace('"bundle_version":','"bundle_version":"71.0","bundle_version":')),
                ('float','{"n":1e888,'+body[1:]),
                ('not finite','{"n":NaN,'+body[1:]),
                ('surrogate','{"s":"\\uD800",'+body[1:])):
            path.write_text(text,encoding='utf-8')
            with self.subTest(case=label),self.assertRaises(core.BuildError):
                core.load_baseline(self.line)
            self.assertEqual(path.read_text(encoding='utf-8'),text)

    def test_legacy_history_needs_an_unambiguous_pairing(self):
        state=dict(self.line,slot='kTwo')
        other=dict(self.original,bundle_identifier='com.apple.Other')
        first=dict(self.original,bundle_identifier='com.apple.MTN_cy',slot='kOne')
        second=dict(first,slot='kTwo')
        path=self.home/'a-install-result.json'
        history=dict(before=[self.original,other],desired=[first,second],
                     selector_hashes=[self.digest,'b'*64])
        for field,value in [
                ('before',[self.original]),('desired',[first]),('desired',[first,first]),
                ('before',[dict(self.original,slot='kTwo'),other]),
                ('selector_hashes',[self.digest,self.digest]),('selector_hashes',[self.digest]),
                ('selector_hashes',[self.digest,None]),('desired',[{},second]),
                ('desired',[dict(first,slot='kThree'),second])]:
            with self.subTest(field=field):
                core.write_receipt(path,history|{field:value})
                self.assertIsNone(core.recover_legacy_baseline(state,exact_only=True))
        # A matching SIM may now live in a different slot from the one used
        # when this receipt was saved.
        core.write_receipt(path,history)
        self.assertEqual(core.recover_legacy_baseline(state,exact_only=True),self.original)
        core.write_receipt(path,history|dict(selector_hashes=['b'*64,self.digest]))
        self.assertEqual(core.recover_legacy_baseline(state,exact_only=True),other)

    def test_incomplete_selector_list_cannot_use_older_heuristic(self):
        state=dict(self.line,slot='kOne',product='iPhone18,1',hardware='V53AP')
        before=dict(self.original,product=state['product'],hardware=state['hardware'])
        desired=dict(self.original,bundle_identifier='com.apple.MTN_cy')
        manifest=dict(selector_sha256=self.digest,packages=[dict(desired,role='forward')],prepared_from=before)
        core.write_receipt(self.home/'manifest.json',manifest)
        path=self.home/'a-switch-result.json'
        core.write_receipt(path,dict(before=before,desired=desired))
        self.assertIsNone(core.recover_legacy_baseline(state,exact_only=True))
        self.assertEqual(core.recover_legacy_baseline(state),self.original)
        for ids in [[],[None],False,{},'invalid',None]:
            core.write_receipt(path,dict(before=before,desired=desired,selector_hashes=ids))
            self.assertIsNone(core.recover_legacy_baseline(state))

    def test_receipt_lookup_does_not_visit_the_catalog(self):
        state=dict(self.line,slot='kOne',product='iPhone18,1',hardware='V53AP')
        before=dict(self.original,product=state['product'],hardware=state['hardware'])
        desired=dict(self.original,bundle_identifier='com.apple.MTN_cy')
        prepared=dict(selector_sha256=self.digest,packages=[dict(desired,role='forward')],prepared_from=before)
        path=self.home/'a-switch-result.json'
        cache=self.home/'cdn'
        cache.mkdir()
        core.write_receipt(cache/'manifest.json',prepared)
        seen=[]
        scan=os.scandir
        def watch(path):
            seen.append(Path(path))
            return scan(path)
        with patch.object(os,'scandir',watch):
            self.assertIsNone(core.recover_legacy_baseline(state))
            core.write_receipt(path,dict(before=before,desired=desired))
            self.assertIsNone(core.recover_legacy_baseline(state))
            self.assertNotIn(cache,seen)
            dated=self.home/'packages-7'/'sample'/'prepared'
            dated.mkdir(parents=True)
            core.write_receipt(dated/'manifest.json',prepared)
            self.assertEqual(core.recover_legacy_baseline(state),self.original)
            seen.clear()
            core.write_receipt(path,dict(before=before,desired=desired,selector_hashes=[self.digest]))
            self.assertEqual(core.recover_legacy_baseline(state,exact_only=True),self.original)
            self.assertTrue(all(visit==self.home for visit in seen))

    def test_invalid_legacy_contributes_no_record(self):
        path=self.home/'manifest.json'
        for body in ('[]','{"selector_sha256":"'+self.digest+'","packages":null}', '{"x":NaN}', '[['*1200):
            path.write_text(body,encoding='utf-8')
            self.assertIsNone(core.recover_legacy_baseline(self.line))
        path=self.home/('phone-state-'+self.digest[:16]+'.json')
        body=json.dumps(dict(**self.line,**self.original))
        path.write_text(body,encoding='utf-8')
        self.assertEqual(core.recover_private_state_baseline(self.line),self.original)
        path.write_text('{"bundle_version":"71.0",'+body[1:],encoding='utf-8')
        self.assertIsNone(core.recover_private_state_baseline(self.line))

    def test_bound_and_non_alias(self):
        from storage_safety import receipt
        path=self.home/'test.json'
        path.write_bytes(b'{"x":1}')
        self.assertEqual(receipt(path,7),{'x':1})
        with self.assertRaises(OSError):receipt(path,6)
        os.link(path,self.home/'alias.json')
        with self.assertRaises(OSError):receipt(path)


if __name__=='__main__':
    unittest.main()
