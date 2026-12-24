"""Independent checks for Windows source archives on all CI hosts."""
from hashlib import sha256
from pathlib import Path
import tempfile
import unittest
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'dev'))
import verify_tree


class Files(unittest.TestCase):
    def setUp(self):
        self.home = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.file = self.home / 'app' / 'Сведения.txt'
        self.file.parent.mkdir()
        self.second = self.home / 'NuGet.Config'
        (self.home / 'Source.sha256').write_bytes(b'')
        self.manifest = self.home / 'Source.sha256'
        self.first = self.create(self.file, b'line 1\nline 2\n')
        self.last = self.create(self.second, b'native input')
        self.save(self.first + self.last)

    def save(self, body):
        self.manifest.write_bytes(body.encode('utf-8-sig'))

    def create(self, path, body):
        path.write_bytes(body)
        return f'{sha256(body).hexdigest()}  {path.relative_to(self.home).as_posix()}\n'

    def reject(self):
        with self.assertRaises(ValueError):
            verify_tree.verify(self.home)

    def test_exact(self):
        self.assertEqual(verify_tree.verify(self.home), 2)
        self.file.write_bytes(b'line 1\r\nline 2\r\n')
        self.reject()

    def test_incomplete_or_extra(self):
        self.file.rename(self.home / 'extras')
        self.reject()
        (self.home / 'extras').rename(self.file)
        self.assertEqual(verify_tree.verify(self.home), 2)
        self.create(self.home / 'extra', b'')
        self.reject()

    def test_bad_rows(self):
        for row in ('', self.last, self.first.upper(), self.first[1:],
                    self.first.replace('app/', '../'), self.first.replace('app/', 'App/'),
                    self.first.replace('app/', 'C:/'), self.first + self.first):
            with self.subTest(row=row):
                self.save(row + self.last)
                self.reject()

    def test_local_data_even_if_listed(self):
        for name in ('DaTa', 'tmp', 'artifacts', 'obj', '.git', '__pycache__'):
            with self.subTest(name=name), tempfile.TemporaryDirectory(dir=self.home) as local:
                path = Path(local) / name / 'file'
                path.parent.mkdir()
                self.save(self.first + self.last + self.create(path, b'example'))
                self.reject()

    def test_posix_names_cannot_break_windows_checkout(self):
        if sys.platform == 'win32':
            # These paths cannot be created via the Windows API.
            self.assertTrue(all(verify_tree.DEVICE.fullmatch(x) for x in ('CoM1', 'nul', 'lPt²')))
            return
        for name in ('con', 'foo:bar', 'a.', 'lpt1.css', 'x\\y', 'Nuget.config', 'a\x0fb'):
            with self.subTest(name=name):
                other = self.home / name
                if other.exists():
                    continue
                try:
                    self.save(self.first + self.last + self.create(other, b'example'))
                    self.reject()
                finally:
                    other.unlink(missing_ok=True)
        link = self.home / 'link'
        link.symlink_to(self.file)
        self.save(self.first + self.last + self.first.replace('app/Сведения.txt', 'link'))
        self.reject()


if __name__ == '__main__':
    unittest.main()
