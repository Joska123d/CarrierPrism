"""UPDATE regressions. Real selection and receipts, no device or CDN access."""
from pathlib import Path
from unittest.mock import AsyncMock, Mock, patch
from types import SimpleNamespace
import contextlib
import copy
import json
import os
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT/'engine'), str(ROOT/'engine/lib')]
os.environ.update(USBMUXD_SOCKET_ADDRESS='127.0.0.1:0', CARRIER_CDN_OFFLINE='1')
import cs_operations as op
from gui_backend import Engine
import carrier_app as core


class ReadStatus(unittest.TestCase):
    def read(self, state):
        from cs_service import Request
        engine=Mock()
        engine.callbacks.return_value=contextlib.nullcontext()
        session=op.Workspace(engine=engine)
        session.handle='stale'
        session.verified=True
        session.usb=Mock(return_value={'state':state})
        engine.refresh.side_effect=op.ReadStopped('cancel')
        with patch.object(core,'log'),patch.object(op,'device_session',return_value=contextlib.nullcontext()):
            reply=Request('demo','read',session,lambda _:None).execute({})
        self.assertFalse(reply['success'])
        self.assertFalse(session.verified)
        self.assertFalse(session.handle)
        return reply

    def test_device_connection_codes(self):
        for state in ('empty','busy','multiple','service'):
            with self.subTest(state=state):
                reply=self.read(state)
                self.assertEqual(reply['code'],state)
                self.assertNotIn('разблокир',reply['message'].lower())

    def test_cancellation_of_device_read(self):
        reply=self.read('one')
        self.assertEqual(reply['code'],'cancelled')
        self.assertIn('USB',reply['message'])
        self.assertNotIn('кеш',reply['message'])


