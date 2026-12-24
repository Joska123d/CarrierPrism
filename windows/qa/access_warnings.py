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
        self.assertIn('экспериментальная',text)
        self.assertIn('для раздачи',text)
        self.assertNotIn('звонков по Wi-Fi на МТС',text)

    def test_no_package(self):
        with patch.object(core,'bundle_settings',side_effect=AssertionError):
            self.assertEqual(core.profile_warnings({},PHONE),[])
            self.assertEqual(len(core.profile_warnings({},TABLET)),1)


if __name__=='__main__':
    unittest.main()
