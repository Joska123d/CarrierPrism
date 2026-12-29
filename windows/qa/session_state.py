"""Session lifetime across failed reads. No USB hardware or web requests."""
from __future__ import annotations

import os
import contextlib
import json
import sys
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, patch

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT/'engine'), str(ROOT/'engine/lib'), str(ROOT/'qa')]
os.environ.update(USBMUXD_SOCKET_ADDRESS='127.0.0.1:0', CARRIER_CDN_OFFLINE='1')

import cs_operations as op
import device_reconnect as reconnect
from cs_service import Request
from reconnect import A, B, view


class CallbackLifetime(unittest.TestCase):
    def test_worker_must_not_approve_another_threads_confirmation(self):
        from concurrent.futures import ThreadPoolExecutor
        from contextvars import copy_context
        from gui_backend import Engine
        with patch.object(op.core,'load_catalog',return_value=[]):
            engine=Engine(op.core)
            other=Engine(op.core)
        seen=[]
        ask=Mock(return_value=True)
        with engine.callbacks(seen.append,ask),ThreadPoolExecutor(1) as pool:
            def read():
                op.core.print('foreign')
                return op.core.confirm_action('INSTALL')
            self.assertFalse(pool.submit(copy_context().run,read).result(3))
            ask.assert_not_called()
            self.assertFalse(seen)
            def competing():
                with engine.callbacks(lambda x:None,ask):pass
            with self.assertRaises(op.core.BuildError):
                pool.submit(competing).result(3)
            def second():
                out=[]
                with other.callbacks(out.append,lambda *_:False):
                    op.core.print('two')
                    self.assertFalse(op.core.confirm_action('RESET'))
                return out
            self.assertEqual(pool.submit(second).result(3),['two\n'])
            self.assertTrue(op.core.confirm_action('INSTALL'))
            op.core.print('one')
            self.assertEqual(seen,['one\n'])
        ask.assert_called_once()

    def test_completed_and_aborted_commands_release_session_references(self):
        import gc
        import weakref
        from gui_backend import Engine
        class Listener:
            def emit(self,text): pass
            def ask(self,*args): return True
        core=SimpleNamespace(load_catalog=lambda:[],scrub=str)
        eng=Engine(core)
        original=eng.emit,eng.ask,eng.transcript
        for error in (False,True):
            with self.subTest(error=error):
                recipient=Listener()
                ref=weakref.ref(recipient)
                try:
                    with eng.callbacks(recipient.emit, recipient.ask):
                        op.core.print("Только во время запроса")
                        self.assertTrue(eng.transcript)
                        if error:raise LookupError
                except LookupError:pass
                del recipient
                gc.collect()
                self.assertIsNone(ref())
                self.assertEqual((eng.emit,eng.ask,eng.transcript),original)
                self.assertFalse(eng.ask('CLEAR',''))
                self.assertFalse(hasattr(core,'print') or hasattr(core,'input'))

    def test_nested_callbacks_are_scoped_even_after_failure(self):
        from gui_backend import Engine
        outer,inner=[],[]
        core=SimpleNamespace(load_catalog=lambda:[],scrub=str,input='outside')
        eng=Engine(core)
        with eng.callbacks(outer.append,lambda *_:False):
            from contextvars import copy_context
            op.core.print('one')
            with self.assertRaises(RuntimeError):
                with eng.callbacks(inner.append,lambda *_:True):
                    op.core.print('two')
                    old=copy_context()
                    raise RuntimeError
            old.run(op.core.print,'too late')
            self.assertFalse(old.run(op.core.confirm_action,'RESET'))
            self.assertFalse(eng.ask('CLEAR',''))
            op.core.print('three')
            self.assertEqual(eng.transcript,outer)
        self.assertEqual(core.input,'outside')
        self.assertEqual((outer,inner),(['one\n','three\n'],['two\n']))


class SystemRelease(unittest.TestCase):
    def test_whole_shipped_version_menu(self):
        release_list=json.loads((ROOT/'app/Assets/Builds.json').read_text(encoding="utf-8-sig"))
        for rows in release_list.values():
            for entry in rows:
                plain=op.core._full_ios_tuple(entry['version'])
                self.assertGreaterEqual(plain,(18,0))
                self.assertEqual(op.core._full_ios_tuple(entry['label']),plain,entry)
                self.assertTrue(op.core.ios_capabilities(entry['version'],channel=entry['channel'])[entry['channel']])

    def test_numeric_system_floor_and_bounded_version(self):
        for value in ('17.7.5','',None,18,True,18.1, '27.4bad','27.3.','20..1','21.3_1','２７.４',
                      '27.3.1.2.3','019.0','27.3.'+'1'*5000,'27.4 beta other','210foo'):
            with self.subTest(case=str(value)[:20]):
                current=op.core.ios_capabilities(value)
                self.assertFalse(any(current[name] for name in ('install','reset')))
        for value in ('18','18.0','18.1.1','27.4','28.0','28.1.1.1','28.0 RC','28.0 beta 2'):
            with self.subTest(value=value):
                current=op.core.ios_capabilities(value)
                self.assertTrue(all(current[name] for name in ('read','fetch','install','reset')))
        self.assertTrue(op.core.ios_capabilities('28.0 beta 1')['beta'])
        self.assertTrue(op.core.ios_capabilities('28.0 RC 2')['rc'])
        self.assertFalse(op.core.ios_capabilities('unknown')['stable'])
        self.assertFalse(op.core.ios_capabilities('27.4',channel='unknown')['stable'])
        self.assertNotIn('выполнены',op.core.ios_capabilities('27.4',channel='beta')['warning'])

    def test_checking_minimum_is_local(self):
        with patch.object(op.core,'_cdn_integration') as provider:
            op.core.require_supported_ios(dict(product='iPhone18,1',hardware='V53AP',version='27.4',build='24D5036h'))
            provider.assert_not_called()


