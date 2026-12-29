"""Offline regressions for a restart, blocked USB reads and post-write stop."""
import asyncio
import contextlib
import io
import json
import os
from pathlib import Path
import sys
import threading
import time
from types import SimpleNamespace
import unittest
from unittest.mock import AsyncMock, Mock, patch

HERE = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(HERE / "engine"), str(HERE / "engine/lib")]
os.environ.update(USBMUXD_SOCKET_ADDRESS="127.0.0.1:0", CARRIER_CDN_OFFLINE="1")
import carrier_app as c
import cs_service
import device_reconnect as rc
from tools.read_phone_carrier_state import read_states as raw_read

PHONE = dict(udid="QA-original-device", product="iPhone17,2", hardware="D94AP",
             version="27.4", build="24D5036h")
USB = SimpleNamespace(serial=PHONE["udid"], connection_type="USB")
OTHER = SimpleNamespace(serial="QA-second-device", connection_type="USB")


def example(n):
    entry = dict(bundle_identifier="com.apple.MTN_cy", bundle_version="74.5.1")
    state = dict(**PHONE, **entry, slot="kOne" if n == 1 else "kTwo", mcc="250", mnc="20",
                 imsi=f"25020000000000{n}", iccid=f"897020000000000001{n}")
    key = c.selector_digest(state)
    return dict(state=state, manifest={"selector_sha256": key}, entry=entry,
                digest=key, expected=entry, exact=True)


ONE, TWO = example(1), example(2)
A, B = ONE["state"], TWO["state"]


def view(*rows, **overrides):
    return dict({**PHONE, **overrides}, lines=list(rows))