class BindingUpdates(unittest.TestCase):
    def setUp(self):
        stack = contextlib.ExitStack()
        self.addCleanup(stack.close)
        self.root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
        stack.enter_context(patch.object(core, 'state_root', return_value=self.root))
        stack.enter_context(patch.object(core, 'recover_legacy_baseline', return_value=None))
        stack.enter_context(patch.object(core, 'recover_private_state_baseline', return_value=None))
        stack.enter_context(patch.object(core, 'native_firmware_version', return_value=None))
        stack.enter_context(patch.object(core, 'log'))
        self.device = dict(udid='offline', product='iPhone18,1', hardware='V53AP',
                           version='27.3', build='24C69')
        self.rows = []
        self.lines = []
        for n, slot in enumerate(('kOne', 'kTwo'), 1):
            ident = f'com.apple.Test{n}_xy'
            self.lines.append(dict(slot=slot, imsi=f'00101000000000{n}', iccid=f'890100000000000000{n}',
                                   bundle_identifier=ident, bundle_version='73.0', mcc='001', mnc='01'))
            self.rows.append(dict(key=slot, identifier=ident, version='74.0', label=f'Test {n}',
                                  path='cdn/'+slot, compatibility_score=400,
                                  cdn=dict(device='iPhone18,1', hardware='v53', build='24C69')))
        # Package verification is isolated here. The signed-pair integration
        # checks are separate and run against the upstream virtual phone.
        self.verify = stack.enter_context(patch('carrier_cdn.cache.validate_bundle'))
        stack.enter_context(patch('carrier_semantics.bundle_digest', side_effect=lambda p: 'd-'+str(p)))
        stack.enter_context(patch('carrier_semantics.compare_bundles', return_value={'changes': []}))
        provider = self.provider = Mock()
        stack.enter_context(patch('carrier_cdn.integration.provider', return_value=provider))
        provider.profiles.return_value = self.rows
        provider.materialize.side_effect = lambda row: 'next-'+row['identifier']
        provider.find_update_source_bundle.side_effect = lambda ident, *a, **k: 'old-'+ident
        c = self.c = SimpleNamespace(
            BuildError=core.BuildError, valid_line=core.valid_line, slot_label=core.slot_label,
            selector_digest=core.selector_digest, version_tuple=core.version_tuple,
            load_baseline=core.load_baseline, remember_baseline=Mock(wraps=core.remember_baseline),
            device_operation_lock=contextlib.nullcontext, require_supported_ios=Mock(),
            load_catalog=Mock(return_value=[]), native_profile=Mock(return_value=None),
            require_suitable=Mock(), refuse_unresolved_attempt=Mock(), explain_error=str,
            recovery_bundle_state=Mock(return_value=('absent',None,'')), recovery_owner=core.recovery_owner,
            pending_recovery_bundle_state=Mock(return_value=('absent', None, '')),
            profile_compatibility=Mock(return_value=(400, 'ok')), UNSUITABLE_SCORE=50,
            load_binding=Mock(return_value=None), build_plan=Mock(return_value=[]),
            execute_plan=AsyncMock(side_effect=AssertionError('unexpected transport')))
        self.engine = Engine(c)
        self.engine.read = Mock(side_effect=lambda: copy.deepcopy(dict(self.device, lines=self.lines)))
        self.addCleanup(c.execute_plan.assert_not_called)

    def plan(self, count=2):
        p = self.engine.update_binding_plan()
        self.assertEqual(len(p['updates']), count, p.get('blockers'))
        return p

    def stop(self, p, message):
        with self.assertRaisesRegex(core.BuildError, message):
            self.engine.update_binding_apply(p)

    def test_missing_recovery_is_explained_per_line_without_blocking_a_valid_one(self):
        c=self.c
        c.recovery_bundle_state=Mock(return_value=('absent',None,''))
        empty=self.engine.rollback_binding_plan()
        self.assertEqual(len(empty['no_rollback']),2)
        self.assertIn('нет точки восстановления',empty['no_rollback'][0])
        self.assertFalse(empty['updates'] or empty['blockers'])
        recovery=dict(identifier='com.apple.Test2_xy',version='72.0',path='test',
                      device=self.device)
        c.recovery_owner=Mock(return_value=('valid',self.device,''))
        c.recovery_bundle_state.side_effect=lambda line: (('absent',None,'') if line['slot']=='kOne'
                                                           else ('valid',recovery,''))
        c.load_baseline=Mock(return_value={'version':'71.0'})
        c.bundle_path=Mock(return_value='exact')
        c.BINDING_BOUND=core.BINDING_BOUND
        c.BINDING_UNBOUND=core.BINDING_UNBOUND
        c.device_proof=core.device_proof
        mixed=self.engine.rollback_binding_plan()
        self.assertEqual([x['slot'] for x in mixed['updates']],['kTwo'],mixed)
        self.assertEqual(len(mixed['no_rollback']),1)
        self.assertFalse(mixed['blockers'])
        self.assertTrue(all('0010100' not in s for s in mixed['no_rollback']))
        c.build_plan.assert_not_called()

    def test_ambiguous_generation_never_means_missing_or_fallback(self):
        c=self.c
        older=dict(identifier='com.apple.Test1_xy',version='71.0',path='old',device=self.device)
        c.load_baseline=Mock(return_value={'version':'70.0'})
        c.bundle_path=Mock(return_value='exact')
        c.BINDING_BOUND=core.BINDING_BOUND
        c.BINDING_UNBOUND=core.BINDING_UNBOUND
        c.device_proof=core.device_proof
        for state in (('valid',None,''), ('valid',{},''), ('absent',older,''),
                      ('absent',None,'read failed'), ('future',None,''), ('future',older,'')):
            for pending in (True,False):
                with self.subTest(state=state[0],none=state[1] is None,pending=pending):
                    c.pending_recovery_bundle_state.return_value=state if pending else ('absent',None,'')
                    c.recovery_bundle_state.return_value=('valid',older,'') if pending else state
                    plan=self.engine.rollback_binding_plan()
                    self.assertFalse(plan['updates'] or plan['no_rollback'])
                    self.assertEqual(len(plan['blockers']),2)
                    for message in plan['blockers']:
                        self.assertIn('проверьте',message.lower())
        c.build_plan.assert_not_called()
        self.verify.assert_not_called()

    def test_top_version_cannot_depend_on_catalog_order(self):
        first,second=self.rows
        for alias in ('74','74.0.0','074.0','74.00','74.0a',74):
            extra=dict(first,version=alias,path='cdn/variant')
            for order in ((extra,first,second),(first,second,extra)):
                with self.subTest(alias=alias,first=order[0]['version']):
                    self.provider.materialize.reset_mock()
                    self.provider.profiles.return_value=list(order)
                    plan=self.plan(1)
                    self.assertEqual([x['slot'] for x in plan['updates']],['kTwo'])
                    self.assertEqual(len(plan['blockers']),1)
                    self.provider.materialize.assert_called_once_with(second)
        # A tie between old records is irrelevant when the newest is unique.
        extra=dict(first,version='74',path='cdn/variant')
        next_row=dict(first,version='74.1',path='cdn/current')
        for order in ((extra,first,next_row,second),(second,next_row,first,extra)):
            self.provider.profiles.return_value=list(order)
            self.assertEqual(self.plan()['updates'][0]['version'],'74.1')
        # Identical textual versions must still be verified file by file.
        extra=dict(first,path='cdn/variant')
        self.provider.profiles.return_value=[first,extra,second]
        self.provider.materialize.side_effect=lambda row: row['path']
        self.assertIn('неоднозначен',self.plan(1)['blockers'][0])
        self.provider.materialize.side_effect=lambda row:row['identifier']
        self.plan(2)
        self.c.remember_baseline.assert_not_called()

    def test_preview_offers_newer_profiles_without_writing(self):
        p = self.plan()
        self.assertFalse(p['blockers'])
        self.assertTrue(all('нет записи' in x['changes'][0] for x in p['updates']))
        self.c.remember_baseline.assert_not_called()
        self.assertFalse(list(self.root.rglob('*.json')))

    def test_only_selected_line_saved_before_build(self):
        p = self.plan()
        p['updates'] = p['updates'][1:]
        self.stop(p, 'Не удалось подготовить')
        rec = dict(self.lines[1], **self.device)
        self.c.remember_baseline.assert_called_once_with(rec, allow_current=True)
        self.assertIsNone(core.load_baseline(self.lines[0]))
        self.assertEqual(core.load_baseline(rec), core._identity(rec))
        self.c.build_plan.assert_called_once()
        self.assertEqual(self.c.build_plan.call_args.kwargs,
                         dict(preserve_baseline=True, exact_active=True))

    def test_original_and_its_recovery_fields_stay_unchanged(self):
        first = self.lines[0]
        core.remember_baseline(dict(first, bundle_version='71.0'))
        path = core.baseline_path(first)
        data = json.loads(path.read_bytes())
        data['rollback'] = {'path': 'do-not-erase'}
        path.write_text(json.dumps(data), 'utf-8')
        original = path.read_bytes()
        p = self.plan()
        self.assertEqual(p['updates'][0]['changes'], [])
        self.stop(p, 'Не удалось подготовить')
        self.assertEqual(path.read_bytes(), original)
        self.assertEqual(self.c.remember_baseline.call_count, 1)
        self.assertEqual(core.load_baseline(self.lines[1]), core._identity(self.lines[1]))

    def test_second_line_failure_prevents_all_sends(self):
        p = self.plan()
        self.c.remember_baseline.side_effect = [core._identity(self.lines[0]), None]
        self.stop(p, 'не удалось сохранить исходный профиль')
        self.assertEqual(self.c.remember_baseline.call_count, 2)
        self.c.build_plan.assert_not_called()

    def test_storage_error_never_builds(self):
        self.c.remember_baseline.side_effect = OSError('offline disk')
        self.stop(self.plan(), 'не удалось сохранить исходный профиль.*offline disk')
        self.c.build_plan.assert_not_called()

    def test_ambiguous_legacy_receipt_cannot_be_adopted_implicitly(self):
        p = self.plan()
        with patch.object(core, 'recover_legacy_baseline', side_effect=[None, core._identity(self.lines[0])]):
            self.stop(p, 'не удалось сохранить исходный профиль')
        self.c.build_plan.assert_not_called()
        self.assertIsNone(core.load_baseline(self.lines[0]))

    def test_existing_unusable_receipt_is_not_a_clean_start(self):
        plan = self.plan()
        line = self.lines[0]
        path = core.baseline_path(line)
        path.parent.mkdir(parents=True, exist_ok=True)
        for raw in (b'{', json.dumps(dict(selector_sha256='wrong', original=core._identity(line))).encode(),
                    json.dumps(dict(selector_sha256=core.selector_digest(line), original={})).encode()):
            with self.subTest(case=raw[:38]):
                path.write_bytes(raw)
                self.assertEqual(len(self.plan(1)['blockers']), 1)
                self.stop(plan, 'Сохранённые данные')
                self.assertEqual(path.read_bytes(), raw)
        self.c.remember_baseline.assert_not_called()
        self.c.build_plan.assert_not_called()

    def test_all_lines_are_rechecked_before_writing_first_receipt(self):
        p = self.plan()
        self.lines[1]['iccid'] = '8901000000000000008'
        self.stop(p, 'изменились')
        self.c.remember_baseline.assert_not_called()

    def test_firmware_change_cancels(self):
        p = self.plan()
        self.device['build'] = '24C70'
        self.stop(p, 'прошивка')
        self.c.remember_baseline.assert_not_called()

    def test_missing_rollback_blocks_plan(self):
        self.provider.find_update_source_bundle.side_effect = ValueError('missing old package')
        self.assertEqual(len(self.plan(0)['blockers']), 2)
        self.c.remember_baseline.assert_not_called()

    def test_changed_candidate_blocks_both(self):
        p = self.plan()
        p['updates'][1]['candidate'] = 'different'
        self.stop(p, 'Пакет изменился')
        self.c.remember_baseline.assert_not_called()

    def test_failed_validation_blocks_both(self):
        p = self.plan()
        self.verify.side_effect = [None, None, None, core.BuildError('invalid signature')]
        self.stop(p, 'invalid signature')
        self.c.remember_baseline.assert_not_called()

    def test_unresolved_recovery_is_not_overwritten(self):
        p = self.plan()
        self.c.pending_recovery_bundle_state.return_value = ('damaged', None, 'incomplete')
        self.stop(p, 'повреждена')
        self.c.remember_baseline.assert_not_called()

    def test_existing_copy_rechecked_for_both_lines_before_updating(self):
        plan=self.plan()
        for damaged,message in [(('damaged',None,'ошибка чтения'),'повреждена'),
                                (('valid',dict(format=1,version='72.0'),''),'не указано устройство'),
                                (('valid',dict(device=dict(self.device,udid='foreign')),''),'другом'),
                                (('unexpected',None,''),'прочитать')]:
            with self.subTest(reason=message):
                self.c.recovery_bundle_state.side_effect=lambda line: damaged if line['slot']=='kTwo' else ('absent',None,'')
                self.assertEqual(self.plan(1)['updates'][0]['slot'],'kOne')
                self.stop(plan,message)
                self.c.remember_baseline.assert_not_called()
                self.c.build_plan.assert_not_called()

    def test_pending_point_must_cover_same_update(self):
        p=self.plan()
        row=p['updates'][0]
        name=row['profile']['identifier']
        pending=dict(device=self.device,identifier=name,version='73.0',digest=row['current_digest'],
                     target=dict(identifier=name,version='74.0'))
        self.c.pending_recovery_bundle_state.side_effect=lambda line: (
            ('valid',pending,'') if line['slot']=='kOne' else ('absent',None,''))
        self.plan()
        pending['target']['digest']=row['candidate_digest']
        self.plan()
        pending['target']['digest']='e'*64
        self.assertIn('другого обновления',self.plan(1)['blockers'][0])
        self.stop(p,'другого обновления')
        self.c.build_plan.assert_not_called()
        pending['target'].pop('digest')
        pending['target']['version']='75.0'
        self.assertIn('другого обновления',self.plan(1)['blockers'][0])
        self.stop(p,'другого обновления')
        pending.pop('target')  # recovery remains readable, update destination is unknown
        self.assertIn('цель обновления',self.plan(1)['blockers'][0])
        self.stop(p,'цель обновления')
        pending['digest']='changed'
        self.assertEqual(self.plan(1)['updates'][0]['slot'],'kTwo')
        self.stop(p,'другого обновления')
        self.c.remember_baseline.assert_not_called()

    def test_prepare_failure_cannot_discard_an_unreadable_or_existing_copy(self):
        plan=self.plan()
        c=self.c
        c.build_plan.return_value=['line1','line2']
        c.load_pending_recovery_bundle=Mock(return_value=None)
        c.save_recovery_bundle=Mock(side_effect=core.BuildError('ошибка подготовки'))
        c.discard_recovery_pending=Mock()
        self.stop(plan,'ошибка подготовки')
        c.discard_recovery_pending.assert_not_called()

    def test_second_package_error_survives_independent_cleanup_errors(self):
        c=self.c
        plan=self.plan()
        c.build_plan.return_value=['first','second']
        created={}
        def capture(line,current,identifier,version,*,pending,metadata):
            slot=line['slot']
            created[slot]=dict(metadata,path=slot,identifier=identifier,version=version,digest='d-'+str(current))
            return slot
        c.save_recovery_bundle=capture
        c.load_pending_recovery_bundle=lambda line:created[line['slot']]
        c.bundle_path=Path
        c.prepare_package=lambda _,line:line
        c.load_manifest=lambda line:line
        c.check_state=Mock()
        c._require_manifest_target=Mock()
        c.package_entry_for=lambda line,_:line
        c.inspect_package=Mock(side_effect=[None,core.BuildError('ошибка пакета второй SIM')])
        c.discard_recovery_pending=Mock(side_effect=[OSError('private-file-name'),None])
        messages=[]
        self.engine.emit=messages.append
        self.stop(plan,'ошибка пакета второй SIM')
        self.assertEqual([x.args[0]['slot'] for x in c.discard_recovery_pending.call_args_list],['kOne','kTwo'])
        for item in c.discard_recovery_pending.call_args_list:
            self.assertIs(item.kwargs['expected'],created[item.args[0]['slot']])
        self.assertNotIn('private-file-name',' '.join(messages))
        self.assertIn('SIM 1',messages[-1])
        self.assertIn('Восстановление',messages[-1])

    def test_native_profile_is_not_an_update_target(self):
        self.c.native_profile.side_effect = lambda _, line: dict(identifier=line['bundle_identifier'],
                                                                 version=line['bundle_version'])
        notes=self.plan(0)['no_update']
        self.assertEqual(len(notes), 2)
        for note in notes:
            self.assertIn('имя и версия совпадают с каталогом',note)
            self.assertIn('Происхождение профиля не подтверждено',note)
            self.assertNotIn('активен встроенный',note)
        self.c.remember_baseline.assert_not_called()

    def test_reject_plan_when_a_different_sim_replaces_a_visible_one(self):
        self.engine.snapshot = self.engine.read()
        self.lines[1]['iccid'] = '89' + '3'*17
        ws = op.Workspace(engine=self.engine)
        for action in ('updates','rollback'):
            with self.subTest(action=action), self.assertRaises(core.BuildError):
                ws.prepare(action)
            self.assertIsNone(ws.pending)
        self.provider.materialize.assert_not_called()
        self.c.remember_baseline.assert_not_called()

    def test_reordering_identical_slots_is_safe_but_slot_swaps_are_not(self):
        self.engine.snapshot = self.engine.read()
        self.lines.reverse()
        self.plan()
        self.lines[0]['slot'], self.lines[1]['slot'] = self.lines[1]['slot'], self.lines[0]['slot']
        with self.assertRaises(core.BuildError):
            self.engine.update_binding_plan()

    def test_cancel_from_pipe_drops_preview_and_stops_before_second_line(self):
        from cs_service import Request
        from carrier_cdn.download_retry import inventory_stop_signal
        for action in ('updates','rollback'):
            for when in ('before','first','after'):
                with self.subTest(action=action,when=when),contextlib.ExitStack() as stack:
                    ws=op.Workspace(engine=self.engine)
                    ws.handle='old-view'
                    ws.pending=('old','updates',{})
                    ws.verified=True
                    ws.check_connected=Mock(return_value=True)
                    stack.enter_context(patch.object(core,'log'))
                    stack.enter_context(patch.object(op,'device_session',return_value=contextlib.nullcontext()))
                    req=Request(7,action,ws,lambda frame:None)
                    calls=[]
                    def touch(row):
                        calls.append(row.get('slot',row.get('key')))
                        if when=='first':req.cancel()
                        return 'next-'+row['identifier'] if action=='updates' else (None,False)
                    if action=='updates':
                        stack.enter_context(patch.object(self.provider,'materialize',side_effect=touch))
                    else:
                        stack.enter_context(patch.object(self.engine,'_rollback_point',side_effect=touch))
                    original=ws.prepare
                    def finish(method):
                        result=original(method)
                        if when=='after':req.cancel()
                        return result
                    ws.prepare=finish
                    if when=='before':req.cancel()
                    result=req.execute({'handle':'old-view'})
                    self.assertEqual(result.get('code'),'cancelled',result)
                    self.assertIsNone(ws.pending)
                    self.assertIn('устройство',result['message'].lower())
                    self.assertEqual(calls,{'before':[],'first':['kOne'],'after':['kOne','kTwo']}[when])
                    self.assertIsNone(inventory_stop_signal())
                    self.c.remember_baseline.assert_not_called()
                    self.c.execute_plan.assert_not_called()

    def test_read_cancel_stops_update_preview_before_partial_ticket(self):
        ws=op.Workspace.__new__(op.Workspace)
        ws.engine=self.engine
        import carrier_semantics
        for owner,field in ((self.provider,'profiles'), (self.provider,'materialize'),
                            (self.provider,'find_update_source_bundle'), (self.c,'refuse_unresolved_attempt'),
                            (carrier_semantics,'compare_bundles')):
            with self.subTest(field=field),patch.object(owner,field,side_effect=op.ReadStopped('cancel')) as called:
                ws.pending=('stale','updates',{})
                with self.assertRaises(op.ReadStopped):
                    ws.prepare('updates')
                self.assertIsNone(ws.pending)
                self.assertEqual(called.call_count,1)
        self.c.remember_baseline.assert_not_called()
        self.assertFalse(list(self.root.rglob('*.json')))

    def test_exact_compatibility_is_not_an_open_ended_threshold(self):
        from carrier_cdn.provider import DynamicProvider
        from carrier_cdn.discovery import Discovery, DynamicError
        store=DynamicProvider(index_root=self.root/'indexes',cache_root=self.root/'cache',offline=True)
        old=dict(build='24B156',version='27.2.1',channel='stable',released='2026-12-01')
        row=self.rows[0]
        for value in (401, 400.5, 400.0, '400', True, None, [], {}, 300, 150, 50, 400):
            exact=type(value) is int and value==400
            row['compatibility_score']=value
            with self.subTest(path='update',score=value):
                result=self.plan(count=1+int(exact))
                self.assertEqual(len(result['blockers']),0 if exact else 1)
            with self.subTest(path='recommendation',score=value), \
                    patch.object(core,'operator_name',return_value='Test'), \
                    patch.object(core,'RECOMMENDED',{'Test':[('Test1_xy',None,'note')]}), \
                    patch.object(core,'has_modem_file',return_value=True):
                self.assertEqual(bool(core.recommended_rows(self.rows, self.lines[0])),exact)
            with self.subTest(path='recovery',score=value), \
                    patch.object(Discovery,'load',return_value=[]), \
                    patch.object(Discovery,'records',return_value=[old]), \
                    patch.object(store,'ensure_index',return_value={}), \
                    patch('carrier_cdn.index.profile_rows',return_value=[row]), \
                    patch.object(store,'materialize',return_value='checked') as read:
                try:
                    path=store.find_previous_release_bundle(row['identifier'],row['version'],self.device)
                except DynamicError:
                    self.assertFalse(exact)
                else:
                    self.assertTrue(exact)
                    self.assertEqual(path,'checked')
                self.assertEqual(read.call_count,int(exact))
        self.c.build_plan.assert_not_called()

    def test_previous_release_precedes_the_selected_build_not_today(self):
        from carrier_cdn.provider import DynamicProvider
        from carrier_cdn.discovery import Discovery, DynamicError
        store=DynamicProvider(index_root=self.root/'indexes',cache_root=self.root/'cache',offline=True)
        history=[
            dict(build='24D5036l', version='27.4 beta 1', channel='beta', released='2026-12-22'),
            dict(build='24D5036h', version='27.4 beta 1', channel='beta', released='2026-12-15'),
            dict(build='24C101', version='27.3.1', channel='stable', released='2026-12-21'),
            dict(build='24C69', version='27.3', channel='stable', released='2026-12-14'),
        ]
        for build,ver,source,rows in (
                ('24D5036h','27.4','24C69',history),
                ('24D5036l','27.4','24C101',history[::-1]),
                ('24D5036h','?','',history),
                ('24D5036h','28.0','',history),
                ('24D5036h','27.4','',history+[dict(history[-1],build='24C70')]),
                ('24D5036h','27.4','',history+[dict(history[1],version='27.5')]),
                ('24E5011a','27.5','24C101',history)):
            with self.subTest(build=build,source=source,ver=ver), \
                    patch.object(Discovery,'load',return_value=[]), \
                    patch.object(Discovery,'records',return_value=rows), \
                    patch.object(store,'ensure_index',return_value=None) as request:
                with self.assertRaises(DynamicError):
                    store.find_previous_release_bundle('com.apple.Test1_xy','73.0',
                        dict(self.device,build=build,version=ver))
                self.assertEqual([x.args[1] for x in request.call_args_list],[source] if source else [])

    def test_previous_release_does_not_retry_after_user_cancellation(self):
        from carrier_cdn.provider import DynamicProvider
        from carrier_cdn.discovery import Discovery
        store=DynamicProvider(index_root=self.root/'indexes',cache_root=self.root/'cache',offline=True)
        old=dict(build='24B156',version='27.2.1',channel='stable',released='2026-12-01')
        target=dict(ident='com.apple.Test1_xy',version='73.0')
        with patch.object(Discovery,'load',return_value=[]),patch.object(Discovery,'records',return_value=[old]), \
             patch.object(store,'ensure_index',return_value={}), \
             patch('carrier_cdn.index.profile_rows',return_value=[self.rows[0]|{'version':target['version']}]*2), \
             patch.object(store,'materialize',side_effect=op.ReadStopped('cancel')) as read:
            with self.assertRaises(op.ReadStopped):
                store.find_previous_release_bundle(target['ident'],target['version'],self.device)
            self.assertEqual(read.call_count,1)

    def test_cancel_does_not_record_either_line(self):
        ws = op.Workspace.__new__(op.Workspace)
        ws.engine = self.engine
        prepared = ws.prepare('updates')
        req = SimpleNamespace(ask=Mock(return_value=False))
        with patch.object(op.FollowUp, 'before', return_value=None):
            result = ws.operate('apply', dict(ticket=prepared['ticket'], slots=['kTwo']), req)
        self.assertEqual(result['status'], 'cancelled')
        self.assertEqual(set(req.proposed), {'kTwo'})
        self.c.remember_baseline.assert_not_called()
        self.assertFalse(list(self.root.rglob('*.json')))