def connected():
    eng = SimpleNamespace(core=op.core, snapshot=view(A, B), rows=[1], dynamic_rows=[1], last_read_usb_id='unit-A')
    scope = op.Workspace(engine=eng)
    scope.connection = 'session-A'
    scope.handle = 'view-A'
    scope.view_key = 'context-A'
    scope.view_stamp = scope.plan_identity = b'test-identity'
    scope.devices = ('unit-A',)
    scope.selection = {'test': 'one'}
    scope.pending = ('item', 'updates', {'updates': []})
    scope.verified = True
    return scope


class USBSession(unittest.TestCase):
    def test_preview_owns_the_usb_session_until_its_last_result(self):
        for action in sorted(op.PREVIEWS):
            for after in [(), ('unit-B',), ('unit-A','unit-B'), OSError('private'), ('unit-A',)]:
                scope=connected()
                req=Mock(stopped=Mock(return_value=False))
                def complete(*args):
                    if action!='return_files':
                        scope.pending=('new',action,{'updates':[]})
                    return {'up_to_date':True}
                with self.subTest(action=action,after=after), \
                        patch.object(op,'read_usb_ids',side_effect=[scope.devices,after]) as probes, \
                        patch.object(scope,'prepare',side_effect=complete), \
                        patch.object(op,'return_files',side_effect=complete):
                    if after==scope.devices:
                        self.assertTrue(scope._execute(action,{'handle':'view-A'},req)['up_to_date'])
                        self.assertTrue(scope.verified and scope.handle=='view-A')
                    else:
                        with self.assertRaises(op.core.BuildError):
                            scope._execute(action,{'handle':'view-A'},req)
                        self.assert_revoked(scope)
                    self.assertEqual(probes.call_count,2)

    def test_preview_rejects_stale_session_but_plain_stop_preserves_view(self):
        for action in sorted(op.PREVIEWS):
            for stopped in (True,False):
                scope=connected()
                req=Mock(stopped=Mock(return_value=False))
                problem=op.ReadStopped if stopped else op.core.BuildError
                with self.subTest(action=action,stopped=stopped), \
                        patch.object(op,'read_usb_ids',return_value=scope.devices), \
                        patch.object(scope,'prepare',side_effect=problem('changed')), \
                        patch.object(op,'return_files',side_effect=problem('changed')):
                    with self.assertRaises(problem):
                        scope._execute(action,{'handle':'view-A'},req)
                    self.assertIsNone(scope.pending)
                    self.assertEqual(bool(scope.handle),stopped)
                    self.assertEqual(bool(scope.engine.snapshot),stopped)
                    self.assertEqual(bool(scope.selection),stopped)
                    self.assertEqual(bool(scope.verified),stopped)
                    if not stopped:
                        with self.assertRaises(op.core.BuildError):
                            scope._execute('reset',{'handle':'view-A','slots':['kOne']},req)

    def test_device_commands_must_not_implicitly_discard_a_second_selection(self):
        chosen = dict(choices={'kOne':'test'})
        slots = dict(slots=['kTwo'])
        for action,fields,extra in (
                ('bind',chosen,slots),('reset',slots,chosen),
                ('restore',slots,dict(ticket='item')),('apply',dict(ticket='item',**slots),chosen),
                ('updates',{},slots),('rollback',{},chosen)):
            for ambiguous in (True,False):
                scope = connected()
                scope.eligible_slots=frozenset({'kOne','kTwo'})
                args=dict(handle=scope.handle,**fields)
                if ambiguous:args.update(extra)
                with self.subTest(action=action,ambiguous=ambiguous), \
                        patch.object(op,'read_usb_ids',return_value=('unit-A',)), \
                        patch.object(scope,'operate',return_value=dict(status='cancelled')) as act, \
                        patch.object(scope,'prepare',return_value=dict(ticket='ok')) as offer:
                    if ambiguous:
                        with self.assertRaises(op.core.BuildError):
                            scope._execute(action,args,Mock())
                        self.assertFalse(scope.pending)
                        if action in op.WRITES:self.assertFalse(scope.handle)
                        act.assert_not_called()
                        offer.assert_not_called()
                    else:
                        scope._execute(action,args,Mock(stopped=Mock(return_value=False)))
                        self.assertEqual(act.call_count,int(action in op.WRITES))
                        self.assertEqual(offer.call_count,int(action not in op.WRITES))

    def assert_revoked(self, scope):
        self.assertFalse(scope.handle or scope.verified or scope.pending or scope.selection)
        self.assertFalse(scope.view_stamp or scope.plan_identity or scope.view_key)
        self.assertFalse(scope.engine.snapshot or scope.engine.last_read_usb_id)
        self.assertFalse(scope.engine.rows or scope.engine.dynamic_rows)
        self.assertNotEqual(scope.connection, 'session-A')

    def test_disconnect_before_dispatch_does_not_restore_authorization(self):
        for state in [(), ('unit-B',), ('unit-A','unit-B'), OSError('private')]:
            for method in ('bind','reset','restore','updates','rollback','apply'):
                with self.subTest(state=type(state).__name__, method=method):
                    scope = connected()
                    args = {'handle':scope.handle}
                    with patch.object(op,'read_usb_ids',side_effect=[state, ('unit-A',), ('unit-A',)]), \
                            patch.object(scope,'operate') as operate, patch.object(scope,'prepare') as prepare:
                        with self.assertRaises((op.core.BuildError, OSError)):
                            scope._execute(method, args, Mock())
                        self.assert_revoked(scope)
                        self.assertEqual(scope.usb()['state'], 'one')
                        with self.assertRaises(op.core.BuildError):
                            scope._execute(method, args, Mock())
                        operate.assert_not_called()
                        prepare.assert_not_called()

    def test_probe_preserves_only_an_observation_and_never_its_handle(self):
        for failure in [ConnectionRefusedError('driver'), TimeoutError('driver')]:
            scope = connected()
            observation = scope.observation = object()
            with patch.object(op,'read_usb_ids',side_effect=failure):
                report = scope.usb()
            self.assertEqual(report['session'], '')
            self.assert_revoked(scope)
            self.assertIs(scope.observation, observation)

    def test_unrelated_stale_client_does_not_clear_a_valid_view(self):
        scope = connected()
        with patch.object(op,'read_usb_ids',return_value=('unit-A',)) as lookup:
            with self.assertRaises(op.core.BuildError):
                scope._execute('reset', {'handle':'stale'}, Mock())
            lookup.assert_not_called()
            self.assertTrue(scope.check_connected())
        self.assertTrue(scope.verified and scope.selection and scope.handle and scope.pending)
        self.assertEqual(scope.view_key, 'context-A')


