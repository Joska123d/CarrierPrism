"""The version picker must remain usable with just the portable Data directory."""
from pathlib import Path
from unittest.mock import patch,Mock
from types import SimpleNamespace
import json,os,sys,unittest,tempfile
from datetime import datetime,timezone
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
import cs_releases as nw,cs_operations as ops
from carrier_cdn import apple_feed
from carrier_cdn.discovery import Discovery
from carrier_cdn.download_retry import ReadStopped

A='iPhone18,1'; B='iPhone17,1'
MODELS={A:'V53AP',B:'D93AP'}

def build(model,version,number,*,url=None):
    base=version.split(' ')[0]
    link=url or f'https://updates.cdn-apple.com/test/{model}_{base}_{number}_Restore.ipsw'
    return dict(osStr='iOS',build=number,version=version,released='2021-08-03',
                sources=[dict(type='ipsw',deviceMap=[model],links=[dict(url=link)])])

def official(model,version,number):
    return dict(version=version,build=number,url=build(model,version,number)['sources'][0]['links'][0]['url'])

def req():
    return SimpleNamespace(stopped=lambda:False,log=Mock(),meter=Mock())

def reject(*args,**kwargs):
    raise AssertionError('Unexpected device or network access')

class Directory(unittest.TestCase):
    def setUp(self):
        area=tempfile.TemporaryDirectory(dir=ROOT/'tmp')
        self.addCleanup(area.cleanup)
        self.path=Path(area.name)
        self.meta=self.path/'metadata'
        self.index=self.path/'indexes'
        self.meta.mkdir();self.index.mkdir()
        self.enterContext(patch.dict(os.environ,{'CARRIER_CDN_METADATA_ROOT':str(self.meta),
                          'CARRIER_CDN_INDEX_ROOT':str(self.index),'USBMUXD_SOCKET_ADDRESS':'127.0.0.1:0'}))
        self.enterContext(patch.object(ops,'read_usb_ids',reject))
        self.enterContext(patch.object(ops.core,'state_root',return_value=self.path))
        self.enterContext(patch.object(apple_feed,'_fetch',reject))
        self.enterContext(patch('carrier_cdn.discovery.request_json',reject))
        self.engine=SimpleNamespace(device_models=lambda:list(MODELS.items()))
        self.ws=ops.Workspace(True,self.engine)
        self.rows=[build(A,'27.2','24B123'),build(A,'27.2 RC','24B111'),build(A,'27.2 beta 3','24B801c'),
                   build(B,'27.1','24A178'),build(A,'27.2','24B123')]

    def write(self,rows):
        (self.meta/'ios-index.json').write_text(json.dumps(rows),'utf-8')

    def put_apple(self):
        data=dict(source=apple_feed.CATALOG,checked=datetime.now(timezone.utc).isoformat(),
                  models={A:official(A,'27.2.1','24B156'),B:official(B,'27.1','24A178')})
        (self.meta/'apple-releases.json').write_text(json.dumps(data),'utf-8')

    def hello(self):
        return self.ws.execute('hello',dict(includeVersions=True),req())['versionLists']

    def test_startup_is_local_and_one_parse_for_all_models(self):
        self.write(self.rows);self.put_apple()
        original=Discovery.load
        with patch.object(Discovery,'load',autospec=True,side_effect=original) as load:
            data=self.hello()
            self.assertEqual(len(load.call_args_list),1)
            self.assertEqual(load.call_args.kwargs,dict(offline=True))
        self.assertEqual([r['build'] for r in data[A]],['24B156','24B123','24B111','24B801c'])
        self.assertEqual([r['channel'] for r in data[A]],['stable','stable','rc','beta'])
        self.assertEqual([r['build'] for r in data[B]],['24A178'])
        self.assertNotIn('url',json.dumps(data))
        self.assertNotIn('versionLists',self.ws.execute('hello',{},req()))

    def test_empty_metadata_and_a_damaged_index_do_not_block_startup(self):
        self.assertEqual(self.hello(),{})
        bad=b'{"not_complete":'
        (self.meta/'ios-index.json').write_bytes(bad)
        self.assertEqual(self.hello(),{})
        self.put_apple()
        self.assertEqual(self.hello()[A][0]['build'],'24B156')
        self.assertEqual((self.meta/'ios-index.json').read_bytes(),bad)
        self.write(self.rows)
        (self.meta/'apple-releases.json').write_text('[]','utf-8')
        self.assertEqual(len(self.hello()[A]),3)

    def test_one_bad_record_cannot_poison_other_models_or_the_window(self):
        broken=build(A,'27.2','24B212')
        broken['sources'][0]['links']=None
        self.write([broken,dict(build(A,'27.1','24B320'),sources=None),None,*self.rows,
                    build(A,'27.2','24B311',url='https://invalid.example/not-an-ipsw'),
                    build(A,'27.2\ud800','24B321'),dict(build(B,'27.8','24D811'),released='2999-05-01')])
        values=self.hello()
        self.assertEqual([r['build'] for r in values[A]],['24B123','24B111','24B801c'])
        self.assertEqual(len(values[B]),1)
        json.dumps(values,ensure_ascii=False).encode()

    def test_older_local_build_survives_without_metadata_and_requires_matching_board(self):
        contents=dict(format=1,device=A,build='23T90',hardware='v53',ios='26.4',profiles={'a.bundle':{}})
        p=self.index/(A+'_23T90_v53.json')
        p.write_text(json.dumps(contents),'utf-8')
        self.assertEqual(self.hello()[A][0]['build'],'23T90')
        self.write([build(A,'26.4','23T90')])
        self.assertEqual(len(self.hello()[A]),1)
        self.write(self.rows)
        self.assertEqual(len(self.hello()[A]),4)
        for key,value in [('hardware','d93'),('build','23T91'),('ios','..'),('device',B)]:
            p.write_text(json.dumps(dict(contents,**{key:value})),'utf-8')
            self.assertEqual(len(self.hello()[A]),3)

    def test_one_online_update_supplies_all_models_without_a_package_download(self):
        self.write(self.rows)
        extra=build(B,'28.1 beta 2','25B191c')
        def loaded(obj,offline):
            obj.checked=True
            return self.rows+[extra]
        with (patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch.object(apple_feed,'lookup',return_value=({A:official(A,'27.2.1','24B156')},None,'live')) as apple,
              patch.object(Discovery,'load',autospec=True,side_effect=loaded) as load):
            reply=self.ws.execute('news',dict(product=A,allModels=True,preview=False,force=True),req())
            self.assertEqual(apple.call_count,1)
            self.assertTrue(apple.call_args.kwargs['force'])
            self.assertEqual(load.call_count,1)
            self.assertFalse(load.call_args.kwargs['offline'])
            self.assertTrue(reply['fresh'])
            self.assertEqual(reply['versionLists'][B][0]['build'],'25B191c')
            self.assertEqual(reply['versions'],reply['versionLists'][A])

    def test_cancellation_offline_and_same_version_reissues(self):
        self.write(self.rows+[build(A,'27.2','24B185')])
        with patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=True)):
            reply=self.ws.execute('news',dict(product=A,allModels=True,preview=False,force=True),req())
            self.assertFalse(reply['fresh'])
            self.assertFalse(reply['newer'])
            self.assertEqual(reply['versionLists'],self.hello())
            self.assertEqual(len(reply['versionLists'][A]),4)
            stopped=req();stopped.stopped=lambda:True
            with self.assertRaises(ReadStopped):
                self.ws.execute('news',dict(product=A,allModels=True,force=True),stopped)

    def test_full_ota_and_combined_devices_and_same_build_promotion(self):
        url='https://updates.cdn-apple.com/2025Fall/patches/123-12345/01234567-0123-4567-89ab-0123456789ab/com_apple_MobileAsset_SoftwareUpdate/'+'f'*40+'.zip'
        ota=dict(osStr='iOS',build='22H100',version='18.7.1',released='2025-01-02',deviceMap=[B],devices={B:{'ota':url}})
        both=build(A,'27.2.1 RC','24B156',url='https://updates.cdn-apple.com/test/iPhone18,1,iPhone17,1_27.2.1_24B156_Restore.ipsw')
        both['sources'][0]['deviceMap']=[A,B]
        self.write([both,ota]);self.put_apple()
        choices=self.hello()
        self.assertEqual([q['channel'] for q in choices[A]],['stable'])
        self.assertEqual([q['channel'] for q in choices[B]],['rc','stable','stable'])
        self.assertTrue(choices[B][-1]['label'].endswith('OTA'))

if __name__=='__main__':unittest.main(verbosity=2)
