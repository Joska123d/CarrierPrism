"""Guard the correspondence between a voice flag and the exact verified row."""
from pathlib import Path
import copy
import hashlib
import json
import sys
import tempfile
import unittest

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'dev'))
from voice_examples import collect, same_readings, sources, roster


class VoiceExamples(unittest.TestCase):
    def setUp(self):
        target=dict(product='iPhone18,1',hardware='V53AP',version='27.3',build='24C69')
        self.rows=[dict(name='Demo',version='73.0',bundled=True),
                   dict(name='Demo',version='74.0',bundled=False),
                   dict(name='Another',version='74.0',bundled=False)]
        self.source=dict(target=target,files=self.rows)
        self.catalog={n+'.bundle':bytes([i])*32 for i,n in enumerate(('Demo','Another'))}
        self.proof=dict(target=target,packages={
            n:dict(fingerprint=d.hex(),version='74.0',signed=2,airplane=n=='Demo.bundle')
            for n,d in self.catalog.items()})

    def test_explicit_and_unknown(self):
        item=collect(self.source,self.catalog,self.proof)
        self.assertEqual(item['permitted'],[1])
        self.assertEqual(item['blocked'],[2])
        self.proof['packages']['Demo.bundle']['airplane']=None
        self.assertEqual(collect(self.source,self.catalog,self.proof)['permitted'],[])

    def test_not_by_name_or_count(self):
        for key,bad in [('signed',0),('signed',True),('version','74.1'),('airplane',1),
                        ('fingerprint','ab'*32),('airplane','false'),('extra','text')]:
            proof=copy.deepcopy(self.proof)
            proof['packages']['Demo.bundle'][key]=bad
            with self.subTest(key=key,bad=bad), self.assertRaises(ValueError):
                collect(self.source,self.catalog,proof)
        target=self.proof['target']
        with self.assertRaises(ValueError):
            collect(self.source,self.catalog,dict(self.proof,target=dict(target,hardware='X')))
        with self.assertRaises(ValueError):
            collect(self.source,{},self.proof)
        with self.assertRaises(ValueError):
            collect(dict(self.source,files=self.rows+self.rows),self.catalog,self.proof)

    def test_two_independent_files(self):
        with tempfile.TemporaryDirectory() as name:
            first,second=(Path(name)/file for file in ('a','b'))
            first.write_bytes(b'{"key":"sample"}')
            second.write_bytes(b'{"key":"new"}')
            with self.assertRaises(ValueError):
                same_readings(first,first,'sample')
            with self.assertRaises(ValueError):
                same_readings(first,second,'sample')
            second.write_bytes(first.read_bytes())
            with self.assertRaises(ValueError):
                same_readings(first,second,'unknown')
            self.assertEqual(same_readings(first,second,'sample')['key'],'sample')

    def test_published_targets(self):
        raw=(ROOT/'app/Assets/VoiceExamples.json').read_bytes()
        parsed=json.loads(raw)
        digest=hashlib.sha256(json.dumps(parsed,sort_keys=True,separators=(',',':')).encode()).hexdigest()
        self.assertEqual(digest,'848d7d83b564bbbfdcb754a14adf9e79fba4a3d1c5a30aaa9de1cbebcbb9064b')
        legacy=dict(parsed,sets=[row for row in parsed['sets'] if row['target']['product'] not in
                                 ('iPhone14,8','iPhone16,2','iPhone18,3')])
        self.assertEqual(len(legacy['sets']),14)
        prior=hashlib.sha256(json.dumps(legacy,sort_keys=True,separators=(',',':')).encode()).hexdigest()
        self.assertEqual(prior,'0c055c7f9d93d86d3bf29803caf485a0f06c04aee3c97688988067a5657f3982')
        self.assertEqual(parsed['schema'],1)
        guides=[g for g in sources() if g['target']['product'].startswith('iPhone')]
        for g,item in zip(guides,parsed['sets'],strict=True):
            self.assertEqual(item['target'],g['target'])
            self.assertEqual(item['roster'],roster(g['files']))
            rows=item['blocked']+item['permitted']
            self.assertEqual(len(rows),len(set(rows)))
            for n in rows:
                self.assertIs(type(n),int)
                self.assertGreaterEqual(n,0)
                self.assertFalse(g['files'][n]['bundled'])


if __name__=='__main__':
    unittest.main()
