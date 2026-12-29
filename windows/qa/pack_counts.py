"""Release metadata must distinguish bundle variants from the number of files."""
import json
from pathlib import Path
import sys
import unittest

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


if __name__ == '__main__':
    unittest.main()