class ReadPermissions(unittest.TestCase):
    def issue(self, snapshot, public, *, ready=True):
        ws = connected()
        eng = ws.engine
        eng.view_identity = Mock(return_value=b'test-identity')
        def read():
            eng.snapshot = snapshot
            eng.last_read_usb_id = 'unit-A'
            eng.rows = []
            return {}
        eng.refresh = read
        data = dict(ready=ready, lines=public, warning='')
        req = Mock()
        req.stopped.return_value = False
        with patch.object(op,'read_usb_ids',return_value=('unit-A',)), \
                patch.object(op,'device_view',return_value=data), patch.object(op,'histories'):
            report = ws.read(req)
        return ws, report

    def test_can_observe_without_a_write_handle(self):
        for ready in (True,False):
            for missing in ('kOne','kTwo'):
                data=view(*(dict(row,bundle_identifier="com.apple.Unknown") if row["slot"]==missing
                            else row for row in (A,B)))
                scope,report=self.issue(data,{s:dict(usable=ready) for s in ("kOne","kTwo")},ready=ready)
                self.assertFalse(report["handle"] or scope.eligible_slots or scope.verified)
                self.assertTrue(all(x.get("identified") is True for x in report["lines"].values()))
        scope,report=self.issue(view(A),{"kOne":dict(usable=False),"kTwo":dict(usable=False)})
        self.assertTrue(report["lines"]["kOne"]["identified"])
        self.assertFalse(report["lines"]["kTwo"]["identified"])
        self.assertFalse(scope.verified or report["handle"])
        for bad in (dict(B,iccid=A["iccid"]),dict(B,conflict=True)):
            _,report=self.issue(view(A,bad),{s:dict(usable=False)for s in ('kOne','kTwo')})
            self.assertFalse(any(x["identified"] for x in report["lines"].values()))

    def test_unknown_active_profile_is_browsable_but_has_no_write_handle(self):
        for slot, blank in [("kOne", dict(bundle_identifier="com.apple.Unknown")),
                            ("kTwo", dict(bundle_identifier="")),
                            ("kTwo", dict(bundle_version="0.0"))]:
            with self.subTest(slot=slot, blank=blank):
                rows = [dict(row, **blank) if row["slot"] == slot else row for row in (A, B)]
                ws, report = self.issue(view(*rows), {s: dict(usable=True) for s in ("kOne", "kTwo")})
                self.assertTrue(report["ready"])
                self.assertFalse(ws.eligible_slots or ws.verified or report["handle"] or report["context"])
                for record in report["lines"].values():
                    self.assertFalse(record["usable"])
                    self.assertIn("SIM 1" if slot == "kOne" else "SIM 2", record["status"])
                with patch.object(ws, "operate") as transfer:
                    with self.assertRaises(op.core.BuildError):
                        ws._execute("reset", {"handle": report["handle"], "slots": ["kOne"]}, Mock())
                    transfer.assert_not_called()
        resumed, clean = self.issue(view(A, B), {s: dict(usable=True) for s in ("kOne", "kTwo")})
        self.assertTrue(resumed.verified and clean["handle"])
        self.assertEqual(resumed.eligible_slots, {"kOne", "kTwo"})

    def test_incomplete_owner_is_read_only(self):
        for snapshot in (view(A, dict(B, conflict=True)), view(A, dict(B, iccid='')),
                         view(A, udid=None), view(A, dict(B, udid='other')), view(A, dict(B, iccid=A['iccid']))):
            with self.subTest(count=len(snapshot['lines'])):
                scope, report = self.issue(snapshot, {'kOne': dict(usable=True), 'kTwo': dict(usable=False)})
                self.assertTrue(report['ready'])
                self.assertFalse(report['handle'] or scope.verified or scope.selection)
                self.assertFalse(report['lines']['kOne']['usable'])
                self.assertNotIn(A['imsi'], repr(report))

    def test_empty_second_slot_does_not_block_a_known_card(self):
        scope, report = self.issue(view(A, dict(slot='kTwo')), {'kOne':dict(usable=True)})
        self.assertTrue(report['handle'] and scope.verified)
        self.assertTrue(report['lines']['kOne']['usable'])

    def test_unavailable_line_cannot_be_submitted_from_an_older_card(self):
        for method in ('bind','reset','restore','apply'):
            with self.subTest(method=method):
                scope, report = self.issue(view(A, B), {'kOne':dict(usable=True), 'kTwo':dict(usable=False)})
                self.assertTrue(report['handle'])
                args = dict(handle=scope.handle)
                if method=='bind':args.update(choices={'kTwo':'test'})
                else:args.update(slots=['kTwo'])
                if method=='apply':args.update(ticket='item')
                with patch.object(op,'read_usb_ids',return_value=('unit-A',)), \
                        patch.object(scope,'operate') as operate:
                    with self.assertRaises(op.core.BuildError):
                        scope._execute(method, args, Mock())
                    operate.assert_not_called()
                    self.assertFalse(scope.handle)

    def test_bad_selection_shape_does_not_reach_bind(self):
        scope, _ = self.issue(view(A), {'kOne': dict(usable=True)})
        with patch.object(op,'read_usb_ids',return_value=('unit-A',)), \
                patch.object(scope,'operate') as operate:
            with self.assertRaises(op.core.BuildError):
                scope._execute('bind', dict(handle=scope.handle, choices=[{}]), Mock())
            operate.assert_not_called()
            self.assertFalse(scope.eligible_slots)


