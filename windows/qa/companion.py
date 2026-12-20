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
from cs_verification import FollowUp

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
                self.assertEqual(self.verify(row,B,request={"kOne":bad})["reason"],"version")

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
