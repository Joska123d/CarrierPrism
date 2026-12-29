"""Repeatable network handoff checks for the manual catalogue and download buttons."""
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ.update(USBMUXD_SOCKET_ADDRESS='127.0.0.1:0',CARRIER_CDN_OFFLINE='1',CARRIER_CDN_BUNDLE_ROOT='')
from carrier_cdn import probe, snapshot, provider
from carrier_cdn.errors import IndexError as BadIndex
import cs_packages as pk


class ReferenceFlow(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch('socket.create_connection',side_effect=AssertionError('offline test')))
        self.enterContext(patch.object(probe,'_reports',{}))
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.p=provider.DynamicProvider(index_root=root/'index',cache_root=root/'cache',offline=False)
        self.t=dict(product='iPhone14,5',hardware='D17AP',build='99Z100',version='99.0')
        self.data=dict(device='iPhone14,5',hardware='d17',build='99Z100',ios='99.0',
                       catalogReview=1,source_url='https://invalid.example/test.ipsw',profiles={})
        self.index=self.enterContext(patch.object(self.p,'index_for',return_value=self.data))
        self.refresh=self.enterContext(patch.object(self.p,'assess_release'))
        self.req=Mock()
        self.assertIsNone(snapshot.catalog('iPhone14,5','99Z100','D17AP'))

    def check(self):
        pk.online_check(self.p,self.t,self.req)
        self.index.assert_called_with(self.t['product'],self.t['build'],self.t['hardware'])

    def test_manual_retry_after_unavailable_source(self):
        probe._reports[probe._report_key(self.data)]=(0,{'state':'pending'})
        self.assertTrue(pk.needs_reference(self.p,self.data))
        self.check()
        self.refresh.assert_called_once_with(self.data,force=True)
        self.req.meter.assert_called_once()
        self.assertEqual(self.req.meter.call_args.args[0],'catalog')
        self.assertEqual(probe.report(self.data)['state'],'pending')

    def test_no_probing_without_consent(self):
        self.p.offline=True
        self.check()
        self.p.offline=False
        self.p.bundle_root=self.p.index_root
        self.check()
        self.assertFalse(pk.needs_reference(self.p,self.data))
        self.p.bundle_root=None
        self.index.return_value=None
        self.check()
        self.assertFalse(pk.needs_reference(self.p,None))
        self.req.meter.assert_not_called()
        self.refresh.assert_not_called()

    def test_embedded_reference_preserves_fast_path(self):
        self.t.update(product='iPhone18,1',hardware='V53AP',version='27.2.1',build='24B156')
        self.data.update(device='iPhone18,1',hardware='v53',ios='27.2.1',build='24B156')
        table=snapshot.catalog('iPhone18,1','24B156','V53AP')
        self.assertTrue(table)
        self.data['profiles']={k:{} for k in table}
        self.assertFalse(pk.needs_reference(self.p,self.data))
        self.check()
        self.refresh.assert_not_called()
        self.data['recheck']=True
        self.check()
        self.refresh.assert_called_once_with(self.data,force=False)

    def test_explicit_preview_honors_disk_mode_and_existing_denials(self):
        for state in ('invalid','format','unconfirmed','ready','ota','adapted','rotated','pending'):
            probe._reports[probe._report_key(self.data)]=(0,{'state':state})
            self.p.offline=True
            pk.online_check(self.p,self.t,self.req,details=True)
            self.refresh.assert_not_called()
            self.p.offline=False
            pk.online_check(self.p,self.t,self.req,details=True)
            if state in ('invalid','format','unconfirmed'):
                self.refresh.assert_not_called()
            else:
                self.refresh.assert_called_once_with(self.data,force=True)
            self.refresh.reset_mock()

    def test_partial_catalog_needs_live_evidence_only_online_and_pending(self):
        self.data.update(device='iPad13,2',hardware='j308',build='22C5125e',ios='18.2')
        self.t.update(product='iPad13,2',hardware='J308AP',build='22C5125e',version='18.2')
        complete={k+'.bundle':{} for k in ('MTS_ru','MySIM','Orange')}
        self.data['profiles']=complete
        tables=({'MTS_ru.bundle':bytes(32)},dict(complete,Extra={}),
                {'MTS_ru.bundle':{},'MySIM.BUNDLE':{},'Orange.bundle':{}})
        for table in tables:
            with self.subTest(count=len(table)), patch.object(snapshot,'catalog',return_value=table):
                self.refresh.reset_mock()
                self.p.offline=True
                self.check()
                self.refresh.assert_not_called()
                self.p.offline=False
                self.assertTrue(pk.needs_reference(self.p,self.data))
                self.check()
                self.refresh.assert_called_once_with(self.data,force=True)
                probe._reports[probe._report_key(self.data)]=(0,{'state':'ready','verified':2})
                self.check()
                self.refresh.assert_called_once()
                probe._reports.clear()

    def test_cached_catalog_cannot_be_mutated_through_a_shared_reference(self):
        key=('iPhone18,1','24B156','V53AP')
        table=snapshot.catalog(*key)
        name=next(iter(table))
        value=table[name]
        try:
            with self.assertRaises(TypeError):
                table[name]=bytes(32)
            self.assertEqual(value,snapshot.lookup(*key,name))
        finally:
            snapshot.catalog.cache_clear()

    def test_never_retry_decided_or_restricted_automatically(self):
        for state in ('ota','ready','rotated','adapted','format','invalid','unconfirmed'):
            with self.subTest(state=state):
                probe._reports[probe._report_key(self.data)]=(0,{'state':state})
                self.assertFalse(pk.needs_reference(self.p,self.data))
                self.check()
                self.assertEqual(probe.report(self.data)['state'],state)
        self.refresh.assert_not_called()

    def test_different_board_or_version_cannot_refresh(self):
        for key,bad in (('hardware','D19AP'),('version','98.9'),('product','iPhone14,3'),('build','99Z109')):
            with self.subTest(key=key),self.assertRaises(BadIndex):
                pk.online_check(self.p,{**self.t,key:bad},self.req)
        self.refresh.assert_not_called()
        self.req.meter.assert_not_called()

    def test_session_evidence_not_shared_with_new_directory(self):
        probe._reports[probe._report_key(self.data)]=(0,{'state':'ready'})
        self.check()
        self.refresh.assert_not_called()
        self.data['profiles']['New.bundle']={'identifier':'com.apple.New','version':'1.0'}
        self.check()
        self.refresh.assert_called_once_with(self.data,force=True)
        self.assertEqual(probe.report(self.data)['state'],'pending')

    def test_two_second_floor_for_manual_retry(self):
        key=probe._report_key(self.data)
        probe._reports[key]=(100,{'state':'pending'})
        with patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'1'}),patch.object(probe.time,'monotonic',return_value=103),patch.object(probe.reference,'_official') as check:
            self.assertEqual(probe.refresh(self.data,force=True)['state'],'pending')
            check.assert_not_called()
        self.enterContext(patch.object(probe,'network_disabled',new=lambda:False))
        with patch.object(probe.time,'monotonic',return_value=101),patch.object(probe.reference,'_official') as check:
            probe.refresh(self.data,force=True)
            check.assert_not_called()
        with patch.object(probe.time,'monotonic',return_value=103),patch.object(probe.reference,'_official',return_value=False) as check:
            probe.refresh(self.data)
            check.assert_not_called()
            self.assertEqual(probe.refresh(self.data,force=True)['state'],'pending')
            check.assert_called_once()


if __name__=='__main__':
    unittest.main()
