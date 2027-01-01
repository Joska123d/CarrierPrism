"""Sanity check that clean lab views are repeatable and offline."""
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from sample_views import populate


class DemoInputs(unittest.TestCase):
    def setUp(self):
        self.temp = self.enterContext(tempfile.TemporaryDirectory())
        self.enterContext(patch("socket.socket.connect",side_effect=AssertionError("network")))
        self.root = Path(self.temp)
        self.files = populate(self.root).parent

    def load(self, name):
        return json.loads((self.files/(name+".json")).read_bytes())

    def test_isolated_repeat(self):
        second = self.root/"second"
        second.mkdir()
        one, two = self.files, populate(second).parent
        def tree(folder):
            return {p.relative_to(folder):p.read_bytes() for p in folder.rglob("*") if p.is_file()}
        self.assertEqual(len(tree(one)),12)
        self.assertEqual(tree(one),tree(two))
        with self.assertRaises(FileExistsError):
            populate(self.root)

    def test_synthetic_session_and_catalog(self):
        single = self.load("virtual2/one")
        dual = self.load("virtual2/device")
        disk = self.load("virtual2/disk")
        self.assertEqual(set(single["lines"]),{"kOne"})
        self.assertEqual(set(dual["lines"]),{"kOne","kTwo"})
        self.assertEqual((dual["handle"], dual["session"]), ("qa-handle","qa-session"))
        self.assertFalse({"session","handle","lines"} & disk.keys())
        def rows(data):
            return {(r["key"],r["name"],r["version"]) for r in data["rows"]}
        self.assertEqual(len(rows(dual)),681)
        for feed in (single, dual, disk):
            apple = [r for r in feed["rows"] if r["source"] == "apple"]
            kit = [r for r in feed["rows"] if r["source"] == "app"]
            self.assertEqual((len(apple),len(kit)), (679,2))
            self.assertEqual({(r["name"],r["version"]) for r in kit},
                             {("MTN_cy","72.0"),("Telia_dk","68.0")})
            self.assertEqual({(r["name"],r["version"]) for r in apple if r["name"] in ("MTN_cy","Telia_dk")},
                             {("MTN_cy","73.0"),("Telia_dk","73.0")})
        self.assertEqual(rows(single),rows(dual))
        self.assertEqual(rows(single),rows(disk))
        for line in dual["lines"].values():
            self.assertEqual(set(line), {"kind","operator","profile","version","mcc","mnc","usable","status","native_profile","identified"})
            self.assertIs(line["identified"], True)
        self.assertEqual({r["key"] for r in dual["rows"]},{f"{n:032x}" for n in range(1,682)})
        self.assertEqual(sum(r["state"]=="saved" for r in dual["rows"]),9)
        self.assertEqual(sum(r["state"]=="included" for r in dual["rows"]),2)
        for row in dual["rows"]:
            self.assertEqual(len(row["features"]),0 if row["state"]=="cloud" else 31)

    def test_partial_and_complete_values_agree(self):
        second = self.root/"partial"
        second.mkdir()
        old = json.loads((populate(second,partial=True)/"device.json").read_bytes())
        today = self.load("virtual2/device")
        for a,b in zip(old["rows"],today["rows"],strict=True):
            self.assertEqual(a["key"],b["key"])
            self.assertEqual(len(a["features"]),16 if b["features"] else 0)
            for k,v in a["features"].items():
                self.assertEqual(v,b["features"][k])

    def test_stable_and_preview_models(self):
        self.assertEqual(self.load("firstnews315/stable")["latest"]["build"],"24B156")
        for group,kind,build in [("firstnews315","preview","24C65"), ("livepubnews","stable","24C69")]:
            with self.subTest(group=group):
                latest = self.load(group+"/"+kind)
                diff = self.load(group+"/diff")
                catalog = self.load(group+"/latest-catalog")
                self.assertEqual(latest["latest"]["build"],build)
                self.assertEqual(latest["official"],kind=="stable")
                self.assertTrue(latest["newer"])
                self.assertEqual(diff["target"],catalog["target"])
                self.assertEqual(diff["target"]["build"],build)
                self.assertEqual(diff["total"],681)
                self.assertEqual(len(catalog["rows"]),684)
                self.assertEqual([r["name"] for r in catalog["rows"] if r["state"]=="saved"],["MobiCom_mn"])


if __name__=="__main__":
    unittest.main(verbosity=2)