class Reconnect(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch.object(c, "POLL_INTERVAL", .012))
        self.enterContext(patch.object(c, "REBOOT_DOWN_TIMEOUT", .1))
        self.enterContext(patch.object(c, "VERIFY_TIMEOUT", .4))
        self.enterContext(patch.object(c, "log"))
        self.enterContext(patch.object(c, "print", create=True))
        self.devices = self.enterContext(patch("pymobiledevice3.usbmux.list_devices", new_callable=AsyncMock))
        self.read = self.enterContext(patch.object(c, "read_states", new_callable=AsyncMock))
        self.send = self.enterContext(patch.object(c, "send_once", new_callable=AsyncMock))
        self.reboot = self.enterContext(patch.object(c, "restart_once", new_callable=AsyncMock))
        self.devices.return_value = []
        self.read.return_value = view(A, B)
        self.events = []
        self.guard = rc.Observer(lambda *args: self.events.append(args))

    def tearDown(self):
        self.send.assert_not_called()
        self.reboot.assert_not_called()
        self.assertFalse(self.guard.active)
        self.assertEqual(rc.expected_device(), "")

    def observe(self, items=(ONE, TWO), reset=False):
        with rc.monitor(self.guard):
            return asyncio.run(c._observe_restart(items, reset=reset))

    @contextlib.contextmanager
    def one_snapshot(self):
        # Assert the diagnosis for one completed sample independently of when
        # Windows schedules a final poll. Deadline transitions are tested below.
        original = c._restart_readings

        async def first(items, deadline):
            async with contextlib.aclosing(original(items, deadline)) as rows:
                yield await anext(rows)

        with patch.object(c, "_restart_readings", first):
            yield

    def test_retry_shows_only_trusted_phases_and_device_neutral_advice(self):
        from gui_backend import gui_message
        from gui_polish import confirmation_summary
        for product, phase, fragment in [
                ('iPad14,2','checked','нет отметки об отправке'),
                ('iPad14,2','verified_binding_not_saved','данные на ПК'),
                ('iPhone18,1','verified','профили подтверждены'),
                ('iPhone18,1','sent_unconfirmed','нет ответа устройства'),
                ('iPad14,2','private-note','этап неизвестен')]:
            for decision in ('Q','RETRY'):
                with self.subTest(product=product,phase=phase,decision=decision):
                    state=dict(A,product=product)
                    lines=[]
                    when='private-time' if phase=='private-note' else '2026-01-02T18:35:10+03:00'
                    receipt={'phase':phase,'started_utc':when}
                    with patch.object(c,'confirm_action',return_value=(decision=='RETRY')) as prompt, \
                         patch.object(c,'print',side_effect=lines.append),patch.dict(os.environ,CARRIER_TUI='0'):
                        ok=c.confirm_retry(receipt,[dict(state=state,profile={'label':'MTN_cy 74.0'})])
                    self.assertEqual(ok, decision=='RETRY')
                    self.assertEqual(prompt.call_count,1)
                    console='\n'.join(lines)
                    summary=confirmation_summary(gui_message(console))
                    self.assertIn(fragment,summary)
                    for term in ('private-', 'iPhone', 'RETRY','пунктом','сброс','не был подтверждён','разрешена'):
                        self.assertNotIn(term,summary)
                    self.assertIn('USB',summary)
                    if phase!='private-note':
                        self.assertIn('2026-01-02 15:35 UTC',console)
                        self.assertIn('по времени компьютера',summary)
        from operation_dialog import channel
        items=[dict(state=A,profile={'label':'MTN_cy 74.0'})]
        for old_setting in ('0','1'):
            with patch.dict(os.environ,CARRIER_TUI=old_setting):
                self.assertFalse(c.confirm_retry({},items))
                for decision in (True,False):
                    prompts=[]
                    with channel(lambda line: None,lambda action:prompts.append(action) or decision):
                        self.assertIs(c.confirm_retry({},items),decision)
                    self.assertEqual(prompts,['RETRY'])
                self.assertFalse(c.confirm_retry({},items))

    def test_reset_joins_log_reader_on_failure_and_cancellation(self):
        async def run(fault):
            tasks = []
            started = asyncio.Event()
            finalized = asyncio.Event()
            transfer = asyncio.Event()
            async def watch(serial, selector, ready, answered, data):
                tasks.append(asyncio.current_task())
                started.set()
                try:
                    if fault != 'waiting-for-log':
                        ready.set()
                    await asyncio.Event().wait()
                finally:
                    await asyncio.sleep(0)
                    finalized.set()
            def read(state):
                if fault == 'read':
                    raise OSError("no receipt")
                return None
            def save(*args, **kwargs):
                if fault == 'save':
                    raise OSError("disk full")
            async def dispatch(*args):
                transfer.set()
                if fault == 'dispatch':
                    raise RuntimeError("transport")
            with patch.multiple(c, watch_reset_answer=watch, RESET_LOG_SETTLE=0,
                                _read_states_waiting=AsyncMock(return_value=view(A)),
                                load_binding=read, load_verified_evidence=Mock(return_value=None),
                                log_overview=Mock(), save_binding=save, require_pending=Mock(),
                                restore_binding=Mock(), _dispatch=dispatch):
                task=asyncio.create_task(c.execute_reset([dict(ONE, selector="unit", payload=b"")]))
                try:
                    await asyncio.wait_for(started.wait(), .7)
                    if fault in ('waiting-for-log','waiting-for-answer'):
                        if fault=='waiting-for-answer':
                            await asyncio.wait_for(transfer.wait(),.7)
                        task.cancel()
                    error = {'save':OSError,'read':OSError,'dispatch':RuntimeError}.get(fault,asyncio.CancelledError)
                    with self.assertRaises(error):
                        await asyncio.wait_for(task, .7)
                    self.assertTrue(finalized.is_set() and all(t.done() for t in tasks), "reader still active")
                    self.assertEqual(transfer.is_set(),fault in ('dispatch','waiting-for-answer'))
                finally:
                    for child in [task,*tasks]:
                        child.cancel()
                    await asyncio.gather(task,*tasks,return_exceptions=True)
        for fault in ('read','save','dispatch','waiting-for-log','waiting-for-answer'):
            with self.subTest(fault=fault):
                asyncio.run(run(fault))

    def test_wrapped_denial_must_stop_read_preview_and_command(self):
        from pymobiledevice3.exceptions import UserDeniedPairingError
        denied=UserDeniedPairingError(A["iccid"])
        outer=OSError("other transport fault")
        outer.__context__=denied
        group=ExceptionGroup("parallel reads",[TimeoutError(),ExceptionGroup("pair",[denied])])
        circular=RuntimeError("cycle")
        circular.__cause__=circular
        self.assertFalse(rc.trust_declined(circular))
        self.assertFalse(rc.trust_declined(ExceptionGroup("UserDeniedPairingError",[circular,TimeoutError()])))
        for action in ('read','updates','rollback','bind','restore','reset','apply'):
            for exc in (outer,group):
                with self.subTest(action=action,kind=type(exc).__name__):
                    ws=Mock()
                    ws.engine.callbacks.return_value=contextlib.nullcontext()
                    ws.execute.side_effect=exc
                    reply=cs_service.Request(7,action,ws,Mock()).execute({})
                    self.assertEqual(reply.get('code'),'UserDeniedPairingError')
                    self.assertNotIn(A["iccid"],str(reply))
                    ws.forget.assert_called_once()

    def test_wrapped_denial_never_reopens_a_connection(self):
        from pymobiledevice3.exceptions import UserDeniedPairingError
        from tools import install_prepared_pair as driver
        self.devices.return_value=[USB]
        for restart in (True,False):
            with self.subTest(restart=restart):
                error=OSError("connection closed")
                error.__cause__=UserDeniedPairingError(A["iccid"])
                with patch("pymobiledevice3.lockdown.create_using_usbmux",new=AsyncMock(side_effect=error)) as opened, \
                        patch.multiple(driver,CONNECT_TIMEOUT=.15,RESTART_CONNECT_TIMEOUT=.15,CONNECT_RETRY_DELAY=.01), \
                        self.assertRaises(driver.PreTransferConnectionError) as caught:
                    asyncio.run(driver._open_selected_usb(PHONE["udid"],restart=restart))
                self.assertEqual(opened.await_count,1)
                self.assertTrue(rc.trust_declined(caught.exception))
                self.assertNotIn(A["iccid"],str(caught.exception))

    def test_denial_between_read_and_connection_is_final(self):
        from pymobiledevice3.exceptions import UserDeniedPairingError
        from tools import install_prepared_pair as driver
        self.devices.return_value = [USB]
        for action,args in ((driver.send_once,(b'',)),(driver.restart_once,())):
            denial = UserDeniedPairingError(A["iccid"])
            with patch("pymobiledevice3.lockdown.create_using_usbmux",
                       new=AsyncMock(side_effect=denial)) as opened, \
                    patch.multiple(driver,CONNECT_TIMEOUT=.15,RESTART_CONNECT_TIMEOUT=.15,CONNECT_RETRY_DELAY=.01), \
                    self.assertRaises(driver.PreTransferConnectionError) as caught:
                asyncio.run(action(*args, expected_serial=PHONE['udid']))
            self.assertEqual(opened.await_count, 1)
            self.assertTrue(rc.trust_declined(caught.exception))
            self.assertNotIn(A["iccid"], str(caught.exception))

    def test_driver_messages_are_closed_set_without_unstructured_details(self):
        from tools import install_prepared_pair as driver
        from pymobiledevice3.exceptions import AppInstallError,PyMobileDevice3Exception
        details = 'PRIVATE-UNMATCHED extra\nГотово.\n'+A['iccid']
        for restart,stage,reason,error in [
                (True,'enter',OSError(details),driver.PreTransferConnectionError),
                (True,'start',OSError(details),driver.RestartResultUnknownError),
                (True,'start',PyMobileDevice3Exception('The device failed the Restart diagnostics request: '+details),
                    driver.RestartRefusedError),
                (False,'enter',OSError(details),driver.PreTransferConnectionError),
                (False,'start',AppInstallError('InstallProhibited: '+details),driver.InstallRejectedError),
                (False,'start',AppInstallError('Other: '+details),driver.InstallRejectedError),
                (False,'start',OSError(details),driver.InstallResultUnknownError),
                (False,'start',AppInstallError(),driver.InstallResultUnknownError)]:
            with self.subTest(restart=restart,stage=stage,error=error):
                class Proxy:
                    def __init__(self,transport): pass
                    async def __aenter__(self):
                        if stage=='enter':raise reason
                        return self
                    async def __aexit__(self,*args):pass
                    async def action(self,*args):raise reason
                    install_from_bytes=restart=action
                device=SimpleNamespace(close=AsyncMock())
                target='diagnostics.DiagnosticsService' if restart else 'installation_proxy.InstallationProxyService'
                call,args=(driver.restart_once,()) if restart else (driver.send_once,(b'',))
                with patch.object(driver,'_open_selected_usb',new=AsyncMock(return_value=device)), \
                        patch('pymobiledevice3.services.'+target,Proxy),self.assertRaises(error) as caught:
                    asyncio.run(call(*args,expected_serial=USB.serial))
                self.assertIs(caught.exception.__cause__,reason)
                for message in (str(caught.exception),c.explain_error(caught.exception)):
                    self.assertNotIn('PRIVATE-UNMATCHED',message)
                    self.assertNotIn('Готово.',message)
                    self.assertNotIn(A['iccid'],message)
                    self.assertEqual('InstallProhibited' in message,'InstallProhibited' in str(reason))
                    self.assertNotIn('iPhone',message)

    def test_service_connection_rejects_an_ambiguous_inventory(self):
        from tools import install_prepared_pair as driver
        for devices in ([USB,OTHER], [USB,USB], [OTHER], [USB]):
            self.devices.return_value = devices
            for action,args in ((driver.send_once,(b'',)),(driver.restart_once,())):
                expected = None if devices==[USB] else PHONE["udid"]
                with patch("pymobiledevice3.lockdown.create_using_usbmux",
                           new=AsyncMock(side_effect=OSError())) as opened, \
                        patch.multiple(driver,CONNECT_TIMEOUT=.12,RESTART_CONNECT_TIMEOUT=.12,CONNECT_RETRY_DELAY=.02), \
                        self.assertRaises(driver.PreTransferConnectionError):
                    asyncio.run(action(*args, expected_serial=expected))
                opened.assert_not_called()

    def test_transport_timeout_is_shared(self):
        from tools import install_prepared_pair as driver
        self.devices.return_value = [USB]
        async def blocked(**kwargs):
            await asyncio.sleep(.8)
            raise OSError()
        with patch("pymobiledevice3.lockdown.create_using_usbmux",side_effect=blocked), \
                patch.multiple(driver,CONNECT_TIMEOUT=.05,RESTART_CONNECT_TIMEOUT=.05,CONNECT_RETRY_DELAY=.4):
            for action,args in ((driver.send_once,(b'',)),(driver.restart_once,())):
                start = time.monotonic()
                with self.assertRaises(driver.PreTransferConnectionError):
                    asyncio.run(action(*args, expected_serial=PHONE["udid"]))
                self.assertLess(time.monotonic()-start,.6)

    def test_driver_cleanup_cannot_change_a_command_or_keep_the_user_waiting(self):
        from tools import install_prepared_pair as driver, read_phone_carrier_state as phone
        for restart in (False,True):
            for kind in ('slow-start','slow-close','close-cancels','error-close','exception','owner-cancels'):
                with self.subTest(kind=kind,restart=restart):
                    device=SimpleNamespace(close=AsyncMock())
                    commands=[]
                    closing=asyncio.Event()
                    class Service:
                        def __init__(self,transport): assert transport is device
                        async def __aenter__(self):
                            if kind=='slow-start':await asyncio.sleep(.40)
                            return self
                        async def __aexit__(self,*args):
                            closing.set()
                            if kind=='close-cancels':raise asyncio.CancelledError
                            if kind=='error-close':raise OSError()
                            if kind in ('slow-close','exception','owner-cancels'):await asyncio.sleep(.55)
                        async def action(self,*args):
                            commands.append(1)
                            if kind=='exception':raise OSError()
                        restart=install_from_bytes=action
                    call,args=(driver.restart_once,()) if restart else (driver.send_once,(b'' ,))
                    target='diagnostics.DiagnosticsService' if restart else 'installation_proxy.InstallationProxyService'
                    async def exercise():
                        task=asyncio.create_task(call(*args,expected_serial=USB.serial))
                        if kind=='owner-cancels':
                            await asyncio.wait_for(closing.wait(),.3)
                            task.cancel()
                        if kind in ('slow-start','exception','owner-cancels'):
                            error={'slow-start':driver.PreTransferConnectionError,
                                   'exception':driver.RestartResultUnknownError if restart else driver.InstallResultUnknownError,
                                   'owner-cancels':asyncio.CancelledError}[kind]
                            with self.assertRaises(error):await task
                        else:await task
                    with patch.object(phone,"CLOSE_TIMEOUT",.030),patch.multiple(driver,CONNECT_TIMEOUT=.055,
                            RESTART_CONNECT_TIMEOUT=.055,_open_selected_usb=AsyncMock(return_value=device)), \
                            patch('pymobiledevice3.services.'+target,Service):
                        start=time.monotonic()
                        asyncio.run(exercise())
                        self.assertLess(time.monotonic()-start,.32)
                    self.assertEqual(commands,[] if kind=='slow-start' else [1])
                    device.close.assert_awaited_once()

    def test_recovery_deadline_covers_service_start_only(self):
        from tools import install_prepared_pair as driver
        from pymobiledevice3.exceptions import PasswordRequiredError
        for case in ('already-expired','connection','service','overrun','locked','begun','unknown','retry'):
            with self.subTest(case=case):
                requested=[]
                completed=[]
                device=SimpleNamespace(close=AsyncMock())
                recheck=AsyncMock()
                opens=[]
                async def connect(*args,**kwargs):
                    opens.append(1)
                    if case=='connection':
                        await asyncio.sleep(.2)
                    if case in ('locked','retry') and len(opens)==1:
                        raise driver.PreTransferConnectionError('locked') from PasswordRequiredError('locked')
                    return device
                if case=='locked':
                    async def slow_read(): await asyncio.sleep(.2)
                    recheck.side_effect=slow_read
                class Proxy:
                    def __init__(self,transport):
                        assert transport is device
                    async def __aenter__(self):
                        if case=='service':
                            await asyncio.sleep(.2)
                        elif case=='overrun':
                            time.sleep(.10)
                        return self
                    async def __aexit__(self,*args):pass
                    async def install_from_bytes(self,data):
                        requested.append(data)
                        if case=='unknown':
                            raise OSError('link lost')
                        if case=='begun':
                            await asyncio.sleep(.2)
                        completed.append(data)
                timeout=0 if case=='already-expired' else .065 if case!='retry' else .8
                with patch.object(c,'send_once',driver.send_once),patch.object(driver,'_open_selected_usb',connect), \
                        patch("pymobiledevice3.services.installation_proxy.InstallationProxyService",Proxy):
                    request=c._send_recovery_wait_unlock(b'data',USB.serial,recheck,timeout)
                    if case in ('begun','retry'):
                        asyncio.run(request)
                        self.assertEqual(completed,[b'data'])
                    elif case=='unknown':
                        with self.assertRaises(driver.InstallResultUnknownError):
                            asyncio.run(request)
                    else:
                        with self.assertRaises(c.BuildError):
                            asyncio.run(request)
                    self.assertEqual(requested,[b'data'] if case in ('begun','unknown','retry') else [])
                    self.assertEqual(len(opens),0 if case=='already-expired' else 2 if case=='retry' else 1)
                    self.assertEqual(recheck.await_count,1 if case in ('locked','retry') else 0)
                    if case not in ('already-expired','connection','locked'):
                        device.close.assert_awaited_once()

    def test_interrupted_inventory_before_send(self):
        # Consume the actual driver's absence signal, not a local translation.
        with self.assertRaises(RuntimeError) as gone:
            asyncio.run(raw_read())
        self.read.side_effect = [gone.exception, view(A,B)]
        result = asyncio.run(c._read_states_waiting(.2))
        self.assertEqual(result,view(A,B))
        self.assertEqual(self.read.await_count, 2)
        for error in ('Подключено несколько устройств по USB.', 'Подключено другое устройство.',
                      'iPhone не найден по USB — другой источник ошибки'):
            self.read.reset_mock()
            self.read.side_effect = [RuntimeError(error), view(A,B)]
            with self.assertRaises(RuntimeError):
                asyncio.run(c._read_states_waiting(.2))
            self.assertEqual(self.read.await_count, 1)

    def test_interrupted_deadlines(self):
        for wait in (c.wait_for_selected_lines,c.wait_for_selected_lines_by_digest):
            with patch.object(c, '_read_states_once', new=AsyncMock(return_value=view(A,B))) as read:
                # Allow a loaded CI host to overshoot. No late read may start.
                with patch.object(c,'POLL_INTERVAL',.04):
                    self.assertFalse(asyncio.run(wait([ONE], timeout=.007)))
                read.assert_not_called()
                asyncio.run(wait([ONE],timeout=.2))
                self.assertTrue(read.await_count and all(0 < call.args[0] <= .2 for call in read.await_args_list))
                read.reset_mock()
                self.assertFalse(asyncio.run(wait([ONE,dict(TWO,state=dict(B,udid="different"))],timeout=.2)))
                read.assert_not_called()
        with patch.object(c,'RECONNECT_TIMEOUT',.2), patch.object(c, '_read_states_once',
                new=AsyncMock(return_value=view(A))) as read:
            asyncio.run(c._read_states_waiting(25))
            self.assertTrue(0 < read.await_args.args[0] <= .2)

    def test_denial_after_restart_never_repolls_any_operation(self):
        from pymobiledevice3.exceptions import UserDeniedPairingError
        for action in ("bind", "restore", "reset", "apply"):
            with self.subTest(action=action):
                self.read.reset_mock()
                self.read.side_effect = [UserDeniedPairingError(A["iccid"]), view(A, B)]
                ws = Mock()
                ws.engine.callbacks.return_value = contextlib.nullcontext()
                events = []
                request = cs_service.Request(7, action, ws, events.append)
                request.confirmed = True
                def check(*args):
                    asyncio.run(c._observe_restart([ONE, TWO], reset=action == "reset"))
                    self.fail("no verification after a denied pairing")
                ws.execute.side_effect = check
                result = request.execute({})
                self.assertEqual(self.read.await_count, 1)
                self.assertTrue(result["success"] and result["data"]["trustDenied"])
                self.assertEqual(result["data"]["status"], "unconfirmed")
                self.assertIn("не доверять", result["data"]["message"].lower())
                self.assertNotIn(A["iccid"], str(result) + str(events))
                self.assertIsNone(ws.observation)
                self.assertFalse(request.observer.active)
                ws.forget.assert_called_once()
                self.assertEqual(events[-1]["phase"], "end")

    def test_denial_before_send_keeps_no_automatic_retry(self):
        from pymobiledevice3.exceptions import UserDeniedPairingError
        def decline():
            self.read.reset_mock()
            self.read.side_effect = [UserDeniedPairingError(A["iccid"]), view(A, B)]
        with rc.monitor(self.guard):
            decline()
            with self.assertRaises(c.BuildError) as err:
                asyncio.run(c._read_states_waiting(.2))
            self.assertEqual(self.read.await_count, 1)
            self.assertTrue(self.guard.declined and rc.trust_declined(err.exception))
            self.assertNotIn(A["iccid"], str(err.exception))
            for wait in (c.wait_for_selected_lines, c.wait_for_selected_lines_by_digest):
                decline()
                self.assertFalse(asyncio.run(wait([ONE], timeout=.3)))
                self.assertEqual(self.read.await_count, 1)
        self.assertFalse(rc.trust_declined(OSError("UserDeniedPairingError")))
        self.assertFalse(rc.Observer(lambda *a: None).declined)

    def test_denial_response_is_per_request_and_never_grants_write_access(self):
        from pymobiledevice3.exceptions import UserDeniedPairingError
        for confirmed in (False, True):
            ws = Mock()
            ws.engine.callbacks.return_value = contextlib.nullcontext()
            events = []
            request = cs_service.Request(9, "bind", ws, events.append)
            request.confirmed = confirmed
            def reject(*args):
                raise c.BuildError("An outer message") from UserDeniedPairingError(PHONE["udid"])
            ws.execute.side_effect = reject
            result = request.execute({})
            self.assertNotIn(PHONE["udid"],str(result)+str(events))
            if confirmed:
                self.assertEqual(result["data"]["status"],"unconfirmed")
                self.assertTrue(result["data"]["trustDenied"])
                self.assertIsNone(ws.observation)
            else:
                self.assertFalse(result["success"])
                self.assertEqual(result["code"],"UserDeniedPairingError")
            ws.forget.assert_called_once()
            self.assertFalse(cs_service.Request(10,"bind",ws,events.append).observer.declined)

    def test_lock_or_pending_trust_is_not_an_explicit_refusal(self):
        from pymobiledevice3.exceptions import PasscodeRequiredError, PairingDialogResponsePendingError
        self.read.side_effect = [PasscodeRequiredError("DeviceLocked",PHONE["udid"],PHONE["version"]), PairingDialogResponsePendingError("waiting"), view(A, B)]
        rebooted, confirmed, _ = self.observe()
        self.assertTrue(rebooted and len(confirmed)==2)
        self.assertEqual(self.read.await_count,3)
        self.assertFalse(self.guard.declined)

    def test_replug_locked_then_both_lines(self):
        self.devices.side_effect = [OSError("busy"), [USB], []]
        self.read.side_effect = [RuntimeError("iPhone заблокирован"), OSError(), view(A),
                                 view(B), view(B, A)]
        restart, matched, seen = self.observe()
        self.assertTrue(restart)
        self.assertEqual(len(matched), 2)
        self.assertEqual(matched, seen)
        self.assertEqual(self.read.await_count, 5)
        self.assertEqual([p for p, n in self.events], ["down", "boot", "end"])

    def test_ipad_one_line(self):
        pad = dict(product="iPad14,6", hardware="J621AP")
        row = dict(A, **pad)
        self.read.return_value = view(row, **pad)
        flag, matched, _ = self.observe([dict(ONE, state=row)])
        self.assertTrue(flag and len(matched) == 1)

    def test_reset_verified_only_after_matching_line(self):
        self.read.side_effect = [view(B), view(dict(A, bundle_identifier="com.apple.Other")),
                                 view(A, B)]
        flag, matched, _ = self.observe(reset=True)
        self.assertTrue(flag and len(matched) == 2)
        self.assertEqual(self.read.await_count, 3)

    def test_unmapped_reset_polls_past_stale_and_intermediate_profiles(self):
        baseline = dict(bundle_identifier="com.apple.Home_ru", bundle_version="74.0")
        restored = dict(A, **baseline)
        item = dict(ONE, expected=None)
        self.read.side_effect = [view(A), view(dict(A, bundle_identifier="com.apple.Unknown")),
                                 view(restored)]
        with patch.object(c, "load_baseline", return_value=baseline) as lookup:
            matched, seen = asyncio.run(c.wait_for_reset([item], .32))
            self.assertEqual(self.read.await_count, 3)
            self.assertEqual(seen[item["digest"]], restored)
            self.assertEqual(matched, {item["digest"]})
            lookup.assert_called_once_with(item["state"])
            lookup.return_value = None
            self.assertFalse(c._observed_return(restored, item))

    def test_unknown_reference_does_not_make_an_unverifiable_line_done_or_hold_its_peer(self):
        for ref, failure in ((None, None), (None, OSError("unreadable")),
                             (dict(bundle_identifier="com.apple.MTN_cy", bundle_version="0"), None)):
            self.read.reset_mock()
            self.read.side_effect = [view(A), view(A, B)]
            with patch.object(c, "load_baseline", return_value=None, side_effect=failure):
                matched, seen = asyncio.run(c.wait_for_reset([dict(ONE, expected=ref), TWO], .3))
                self.assertEqual(matched, {TWO["digest"]})
                self.assertEqual(self.read.await_count, 2)
                self.assertEqual(seen, {ONE["digest"]: A, TWO["digest"]: B})

    def test_equal_version_is_not_proof_of_return(self):
        # 4PDA 146680872. A package from another operator can have exactly
        # the same version as the target. Exercise the live poll and both
        # gates for each SIM, including the no-mapping fallback.
        builtin = dict(bundle_identifier="com.apple.MTS_ru", bundle_version="74.0")
        foreign = dict(bundle_identifier="com.apple.Vodafone_tr", bundle_version="74.0")
        for owner, other in [(ONE, TWO), (TWO, ONE)]:
            previous = dict(owner["state"], **foreign)
            for expected, history in [(builtin, None), (None, builtin), (None, None)]:
                item = dict(owner, state=previous, expected=expected)
                for source in (builtin, foreign):
                    observed = dict(previous, **source)
                    for problem in ("ok", "different SIM", "moved", "conflict", "empty"):
                        with self.subTest(slot=previous["slot"], expected=expected, history=history,
                                          profile=source, problem=problem):
                            row = {"ok": observed, "different SIM": dict(observed, iccid=other["state"]["iccid"]),
                                   "moved": dict(observed, slot=other["state"]["slot"]),
                                   "conflict": dict(observed, conflict=True), "empty": None}[problem]
                            with patch.object(c, "load_baseline", return_value=history):
                                identity = c._observed_return(row, item)
                            ready = c._matches_return(row, item, expected or history)
                            valid = bool((expected or history) and source == builtin and problem == "ok")
                            self.assertIs(identity, valid)
                            for reboot, removed, contradiction in ((True, True, None), (True, False, None),
                                                                   (False, True, None), (True, True, True)):
                                evidence = dict(removed=removed, generic_result=contradiction)
                                self.assertIs(identity and c.reset_confirmed(evidence, ready, row, reboot),
                                              bool(valid and reboot and removed and not contradiction))

    def test_no_disconnection_is_not_success(self):
        self.devices.return_value = [USB]
        self.assertFalse(self.observe()[0])
        self.assertIn("uncertain", [p for p, n in self.events])

    def test_unscoped_install_contradiction_never_completes_reset(self):
        from datetime import datetime, timedelta
        t0 = datetime(2026, 12, 1)
        deletion = "Deleting Bundle /private/var/mobile/Library/Carrier Bundles/iPhone/Test.bundle"
        def apply(messages):
            proof = {"baseline_ts": t0}
            note = lambda text, **kw: c._note_reset_message(text, "Test.bundle", proof, **kw)
            for entry in messages:
                note(entry, event_time=None)
            note(deletion, event_time=t0 + timedelta(seconds=1))
            self.assertTrue(proof.get("removed"))
            return proof
        def confirmed(proof):
            return c.reset_confirmed(proof, True, A, True)
        self.assertTrue(confirmed(apply([])))
        negatives = ['"kInstallResult": false', '{"kInstallResult":false}', 'kInstallResult = 0;',
                     '"kInstallResult" : NO', 'else_kInstallResult = 1', 'kInstallResultExtra: true']
        for value in negatives:
            with self.subTest(benign=value):
                self.assertTrue(confirmed(apply([value])))
        positive = ['"kInstallResult": true', '{"kInstallResult":true}', '"kInstallResult"\t:\ntrue',
                    '"kInstallResult": 1;', 'kInstallResult = YES;', '"kInstallResult":false,"kInstallResult":true']
        unknown = ['"kInstallResult":', '"kInstallResult": falsehood', 'kInstallResult = <private>;',
                   '"kInstallResult" : null', '"kInstallResult": "false"', '"kInstallResult"']
        for value in positive + unknown:
            with self.subTest(conflict=value):
                proof = apply([value, negatives[0]])
                self.assertFalse(confirmed(proof))
                self.assertTrue(proof.get('generic_result') if value in positive else proof.get('generic_unknown'))
                self.assertNotIn('private', str(proof))
                self.assertFalse(confirmed(apply([negatives[0], value])))
        earlier = {}
        c._note_reset_message(positive[0], 'Test.bundle', earlier, after_send=False, event_time=t0)
        self.assertFalse(earlier)

    def test_deletion_must_identify_the_only_removed_item(self):
        from datetime import datetime, timedelta
        selector = "Example.bundle"
        path = "/private/var/mobile/Library/Carrier Bundles/iPhone/" + selector
        event = "Deleting Bundle " + path
        when = datetime(2026, 12, 12)
        def proof(text):
            notes = dict(baseline_ts=when)
            c._note_reset_message(text, selector, notes, event_time=when+timedelta(seconds=1))
            self.assertNotIn(selector, str(notes))
            return bool(notes.get("removed"))
        for bad in (event + ".backup", event + "/item", event + "\\other", event + "字",
                    event + "%2Fitem", "Not " + event, "will retry: " + event,
                    event + ", failed", event + " later", event.replace("private/var","tmp"),
                    "Deleting Bundle /private/other.bundle instead of " + path,
                    "Deleting Bundle /private/other.bundle\nOriginal " + path,
                    event + " or " + path, "Deleting Bundle " + path + "\0...",
                    event.replace("/iPhone/", "/iPad/"), event + ", done\n" + event):
            with self.subTest(message=bad):
                self.assertFalse(proof(bad))
        for good in (event, "[cb.bun] "+event, event+", done", " "+event+"\r\n"):
            self.assertTrue(proof(good), good)

    def test_interrupted_or_contradictory_observation_stays_pending(self):
        complete = dict(removed=True, generic_result=False)
        self.assertTrue(c.reset_confirmed(complete, True, A, True))
        self.assertFalse(c.reset_confirmed(complete, True, ONE, True))  # plan entry, not a line
        for flag, value in (("kept_invalid", True), ("log_error", "OSError"),
                            ("trust_declined", True), ("generic_unknown", True),
                            ("generic_result", True)):
            with self.subTest(flag=flag):
                proof = dict(complete, **{flag: value})
                self.assertFalse(c.reset_confirmed(proof, True, A, True))

    def test_reset_requires_a_single_recent_commcenter_stream(self):
        from datetime import datetime, timedelta
        when = datetime(2026, 12, 1)
        name = "Test.bundle"
        marker = "Deleting Bundle /private/var/mobile/Library/Carrier Bundles/iPhone/Test.bundle"
        opened = SimpleNamespace(pid=104, timestamp=when, message="ready")
        def deleted(pid):
            return SimpleNamespace(pid=pid, timestamp=when + timedelta(seconds=2), message=marker)
        def exercise(keys, records, status="RequestSuccessful"):
            proof = {}
            class Relay:
                def __init__(self, _):pass
                async def __aenter__(self):return self
                async def __aexit__(self, *exc):return False
                async def get_pid_list(self):
                    return dict(Status=status, Payload={key:dict(ProcessName="CommCenter") for key in keys})
                async def syslog(self, pid=-1):
                    for i, record in enumerate(records):
                        if i==1:proof['send_started']=True
                        yield record
            ready = asyncio.Event()
            with patch('pymobiledevice3.lockdown.create_using_usbmux', new=AsyncMock(return_value=object())), \
                    patch('pymobiledevice3.services.os_trace.OsTraceService', Relay), \
                    patch.object(c, 'close_device', new=AsyncMock()) as close:
                asyncio.run(c.watch_reset_answer('test', name, ready, asyncio.Event(), proof))
            close.assert_awaited_once()
            self.assertNotIn(marker, str(proof))
            return ready.is_set(), proof
        for keys in (['0'], ['-1'], ['+104'], ['104 '], ['2147483648'], ['104','105']):
            with self.subTest(keys=keys):
                self.assertFalse(exercise(keys,[opened,deleted(104)])[0])
        with self.subTest(status='invalid'):
            self.assertFalse(exercise(['104'],[opened,deleted(104)],'Failed')[0])
        for bad in (0, 105, None, "104", 104.0, True):
            with self.subTest(sender=bad):
                ready, proof = exercise(['104'],[opened,deleted(bad)])
                self.assertTrue(ready)
                self.assertFalse(proof.get('removed'))
                self.assertFalse(exercise(['104'],[deleted(bad)])[0])
        ready, proof = exercise(['104'],[opened,deleted(105),deleted(104)])
        self.assertTrue(ready and proof['removed'])
        self.assertEqual(proof['baseline_ts'],when)
        self.assertTrue(exercise([104],[opened,deleted(104)])[1]['removed'])

    def test_missing_or_mixed_identity(self):
        for who in ["", "unknown"]:
            with self.assertRaisesRegex(rc.WaitEnded, "identity"):
                self.observe([ONE, dict(TWO, state=dict(B, udid=who))])
        self.devices.assert_not_called()

    def test_no_pairing_another_phone(self):
        with patch("pymobiledevice3.lockdown.create_using_usbmux") as connect:
            for devices, code in [([], "absent"), ([OTHER], "other"), ([USB, OTHER], "multiple")]:
                self.devices.return_value = devices
                with rc.only_device(USB.serial), self.assertRaises(RuntimeError) as caught:
                    asyncio.run(raw_read())
                self.assertEqual(rc.error_state(caught.exception), code)
            connect.assert_not_called()

    def test_driver_text_does_not_decide_whether_to_retry(self):
        from pymobiledevice3.exceptions import DeviceNotFoundError, PasswordRequiredError
        for exc,status in (
                (OSError("read blocked"),"retry"),(RuntimeError("USB unlocked"),"retry"),
                (RuntimeError("blocked while waiting for DeviceNotFound"),"retry"),
                (RuntimeError("сервер заблокирован"),"retry"),
                (TimeoutError("есть другое устройство в сети"),"retry"),
                (PasswordRequiredError("passcode"),"locked"),
                (DeviceNotFoundError("unlocked"),"absent")):
            with self.subTest(case=type(exc).__name__,status=status):
                self.assertEqual(rc.error_state(exc),status)
        with patch("pymobiledevice3.lockdown.create_using_usbmux") as connect:
            for devices,status in (([],"absent"),([OTHER],"other"),([USB,OTHER],"multiple")):
                self.devices.return_value=devices
                with rc.only_device(USB.serial),self.assertRaises(RuntimeError) as caught:
                    asyncio.run(raw_read())
                wrapper=OSError("transport closed")
                wrapper.__cause__=caught.exception
                with self.subTest(expected=status):
                    self.assertEqual(rc.error_state(wrapper),status)
                    for method in ('read','updates','rollback'):
                        ws=Mock()
                        ws.engine.callbacks.return_value=contextlib.nullcontext()
                        ws.execute.side_effect=wrapper
                        reply=cs_service.Request(7,method,ws,Mock()).execute({})
                        self.assertEqual(reply.get('code'),status)
                        self.assertNotIn("transport closed",reply['message'])
                        ws.forget.assert_called_once()
            connect.assert_not_called()

    def test_wrong_phone_version_board_os_build(self):
        for field in PHONE:
            with self.subTest(field=field):
                self.read.return_value = view(A, B, **{field: "another"})
                self.assertEqual(asyncio.run(c.wait_for_plan([ONE, TWO], .05)), ({}, {}))

    def test_restart_rejects_mixed_firmware_or_malformed_sibling(self):
        digest = ONE["digest"]
        self.assertIs(c._restart_line(view(B, A), digest, A), A)
        for field, value in (("product", "iPhone18,1"), ("hardware", "V53AP"),
                             ("build", "24D5036l"), ("version", "27.3.1"),
                             ("udid", OTHER.serial)):
            for position in (0, 1):
                with self.subTest(field=field, slot=position):
                    pair = [A, B]
                    pair[position] = dict(pair[position], **{field: value})
                    self.assertIsNone(c._restart_line(view(*pair), digest, A))
                    self.assertIsNone(c._restart_line(view(A, B), digest, dict(A, **{field: value})))
        for bad in ([A, None], [A, B, B], [A, dict(B, slot="kThree")],
                    [A, dict(B, iccid=A["iccid"])], [A, dict(B, conflict=True)], 2, None):
            with self.subTest(variant=str(type(bad))):
                self.assertIsNone(c._restart_line(dict(PHONE, lines=bad), digest, A))
        for poll in (c.wait_for_plan, c.wait_for_reset):
            self.read.reset_mock()
            self.read.side_effect = [view(dict(A, udid=OTHER.serial)), view(A, dict(B, version="27.3.1")),
                                     view(A, B)]
            self.assertTrue(asyncio.run(poll([ONE], .37))[0])
            self.assertEqual(self.read.await_count, 3)

    def test_conflicting_or_unrelated_sim_cannot_pass(self):
        for rows in [[A, A], [dict(A, conflict=True)], [B], [dict(A, imsi=B["imsi"])],
                     [dict(A, bundle_version="74.4")], [dict(A, bundle_identifier="com.apple.Test")]]:
            self.read.return_value = view(*rows)
            self.assertFalse(asyncio.run(c.wait_for_plan([ONE], .045))[0])
            self.assertFalse(asyncio.run(c.wait_for_reset([ONE], .045))[0])

    def test_install_receipt_compares_typed_labels_without_coercion(self):
        labels=[('com.apple.Tele2_ru','74.5'), ('com.apple.1and1_de','12'),
                ('com.apple.MobiCom_mn','74.5.1'),('com.apple.Carrier+2','74.0')]
        for name,value in labels:
            row=dict(A,bundle_identifier=name,bundle_version=value)
            entry=c._identity(row)
            self.assertTrue(c._confirmed_package(row,entry))
            for other in (value+'.0',value+' ',value+'b',None,False):
                self.assertFalse(c._confirmed_package(dict(row,bundle_version=other),entry))
        for name,value in [('com.apple.Test',74.5),('com.apple.Test',74),
                           ('Test','74.5'),('com.apple.','74.5'),('com.apple...Test','74.5'),
                           ('com.apple.'+A["iccid"],'74.5'),('com.apple.Test','0.0')]:
            with self.subTest(name=name[-4:],kind=type(value).__name__):
                ticket=dict(bundle_identifier=name,bundle_version=value)
                self.assertFalse(c._confirmed_package(ticket,ticket))
                target=dict(ticket,bundle_version=str(value))
                self.assertFalse(c._confirmed_package(ticket,target))
                self.assertFalse(c._confirmed_package(target,ticket))
        for item in (None,1,[],{},'test'):
            self.assertFalse(c._confirmed_package(item,ONE["entry"]))
            self.assertFalse(c._confirmed_package(A,item))

    def test_same_version_different_install_name_is_an_explicit_mismatch(self):
        self.read.return_value=view(dict(A,bundle_identifier="com.apple.Test"),B)
        with self.one_snapshot():
            _,ok,_=self.observe([ONE,TWO])
        self.assertEqual(list(ok),[TWO["digest"]])
        self.assertEqual(self.guard.last,"version")
        self.assertIn("SIM 1 · версия совпала",self.guard.detail)
        self.assertIn("название отличается",self.guard.detail)
        self.assertNotIn("Test",self.guard.detail)
        self.assertNotIn("SIM 2",self.guard.detail)

    def test_install_requires_exact_version_for_every_sim(self):
        # A regular install used the early "already active" comparison after
        # sending. Never convert a higher, truncated or malformed version to OK.
        for value in ("75.0", "74.5.1.0", "74.5.1b", "74.5.1.invalid", "", None):
            with self.subTest(version=value), self.one_snapshot():
                self.read.return_value = view(A, dict(B, bundle_version=value))
                matches, _ = asyncio.run(c.wait_for_plan(
                    [dict(ONE, exact=False), dict(TWO, exact=False)], .4))
                self.assertEqual(list(matches), [ONE["digest"]])

    def test_do_not_call_an_alias_current_or_schedule_a_rollback(self):
        from gui_backend import Engine
        entry = dict(identifier=A["bundle_identifier"], version="74.5.1", label="test")
        binding = dict(identity=A,status=c.BINDING_BOUND,reason="install-verified")
        with patch.object(c, "load_binding", return_value=binding):
            self.assertTrue(Engine._recovery_already_active(c, A, entry))
            for version in ("74.5.1.0", "74.5.1b"):
                alias = dict(A,bundle_version=version)
                with self.assertRaises(c.BuildError):
                    c.already_active(alias, entry)
                with self.assertRaises(c.BuildError):
                    Engine._recovery_already_active(c, alias, entry)
            with contextlib.redirect_stdout(io.StringIO()):
                self.assertTrue(c.already_active(dict(A,bundle_version="75.0"),entry))
            self.assertFalse(c.already_active(dict(A,bundle_version="73.0"),entry))

    def test_reissued_or_ambiguous_line_is_not_confirmation(self):
        for rows in ([dict(A, slot="kTwo")], [dict(A, mnc="02")], [dict(A, mcc="")],
                     [A, dict(B, slot="kOne")]):
            with self.subTest(kind=len(rows)):
                self.read.return_value = view(*rows)
                for poll in (c.wait_for_plan, c.wait_for_reset):
                    self.assertFalse(asyncio.run(poll([ONE], .08))[0])

    def test_newer_then_selected_version_is_repolled_without_a_second_send(self):
        self.read.side_effect = [view(dict(A, bundle_version="75.0")), view(A)]
        rebooted, confirmed, _ = self.observe([dict(ONE, exact=False)])
        self.assertTrue(rebooted)
        self.assertEqual(confirmed, {ONE["digest"]: A})
        self.assertEqual(self.read.await_count, 2)

    def test_mismatch_message_only_contains_short_versions(self):
        for value in ("75.0", "74.1" + PHONE["udid"], A["iccid"]):
            self.guard = rc.Observer(lambda *args: self.events.append(args))
            self.read.return_value = view(A, dict(B, bundle_version=value))
            with self.one_snapshot():
                _, confirmed, _ = self.observe([ONE, TWO])
            self.assertEqual(list(confirmed), [ONE["digest"]])
            if value == "75.0":
                self.assertEqual(self.guard.last, "version")
                self.assertEqual(self.guard.detail, "SIM 2 · ожидалась 74.5.1, прочитана 75.0.")
            else:
                self.assertEqual(self.guard.last, "lines")
                self.assertEqual(self.guard.detail, "SIM 2 · недостаточно данных для сверки профиля.")
                self.assertNotIn(value,self.guard.detail)

    def test_safe_reset_comparison_never_prints_untrusted_data(self):
        comparisons=[]
        token=rc._state.set(lambda state, message: comparisons.append((state, message)))
        try:
            for value in (A["iccid"], PHONE["udid"], "74.5.1\n", "74.５", "74.5.1.2.3", "74.5.1"):
                rc.progress("version", [("kOne","74.5",value,"previous"),
                                        ("kTwo","74.5","74.5","different"),
                                        ("kOne","77.0","77.0","different")])
                state, text=comparisons[-1]
                self.assertEqual(state,"version")
                self.assertIn("SIM 2 · версия совпала (74.5), но название отличается.", text)
                self.assertEqual("SIM 1" in text, value=="74.5.1")
                self.assertNotIn("77.0",text)
            rc.progress("lines")
            self.assertEqual(comparisons[-1],("lines",""))
        finally:
            rc._state.reset(token)

    def test_generic_identity_does_not_confirm_reset_even_when_version_matches(self):
        for label in ('Unknown','Carrier','NULL','None'):
            with self.subTest(label=label):
                entry=dict(ONE["entry"],bundle_identifier="com.apple."+label)
                item=dict(ONE,entry=entry,expected=entry)
                line={**A,**entry}
                self.assertTrue(c.valid_original_identity(entry))  # readable historic record
                self.assertFalse(c._observed_return(line,item))
                self.assertFalse(c._confirmed_package(line,entry))
                self.assertFalse(c.reset_confirmed({"removed": True},True,line,True))
        self.read.return_value=view(dict(A,bundle_identifier="com.apple.Unknown"))
        with self.one_snapshot():
            _,confirmed,_=self.observe([ONE],reset=True)
        self.assertFalse(confirmed)
        self.assertEqual(self.guard.last,"lines")
        self.assertIn("SIM 1 · недостаточно данных",self.guard.detail)

    def test_incomplete_slot_diagnostics_are_scoped_and_transient(self):
        batches=[]
        token=rc._state.set(lambda k,v:batches.append((k,v)))
        try:
            rc.progress("version",[("kTwo","74.5","74.6")],incomplete=["kOne",A["iccid"]])
            self.assertIn("SIM 2 · ожидалась 74.5",batches[-1][1])
            self.assertIn("SIM 1 · недостаточно данных",batches[-1][1])
            self.assertNotIn(A["iccid"],batches[-1][1])
            rc.progress("locked",incomplete=["kOne"])
            self.assertEqual(batches[-1],("locked",""))
            rc.progress("lines",incomplete=["kTwo","kTwo"])
            self.assertEqual(batches[-1][1].count("SIM 2"),1)
            self.assertEqual(rc.incomplete_notice(batches[-1][1]),batches[-1][1])
            self.assertEqual(rc.incomplete_notice(batches[-1][1]+PHONE["udid"]),"")
            rc.progress("lines",incomplete=["kTwo","kOne"])
            self.assertEqual(rc.incomplete_notice(batches[-1][1]).count("SIM"),2)
            rc.progress("lines")
            self.assertEqual(batches[-1],("lines",""))
        finally:
            rc._state.reset(token)

    def test_newer_system_profile_remains_a_valid_reset_candidate_only(self):
        # RESET removes the binding. It does not send the requested version.
        self.read.return_value = view(dict(A, bundle_version="75.0"))
        self.assertTrue(asyncio.run(c.wait_for_reset([ONE], .10))[0])

    def test_no_merge_of_two_incomplete_snapshots(self):
        import itertools
        self.read.side_effect = itertools.cycle([view(A), view(B)])
        for poll in [c.wait_for_plan, c.wait_for_reset]:
            matched, seen = asyncio.run(poll([ONE, TWO], .11))
            self.assertEqual(len(seen), 2)
            self.assertLess(len(matched), 2)

    def test_transport_loss_or_other_device_cancels_stale_partial_match(self):
        import itertools
        for poll in (c.wait_for_plan, c.wait_for_reset):
            for kind, after in (("other", view(A, B, udid=OTHER.serial)),
                                ("io", OSError("lost")), ("late", asyncio.TimeoutError())):
                with self.subTest(poll=poll.__name__, kind=kind):
                    self.read.side_effect = itertools.chain([view(A)], itertools.repeat(after))
                    matched, seen = asyncio.run(poll([ONE, TWO], .16))
                    self.assertIn(ONE["digest"], seen)  # diagnostic history only
                    self.assertNotIn(TWO["digest"], seen)
                    self.assertFalse(matched)
            self.read.side_effect = [view(A), view(A, B, udid=OTHER.serial), OSError("lost"), view(B, A)]
            matched, _ = asyncio.run(poll([ONE, TWO], .4))
            self.assertEqual(set(matched), {ONE["digest"], TWO["digest"]})

    def test_expired_second_read_cannot_reuse_first_profile_notice(self):
        for poll in (c.wait_for_plan, c.wait_for_reset):
            for issue in ('version', 'lines'):
                for elapsed in (1, 2, 3):
                    with self.subTest(poll=poll.__name__, issue=issue, elapsed=elapsed):
                        notices, calls = [], []
                        clock = [0]
                        loop = SimpleNamespace(time=lambda:clock[0])

                        async def sleep(value):
                            clock[0] += value

                        async def read(budget):
                            calls.append(budget)
                            if len(calls)==1:
                                bad = dict(B, bundle_version='74.1' if issue=='version' else '')
                                return view(A, bad)
                            clock[0] += elapsed
                            return view(A, B)

                        api = SimpleNamespace(sleep=sleep, get_running_loop=lambda:loop)
                        token = rc._state.set(lambda k,v:notices.append((k,v)))
                        try:
                            with patch.multiple(c, asyncio=api, POLL_INTERVAL=1, _read_states_once=read):
                                matches, seen = asyncio.run(poll([ONE, TWO], 4))
                        finally:
                            rc._state.reset(token)
                        self.assertEqual(calls, [3, 2])
                        self.assertEqual(notices[0][0], issue)
                        self.assertIn("SIM 2", notices[0][1])
                        if elapsed > 2:
                            self.assertFalse(matches)
                            self.assertEqual(notices[-1], ("retry", ""))
                            self.assertNotEqual(seen[TWO["digest"]], B)
                        else:
                            self.assertEqual(set(matches), {ONE["digest"], TWO["digest"]})
                            self.assertEqual(notices[-1], ("lines", ""))
                            self.assertEqual(seen[TWO["digest"]], B)

    def test_late_answer_does_not_match(self):
        async def late():
            time.sleep(.09)
            return view(A)
        self.read.side_effect = late
        self.assertFalse(asyncio.run(c.wait_for_plan([ONE], .05))[0])

    def test_child_cancel_is_transient(self):
        self.read.side_effect = [asyncio.CancelledError(), view(A)]
        self.assertTrue(self.observe([ONE])[1])

    def test_slow_read_cannot_take_another_full_timeout(self):
        async def slow():
            await asyncio.sleep(2)
        self.read.side_effect = slow
        for poll in [c.wait_for_plan, c.wait_for_reset]:
            start = time.monotonic()
            self.assertFalse(asyncio.run(poll([ONE], .12))[0])
            self.assertLess(time.monotonic() - start, .8)

    def test_request_cancels_only_observation(self):
        for action in ("bind", "restore", "reset", "apply"):
            ws = Mock()
            ws.engine.callbacks.return_value = contextlib.nullcontext()
            events = []

            def output(msg):
                events.append(msg)
                if msg.get("phase") == "boot":
                    request.cancel()

            request = cs_service.Request(1, action, ws, output)
            request.confirmed = True

            def execute(*args):
                request.cancel()
                self.assertFalse(request.stopped() or request.observer.active)
                asyncio.run(c._observe_restart([ONE], reset=action == "reset"))
                self.fail("a stopped observer must not advance the operation")

            ws.execute.side_effect = execute
            result = request.execute({})
            self.assertEqual(result["data"]["status"], "unconfirmed")
            self.assertIn("Прочитать по USB", result["data"]["message"])
            self.assertIsNone(ws.observation)
            self.assertFalse(result["renew"])
            ws.forget.assert_called_once()
            ws.execute.assert_called_once()
            self.assertEqual([e["phase"] for e in events], ["down", "boot", "end"])
            for private in (PHONE["udid"], A["imsi"], A["iccid"], ONE["digest"]):
                self.assertNotIn(private, json.dumps(events))
        self.read.assert_not_called()

    def test_stop_in_gap(self):
        with patch.object(c, "log", side_effect=lambda *a, **k: self.guard.cancel()):
            with self.assertRaisesRegex(rc.WaitEnded, "stopped"):
                self.observe()
        self.assertFalse(self.guard.cancel())
        self.read.assert_not_called()

    def test_late_worker_never_opens_usb_after_wait(self):
        # A thread is accepted by the OS but its event loop starts only after
        # the caller has stopped waiting. Hold just the worker entry point.
        for event in ('stop', 'timeout', 'owner'):
            with self.subTest(event=event):
                reports, starts, deferred = [], [], []
                guard = rc.Observer(lambda *x: reports.append(x))

                async def read_only():
                    starts.append('opened')

                def delayed(*, target, name, daemon):
                    self.assertEqual(name, 'UsbObservation')
                    self.assertTrue(daemon)
                    deferred.append(target)
                    return SimpleNamespace(start={'stop': guard.cancel,
                        'timeout':lambda:None, 'owner':asyncio.current_task().cancel}[event])

                async def run():
                    with guard.window():
                        await guard.run(read_only, .04 if event=='timeout' else 5, 'boot')

                with patch.object(rc, 'threading', SimpleNamespace(Event=threading.Event, Thread=delayed)):
                    if event=='owner':
                        with self.assertRaises(asyncio.CancelledError):
                            asyncio.run(run())
                    else:
                        reason = 'stopped' if event=='stop' else event
                        with self.assertRaisesRegex(rc.WaitEnded, reason):
                            asyncio.run(run())
                self.assertEqual(len(deferred), 1)
                self.assertTrue(guard.retire)
                self.assertFalse(guard.active)
                self.assertEqual(reports[-1], ('end', 0))
                observed = list(reports)
                deferred[0]()
                self.assertEqual(reports, observed)
                self.assertEqual(starts, [])

    def test_startup_delay_spends_the_observation_budget(self):
        for reason in ('slow', 'stop', 'ready'):
            with self.subTest(reason=reason):
                reads = []
                clock = [4.]
                guard = rc.Observer(lambda *x: None)
                async def read_only():
                    reads.append(1)
                    return True

                def worker(*, target, **kw):
                    def delayed_start():
                        if reason == 'stop':
                            guard.cancel()
                        elif reason == 'slow':
                            clock[0] += 5
                        threading.Thread(target=target, **kw).start()
                    return SimpleNamespace(start=delayed_start)

                async def exercise():
                    with guard.window():
                        return await guard.run(read_only, 5, 'boot')

                with patch.object(rc, 'time', SimpleNamespace(monotonic=lambda:clock[0])), \
                     patch.object(rc, 'threading', SimpleNamespace(Event=threading.Event, Thread=worker)):
                    if reason == 'ready':
                        self.assertTrue(asyncio.run(exercise()))
                    else:
                        with self.assertRaisesRegex(rc.WaitEnded, 'timeout' if reason=='slow' else 'stopped'):
                            asyncio.run(exercise())
                    self.assertEqual(reads, [1] if reason=='ready' else [])

    def test_retired_reader_cannot_change_published_progress_after_timeout(self):
        release,late=threading.Event(),threading.Event()
        async def reader():
            rc.progress("lines",incomplete=["kOne"])
            release.wait(5)
            rc.progress("version",[("kTwo","74.5","74.6")])
            late.set()
        try:
            with self.guard.window(), self.assertRaisesRegex(rc.WaitEnded,"timeout"):
                asyncio.run(self.guard.run(reader,.07,"boot"))
            self.assertTrue(self.guard.retire)
            self.assertEqual(self.guard.last,"lines")
            self.assertIn("SIM 1",self.guard.detail)
            stop=(self.guard.last,self.guard.detail,list(self.events))
        finally:
            release.set()
            self.assertTrue(late.wait(1))
        self.assertEqual(stop,(self.guard.last,self.guard.detail,self.events))

    def test_timeout_retires_stuck_read_after_final_response(self):
        release = threading.Event()
        left = threading.Event()

        async def blocked():
            try:
                release.wait(6)
                return view(A)
            finally:
                left.set()

        ws = Mock()
        ws.engine.callbacks.return_value = contextlib.nullcontext()
        request = cs_service.Request(1, "apply", ws, self.events.append)
        request.confirmed = True
        ws.execute.side_effect = lambda *a: asyncio.run(c._observe_restart([ONE]))
        self.read.side_effect = blocked
        start = time.monotonic()
        try:
            result = request.execute({})
            self.assertTrue(result.get("renew"))
            self.assertEqual(result["data"]["status"], "unconfirmed")
            self.assertLess(time.monotonic() - start, 4)
        finally:
            release.set()
            self.assertTrue(left.wait(2))
        self.assertEqual(self.events[-1]["phase"], "end")
        self.assertFalse(request.observer.active or request.observer.cancel())

    def test_fixed_labels_no_transport_details(self):
        self.read.side_effect = RuntimeError("iPhone заблокирован " + USB.serial)
        self.assertFalse(self.observe()[1])
        self.assertIn("locked", [p for p, _ in self.events])
        self.assertNotIn(USB.serial, str(self.events))
        self.assertTrue(all(code in rc.LABELS or code == "end" for code, _ in self.events))


if __name__ == "__main__":
    unittest.main(verbosity=2)
