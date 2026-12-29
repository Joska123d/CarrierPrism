"""Broken offline examples cannot silently change the guide."""
from copy import deepcopy
from unittest import TestCase, main
from guide82 import asset, check_details
from guide_rescan import sources


class PublicIndex(TestCase):
    @classmethod
    def setUpClass(cls):
        cls.all=sources()
        cls.info=asset('GuideDetails.json')

    def test_examples(self):
        check_details(self.info,self.all)

    def test_shift(self):
        data=deepcopy(self.info)
        data['sets'][1]['indices'].reverse()
        with self.assertRaisesRegex(ValueError,'assignments'):
            check_details(data,self.all)

    def test_catalogue_bindings_independently(self):
        new = {'iPhone14,8', 'iPhone16,2', 'iPhone18,3'}
        self.assertEqual(len(self.info['sets']),19)
        self.assertEqual({row['target']['product'] for row in self.info['sets']} & new,new)
        for i,record in enumerate(self.info['sets']):
            with self.subTest(target=record['target']):
                data=deepcopy(self.info)
                values=data['sets'][i]['indices']
                # Reassign only two different rows. The list length, histogram,
                # version, board and every other catalogue remain untouched.
                other=next(j for j,val in enumerate(values) if val!=values[0])
                values[0],values[other]=values[other],values[0]
                self.assertNotEqual(values,record['indices'])
                self.assertCountEqual(values,record['indices'])
                message='New assignments' if record['target']['product'] in new else 'Reference assignments'
                with self.assertRaisesRegex(ValueError,message):
                    check_details(data,self.all)

    def test_invalid_index(self):
        for case in (-1,9999,True,0.0,'0',None):
            data=deepcopy(self.info)
            data['sets'][0]['indices'][-1]=case
            with self.assertRaisesRegex(ValueError,'index'):
                check_details(data,self.all)

    def test_source(self):
        for field in ('hardware','build','product','version'):
            data=deepcopy(self.info)
            data['sets'][0]['target'][field]='other'
            with self.assertRaisesRegex(ValueError,'target'):
                check_details(data,self.all)

    def test_extra_or_incomplete(self):
        for mutate in (lambda d:d['kinds'][0].update(comment='private'),lambda d:d['sets'].pop(),
                       lambda d:d['sets'][0]['indices'].pop(),lambda d:d['sets'][0].update(roster='bad')):
            data=deepcopy(self.info)
            mutate(data)
            with self.assertRaises(ValueError):
                check_details(data,self.all)


if __name__=='__main__':
    main()