class ExactRecovery(unittest.TestCase):
    def setUp(self):
        self.before = dict(bundle_identifier='com.apple.Test_xy', bundle_version='73.0')
        self.target = dict(self.before, bundle_version='72.0')
        self.state = dict(self.before, slot='kOne', imsi='001010000000001', iccid='8901000000000000001',
                          mcc='001', mnc='01')
        self.item = dict(state=self.state, digest=core.selector_digest(self.state), expected_live=self.before,
                         rollback_original=self.before.copy(), rollback_target=self.target.copy())
        self.seen = {**self.state, **self.target}

    def check_identity(self, **changes):
        with patch.object(core, 'load_baseline', return_value=self.before):
            return core._observed_return({**self.seen, **changes}, self.item)

    def test_exact_return_does_not_replace_reset_evidence(self):
        self.assertTrue(self.check_identity())
        proof = dict(removed=True)
        self.assertTrue(core.reset_confirmed(proof, True, self.seen, True))
        self.assertFalse(core.reset_confirmed({}, True, self.seen, True))
        self.assertFalse(core.reset_confirmed(proof, True, self.seen, False))
        self.assertFalse(core.reset_confirmed(dict(proof, generic_result=True), True, self.seen, True))

    def test_unrelated_or_approximate_profiles_do_not_match(self):
        for delta in (dict(slot='kTwo'), dict(mnc='02'), dict(mcc='250'), dict(imsi='001010000000002'),
                      dict(bundle_identifier='com.apple.Other_xy'), dict(bundle_version='71.0'),
                      dict(bundle_version='72.1'), dict(bundle_version='73.0'), dict(bundle_version='')):
            with self.subTest(change=delta):
                self.assertFalse(self.check_identity(**delta))

    def test_ordinary_reset_and_changed_baseline_fail_closed(self):
        target = self.item.pop('rollback_target')
        self.assertFalse(self.check_identity())
        self.item['rollback_target'] = target
        self.item['rollback_original'] = dict(self.before, bundle_version='70.0')
        self.assertFalse(self.check_identity())
        self.item.pop('rollback_original')
        self.assertFalse(self.check_identity())

    def test_explicit_native_mapping_still_overrides_recovery(self):
        self.item['expected'] = dict(bundle_identifier='com.apple.Different_xy', bundle_version='71.0')
        self.assertFalse(self.check_identity())


