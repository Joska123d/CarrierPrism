"""Release metadata must distinguish bundle variants from the number of files."""
import json
from pathlib import Path
import sys
import unittest
import tempfile
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'dev'))
import portable82


class Counts(unittest.TestCase):
    def setUp(self):
        self.items = ['a/P.bundle', 'b/P.bundle', 'c/R.bundle']
        self.files = ['catalog.json'] + [p + '/' + n for p in self.items
                                           for n in ('Info.plist', 'carrier.plist')]
        self.catalog = {'families': [{'donors': [{'path': p} for p in self.items[:2]]}],
                        'revert': {'path': self.items[2]}}

    def count(self):
        return portable82.profile_counts(self.files, json.dumps(self.catalog).encode())

    def test_variants(self):
        self.assertEqual(self.count(), dict(profileFiles=7, profiles=3, profileNames=2))

    def test_extra_signature_is_a_file(self):
        self.files.append('a/P.bundle/overrides_X.der.pri')
        self.files.append('a/P.bundle/signatures/common.plist')
        self.assertEqual(self.count(), dict(profileFiles=9, profiles=3, profileNames=2))

    def test_unrelated_or_incomplete_folders(self):
        for bad in ['other.bundle/Info.plist', 'c/R.bundle/t/extra.bundle/Info.plist',
                    'foo', 'd/E.bundle/carrier.plist', 'a/P.bundle/Info.plist']:
            self.files.append(bad)
            with self.assertRaises(ValueError):
                self.count()
            self.files.pop()
        self.files.remove('b/P.bundle/Info.plist')
        self.files.append('b/P.bundle/signatures/Info.plist')
        with self.assertRaises(ValueError):
            self.count()

    def test_duplicated_catalog_link(self):
        self.catalog['families'].append(self.catalog['families'][0])
        self.assertEqual(self.count()['profiles'], 3)
        self.catalog['revert']['path'] = 'elsewhere/R.bundle'
        with self.assertRaises(ValueError):
            self.count()


class Publish(unittest.TestCase):
    def setUp(self):
        self.home=Path(self.enterContext(tempfile.TemporaryDirectory())).resolve()
        self.enterContext(patch.object(portable82,'ROOT',self.home))
        self.output=self.home/'artifacts'/'package'
        self.output.parent.mkdir()
        self.app=self.home/portable82.BINARY
        self.app.write_bytes(b'local test app')
        self.enterContext(patch('builtins.print'))

    def fill(self,exe,pending):
        self.assertFalse(self.output.exists())
        pending.mkdir()
        sub=pending/'Portable'
        sub.mkdir()
        (sub/portable82.BINARY).write_bytes(exe.read_bytes())
        archive=pending/portable82.NAME
        archive.write_bytes(b'archive')
        data=dict(package=archive.name,packageSha256=portable82.digest(archive),exeSha256=portable82.digest(exe))
        (pending/'package.json').write_text(json.dumps(data),encoding='utf-8')

    def test_partial_never_appears_even_on_write_error(self):
        def stop(exe,pending):
            self.fill(exe,pending)
            raise OSError(28,'out of space')
        with patch.object(portable82,'_prepare',stop),self.assertRaises(OSError):
            portable82.prepare(self.app,self.output)
        self.assertEqual(list(self.output.parent.iterdir()),[])
        with patch.object(portable82,'_prepare',self.fill):
            portable82.prepare(self.app,self.output)
        self.assertEqual((self.output/portable82.NAME).read_bytes(),b'archive')

    def test_changed_after_receipt(self):
        def alter(exe,pending):
            self.fill(exe,pending)
            (pending/portable82.NAME).write_bytes(b'damaged')
        with patch.object(portable82,'_prepare',alter),self.assertRaisesRegex(ValueError,'Staged package'):
            portable82.prepare(self.app,self.output)
        self.assertFalse(self.output.exists())

    def test_another_destination_wins(self):
        def race(exe,pending):
            self.fill(exe,pending)
            self.output.mkdir()
            (self.output/'previous.txt').write_text('kept')
        with patch.object(portable82,'_prepare',race),self.assertRaises(FileExistsError):
            portable82.prepare(self.app,self.output)
        self.assertEqual((self.output/'previous.txt').read_text(),'kept')
        with patch.object(portable82,'_prepare') as writer,self.assertRaises(ValueError):
            portable82.prepare(self.app,self.output)
        writer.assert_not_called()


if __name__ == '__main__':
    unittest.main()
