"""Offline tests of the presentation-only catalog reconciliation."""
import copy
import unittest

from guide_manifest import compare


class Comparison(unittest.TestCase):
    def setUp(self):
        def file(bundled):
            return dict(name='Example',version='74.0',bundled=bundled,international=None,values=['Нет данных']*31)
        self.old=dict(target=dict(product='iPhone18,1',hardware='V53AP',build='24C69',version='27.3'),
                      files=[file(False),file(True)])
        self.new=copy.deepcopy(self.old)
        self.new['files'].reverse()
        for row in self.new['files']:
            row['deviceEvidence']=dict(list='none',scope='board',exact=False,conditions=False)
        self.proof=dict(state='ready',verified=1,total=1,allGroups=2,fingerprint='b'*64)

    def test_order_and_kit(self):
        rows,counts=compare(self.old,self.new,self.proof)
        self.assertEqual([r['bundled'] for r in rows],[False,True])
        self.assertEqual(counts['apple'],1)
        self.assertEqual(counts['bundled'],1)
        self.assertFalse(counts['changes'])

    def test_bad_evidence(self):
        for key,value in [('state','unknown'),('verified',True),('total',2),('allGroups',0),('fingerprint','')]:
            with self.assertRaises(ValueError):
                compare(self.old,self.new,{**self.proof,key:value})

    def test_wrong_release(self):
        for key in self.old['target']:
            with self.assertRaises(ValueError):
                compare(self.old,dict(self.new,target={**self.new['target'],key:'different'}),self.proof)

    def test_complete_ota_only(self):
        ota=dict(self.proof,state='ota',checked=1)
        self.assertEqual(compare(self.old,self.new,ota)[1]['apple'],1)
        for key,value in [('checked',0),('checked',True),('verified',0),('allGroups',0),
                          ('unverified',['bad']),('unverifiedBundles',['bad.bundle'])]:
            with self.assertRaises(ValueError):
                compare(self.old,self.new,{**ota,key:value})

    def test_repeated_or_malformed(self):
        rows=self.new['files']
        for variant in (rows[:1],rows*2,[rows[0],dict(rows[1],bundled=True)],
                        [rows[0],dict(rows[1],session='private')],
                        [rows[0],dict(rows[1],values=['short'])]):
            with self.assertRaises(ValueError):
                compare(self.old,dict(self.new,files=variant),self.proof)

    def test_changed_fields(self):
        self.new['files'][0]['values'][8]='Включено'
        self.new['files'][0]['international']=True
        _,stats=compare(self.old,self.new,self.proof)
        self.assertEqual(stats['changes'],[('Example','74.0',True,[8,'international'])])


if __name__=='__main__':
    unittest.main()