class PreviousEntryTest(unittest.TestCase):
    def test_select_one_matching_donor_and_never_merge(self):
        from reconnect_virtual import previous_entry
        phone=SimpleNamespace(product='iPhone18,1',hardware='V53AP',build='24C69')
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp).resolve()
            donor,cache=root/'previous',root/'isolated'
            def sample(build,board='v53'):
                data=donor/f'iPhone18,1/{build}/{board}/73.0/MobiCom_mn.bundle.entry/MobiCom_mn.bundle'
                data.mkdir(parents=True)
                (data/'example').write_bytes(b'test')
            sample('24B156','v54')
            sample('24C69')
            with self.assertRaisesRegex(ValueError,'exactly one'):
                previous_entry(donor,cache,phone)
            sample('24B156')
            selected=previous_entry(donor,cache,phone)
            self.assertEqual(selected.parents[2].name,'24B156')
            self.assertEqual(previous_entry(donor,cache,phone),selected)
            dest=selected/'MobiCom_mn.bundle/example'
            dest.write_bytes(b'changed')
            with self.assertRaisesRegex(ValueError,'Conflicting'):
                previous_entry(donor,cache,phone)
            self.assertEqual(dest.read_bytes(),b'changed')
            self.assertEqual((donor/dest.relative_to(cache)).read_bytes(),b'test')
            sample('24A999')
            with self.assertRaisesRegex(ValueError,'exactly one'):
                previous_entry(donor,cache,phone)


if __name__ == '__main__':
    unittest.main(verbosity=2)
