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

    def test_no_disconnection_is_not_success(self):
        self.devices.return_value = [USB]
        self.assertFalse(self.observe()[0])
        self.assertIn("uncertain", [p for p, n in self.events])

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

    def test_wrong_phone_version_board_os_build(self):
        for field in PHONE:
            with self.subTest(field=field):
                self.read.return_value = view(A, B, **{field: "another"})
                self.assertEqual(asyncio.run(c.wait_for_plan([ONE, TWO], .05)), ({}, {}))

    def test_conflicting_or_unrelated_sim_cannot_pass(self):
        for rows in [[A, A], [dict(A, conflict=True)], [B], [dict(A, imsi=B["imsi"])],
                     [dict(A, bundle_version="74.4")], [dict(A, bundle_identifier="com.apple.Test")]]:
            self.read.return_value = view(*rows)
            self.assertFalse(asyncio.run(c.wait_for_plan([ONE], .045))[0])
            self.assertFalse(asyncio.run(c.wait_for_reset([ONE], .045))[0])

    def test_install_requires_exact_version_for_every_sim(self):
        # A regular install used the early "already active" comparison after
        # sending. Never convert a higher, truncated or malformed version to OK.
        for value in ("75.0", "74.5.1.0", "74.5.1b", "74.5.1.invalid", "", None):
            with self.subTest(version=value):
                self.read.return_value = view(A, dict(B, bundle_version=value))
                matches, _ = asyncio.run(c.wait_for_plan(
                    [dict(ONE, exact=False), dict(TWO, exact=False)], .10))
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
            _, confirmed, _ = self.observe([ONE, TWO])
            self.assertEqual(list(confirmed), [ONE["digest"]])
            self.assertEqual(self.guard.last, "version")
            self.assertEqual(self.guard.detail, "SIM 2 · ожидалась 74.5.1, прочитана 75.0." if value == "75.0" else "")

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
