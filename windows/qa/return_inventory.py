"""Local return diagnostics, using only private disposable data and synthetic USB."""
from contextlib import nullcontext
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from session_state import connected, op, Request
from reconnect import A, B, view
from gui_backend import Engine
from tablets import DEVICE as IPAD, sample

c=op.core


class Inventory(unittest.TestCase):
    def setUp(self):
        self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.enterContext(patch.object(c,'state_root',return_value=self.home))
        self.enterContext(patch.object(c,'log'))
        self.enterContext(patch.object(c,'load_catalog',return_value=[]))
        self.enterContext(patch.object(c,'device_operation_lock',return_value=nullcontext()))
        self.enterContext(patch.object(c,'prepare_package',side_effect=AssertionError('unexpected build')))
        self.enterContext(patch.object(c,'execute_plan',side_effect=AssertionError('unexpected write')))
        self.usb=self.enterContext(patch.object(op,'read_usb_ids',return_value=('unit-A',)))
        self.ws=connected()
        self.engine=self.ws.engine=Engine(c)
        self.setup_phone(A,B)
        self.files=self.home/'example'
        self.files.mkdir()
        (self.files/'file').write_bytes(b'test')

    def setup_phone(self,*lines,**kwargs):
        self.ws.eligible_slots=frozenset(r['slot'] for r in lines)
        self.engine.snapshot=view(*lines,**kwargs)
        self.engine.read=lambda:view(*lines,**kwargs)

    def call(self,success=True,**args):
        messages=[]
        request=Request(1,'return_files',self.ws,messages.append)
        old=self.ws.handle
        before={p:p.read_bytes() for p in self.home.rglob('*') if p.is_file()}
        with patch.object(c,'_recover_recovery_commit',side_effect=AssertionError('implicit repair')):
            result=request.execute({'handle':old,**args})
        self.assertEqual(before,{p:p.read_bytes() for p in self.home.rglob('*') if p.is_file()})
        self.assertFalse(any(ev['type']=='confirm' for ev in messages))
        for value in (A['imsi'],B['iccid'],str(self.home),A['udid'],c.selector_digest(A),old):
            if value:self.assertNotIn(value,json.dumps([messages,result],ensure_ascii=False))
        self.assertEqual(result['success'],success,result)
        if not success:return result
        self.assertEqual(self.ws.handle,old)
        self.assertFalse(self.ws.pending or self.ws.observation)
        return result['data']['lines']

    def baseline(self,line):
        data={'selector_sha256':c.selector_digest(line),'original':c._identity(line)}
        path=c.baseline_path(line)
        path.parent.mkdir(parents=True,exist_ok=True)
        c.write_receipt(path,data)
        return path

    def save(self,line,pending=False,**meta):
        return c.save_recovery_bundle(line,self.files,'com.apple.Example_xy','73.1',
                                      metadata=meta,pending=pending)

    def test_partial_history_and_other_device(self):
        self.save(A,device=view(A,B))
        self.save(B,device=view(A,B,udid='QA-other'))
        current=self.call()
        self.assertEqual(current['kOne']['point'],dict(state='stored',name='Example_xy',version='73.1'))
        self.assertEqual(current['kTwo']['point'],dict(state='other'))
        self.save(A,True,device=view(A,B))
        self.assertEqual(self.call()['kOne']['point']['state'],'draft')
        (c.recovery_dir(A)/'pending'/'file').write_bytes(b'different')
        self.assertEqual(self.call()['kOne']['point'],dict(state='damaged'))

    def test_no_substitute_for_legacy_future_or_incomplete_copy(self):
        self.save(A)
        self.assertEqual(self.call()['kOne']['point'],dict(state='legacy'))
        meta=c.recovery_dir(A)/'metadata.json'
        c.write_receipt(meta,dict(c.read_private_receipt(meta),format=3))
        self.assertEqual(self.call()['kOne']['point'],dict(state='unsupported'))
        c._recovery_journal(c.recovery_dir(A)).write_bytes(b'{')
        self.assertEqual(self.call()['kOne']['point'],dict(state='interrupted'))

    def test_tablet_exact_catalog_only(self):
        line=dict(A,**IPAD,bundle_identifier='com.apple.MegaFon_ru',bundle_version='74.0')
        self.setup_phone(line,**IPAD)
        self.baseline(line)
        row=sample('MegaFon_ru')
        with patch.object(c,'cached_rollback_package',side_effect=AssertionError('phone-only cache')), \
             patch.object(c,'inspect_recovery_state',side_effect=AssertionError('phone-only point')):
            for patch_ in ({},{'hardware':'J999AP'},{'device':'iPad16,3'},{'build':'24C65'},{'index_ios':'27.2'}):
                self.engine.rows=[dict(row,cdn=dict(row['cdn'],**patch_))]
                current=self.call()['kOne']
                self.assertEqual(current['point'],dict(state='tablet'))
                self.assertEqual(current['package']['state'],'absent' if patch_ else 'listed')

    def test_damaged_and_general_baselines(self):
        a=self.baseline(A)
        self.baseline(dict(B,bundle_identifier='com.apple.Unknown'))
        a.write_bytes(b'{')
        current=self.call()
        self.assertEqual(current['kOne']['baseline'],dict(state='unreadable'))
        self.assertEqual(current['kTwo']['baseline'],dict(state='general'))
        self.assertTrue(all(v['package']==dict(state='unchecked') for v in current.values()))

    def test_file_changes_during_inspection(self):
        original={'original':c._identity(A)}
        with patch.object(c,'_baseline_record',side_effect=(original,dict(original,changed=True),None)), \
             patch.object(c,'cached_rollback_package',return_value=None):
            current=self.call()
        self.assertEqual(current['kOne']['baseline'],dict(state='changed'))
        self.assertEqual(current['kOne']['package'],dict(state='unchecked'))

    def test_companion_drift_consumes_session(self):
        self.engine.read=lambda:view(A,dict(B,bundle_version='72.0'))
        self.call(False)
        self.assertFalse(self.ws.pending or self.ws.handle or self.engine.snapshot)

    def test_cancel_never_leaves_a_write_offer(self):
        from carrier_cdn.download_retry import ReadStopped
        with patch.object(op,'return_files',side_effect=ReadStopped('stop')):
            self.assertEqual(self.call(False)['code'],'cancelled')
        self.assertFalse(self.ws.pending)
        self.assertTrue(self.ws.verified)
        self.call()

    def test_stop_after_first_record_does_not_read_companion(self):
        response=[]
        request=Request(1,'return_files',self.ws,response.append)
        seen=[]
        def cancel(line):
            seen.append(line['slot'])
            request.cancel()
        with patch.object(c,'_baseline_record',cancel), \
             patch.object(c,'inspect_recovery_state',side_effect=AssertionError('ignored stop')):
            result=request.execute(dict(handle=self.ws.handle))
        self.assertEqual(seen,['kOne'])
        self.assertFalse(result['success'] or self.ws.pending or self.ws.observation)
        self.assertEqual(result['code'],'cancelled')
        self.assertTrue(self.ws.verified)
        self.call()

    def test_invalid_cached_pointer_is_distinct_from_absent(self):
        path=self.baseline(A)
        marker=self.home/'private-value'
        marker.write_bytes(b'do not use')
        c.write_receipt(path,dict(c.read_private_receipt(path),rollback={'package':str(marker)}))
        self.baseline(B)
        first,second=self.call().values()
        self.assertEqual(first['package'],dict(state='unconfirmed'))
        self.assertEqual(second['package'],dict(state='absent'))
        # A local receipt without a prepared rollback can match just the
        # included version, the Apple version, both, or neither.
        app=dict(identifier=B['bundle_identifier'],version=B['bundle_version'],compatibility_score=400)
        apple=dict(app,cdn=dict(device=B['product'],build=B['build']))
        for state,rows in [('included',[app]),('listed',[apple]),('both',[apple,app]),('both',[app,apple]),
                           ('listed',[dict(app,version='72.0'),apple]),('included',[app,dict(apple,identifier='com.apple.Other')])]:
            self.engine.rows=rows
            one,two=self.call().values()
            self.assertEqual(one['package'],dict(state='unconfirmed'))
            self.assertEqual(two['package'],dict(state=state,name='MTN_cy',version=B['bundle_version']))
        self.engine.rows=[dict(app,version='72.0')]
        self.assertEqual(self.call()['kTwo']['package'],dict(state='absent'))

    def test_no_partial_results_or_target_injection(self):
        for fields in (dict(slots=['kOne']),dict(ticket='item'),dict(handle='stale')):
            self.call(False,**fields)
        self.usb.side_effect=[('unit-A',),('unit-B',)]
        self.call(False)
        self.assertFalse(self.ws.pending or self.ws.handle)
        self.ws.files_only=True
        self.call(False)


if __name__=='__main__':
    unittest.main()
