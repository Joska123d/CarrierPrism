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
        refresh=st.cache_selection(root,models,board)
        self.assertEqual(st.remove_selection(root,models,refresh,board),1)
        self.assertFalse(dest.exists())
        self.assertTrue(other.is_dir())
        self.assertEqual(st.remove_selection(root,models,st.cache_selection(root,models)),1)
        self.assertFalse(other.exists())
        check_neighbours()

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
            self.assertIn('iPhone 17 Pro',gui.ask.call_args.args[1])
            self.assertIn('Папок пакетов — 1',gui.ask.call_args.args[1])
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

    def test_display_budget(self):
        display=provider._Display()
        display.remaining=12
        display.remember('a',{},self.src,{'carrier.plist':b'confirmed'})
        display.remember('b',{},self.src,{'carrier.plist':b'too big'})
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
        self.asset=dict(name='CarrierPrism-8.10.2-Portable-Windows-x64.zip',state='uploaded',size=123,
                        browser_download_url='https://invalid.example/download.exe')
        self.post=dict(prerelease=False, draft=False, tag_name='v8.10.2', published_at='2026-01-01T10:00:00Z',
                       assets=[self.asset],body='Untrusted release notes')

    def test_only_public_version_ever_returned(self):
        import cs_operations as op
        w=op.Workspace(files_only=True,engine=Mock())
        data=w.execute('app_release',{'token':'not-for-publication'},None)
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

    def test_incomplete_upload_is_not_an_update(self):
        for attr in [dict(state='new'),dict(size=0),dict(size=True),dict(name='other.zip')]:
            with self.subTest(**attr):
                self.post['assets']=[dict(self.asset,**attr)]
                self.assertEqual(self.probe.check_app_release()['state'],'pending')
                self.assertEqual(self.probe._version_hint(),'')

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
        self.line=dict(imsi='001010000000001',iccid='890100000000000001')
        self.original=dict(bundle_identifier='com.apple.Example_xy',bundle_version='70.0')
        self.digest=core.selector_digest(self.line)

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
                self.assertEqual(len(attempts),fail)
                self.assertEqual(core.recovery_bundle_state(self.line)[1]['case'],'older' if fail<5 else 'newer')
                self.assertEqual(core.pending_recovery_bundle_state(self.line)[0],'valid' if fail<5 else 'absent')
                self.assertFalse(core._recovery_journal(root).exists())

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
