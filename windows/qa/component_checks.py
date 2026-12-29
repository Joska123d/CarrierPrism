"""Independent negative cases for the public Windows component index."""
import io
import sys
import unittest
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "dev"))
import component_inventory as inventory


class Components(unittest.TestCase):
    def archive(self, **replace):
        content = {"Versions.txt": b"CPython 3.15.3\nFirst_lib 11.8.4\nSecond 0.1\n",
                   "CPython/LICENSE.txt": b"notice", "First_lib/LICENSE": b"terms",
                   "Second/METADATA.txt": b"metadata"}
        content.update(replace)
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, "w") as archive:
            for name, value in content.items():
                if value is not None:
                    archive.writestr(name, value)
        buf.seek(0)
        return inventory.notices(buf, {"first-lib":"11.8.4", "second":"0.1"}, "3.15.3")

    def test_notice_coverage(self):
        self.assertEqual(self.archive(), {"second"})
        for changes in ({"First_lib/LICENSE":None}, {"Second/METADATA.txt":b""},
                        {"Third/LICENSE":b"extra"}, {"first-lib/OTHER":b"extra"},
                        {"First_lib/./LICENSE":b"same"}, {"../x":b"unsafe"},
                        {"CPython/LICENSE.txt":None}, {"First_lib/template.exe":b"executable"}):
            with self.subTest(changes=changes), self.assertRaises(ValueError):
                self.archive(**changes)

    def test_names_and_versions(self):
        original = b"CPython 3.15.3\nFirst_lib 11.8.4\nSecond 0.1\n"
        for text in (original + b"Second 0.1\n", original.replace(b"First_lib", b"first-lib"),
                     original.replace(b"3.15.3", b"3.15.2"), original.replace(b"11.8.4", b"11.49.1"),
                     original.replace(b"Second 0.1\n",b""), original+b"injected 1.0\n"):
            with self.subTest(text=text), self.assertRaises(ValueError):
                self.archive(**{"Versions.txt":text})

    def test_locks(self):
        pin = "one_two==1.2 --hash=sha256:" + "a"*64
        self.assertEqual(inventory.pins("# verified\n"+pin), {"one-two":"1.2"})
        for text in (pin+" extra", pin[:-1], "", "one-two==1.2", pin+"\n"+pin.replace("_","-")):
            with self.subTest(text=text), self.assertRaises(ValueError):
                inventory.pins(text)

    def test_index_matches_source_without_build(self):
        versions = inventory.pins((ROOT / "dev/requirements-315.lock").read_text("utf-8"))
        report = (ROOT / "COMPONENTS.md").read_text("utf-8")
        inventory.check_index(report, versions)
        for edited in (report.replace("pymobiledevice3", "other-package"), report + report,
                       report.replace(versions["pymobiledevice3"], "0.0.0")):
            with self.assertRaises(ValueError):
                inventory.check_index(edited, versions)


if __name__ == "__main__":
    unittest.main()