class SelectionScope(unittest.TestCase):
    def test_same_network_code_but_new_carrier_rule(self):
        import gui_backend
        state=connected()
        eng=state.engine
        stamp=gui_backend.Engine.view_identity(eng)
        req=SimpleNamespace(confirmed=True,targets={'kOne':('Test','78.1')})
        with op.protect_selection(eng,['kOne'],req):
            reconnect.check_selection(view(A, dict(B,gid1='1244')),['kOne'])
            for left,right in ((dict(A,gid1='FA3207'),B),(A,dict(B,gid1='fa3207'))):
                with self.assertRaises(op.core.BuildError):
                    reconnect.check_selection(view(left,right), ['kOne'])
                eng.snapshot = view(left,right)
                self.assertNotEqual(stamp,gui_backend.Engine.view_identity(eng))
                changed, old = (left,A) if left!=A else (right,B)
                self.assertIsNone(op.core._restart_line(eng.snapshot,op.core.selector_digest(changed),old))

    def test_exact_intent_in_both_stages_of_rollback(self):
        state = connected()
        goal = {'kOne': ('Test','74.0')}
        native = {'kOne': ('Tele2_ru','74.0')}
        req = SimpleNamespace(confirmed=True,targets=goal,planned_action='ROLLBACK')
        with op.protect_selection(state.engine, ['kOne'], req):
            reconnect.check_selection(view(A,B), ['kOne'], native, reset=True)
            reconnect.check_selection(view(A,B), ['kOne'], goal)
            for other in (native, {}, {'kOne':('Test','74.00')}, {'kOne':('Test','73.9')}):
                with self.assertRaises(op.core.BuildError):
                    reconnect.check_selection(view(A,B), ['kOne'], other)
            req.planned_action = 'RESET'
            with self.assertRaises(op.core.BuildError):
                reconnect.check_selection(view(A,B), ['kOne'], goal)
            req.planned_action = 'INSTALL'
            with self.assertRaises(op.core.BuildError):
                reconnect.check_selection(view(A,B), ['kOne'], goal, reset=True)

    def test_selected_phase_can_change_but_companion_cannot(self):
        state = connected()
        req = SimpleNamespace(confirmed=True,targets={'kOne':('Test','78.1')})
        with op.protect_selection(state.engine, ['kOne'], req):
            changed = dict(A, bundle_version='78.1')
            reconnect.check_selection(view(B, changed), ['kOne'])
            for snapshot in (view(A), view(A, dict(B,bundle_version='78.1')),
                             view(B, dict(A,iccid='89'+'7'*17)), view(A, B, udid='other')):
                with self.assertRaises(op.core.BuildError):
                    reconnect.check_selection(snapshot, ['kOne'])
            for slots in ([], ['kOne','kOne'], ['kTwo'], ['kOne','kTwo']):
                with self.assertRaises(op.core.BuildError):
                    reconnect.check_selection(view(A, B), slots)

    def test_scope_and_expected_usb_device_expire_on_error(self):
        state = connected()
        with reconnect.only_device('outer'):
            with self.assertRaises(op.core.BuildError):
                req = SimpleNamespace(confirmed=True,targets={'kOne':('Test','78.1'), 'kTwo':('Test','78.1')})
                with op.protect_selection(state.engine, ['kOne','kTwo'], req):
                    self.assertEqual(reconnect.expected_device(), A['udid'])
                    reconnect.check_selection(view(dict(A,bundle_version='78.1'), B),['kTwo'])
                    reconnect.check_selection(view(A),['kTwo'])
            self.assertEqual(reconnect.expected_device(), 'outer')
            reconnect.check_selection(None, [])


