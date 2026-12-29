"""Post-reboot readback. Fake public data only. No real device, receipts or USB."""
import os
from pathlib import Path
import sys
import unittest
from types import SimpleNamespace
ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / "engine"), str(ROOT / "engine/lib"), str(ROOT / "qa")]
os.environ.update(USBMUXD_SOCKET_ADDRESS="127.0.0.1:0", CARRIER_CDN_OFFLINE="1")
from reconnect import A, B, view, c
from cs_verification import FollowUp, protect_selection, histories


class ReadingHistory(unittest.TestCase):
    def test_only_a_receipt_for_this_attempt_informs_pending_history(self):
        import tempfile
        from unittest.mock import patch
        root=Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.enterContext(patch.object(c,'state_root',return_value=root))
        self.enterContext(patch.object(c,'log'))
        self.assertTrue(c.save_binding(A,c.BINDING_PENDING,A,required=True,device=view(A,B)))
        self.assertTrue(c.save_binding(B,c.BINDING_BOUND,B,required=True,device=view(A,B)))
        def verify(expected,line=A):
            def disk():
                return {p:p.read_bytes() for p in root.rglob('*') if p.is_file()}
            before=disk()
            public={'kOne':{'usable':True},'kTwo':{'usable':True}}
            histories(SimpleNamespace(core=c,snapshot=view(line,B)),public)
            self.assertEqual(disk(),before)
            self.assertEqual(public['kOne'].get('historyState'),expected)
            self.assertEqual(public['kTwo'].get('historyState'),'match')
            self.assertNotIn(A['iccid'],str(public))
            self.assertNotIn(c.load_binding(A)['attempt'],str(public))
            return public['kOne']['history']
        verify('pending')
        c.record_verified_evidence(A,A,attempt='other')
        verify('pending')
        c.record_verified_evidence(A,A)
        self.assertIn('сверка',verify('observed').lower())
        self.assertIn('отличается',verify('changed',dict(A,bundle_version='73.0')))
        receipt=c.evidence_path(A).read_bytes()
        c.evidence_path(A).write_bytes(b'{')
        verify('unreadable')
        c.evidence_path(A).write_bytes(receipt)
        c.record_verified_evidence(A,dict(A,bundle_identifier='com.apple.Unknown'))
        verify('incomplete')
        c.save_binding(A,c.BINDING_BOUND,A,required=True,device=dict(view(A,B),udid='QA-other'))
        verify('foreign')
        c.save_binding(A,c.BINDING_UNBOUND,required=True,device=view(A,B))
        verify('unbound')


