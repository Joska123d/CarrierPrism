"""Contract for the public handbook generator, with no network or device."""
import copy
import itertools
import unittest

from reference_fields import public_details


class PublicExamples(unittest.TestCase):
    def setUp(self):
        self.board = dict(list='listed', scope='board', exact=True, conditions=False)
        self.voice = dict(band='nb-swb', rate='5.9-24.4', receive='2')

    def test_device_states_and_exclusion(self):
        for state, scope in itertools.product(('listed', 'outside', 'none', 'unknown'),
                                              ('board', 'common', 'other')):
            d = dict(self.board, list=state, scope=scope)
            result = public_details(dict(deviceEvidence=d, session='private', voiceModes=None))
            self.assertEqual(result, {'deviceEvidence': d})
            self.assertIsNot(result['deviceEvidence'], d)

    def test_no_accidental_keys(self):
        for item in (None, {}, dict(self.board, model='private'), dict(self.board, scope='path'),
                     dict(self.board, list='yes'), dict(self.board, exact=1), dict(self.board, conditions='no')):
            with self.assertRaises(ValueError):
                public_details(dict(deviceEvidence=item))

    def test_allowed_audio(self):
        for receive in (None, '?', '-1', '0', '2', '3', '5', '7'):
            modes = [dict(self.voice, receive=receive), dict(band=None, rate='?', receive=receive)]
            src = dict(deviceEvidence=self.board, voiceModes=modes)
            original = copy.deepcopy(src)
            result = public_details(src)
            modes[0]['band'] = 'wb'
            self.assertEqual(result, original)

    def test_audio_rejections(self):
        for value in ([], [self.voice]*9, [self.voice]*2, [None], [dict(self.voice, phone='private')],
                      [dict(self.voice, receive='1')], [dict(self.voice, band='swb-x')],
                      [dict(self.voice, rate='123456789')], [dict(self.voice, rate=1.5)],
                      [dict(self.voice, band='wb\n')], [dict(self.voice, rate='+7')]):
            with self.assertRaises(ValueError):
                public_details(dict(deviceEvidence=self.board, voiceModes=value))


if __name__ == '__main__':
    unittest.main()
