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
    def issue(self, snapshot, public):
        ws = connected()
        eng = ws.engine
        eng.view_identity = Mock(return_value=b'test-identity')
        def read():
            eng.snapshot = snapshot
            eng.last_read_usb_id = 'unit-A'
            eng.rows = []
            return {}
        eng.refresh = read
        data = dict(ready=True, lines=public, warning='')
        req = Mock()
        req.stopped.return_value = False
        with patch.object(op,'read_usb_ids',return_value=('unit-A',)), \
                patch.object(op,'device_view',return_value=data), patch.object(op,'histories'):
            report = ws.read(req)
        return ws, report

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
                args = dict(handle=scope.handle, slots=['kTwo'], choices={'kTwo':'test'})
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
        self.assertEqual(req.local_intent,('DELETE_CACHE',()))
        self.assertEqual(scope.execute('delete',dict(all=True,target=None),req)['status'],'cancelled')
        self.assertEqual(req.local_intent,('CLEAR',()))

    def test_local_confirmations_are_single_use_and_match_the_exact_keys(self):
        for action,keys in [('CLEAR',()),('DELETE_CACHE',()),('DELETE_PROFILES',('a','b'))]:
            method='delete_profiles' if keys else 'delete'
            req,events=self.make_request({},method=method)
            req.local_intent=(action,keys)
            wrong='DELETE_CACHE' if action=='CLEAR' else 'CLEAR'
            self.assertFalse(req.ask(wrong,''))
            if keys:self.assertFalse(req.ask(action,'',profile_keys=['b','a']))
            self.assertFalse(events)
            self.assertTrue(req.ask(action,'',profile_keys=list(keys)))
            self.assertFalse(req.ask(action,'',profile_keys=list(keys)))
            self.assertEqual(len(events),1)
            self.assertFalse(req.confirmed)
            req,events=self.make_request({},answer=False,method=method)
            req.local_intent=(action,keys)
            self.assertFalse(req.ask(action,'',profile_keys=list(keys)))
            self.assertFalse(req.ask(action,'',profile_keys=list(keys)))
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
    def test_wrong_and_duplicate_target_slots_never_get_a_ticket(self):
        target = dict(slot='kOne',line=A,profile={'identifier':'com.apple.TEST','version':'1'})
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
