"""APN bit fields must have an explicit, integral plist representation."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'engine/lib'))
from profile_info import describe,mask,apn_policy

NEW='APNEditabilityTypemaskNew'
OLD='APNEditabilityTypemask'
OVERRIDE='AllowEDGEEditing'
RULES=('APN интернета','Режим модема')
INVALID=(True,False,1.9,17.0,'17',' 17','+17','1_7','１７',b'17',None,float('nan'),
         -1,2**32,2**33+17,{},[])


class ApnMaskTests(unittest.TestCase):
    def test_multiple_candidates_are_not_one(self):
        primary={'type-mask':32821,'apn':'internet.tele2.ee'}
        mms={'type-mask':4,'apn':'mms.tele2.ee'}
        duplicate={'type-mask':4,'apn':'MMS.TELE2.EE'}
        for entries in [[primary,mms],[mms,primary],[primary,mms,duplicate]]:
            info=dict(describe({'apns':entries,NEW:17}))
            self.assertEqual(info['APN для MMS'],'internet.tele2.ee / mms.tele2.ee')
            self.assertEqual(info['APN интернета'],'internet.tele2.ee · редактируется')
        info=dict(describe({'apns':[primary,{'apn':'second','type-mask':17}],NEW:17}))
        for field in RULES:
            self.assertEqual(info[field],'Несколько APN · internet.tele2.ee / second · редактируется')

    def test_reject_arbitrary_objects_and_addresses(self):
        for value in (b'bytes',['key'],{'e':'mail'},'file:///tmp','a\nb','a@b.ru','ok · редактируется',
                      'a'*120,'\x00','   ','../data','a/b','a.b\u202ee'):
            data={'apns':[{'apn':value,'type-mask':21}]}
            info=dict(describe(data))
            for field in (*RULES,'APN для MMS'):
                self.assertEqual(info[field],'Нет данных')

    def test_bounded_output(self):
        data={'apns':[{'apn':'data'+str(i),'type-mask':21}for i in range(500)]}
        info=dict(describe(data))
        self.assertEqual(info['APN для MMS'],'Несколько APN')
        for field in RULES:
            self.assertEqual(info[field],'Несколько APN · нет флага правки')
        names=[{'type-mask':21,'apn':'a'*n} for n in (33,32,14)]
        info=dict(describe({'apns':names,OLD:1}))
        self.assertTrue(info[RULES[1]].endswith(' · фиксирован'))
        self.assertLess(max(map(len,info.values())),115)
    def test_strict_bits(self):
        for value in INVALID:
            with self.subTest(value=repr(value)):
                self.assertEqual(mask(value),0)
        for value in (0,1,16,2**31,2**32-1):
            self.assertEqual(mask(value),value)

    def test_new_rules_and_legacy(self):
        for i in [*range(256),2**20+16,2**32-1]:
            expected=bool(i&1),bool(i&16)
            for record in ({NEW:i,OLD:i^17,OVERRIDE:True},{OLD:i,OVERRIDE:False},{NEW:i}):
                self.assertEqual(apn_policy(record),expected)
        self.assertEqual(apn_policy({OVERRIDE:True}),(True,True))
        self.assertEqual(apn_policy({OVERRIDE:False}),(False,False))

    def test_broken_rule_is_neither_a_grant_nor_a_lock(self):
        for invalid in INVALID:
            for rule in ({NEW:invalid,OLD:17,OVERRIDE:True},{OLD:invalid,OVERRIDE:True}):
                with self.subTest(value=repr(invalid)):
                    record=dict(rule,apns=[{'type-mask':17,'apn':'internet'}])
                    self.assertEqual(apn_policy(record),(False,False))
                    info=dict(describe(record))
                    for field in RULES:
                        self.assertEqual(info[field],'internet · нет флага правки')
        for flag,caption in [(1,'нет флага правки'),(True,'редактируется'),(False,'фиксирован')]:
            record={OVERRIDE:flag,'apns':[{'type-mask':17,'apn':'internet'}]}
            self.assertEqual(dict(describe(record))[RULES[0]],'internet · '+caption)

    def test_malformed_role_is_not_a_data_point(self):
        for invalid in [*INVALID,21.3,b'21','21']:
            data={'apns':[{'apn':'bad','type-mask':invalid},{'apn':'verified','type-mask':21}]}
            info=dict(describe(data))
            for field in (*RULES,'APN для MMS'):
                self.assertEqual(info[field].split(' · ')[0],'verified')


if __name__=='__main__':
    unittest.main()