class Consent(unittest.TestCase):
    def test_generic_profile_is_not_a_confirmable_carrier(self):
        for method,kind in [('bind','INSTALL'),('bind','FOREIGN'),('reset','RESET'),('restore','RESTORE')]:
            for name in ('Unknown','unknown','None','null','Carrier'):
                req,events=self.make_request({'kOne':(name,'74.5.1')},method=method)
                with self.subTest(name=name,method=method),self.assertRaises(op.core.BuildError):
                    req.confirmation_targets(kind)
                self.assertFalse(events)
                self.assertFalse(req.confirmed)
        req,_=self.make_request({'kOne':('','')},method='reset')
        self.assertEqual(req.confirmation_targets('RESET'),{'kOne':('','')})

    def test_incomplete_selection_is_rejected_before_first_profile(self):
        first,other=dict(slot='kOne'),dict(slot='kTwo')
        row=dict(identifier='com.apple.MTN_cy',version='74.0')
        pair=[first,other]
        selected={'kOne':row,'kTwo':row}
        cases=[([],{}),([first],{}),([first],selected),([first,first],{'kOne':row}),
               ([dict(slot='unknown')],{'unknown':row}),(pair,{'kOne':row}),
               (pair,dict(selected,kTwo=None)),(pair,dict(selected,kTwo={})),
               (pair,dict(selected,kTwo=[])),(pair,None)]
        for lines,choices in cases:
            with self.subTest(lines=lines,choices=choices), \
                    patch.object(op.core,'already_active',return_value=True) as inspect_one, \
                    patch.object(op.core,'remember_baseline') as baseline, \
                    patch('builtins.input',side_effect=AssertionError):
                with self.assertRaises(op.core.BuildError):
                    op.core.build_plan([],lines,choices)
                inspect_one.assert_not_called()
                baseline.assert_not_called()
        with patch.object(op.core,'already_active',return_value=True) as inspect_one:
            self.assertEqual(op.core.build_plan([],pair,selected),[])
            self.assertEqual(inspect_one.call_count,2)

    def test_interrupted_storage_change_expires_old_plan(self):
        scope=connected()
        scope.engine.clear_cache=Mock(return_value=SimpleNamespace(status='changed',message='Проверьте кеш'))
        self.assertEqual(scope.execute('delete',{'all':True},Mock())['status'],'changed')
        self.assertFalse(scope.handle or scope.verified or scope.pending or scope.selection)
        self.assertIsNone(scope.engine.snapshot)

    def test_bulk_delete_does_not_infer_a_scope_from_an_ambiguous_request(self):
        scope=connected()
        eng=scope.engine
        outcome=SimpleNamespace(status='cancelled',message='Отменено')
        target=dict(product='iPhone18,1',hardware='V53AP',version='27.3',build='24C69')
        eng.clear_cache=Mock(return_value=outcome)
        eng.delete_cache_set=Mock(return_value=outcome)
        eng.cache_inventory=Mock(return_value=[dict(target,ios='27.3')])
        for args in (dict(all=True,target=target),dict(all=0,target=target),dict(all='false',target=target),
                     dict(target=dict(target,version='27.2')),dict(target=dict(target,keys=[])),dict(all=False)):
            with self.subTest(args=args),self.assertRaises(op.core.BuildError):
                scope.execute('delete',args,Mock())
        eng.clear_cache.assert_not_called()
        eng.delete_cache_set.assert_not_called()
        req=Mock()
        self.assertEqual(scope.execute('delete',dict(all=False,target=target),req)['status'],'cancelled')
        self.assertEqual(req.local_intent,('DELETE_CACHE',(),frozenset(target.items())))
        self.assertEqual(scope.execute('delete',dict(all=True,target=None),req)['status'],'cancelled')
        self.assertEqual(req.local_intent,('CLEAR',(),None))

    def test_scoped_removal_requires_the_exact_storage_identity(self):
        target=dict(product='iPhone18,1',hardware='V53AP',version='27.3',build='24C69')
        req,events=self.make_request({},method='delete')
        req.local_intent=('DELETE_CACHE',())
        self.assertFalse(req.ask('DELETE_CACHE',''))
        self.assertFalse(events)
        for action,keys in (('DELETE_CACHE',()),('DELETE_PROFILES',('f'*32,))):
            method='delete_profiles' if keys else 'delete'
            req,events=self.make_request({},method=method)
            req.local_intent=(action,keys,frozenset(target.items()))
            def ask(value):
                return req.ask(action,'',cache_target=value,profile_keys=list(keys))
            for other in (None,[],{},dict(target,extra=1),dict(target,build='24C68'),
                          dict(target,hardware='v53ap'),dict(target,product='iPad13,1'),
                          dict(target,version='27.3.1'),dict(target,build=[])):
                self.assertFalse(ask(other))
            self.assertFalse(events)
            confirmed=target.copy()
            self.assertTrue(ask(confirmed))
            confirmed['hardware']='new'
            self.assertEqual(events[0]['cacheTarget'],target)
            self.assertFalse(ask(target))
            self.assertEqual(len(events),1)
        req,events=self.make_request({},method='delete')
        req.local_intent=('CLEAR',(),None)
        self.assertFalse(req.ask('CLEAR','',cache_target=target))
        self.assertFalse(events)

    def test_local_confirmations_are_single_use_and_match_the_exact_keys(self):
        for action,keys in [('CLEAR',()),('DELETE_CACHE',()),('DELETE_PROFILES',('a','b'))]:
            method='delete_profiles' if keys else 'delete'
            req,events=self.make_request({},method=method)
            target=None if action=='CLEAR' else dict(product='iPhone18,1',hardware='V53AP',version='27.3',build='24C69')
            intent=(action,keys,frozenset(target.items()) if target else None)
            req.local_intent=intent
            wrong='DELETE_CACHE' if action=='CLEAR' else 'CLEAR'
            self.assertFalse(req.ask(wrong,''))
            if keys:self.assertFalse(req.ask(action,'',profile_keys=['b','a'],cache_target=target))
            self.assertFalse(events)
            self.assertTrue(req.ask(action,'',profile_keys=list(keys),cache_target=target))
            self.assertFalse(req.ask(action,'',profile_keys=list(keys),cache_target=target))
            self.assertEqual(len(events),1)
            self.assertFalse(req.confirmed)
            req,events=self.make_request({},answer=False,method=method)
            req.local_intent=intent
            self.assertFalse(req.ask(action,'',profile_keys=list(keys),cache_target=target))
            self.assertFalse(req.ask(action,'',profile_keys=list(keys),cache_target=target))
            self.assertEqual(len(events),1)

    def make_request(self, destinations, answer=True, method='bind'):
        scope = connected()
        scope.engine.confirm_targets = destinations
        scope.check_connected = Mock(return_value=True)
        prompts = []
        def display(event):
            prompts.append(event)
            if isinstance(destinations,dict):
                destinations.clear()  # The source can change while a dialog is open.
            request.reply(event['nonce'], answer)
        request = Request('demo',method,scope,display)
        request.selected_slots = frozenset(['kOne'])
        return request,prompts

    def test_stale_answers_never_outlive_display_or_usb_recheck(self):
        for scenario in ('close-before','close-during','late-answer','late-check','send-error','decline'):
            with self.subTest(scenario=scenario):
                req,events=self.make_request({'kOne':('Test','1')},answer=scenario!='decline')
                clock=[0.]
                original=req.write
                def display(event):
                    if scenario=='send-error':raise BrokenPipeError()
                    if scenario=='late-answer':clock[0]=301
                    original(event)
                def check():
                    if scenario=='close-during':req.stop.set()
                    if scenario=='late-check':clock[0]=300
                    return True
                req.write=display
                req.ws.check_connected.side_effect=check
                if scenario=='close-before':req.stop.set()
                with patch('cs_service.time.monotonic',side_effect=lambda:clock[0]):
                    if scenario=='send-error':
                        with self.assertRaises(BrokenPipeError):req.ask('INSTALL','')
                    else:self.assertFalse(req.ask('INSTALL',''))
                self.assertFalse(req.pending or req.confirmed or req.targets)
                self.assertEqual(len(events),int(scenario not in ('close-before','send-error')))
                req.ws.engine.confirm_targets={'kOne':('Test','1')}
                req.write=Mock(side_effect=AssertionError('second prompt'))
                self.assertFalse(req.ask('INSTALL',''))

    def test_confirmation_code_cannot_be_extracted_from_any_text(self):
        from gui_backend import Engine
        engine=Engine(SimpleNamespace(load_catalog=lambda:[],scrub=str,BuildError=op.core.BuildError))
        for token in ('отмена INSTALL','1INSTALL','INSTALL1','INSTALL\n','INSTALL INSTALL',
                      'INSTALL RESET','INSTALL.','\u200bINSTALL','install','YES','',False,None):
            with self.subTest(token=token,scope='request'):
                req,events=self.make_request({'kOne':('MTN_cy','73.0')})
                with self.assertRaises(op.core.BuildError):
                    req.ask(token,'')
                self.assertFalse(events or req.confirmed or req.targets)
            with self.subTest(token=token,scope='engine'):
                ask=Mock(return_value=True)
                with engine.callbacks(lambda x:None,ask),self.assertRaises(op.core.BuildError):
                    op.core.confirm_action(token)
                ask.assert_not_called()
        ask=Mock(return_value=True)
        with engine.callbacks(lambda x:None,ask):
            self.assertTrue(op.core.confirm_action('INSTALL'))
            ask.assert_called_once_with('INSTALL','')

    def test_confirmation_must_match_action_and_visible_selection(self):
        target = ('MTN_cy','73.0')
        for action,targets in (
                ('RESET', {'kOne':target}), ('ROLLBACK', {'kOne':target}),
                ('INSTALL', {}), ('RETRY', {'kOne':target}),
                ('INSTALL', {'kOne':target,'kTwo':target}),
                ('INSTALL', {'kOne':target,'kOther':target}),
                ('INSTALL', {'kOne':('','')}), ('INSTALL', {'kOne':'invalid'})):
            with self.subTest(action=action):
                req, events = self.make_request(targets)
                with self.assertRaises(op.core.BuildError):
                    req.ask(action, '')
                self.assertFalse(events or req.confirmed or req.targets)

    def test_exact_cardinality_for_reset_and_planned_updates(self):
        for action in ('INSTALL','RESTORE','UPDATE','ROLLBACK','RESET'):
            method={'INSTALL':'bind','RESTORE':'restore','RESET':'reset'}.get(action,'apply')
            for count in (1,2):
                for tail in ((),('label',),(None,),('label','extra')):
                    pair=('Tele2_ru','73.0')+tail
                    targets={'kOne':pair}
                    if count==2:targets['kTwo']=pair
                    req,events=self.make_request(targets,method=method)
                    req.selected_slots=frozenset(('kOne','kTwo'))
                    if method=='apply':
                        req.planned_action=action
                        req.proposed=targets
                    ok=(count==2 or method in ('bind','restore')) and (
                        not tail or method!='apply' and tail==('label',))
                    with self.subTest(action=action,count=count,tail=tail):
                        if ok:
                            self.assertTrue(req.ask(action,''))
                            self.assertEqual(len(req.targets),count)
                            self.assertTrue(all(v==pair[:2] for v in req.targets.values()))
                        else:
                            with self.assertRaises(op.core.BuildError):req.ask(action,'')
                            self.assertFalse(req.pending or req.targets or req.confirmed or events)

    def test_values_are_frozen_before_display_and_extra_prompt_is_rejected(self):
        req,events = self.make_request({'kOne':['MTN_cy','73.0','display']})
        self.assertTrue(req.ask('INSTALL', ''))
        self.assertEqual(events[0]['targets'], {'kOne':['MTN_cy','73.0']})
        self.assertEqual(req.targets, {'kOne':('MTN_cy','73.0')})
        with self.assertRaises(op.core.BuildError):
            req.ask('INSTALL', '')
        self.assertEqual(len(events), 1)

    def test_legitimate_decline_and_reset_with_no_expected_file(self):
        req,_ = self.make_request({'kOne':['Test','1']}, answer=False)
        self.assertFalse(req.ask('INSTALL', ''))
        self.assertFalse(req.confirmed or req.targets)
        req,_ = self.make_request({'kOne':('','')}, method='reset')
        self.assertTrue(req.ask('RESET', ''))
        self.assertEqual(req.targets, {'kOne':('','')})

    def test_foreign_warning_or_retry_alone_never_confirms_install(self):
        req,events = self.make_request({'kOne':('MTN_cy','73.0')})
        self.assertTrue(req.ask('FOREIGN', ''))
        self.assertFalse(req.confirmed or req.targets)
        req.ws.engine.confirm_targets = {'kOne':('MTN_cy','73.0')}
        self.assertTrue(req.ask('INSTALL', ''))
        req.ws.engine.confirm_targets = {'kTwo':('Changed','74.0')}
        self.assertTrue(req.ask('RETRY', ''))
        self.assertEqual(events[1]['targets'], events[2]['targets'])
        self.assertEqual(req.targets, {'kOne':('MTN_cy','73.0')})

    def test_foreign_warning_cannot_be_reused_for_another_plan(self):
        first=('MTN_cy','73.0')
        for action,changed in [('FOREIGN',{'kOne':first}),('INSTALL',{'kTwo':first}),
                               ('INSTALL',{'kOne':('MTN_cy','74.0')}),
                               ('RESTORE',{'kOne':('Test','73.0')})]:
            with self.subTest(action=action,changed=changed):
                req,events=self.make_request({'kOne':first},method='restore' if action=='RESTORE' else 'bind')
                req.selected_slots=frozenset(('kOne','kTwo'))
                self.assertTrue(req.ask('FOREIGN',''))
                req.ws.engine.confirm_targets=changed
                with self.assertRaises(op.core.BuildError):req.ask(action,'')
                self.assertFalse(req.confirmed or req.targets)
                self.assertEqual(len(events),1)

    def test_update_and_rollback_are_distinct(self):
        for action in ['UPDATE','ROLLBACK']:
            req,events = self.make_request({},method='apply')
            req.proposed = {'kOne': ('Test','74.0')}
            req.planned_action = action
            with self.assertRaises(op.core.BuildError):
                req.ask('UPDATE' if action=='ROLLBACK' else 'ROLLBACK','')
            self.assertTrue(req.ask(action,''))
            self.assertEqual(len(events),1)