class IndependentLines(unittest.TestCase):
    def setUp(self):
        self.home=SimpleNamespace(core=c,snapshot=view(A.copy(),B.copy()))
        self.first=dict(A,bundle_identifier="com.apple.MobiCom_mn")
        self.request={"kOne":("MobiCom_mn","74.5.1")}
        self.saved=FollowUp.before(self.home)

    def verify(self, *rows, request=None, ready=True, reset=False, **version):
        self.home.snapshot=view(*rows,**version)
        before=repr(self.home.snapshot)
        event=FollowUp(self.saved,"nonce",reset,self.request if request is None else request)
        self.assertNotIn(A["imsi"],repr(event))
        proof=event.verify(self.home,ready)
        self.assertEqual(self.home.snapshot.__repr__(),before)
        self.assertEqual(proof["token"],"nonce")
        self.assertEqual(proof["matched"],not proof["reason"])
        for secret in (A["imsi"], B["iccid"], self.home.snapshot["udid"], "C:\\", "private-identifier"):
            self.assertNotIn(secret,proof["details"])
        return proof

    def test_equal_but_unreadable_profile_is_not_a_valid_start(self):
        for line in (dict(B, bundle_identifier="com.apple.Unknown"),
                     dict(B, bundle_identifier=None), dict(B, bundle_version="0.0")):
            with self.subTest(problem=line.get("bundle_version")):
                self.home.snapshot = view(A, line)
                request = SimpleNamespace(confirmed=True, targets=self.request)
                with self.assertRaisesRegex(c.BuildError, "SIM 2"):
                    with protect_selection(self.home, ["kOne"], request):
                        self.fail("permitted a write with unknown companion profile")
                self.assertFalse(getattr(request, "transfer_attempted", False))

    def test_untouched_companion(self):
        for rows in [(self.first,B),(B,self.first)]:
            proof=self.verify(*rows)
            self.assertTrue(proof["matched"])
            self.assertIn("SIM 1",proof["details"])
            self.assertIn("SIM 2  ·  вне плана  ·  без изменений",proof["details"])

    def test_new_carrier_or_version_on_unselected_line(self):
        for changed in [dict(bundle_identifier="com.apple.MegaFon_ru"),dict(bundle_version="74.6"),
                        dict(bundle_version="74.5.1.0"),dict(bundle_version="74.5")]:
            with self.subTest(changed=changed):
                answer=self.verify(self.first,{**B,**changed})
                self.assertEqual(answer["reason"],"companion-changed")
                self.assertIn("MTN_cy 74.5.1 → ",answer["details"])
                self.assertIn("MobiCom_mn 74.5.1",answer["details"])

    def test_companion_check_in_reverse(self):
        moved=dict(B,bundle_identifier="com.apple.MobiCom_mn")
        answer=self.verify(dict(A,bundle_version="74.7"),moved,request={"kTwo":("MobiCom_mn","74.5.1")})
        self.assertEqual(answer["reason"],"companion-changed")
        self.assertIn("SIM 1  ·  вне плана",answer["details"])

    def test_unavailable_never_means_unchanged(self):
        for invalid in [dict(bundle_identifier=v) for v in ("Unknown","com.apple.Unknown",None,"",r"C:\Temp\private-identifier")]+[
            dict(bundle_version="0"),dict(bundle_version="0.0"),dict(bundle_version=""),dict(bundle_version="private-identifier")]:
            with self.subTest(invalid=invalid):
                answer=self.verify(self.first,{**B,**invalid})
                self.assertEqual(answer["reason"],"companion-unknown")
                self.assertNotIn("без изменений",answer["details"])

    def test_two_unknowns_do_not_prove_a_match(self):
        for bad in [("Unknown","73.0"),("none","74.5"),("MTN_cy","0.0"),("Test","0"),("MTN_cy","")]:
            with self.subTest(bad=bad):
                row=dict(A,bundle_identifier=bad[0],bundle_version=bad[1])
                self.assertEqual(self.verify(row,B,request={"kOne":bad})["reason"],"profile-unknown")

    def test_selected_missing_data_is_not_evidence_of_a_different_profile(self):
        pair={**self.request,"kTwo":("MTN_cy","74.5.1")}
        for field in [dict(bundle_identifier="com.apple.Unknown"),dict(bundle_identifier=None),
                      dict(bundle_version="0"),dict(bundle_version=""),dict(bundle_version=74)]:
            for reset in (True,False):
                with self.subTest(field=field,reset=reset):
                    proof=self.verify({**self.first,**field},B,reset=reset)
                    self.assertEqual(proof["reason"],"profile-unknown")
                    self.assertIn("нет точных данных",proof["details"])
                    self.assertIn("без изменений",proof["details"])
                    # Preserve a positive mismatch if the other selected line
                    # differs. The second unavailable slot must not hide it.
                    wrong=dict(B,bundle_identifier="com.apple.Telia_dk")
                    self.assertEqual(self.verify({**self.first,**field},wrong,request=pair,reset=reset)["reason"],"version")
                    self.assertEqual(self.verify(A,{**B,**field},request=pair,reset=reset)["reason"],"version")

    def test_wire_proof_never_publishes_values_disguised_as_a_package(self):
        private = ("01234567-" + "ABCD" * 4, "a1b2c3d4" * 4, "c1b2d3ff" * 5,
                   "QA_" + "123456789" * 2, "ghp_" + "Ab9Q" * 9, "7.999.999.25.25",
                   "IMEI-" + "0011" * 4, "99..0", ".Unresolved", "7.999.999.00.00")
        for n, value in enumerate(private):
            with self.subTest(case=n):
                row = dict(A, bundle_identifier="com.apple." + value)
                proof = self.verify(row, B, request={"kOne": (value, A["bundle_version"])})
                self.assertFalse(proof["matched"])
                self.assertNotIn(value, proof["details"])
                proof = self.verify(self.first, dict(B, bundle_identifier="com.apple." + value))
                self.assertEqual(proof["reason"], "companion-unknown")
                self.assertNotIn(value, proof["details"])
        for field in (True, 74, 74.0, "7.999.999.25.25", "999.999.2545"):
            proof = self.verify(dict(self.first, bundle_version=field), B,
                                request={"kOne": ("MobiCom_mn", field)})
            self.assertFalse(proof["matched"])
            self.assertIn("нет точных данных", proof["details"])

    def test_shipped_names_remain_usable(self):
        from carrier_cdn import snapshot
        from cs_verification import _name
        names = snapshot._load()[-1]
        self.assertGreater(len(names), 700)
        for filename in names:
            label = filename.removesuffix(".bundle")
            self.assertEqual(_name(label), label)
            self.assertEqual(_name("com.apple." + label), label)

    def test_same_network_replaced_number_or_slot(self):
        for rows in [(self.first,),(self.first,dict(B,iccid="8970200000000000033")),
                    (dict(self.first,slot="kTwo"),dict(B,slot="kOne")),
                    (self.first,dict(B,mnc="08")),(self.first,dict(A,slot="kTwo")),
                    (self.first,dict(B,conflict=True)), (self.first,dict(B,slot="kOne"))]:
            self.assertEqual(self.verify(*rows)["reason"],"identity")

    def test_catalog_or_target_missing(self):
        self.assertEqual(self.verify(self.first,B,ready=False)["reason"],"catalog")
        self.assertEqual(self.verify(self.first,B,request={})["reason"],"targets")
        for bad in ({"kThree":("MobiCom_mn","74.5.1")},{"kOne":None},{"kOne":("MobiCom_mn",)}):
            self.assertEqual(self.verify(self.first,B,request=bad)["reason"],"identity")

    def test_firmware_and_device_replacement(self):
        for changed in [dict(build="test"),dict(version="27.5"),dict(udid="other"),dict(hardware="D17AP"),dict(product="iPhone18,1")]:
            self.assertEqual(self.verify(self.first,B,**changed)["reason"],"identity")

    def test_real_request_covers_both(self):
        req=dict(self.request,kTwo=("MTN_cy","74.6"))
        answer=self.verify(self.first,dict(B,bundle_version="74.6"),request=req)
        self.assertTrue(answer["matched"])
        self.assertNotIn("вне плана",answer["details"])
        self.assertEqual(self.verify(self.first,B,request=req)["reason"],"version")

    def test_reset_only_accepts_newer_native_on_selected_line(self):
        higher=dict(self.first,bundle_version="74.6")
        self.assertTrue(self.verify(higher,B,reset=True)["matched"])
        self.assertEqual(self.verify(higher,B)["reason"],"version")
        other=dict(B,bundle_version="74.6")
        self.assertEqual(self.verify(higher,other,reset=True)["reason"],"companion-changed")
        double=self.verify(higher,other)
        self.assertEqual(double["reason"],"version")
        self.assertIn("вне плана",double["details"])
        self.assertIn("ожидался",double["details"])

    def test_one_line(self):
        self.home.snapshot=view(A)
        self.saved=FollowUp.before(self.home)
        answer=self.verify(self.first)
        self.assertTrue(answer["matched"])
        self.assertNotIn("SIM 2",answer["details"])

if __name__=="__main__":
    unittest.main(verbosity=2)
