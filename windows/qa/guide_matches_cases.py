"""Only complete and unambiguous guide sources may be cross-referenced."""
import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'dev'))
from guide_matches import ASSETS, compute, identity, manifest, table_hash


class HandbookSources(unittest.TestCase):
    def setUp(self):
        self.target = dict(product='iPhone18,1', hardware='V53AP', build='24C69', version='27.3')
        self.rows = [{'name': 'Test_xy', 'version': '74.0', 'bundled': False},
                     {'name': 'Earlier_xy', 'version': '72.0', 'bundled': True}]
        self.source = dict(target=self.target, files=self.rows)
        self.rows_from_apple = {'Test_xy.bundle': 'a' * 64}
        self.key = 'iPhone18,1_v53_24C101'
        self.catalogs = {identity(self.target): ('old', self.rows_from_apple),
                         self.key: ('new', self.rows_from_apple.copy())}
        self.menu = {'iPhone18,1': [dict(build='24C69', version='27.3'),
                                    dict(build='24C101', version='27.3.1')]}

    def pairs(self):
        return manifest([self.source], self.catalogs, self.menu)[0]

    def test_exact_published_resource(self):
        _, expected, needed = compute()
        self.assertEqual(expected, json.loads((ASSETS / 'GuideMatches.json').read_bytes()))
        self.assertEqual((len(expected), len(needed), sum(r['count'] for r in expected)),
                         (22, 41, 14235))
        self.assertEqual({pair['target']['product'][:4] for pair in expected}, {'iPho', 'iPad'})
        self.assertEqual(len({identity(r['target']) for r in expected}), len(expected))

    def test_skip_external_rows_and_never_treat_reissue_as_original(self):
        pair, = self.pairs()
        self.assertEqual(pair['count'], 1)
        self.assertEqual(pair['target'], dict(self.target, build='24C101', version='27.3.1'))
        self.assertEqual(pair['source'], self.target)
        before = pair['fingerprint']
        self.rows[0]['version'] = '74.1'
        self.assertNotEqual(before, self.pairs()[0]['fingerprint'])
        self.assertNotEqual(before, table_hash({'Test_xy.bundle': 'c' * 64}, {'Test_xy.bundle': '74.0'}))

    def test_identical_contents_of_other_hardware_do_not_count(self):
        target = self.catalogs.pop(self.key)
        for key in ('iPhone18,2_v54_24C101', 'iPhone18,1_v53s_24C101', 'iPad13,2_j308_24C101'):
            self.catalogs[key] = target
        self.assertEqual(self.pairs(), [])
        self.target['hardware'] = 'V53sAP'
        with self.assertRaises(ValueError):
            self.pairs()

    def test_changed_name_content_partial_or_extra_are_not_a_match(self):
        for entries in ({'Test_xy.bundle': 'b' * 64}, {'Test_xz.bundle': 'a' * 64},
                        {}, dict(self.rows_from_apple, Other='c' * 64)):
            self.catalogs[self.key] = ('new', entries)
            self.assertEqual(self.pairs(), [])

    def test_no_guessing_from_conflicting_or_missing_build(self):
        rows = self.menu['iPhone18,1']
        rows.append(dict(rows[1], version='27.3.2'))
        with self.assertRaises(ValueError):
            self.pairs()
        del rows[1:]
        with self.assertRaises(ValueError):
            self.pairs()

    def test_ambiguous_source_and_partial_roster_fail_closed(self):
        with self.assertRaises(ValueError):
            manifest([self.source, self.source], self.catalogs, self.menu)
        self.rows.append(dict(self.rows[0], name='TEST_xy'))
        with self.assertRaises(ValueError):
            self.pairs()
        self.rows.pop()
        self.rows[1]['bundled'] = False
        with self.assertRaises(ValueError):
            self.pairs()


if __name__ == '__main__':
    unittest.main()