class TransferPhase(unittest.TestCase):
    def test_interrupted_read_is_not_cancellation_of_a_sent_command(self):
        for action in ('bind','reset','restore','apply'):
            for started in (None,False,True):
                with self.subTest(method=action,started=started):
                    ws=connected()
                    ws.engine.callbacks=lambda *_: contextlib.nullcontext()
                    req=Request(13,action,ws,lambda frame:None)
                    req.confirmed=True
                    req.transfer_attempted=started
                    ws.execute=Mock(side_effect=op.ReadStopped('Private-path-should-not-show'))
                    with patch.object(op.core,'log'):
                        reply=req.execute({})
                    self.assertFalse(reply['success'])
                    self.assertEqual(reply['code'],'not-sent' if started is False else 'unknown')
                    self.assertNotIn('Private-path',reply['message'])
                    self.assertNotIn('кеш',reply['message'])
                    self.assertIsNone(ws.pending)
                    self.assertFalse(ws.verified)
                    self.assertFalse(ws.handle)

    def test_reset_inference_cannot_be_based_on_the_display_name(self):
        req=Request('test','reset',connected(),Mock())
        for reason in ('stopped','timeout','identity','unconfirmed'):
            for last in ('lines','version','locked','absent','retry','other'):
                req.observer.last=last
                req.observer.detail='SIM 2 · ожидалась VimpelCom_ru 74.5, прочитана CTM_mo 74.5.1.'
                text=req.recheck_message(reason)
                self.assertNotIn('привязка не снялась',text.lower())
                for phrase in ('журнал','название','не отправляйте','Прочитать по USB'):
                    self.assertIn(phrase,text)
                self.assertEqual('CTM_mo' in text,last=='version' and reason=='unconfirmed')
        req.method='bind'
        self.assertNotIn('сброс',req.recheck_message('unconfirmed').lower())

    def test_preflight_is_distinct_from_unconfirmed_transfer(self):
        for phase in ('before', 'after', 'unobserved'):
            with self.subTest(phase=phase):
                scope = connected()
                scope.engine.callbacks = lambda *_: contextlib.nullcontext()
                request = Request('demo','apply',scope,lambda _:None)
                request.confirmed = True
                request.targets = {'kOne':('Test','74.0')}
                def process(*_):
                    if phase=='unobserved':
                        raise op.core.BuildError('Проверка SIM прервана.')
                    with op.protect_selection(scope.engine, ['kOne'], request):
                        if phase=='after':
                            reconnect.mark_transfer()
                        raise op.core.BuildError('Проверка SIM прервана.')
                scope.execute = process
                with patch.object(op.core,'log'):
                    reply = request.execute({})
                self.assertFalse(reply['success'])
                self.assertEqual(reply['code'],'not-sent' if phase=='before' else 'unknown')
                self.assertEqual('не отправлялись' in reply['message'], phase=='before')


