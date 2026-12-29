"""Service warnings from synthetic public metadata. No USB, pairing or network."""
from pathlib import Path
import os
import sys
import unittest
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ.update(USBMUXD_SOCKET_ADDRESS='127.0.0.1:0',CARRIER_CDN_OFFLINE='1')
import carrier_app as core


PHONE=dict(product='iPhone18,1',hardware='V53AP',mcc='250',mnc='20')
TABLET=dict(product='iPad17,2',hardware='J818AP',mcc='250',mnc='01')
ROW=dict(label='Example',path='example.bundle.entry')
RULE='APNEditabilityTypemaskNew'


class Warnings(unittest.TestCase):
    def test_wifi_explanation_for_matching_network_only(self):
        mobile=dict(PHONE,mnc='01')
        native=dict(ROW,identifier='com.apple.MTS_ru')
        for line,row,on_tablet in [(mobile,ROW,False),(mobile,native,False),
                                   (TABLET,ROW,False),(mobile,ROW,True),
                                   (dict(mobile,mcc='257',mnc='02'),ROW,False)]:
            for matched in (True,False):
                with self.subTest(line=line.get('product'),tablet=on_tablet,matched=matched), \
                        patch.object(core,'bundle_settings',return_value={}), \
                        patch.object(core,'mts_wifi_calling',return_value=matched) as lookup:
                    detail=' '.join(core.profile_warnings(row,line,catalogue=True,tablet=on_tablet))
                    eligible=line==mobile and row is ROW and not on_tablet
                    self.assertEqual(lookup.call_count,int(eligible))
                    self.assertEqual('регистрацию' in detail.lower(),eligible and matched)
                    self.assertEqual('Есть риск' in detail,eligible and not matched)
                    if not eligible:
                        self.assertNotIn('МТС',detail)
                    if on_tablet or line is TABLET:
                        self.assertIn('iPad',detail)
                    if eligible:
                        # Informational text must never become an extra alert.
                        preflight=' '.join(core.profile_warnings(row,line))
                        self.assertEqual(preflight,'' if matched else detail)

    def test_operator_notes_name_a_check_instead_of_promising_service(self):
        examples=0
        for network,rows in core.RECOMMENDED.items():
            for name,version,note in rows:
                with self.subTest(network=network,name=name,version=version):
                    self.assertTrue(note.startswith(('Проверьте','Сравните','Сверьте','Уточните')),note)
                    self.assertNotRegex(note,r'не правится|нет роуминга|не работают|не запущен|фиксирован|не через IMS')
                    self.assertNotIn('★',note)
                    self.assertLessEqual(len(note),155)
                    examples+=1
        self.assertEqual(examples,14)

    def test_action_and_cached_note_agree_for_missing_apn_flags(self):
        for name,value in [('MobiCom_mn','internet'),('Ncell_np','web')]:
            note,=[text for key,_,text in core.RECOMMENDED['Билайн'] if key==name]
            row={'identifier':'com.apple.'+name,'path':'item.bundle','label':name}
            test={'apns':[{'apn':value,'type-mask':17}]}
            with patch.object(core,'bundle_settings',return_value=test):
                advice=core.profile_warnings(row,dict(PHONE,mnc='99'))
            self.assertIn('APN',note)
            self.assertIn('нет флага правки',' '.join(advice))
            self.assertNotIn('не правится',note)

    def test_beeline_warning_uses_the_line_and_does_not_name_a_safe_fallback(self):
        operator=dict(PHONE,mnc='99')
        signal={'Preconditions':'None'}
        with patch.object(core,'bundle_settings',return_value={'IMSConfig':{'Signaling':signal}}):
            notice=' '.join(core.profile_warnings(ROW,operator))
            self.assertIn('входящие',notice)
            self.assertNotIn('пропадали входящие',' '.join(core.profile_warnings(ROW,operator,catalogue=True)))
            self.assertNotIn('★',notice)
            for line in (PHONE,dict(operator,mcc='257'),TABLET):
                self.assertNotIn('входящие',' '.join(core.profile_warnings(ROW,line)))
            signal['RequirePreconditionsWhenMandatory']=True
            self.assertNotIn('входящие',' '.join(core.profile_warnings(ROW,operator)))

    def message(self,settings,line=PHONE):
        with patch.object(core,'bundle_settings',return_value=settings) as lookup:
            answer=' '.join(core.profile_warnings(ROW,line))
        lookup.assert_called_once()
        return answer

    def test_tethering_independent_of_internet(self):
        for bits,label in [(1,'для раздачи'),(16,'для интернета'),(0,'для интернета и раздачи'),(17,'')]:
            settings={RULE:bits,'apns':[{'apn':'public','type-mask':17}]}
            note=self.message(settings)
            if label:
                self.assertIn(label,note)
                self.assertIn('ограничена',note)
                self.assertNotIn('public',note)
            else:self.assertEqual(note,'')
        self.assertIn('для раздачи',self.message({RULE:1,'apns':[{'apn':'share','type-mask':16}]}))

    def test_unknown_not_blocked(self):
        text=self.message({'apns':[{'apn':'internet','type-mask':17}]})
        self.assertIn('нет флага правки',text)
        self.assertNotIn('ограничена',text)
        self.assertNotIn('нет разрешения',text)
        self.assertEqual(self.message({RULE:0,'apns':[{'apn':'mms','type-mask':4}]}),'')

    def test_ambiguous_without_revealing_data(self):
        entries=[{'apn':v,'type-mask':17} for v in ('hidden1','hidden2','file:///tmp','user@domain.tld')]
        text=self.message({RULE:17,'apns':entries})
        self.assertIn('несколько',text)
        for r in entries:self.assertNotIn(r['apn'],text)
        self.assertEqual(text,self.message({RULE:17,'apns':entries[::-1]}))

    def test_tablet_data_only(self):
        text=self.message({RULE:1,'apns':[{'apn':'internet','type-mask':17}]},TABLET)
        self.assertIn('iPad Wi-Fi + Cellular',text)
        self.assertIn('Голосовые услуги iPhone на планшет не переносятся.',text)
        self.assertIn('для раздачи',text)
        self.assertNotIn('звонков по Wi-Fi на МТС',text)

    def test_no_package(self):
        with patch.object(core,'bundle_settings',side_effect=AssertionError):
            self.assertEqual(core.profile_warnings({},PHONE),[])
            self.assertEqual(len(core.profile_warnings({},TABLET)),1)


if __name__=='__main__':
    unittest.main()