class OfferSafety(unittest.TestCase):
    def test_only_exact_profile_pairs_can_receive_an_offer(self):
        future=dict(identifier=A['bundle_identifier'],version='74.10')
        older=dict(identifier='com.apple.TEST_xy',version='74.0')
        item=dict(slot='kOne',line=A,profile=future)
        prior=dict(item,profile=older,resume_reset='reset-proof')
        cases=[dict(item,line=dict(A,bundle_version='0')),dict(item,line=dict(A,bundle_identifier='short')),
               *(dict(item,profile=dict(future,**changes)) for changes in (
                   dict(identifier='TEST_xy'),dict(identifier='com.apple.Unknown'),
                   dict(identifier='com.apple.123456789'),dict(version=75),dict(version=None),
                   dict(version='74.5.2 '),dict(version='75.0x'),dict(version='0.00')))]
        for action in ('updates','rollback'):
            invalid=cases.copy()
            if action=='updates':
                invalid += [dict(item,profile=dict(future,version='74.5.1.0')),
                            dict(item,profile=dict(future,version='74.4')),dict(item,profile=older),
                            dict(item,resume_reset='unexpected')]
            else:invalid.append(dict(prior,resume_reset=False))
            for entry in invalid+[item if action=='updates' else prior]:
                ws=connected()
                ws.engine.update_binding_plan=ws.engine.rollback_binding_plan=Mock(return_value=dict(updates=[entry]))
                with self.subTest(action=action,entry=entry):
                    if entry in invalid:
                        with self.assertRaises(op.core.BuildError):
                            ws.prepare(action)
                        self.assertIsNone(ws.pending)
                    else:
                        view=ws.prepare(action)
                        self.assertEqual(len(view['ticket']),36)
                        self.assertEqual(view['choices'][0]['resume'],action=='rollback')
                        self.assertEqual(view['choices'][0]['proposed'],
                                         'MTN_cy 74.10' if action=='updates' else 'TEST_xy 74.0')

    def test_wrong_and_duplicate_target_slots_never_get_a_ticket(self):
        target = dict(slot='kOne',line=A,profile={'identifier':A['bundle_identifier'],'version':'75.0'})
        for wrong in (target, dict(target,slot='kTwo'), dict(target,line=B,slot='kInvalid')):
            with self.subTest(slot=wrong['slot']):
                ws = connected()
                ws.engine.update_binding_plan = Mock(return_value=dict(updates=[target,wrong]))
                with self.assertRaises(op.core.BuildError):
                    ws.prepare('updates')
                self.assertIsNone(ws.pending)

    def test_empty_proposal_revokes_older_selection(self):
        ws = connected()
        ws.engine.rollback_binding_plan = Mock(return_value=dict(updates=[],blockers=['SIM 2']))
        report = ws.prepare('rollback')
        self.assertEqual(report['blockers'], ['SIM 2'])
        self.assertFalse(report['ticket'])
        self.assertIsNone(ws.pending)


if __name__ == '__main__':
    unittest.main()
