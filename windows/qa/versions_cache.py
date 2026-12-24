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
    def test_only_intelligible_versions_and_channels_can_be_presented(self):
        for version,channel in (('27.3 beta 2','stable'),('27.3 RC','beta'),('27.3 beta','rc'),
                ('27.3 · OTA','stable'),('27.3 beta ０','beta'),('27.3 beta ０.1','beta'),
                ('27.3 (24C69)','stable'),('27.3 beta 0','beta'),('27.3  Test','beta'),
                ('27.3','private'),('17.7','local'),('27.3 beta 3','local'),('２７.３','stable')):
            with self.subTest(version=version,channel=channel):
                self.assertIsNone(nw.version_choice(dict(version=version,channel=channel,build='24C69')))
        for version,channel,display in (('27.3 beta 1.1','beta','27.3 beta 1.1'),
                ('27.3 release candidate 2','rc','27.3 RC 2'),('27.3 BETA 2','beta','27.3 beta 2'),
                ('27.3','stable','27.3'),('27.3','beta','27.3'),('27.3','rc','27.3')):
            with self.subTest(version=version,channel=channel):
                row=nw.version_choice(dict(version=version,build='24C69',channel=channel,urls=['example.zip']))
                self.assertEqual((row['version'],row['label']),('27.3',display+' · OTA'))

    def test_ambiguous_names_do_not_change_support_text_or_hide_good_releases(self):
        from carrier_cdn.os_labels import remember,os_title
        product='iPad91,4'
        good=dict(version='29.3',build='26C518',channel='stable',label='29.3')
        remember(product,[good])
        for bad in [dict(good,label='29.3 beta 2'),dict(good,label='29.3 RC',channel='beta'),
                    dict(good,label='29.30'),dict(good,label='29.3 · OTA · OTA')]:
            remember(product,[bad])
            self.assertEqual(os_title(product,'26C518'),'iPadOS 29.3 (26C518)')
        records=Discovery.records([build(A,'29.3','26C518'),build(A,'29.4','26C518'),build(A,'29.2','26B157')],A)
        selected=apple_feed.record(official(A,'29.3','26C518'),A)
        for group in (records,records[::-1]):
            self.assertEqual(['29.2'],[v['version'] for v in nw._merged(group,None)])
            self.assertEqual(['29.3','29.2'],[v['version'] for v in nw._merged(group,selected)])
        versions=nw._merged(Discovery.records([build(A,'29.3','26C518'),build(A,'29.3','26C521')],A),None)
        self.assertEqual({'26C518','26C521'},{v['build'] for v in versions})

    def test_every_shipped_title_round_trips_through_the_live_route(self):
        from ios_menu import asset
        from carrier_cdn.os_labels import _entry
        for rows in json.loads(asset.read_bytes()).values():
            for row in rows:
                given=dict(row,version=row['label'].removesuffix(' · OTA'),
                           urls=['test.zip'] if row['label'].endswith(' · OTA') else ['test.ipsw'])
                self.assertEqual(nw.version_choice(given),row)
                self.assertIsNotNone(_entry(row))

    def test_equal_versions_do_not_imply_equal_apple_files(self):
        def image(code,hardware="J308AP"):
            return dict(device="iPad13,2",hardware=hardware,build=code,profiles={
                n+".bundle":dict(identifier="com.apple."+n,version=v)
                for n,v in (("Softbank_jp","58.5.12"),("Dialog_lk","58.5.5"),("NoReference","58.5"))})
        old=image("22A5282m")
        new=image("22A5297f")
        diff=nw.compare(old,new)
        self.assertEqual([(i["name"],i["state"]) for i in diff["items"]],[("Dialog_lk","files"),("Softbank_jp","files")])
        self.assertEqual((diff["filesCompared"],diff["filesUnknown"]),(2,1))
        self.assertEqual(nw.compare(new,new)["items"],[])
        for missing in (image("25A111"),image("22A5297f","J309AP")):
            unverified=nw.compare(old,missing)
            self.assertEqual((unverified["filesCompared"],unverified["filesUnknown"]),(0,3))
            self.assertEqual(unverified["items"],[])
        self.assertNotIn("hash",json.dumps(diff).lower())
        self.assertEqual(nw.compare(None,new)["filesUnknown"],0)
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

    def test_show_official_builds_before_history_without_urls_or_stale_models(self):
        from carrier_cdn.errors import NetworkError
        self.put_apple()
        directory=Discovery(self.meta)
        frames=[]
        r=req()
        r.send=lambda kind,**data:frames.append((kind,data))
        def history(**kwargs):
            self.assertEqual(len(frames),1)
            kind,item=frames[0]
            self.assertEqual(kind,'progress')
            self.assertEqual(item['phase'],'versions')
            self.assertEqual(item['stableBuilds'],{A:dict(label='28.1',version='28.1',build='25B197',
                                                           channel='stable',released='')})
            self.assertNotIn('https',json.dumps(frames))
            raise NetworkError('history unavailable')
        with (patch.object(apple_feed,'_fetch',return_value={A:official(A,'28.1','25B197')}),
              patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch.object(directory,'load',side_effect=history),patch.object(nw,'Discovery',return_value=directory)):
            out=nw.bulletin(self.engine,dict(product=A,force=True,allModels=True,earlyList=True),r)
        self.assertEqual(out['archive'],'offline')
        self.assertEqual(out['latest']['build'],'25B197')
        self.assertIn(B,out['versionLists'])
        frames.clear()
        for offline,early in [(False,False),(True,True)]:
            with (patch.object(apple_feed,'_fetch',return_value={A:official(A,'28.1','25B197')}),
                  patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=offline)),
                  patch.object(Discovery,'load',return_value=self.rows)):
                out=nw.bulletin(self.engine,dict(product=A,force=True,allModels=True,earlyList=early),r)
            self.assertEqual(frames,[])
            self.assertEqual(out['latest']['build'],'25B197')

    def test_partial_apple_response_keeps_unseen_model_without_marking_it_live(self):
        from carrier_cdn.errors import NetworkError
        directory=Discovery(self.meta)
        pad='iPad13,6'
        models={A:'V53AP',pad:'J518AP'}
        tablet=lambda version,build:dict(version=version,build=build,
            url=f'https://updates.cdn-apple.com/test/iPad_Pro_Spring_2021_{version}_{build}_Restore.ipsw')
        first=tablet('27.3','24C69')
        second=tablet('28.0','25A121')
        service=SimpleNamespace(device_models=lambda:list(models.items()))
        phone=official(A,'27.3','24C69')
        with patch.object(apple_feed,'_fetch',return_value={A:phone,pad:first}):
            apple_feed.lookup(directory,force=True)
        keep=self.meta/'apple-releases.json'
        old=json.loads(keep.read_text('utf-8'))
        old['checked']='2026-01-15T12:15:32+00:00'
        keep.write_text(json.dumps(old),'utf-8')
        newer=official(A,'28.1','25B197')
        def bulletin(product):
            return nw.bulletin(service,dict(product=product,force=True,allModels=True),req())
        with (patch.object(apple_feed,'_fetch',return_value={A:newer}),
              patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch.object(Discovery,'load',side_effect=NetworkError('test outage'))):
            now=bulletin(A)
            self.assertTrue(now['fresh'])
            self.assertEqual(now['latest']['build'],newer['build'])
            self.assertIn(pad,now['versionLists'])
            missed=bulletin(pad)
            self.assertEqual(missed['latest']['build'],first['build'])
            self.assertEqual(missed['checked'],old['checked'])
            self.assertEqual((missed['fresh'],missed['apple'],missed['newer']),(False,'offline',False))
            self.assertTrue(missed['warning'])
        # No information about the absent model inside the live rows on disk.
        self.assertNotIn(pad,json.loads(keep.read_text('utf-8'))['models'])
        memo=nw.cached_versions(models)
        self.assertEqual(set(memo),set(models))
        self.assertEqual(memo[pad][0]['build'],first['build'])
        self.assertEqual(directory.find(pad,first['build'],'27.3',offline=True)['urls'],[first['url']])
        with (patch.object(apple_feed,'_fetch',return_value={pad:second}),
              patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch.object(Discovery,'load',side_effect=NetworkError('test outage'))):
            restored=bulletin(pad)
            self.assertTrue(restored['fresh'])
            self.assertEqual(restored['latest']['build'],second['build'])
            self.assertEqual(restored['versionLists'][A][0]['build'],newer['build'])
            self.assertEqual(len(restored['versionLists'][pad]),1)

    def test_cancel_before_apple_feed_is_committed_preserves_both_models(self):
        self.put_apple()
        directory=Discovery(self.meta)
        filename=self.meta/'apple-releases.json'
        before=filename.read_bytes()
        from carrier_cdn import util
        def interpose(path,data,**kwargs):
            def cancel():raise ReadStopped('stopped after flush')
            callback=kwargs.get('before_replace')
            if callback:
                with patch.object(apple_feed,'check_read',cancel):
                    return util.atomic_write_json(path,data,before_replace=callback)
            return util.atomic_write_json(path,data)
        with (patch.object(apple_feed,'_fetch',return_value={A:official(A,'27.3','24C69')}),
              patch.object(apple_feed,'atomic_write_json',interpose)):
            with self.assertRaises(ReadStopped):
                apple_feed.lookup(directory,force=True)
        self.assertEqual(before,filename.read_bytes())
        self.assertEqual(list(self.meta.glob('.tmp-*')),[])

    def test_crossed_apple_checks_never_replace_a_newer_result(self):
        self.put_apple()
        directory=Discovery(self.meta)
        late=official(A,'27.2','24B123')
        fast=official(A,'27.3','24C69')
        def slow():
            # A different file-only session finished between request and commit.
            with patch.object(apple_feed,'_fetch',return_value={A:fast}):
                apple_feed.lookup(Discovery(self.meta),force=True)
            return {A:late}
        with patch.object(apple_feed,'_fetch',slow):
            actual,_,state=apple_feed.lookup(directory,force=True)
        self.assertEqual(apple_feed.cached(directory)[0][A],fast)
        self.assertEqual(actual[A],fast)
        self.assertNotEqual(state,'live')
        self.assertEqual(self.hello()[B][0]['build'],'24A178')

    def test_retained_apple_records_require_valid_url_model_and_original_time(self):
        self.put_apple()
        directory=Discovery(self.meta)
        filename=self.meta/'apple-releases.json'
        old=json.loads(filename.read_text('utf-8'))
        absent=old['models'].pop(B)
        sample=dict(absent,checked=old['checked'])
        for bad in (None,[],{'checked':'unknown'},dict(sample,url=old['models'][A]['url']),
                    dict(sample,checked='2035-09-10'),dict(sample,checked='9999-12-30T00:00:00+00:00'),
                    dict(sample,checked=[]),dict(sample,build='10A120')):
            with self.subTest(bad=bad):
                filename.write_text(json.dumps(old|dict(previous={B:bad,A:sample})),'utf-8')
                self.assertEqual(self.hello().keys(),{A})
        filename.write_text(json.dumps(old|dict(previous={B:sample})),'utf-8')
        self.assertEqual(self.hello().keys(),{A,B})
        # A fresh historical feed can confirm a reissue missing from the
        # direct list. A retained entry must not overrule it as "live".
        current=dict(build(B,'27.1','24A185'),released='2026-03-19')
        with (patch.object(apple_feed,'_fetch',return_value=old['models']),
              patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch('carrier_cdn.discovery.request_json',return_value=([current],{}))):
            state=nw.bulletin(self.engine,dict(product=B,force=True,allModels=True),req())
        self.assertTrue(state['fresh'])
        self.assertEqual(state['apple'],'offline')
        self.assertEqual(state['latest']['build'],'24A185')
        self.assertEqual(state['versionLists'][B][0]['build'],'24A185')
        self.assertFalse(state['official'])

    def test_release_menu_preserves_old_builds_and_only_freezes_valid_fields(self):
        from ios_menu import asset,check,replace_menu,display_digest
        import copy
        baseline=json.loads(asset.read_bytes())
        temp=self.path/'Builds.json'
        temp.write_bytes(asset.read_bytes())
        before=temp.read_bytes()
        first=baseline[A][0]
        for patch_row in (dict(version='27..3'),dict(build='noid'),dict(released='2026-02-29'),
                           dict(label='27.4 beta 1 https://invalid.example'),dict(label='27.4 beta 2',channel='stable'),
                           dict(url='url'),dict(released='2026W198')):
            changed=copy.deepcopy(baseline)
            changed[A][0]=first|patch_row
            with self.subTest(patch=patch_row),self.assertRaises((AssertionError,ValueError)):
                replace_menu(changed,temp)
            self.assertEqual(temp.read_bytes(),before)
        conflict=copy.deepcopy(baseline)
        conflict[A].append(dict(first,version='58.1',label='58.1',channel='stable'))
        with self.assertRaises((AssertionError,ValueError)):
            replace_menu(conflict,temp)
        self.assertEqual(temp.read_bytes(),before)
        fractional=copy.deepcopy(baseline)
        fractional[A].append(dict(first,version='58.1',label='58.1 beta 2.1',build='55A123b',channel='beta'))
        check(fractional)
        shifted=copy.deepcopy(baseline)
        shifted[A][0]=first|dict(build='55D123')
        self.assertNotEqual(display_digest(shifted),display_digest(baseline))
        with self.assertRaisesRegex(ValueError,'missing releases'):
            replace_menu(shifted,temp)
        self.assertEqual(temp.read_bytes(),before)
        extended=copy.deepcopy(baseline)
        extended[A].insert(0,dict(version='58.1',label='58.1',build='55A321',channel='stable',released=''))
        with patch('ios_menu.os.replace',side_effect=OSError('full')),self.assertRaises(OSError):
            replace_menu(extended,temp)
        self.assertEqual(temp.read_bytes(),before)
        self.assertEqual(set(self.path.iterdir()),{self.meta,self.index,temp})
        replace_menu(extended,temp)
        self.assertEqual(json.loads(temp.read_bytes()),extended)

    def test_exact_release_from_apple_on_first_use_does_not_wait_for_history(self):
        ipad='iPad13,6'
        pad_row=dict(version='27.3',build='24C69',url='https://updates.cdn-apple.com/test/iPad_Pro_Spring_2021_27.3_24C69_Restore.ipsw')
        for model,item in ((A,official(A,'28.1','25B197')),(ipad,pad_row)):
            with self.subTest(model=model),patch.object(apple_feed,'_fetch',return_value={model:item}) as fetch:
                # The combined historical index is deliberately inaccessible.
                directory=Discovery(self.meta)
                self.assertEqual(directory.find(model,item['build'],item['version']),apple_feed.record(item,model))
                self.assertTrue(directory.find(model,item['build'],item['version'],offline=True)['official'])
                fetch.assert_called_once()
                self.assertFalse(directory.index_path.exists())
                (self.meta/'apple-releases.json').unlink()

    @patch('carrier_cdn.build_card._documents', return_value=None)
    def test_apple_first_use_cannot_pick_another_build_and_never_asks_twice(self, no_card):
        from carrier_cdn.errors import DynamicError
        directory=Discovery(self.meta)
        current=official(A,'27.2','24B123')
        for result in ({A:current},{B:current},{A:dict(current,url='https://example.org/x')},{}):
            with self.subTest(keys=list(result)),patch.object(apple_feed,'lookup') as lookup, \
                  patch.object(directory,'load',return_value=self.rows) as archive:
                lookup.return_value=(result,None,'live' if result else 'offline')
                with self.assertRaises(DynamicError):directory.find(A,'24B123','27.2.1')
                archive.assert_called_once()
                lookup.assert_called_once()
        with patch.object(apple_feed,'_fetch',side_effect=ReadStopped('stop')), \
             patch.object(directory,'load',side_effect=reject), self.assertRaises(ReadStopped):
            directory.find(A,'24B123','27.2')
        with patch.object(directory,'load',return_value=self.rows):
            self.assertEqual(directory.find(A,'24B801c','27.2')['channel'],'beta')
            self.assertEqual(directory.find(A,'24B123','27.2',offline=True)['build'],'24B123')
        self.write(self.rows)
        with patch.object(directory,'load',side_effect=reject):
            self.assertEqual(directory.find(A,'24B123','27.2')['build'],'24B123')

    @patch('carrier_cdn.build_card._documents', return_value=None)
    def test_exact_fallback_keeps_the_requested_historical_version(self, no_card):
        from carrier_cdn.errors import NetworkError
        for failure in (False,True):
            fetch=Mock(side_effect=NetworkError('simulated outage')) if failure else Mock(return_value={A:official(A,'27.3','24C69')})
            directory=Discovery(self.meta)
            with self.subTest(failure=failure), patch.object(apple_feed,'_fetch',fetch), \
                  patch.object(directory,'load',return_value=self.rows) as archive:
                result=directory.find(A,'24B123','27.2')
                self.assertEqual(result['build'],'24B123')
                self.assertNotIn('official',result)
                self.assertEqual(result['urls'],[official(A,'27.2','24B123')['url']])
                archive.assert_called_once()
                fetch.assert_called_once()

    def test_exact_card_reuses_tiny_index_without_claiming_all_versions(self):
        from carrier_cdn import discovery
        from urllib.error import HTTPError
        ids='https://raw.githubusercontent.com/littlebyteorg/appledb/gh-pages/ios/'
        key='iOS;25D5001f'
        item=dict(build(A,'28.4 beta','25D5001f'),key=key,uniqueBuild='25D5001f',deviceMap=[A])
        directory=Discovery(self.meta)
        calls=[]
        def one(url,**opts):
            calls.append(url)
            self.assertNotIn(A,url)
            self.assertNotIn('X-Device',opts.get('headers',{}))
            if url==ids+'iOS/index.json':return [key,key+'-sim',key+'-17A128-SDK'],{}
            if url==ids+key+'.json':return item,{}
            raise HTTPError(url,404,'unavailable',{},None)
        with patch.object(discovery,'request_json',side_effect=one):
            actual=directory.find(A,'25D5001f','28.4')
        self.assertEqual(calls,[ids+'iOS/index.json',ids+key+'.json'])
        self.assertEqual(actual,Discovery.records([item],A)[0])
        self.assertEqual(actual,Discovery(self.meta).find(A,'25D5001f','28.4',offline=True))
        self.assertEqual(actual,Discovery(self.meta).find(A,'25D5001f','28.4'))
        self.assertFalse(directory.index_path.exists())
        self.assertFalse(directory.state_path.exists())
        self.assertFalse(directory.checked)
        self.assertIsNone(directory.checked_at())
        with self.assertRaises(ValueError):directory.find(B,'25D5001f','28.4',offline=True)
        with self.assertRaises(ValueError):directory.find(A,'25D5001f','28.5',offline=True)

    def test_individual_build_checks_both_keys_and_rejects_ambiguous_urls(self):
        from carrier_cdn import discovery
        key='iOS;24C69'
        d=Discovery(self.meta)
        item=dict(build(A,'27.3','24C69'),key=key,uniqueBuild='24C69',deviceMap=[A])
        rc=dict(item,key=key+'-RC',uniqueBuild='24C69-RC',version='27.3 RC',rc=True)
        differing=rc|{'sources':build(A,'27.3','24C69',url=official(A,'27.3','24C69')['url'].replace('/test/','/other/'))['sources']}
        for test,copy,expect in [('disagree',differing,'fail'),('final-and-rc',rc,'stable'),
                                  ('final-only-elsewhere',rc,'rc')]:
            with self.subTest(test=test),tempfile.TemporaryDirectory(dir=self.path) as t:
                d=Discovery(Path(t))
                first=item if test!='final-only-elsewhere' else item|{'sources':[],'deviceMap':[B]}
                calls=[]
                def load(url,**opts):
                    calls.append(url)
                    return {key+'.json':first,key+'-RC.json':copy,'index.json':[key+'-RC',key],
                            'main.json':[first,copy]}[url.split('/')[-1]],{}
                with patch.object(discovery,'request_json',side_effect=load),patch.object(apple_feed,'_fetch',return_value={}):
                    if expect=='fail':
                        with self.assertRaises(ValueError):d.find(A,'24C69','27.3')
                        self.assertFalse(list(Path(t).glob('release-*.json')))
                    else:
                        self.assertEqual(d.find(A,'24C69','27.3')['channel'],expect)
                        self.assertEqual(d.find(A,'24C69','27.3',offline=True)['channel'],expect)
                        self.assertFalse(d.index_path.exists())
                self.assertEqual({url.split('/')[-1] for url in calls[:3]},{'index.json',key+'.json',key+'-RC.json'})

    def test_single_directory_falls_back_without_trusting_path_or_device(self):
        from carrier_cdn import discovery
        key='iOS;24B801c'
        item=dict(self.rows[2],key=key,deviceMap=[A],uniqueBuild='24B801c')
        for n,(keys,entry) in enumerate((
                ([key,key],item),([key,key+'-new'],item),([key],[item]),([key],item|{'key':key+'-RC'}),
                ([key],item|{'deviceMap':[B]}),([key],item|{'build':'24B802c'}),
                ([key],item|{'uniqueBuild':'../abc'}),([key],item|{'osStr':'iPadOS'}),
                ([key],item|{'version':'27.3'}),([key],item|{'released':'not a date'}),
                ([key],dict(item,prerequisiteBuild='24B793a')),([key],item|{'sources':[]}),
                ([key,key+'/../../abc'],item),([key+'-RC'],item),([key,key+'-RC'],item))):
            with self.subTest(n=n),tempfile.TemporaryDirectory(dir=self.path) as folder:
                d=Discovery(Path(folder))
                def load(url,**opts):
                    name=url.split('/')[-1]
                    self.assertIn(name,('index.json',key+'.json',key+'-RC.json','main.json'))
                    return (keys if name=='index.json' else self.rows if name=='main.json' else entry),{}
                with patch.object(discovery,'request_json',side_effect=load):
                    self.assertEqual(d.find(A,'24B801c','27.2')['channel'],'beta')
                self.assertTrue(d.checked)
                self.assertFalse(list(Path(folder).glob('release-*.json')))

    def test_single_request_cancelled_between_list_and_record(self):
        from carrier_cdn import discovery,download_retry as retry
        events=[]
        def one(url,**opts):
            events.append(url)
            return ['iOS;24B801c'],{}
        with patch.object(discovery,'request_json',side_effect=one),retry.firmware_download(
                lambda:bool(events),lambda _:None),self.assertRaises(ReadStopped):
            Discovery(self.meta).find(A,'24B801c','27.2')
        self.assertEqual(len(events),1)
        self.assertTrue(events[0].endswith('/index.json'))
        self.assertEqual(list(self.meta.glob('*.json')),[])

    def test_slow_build_card_never_replaces_newer_card_or_whole_directory(self):
        from carrier_cdn import discovery
        key='iOS;24B801c'
        item=dict(self.rows[2],key=key,deviceMap=[A],uniqueBuild='24B801c')
        newer=json.loads(json.dumps(item).replace('/test/','/published/'))
        for full in (False,True):
            with self.subTest(full=full),tempfile.TemporaryDirectory(dir=self.path) as folder:
                d=Discovery(Path(folder))
                peer=Discovery(Path(folder))
                saved={}
                def version(url,**opts):
                    self.assertFalse(url.endswith('main.json'))
                    if url.endswith('index.json'):return [key],{}
                    if full:
                        with patch.object(discovery,'request_json',return_value=([newer],{})):
                            peer.load()
                    else:
                        with patch.object(discovery,'request_json',side_effect=[([key],{}),(newer,{})]):
                            peer.find(A,'24B801c','27.2')
                    saved.update({p.name:p.read_bytes() for p in Path(folder).glob('*.json')})
                    return item,{}
                with patch.object(discovery,'request_json',side_effect=version):
                    chosen=d.find(A,'24B801c','27.2')
                self.assertIn('/published/',chosen['urls'][0])
                self.assertEqual(chosen,peer.find(A,'24B801c','27.2',offline=True))
                self.assertEqual(saved,{p.name:p.read_bytes() for p in Path(folder).glob('*.json')})

    def test_build_card_age_cancel_and_corrupt_local_source(self):
        from carrier_cdn import discovery,build_card,download_retry as retry
        from datetime import timedelta
        key='iOS;24B801c'
        item=dict(self.rows[2],key=key,deviceMap=[A],uniqueBuild='24B801c')
        d=Discovery(self.meta)
        with patch.object(discovery,'request_json',side_effect=[([key],{}),(item,{})]):
            current=d.find(A,'24B801c','27.2')
        card=next(self.meta.glob('release-*.json'))
        saved=json.loads(card.read_bytes())
        stamp=datetime.now(timezone.utc)
        for hours,local,offline in ((-23,True,True),(-25,False,True),(-300,False,True),(1,False,False)):
            with self.subTest(hours=hours):
                copy=saved|dict(at=(stamp+timedelta(hours=hours)).isoformat())
                card.write_text(json.dumps(copy),'utf-8')
                self.assertEqual(bool(build_card.lookup(d,A,'24B801c','27.2',local=True)),local)
                self.assertEqual(bool(build_card.lookup(d,A,'24B801c','27.2',offline=True)),offline)
        for data in (b'{',b'{}',b' '*262145,json.dumps(saved|{'key':'iPadOS;24B801c'}).encode(),
                     json.dumps(saved).replace('updates.cdn-apple.com','unrelated.test').encode()):
            card.write_bytes(data)
            self.assertIsNone(build_card.lookup(d,A,'24B801c','27.2',local=True))
        before=card.read_bytes()
        with patch.object(discovery,'request_json',side_effect=[([key],{}),(item,{})]),retry.firmware_download(
                lambda:bool(list(self.meta.glob('.tmp-*'))),lambda _:None),self.assertRaises(ReadStopped):
            d.find(A,'24B801c','27.2')
        self.assertEqual(card.read_bytes(),before)
        self.assertEqual(list(self.meta.glob('.tmp-*')),[])
        self.assertIsNone(build_card.lookup(d,A,'24B801c','27.2',offline=True))
        self.assertIn('24B801c',current['urls'][0])

    def test_card_does_not_retry_rate_limit_or_write_a_fallback(self):
        from carrier_cdn import discovery
        from carrier_cdn.errors import NetworkError
        from urllib.error import HTTPError
        for code,headers in ((429,{}),(503,{'Retry-After':'600'})):
            with self.subTest(code=code):
                cause=HTTPError('test',code,'some private response',headers,None)
                with patch.object(discovery,'request_json',side_effect=cause) as get:
                    with self.assertRaises(NetworkError) as error:Discovery(self.meta).find(A,'24B801c','27.2')
                self.assertTrue(cause.closed)
                self.assertEqual(get.call_count,1)
                self.assertNotIn('private',str(error.exception))
                self.assertFalse(list(self.meta.glob('*.json')))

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

    def test_legacy_recovery_is_per_row_and_read_only(self):
        target=self.meta/'ios-index.json'
        extra=build(A,'27.8','24D999')
        row=json.dumps(extra)
        for bad in (row.replace('"24D999"','"24D999","build":"24D999"'),
                    row[:-1]+',"other":NaN}',row[:-1]+',"extra":{"unpaired":"\\ud800"}}'):
            raw=('['+bad+','+json.dumps(self.rows)[1:]).encode()
            target.write_bytes(raw)
            self.assertEqual([r['build'] for r in self.hello()[A]],['24B123','24B111','24B801c'])
            self.assertEqual(target.read_bytes(),raw)
            with self.assertRaises(ValueError):
                Discovery(self.meta)._cached(recover_rows=False)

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

    def test_stored_only_follows_catalog_headers_instead_of_the_version_directory(self):
        self.write(self.rows)
        def menu():
            return self.ws.execute('hello',dict(includeVersions=True,onlyStored=True),req())['versionLists']
        self.assertEqual(menu(),{})
        def store(number,board='v53',version='27.2'):
            contents=dict(format=1,device=A,build=number,hardware=board,ios=version,profiles={'a.bundle':{}})
            p=self.index/(A+'_'+number+'_v53.json')
            p.write_text(json.dumps(contents),'utf-8')
            return p
        store('24B123',board='d93')
        store('24B801c')
        store('24B111',version='27.1')
        store('25A104',version='28.0')
        store('24B001').write_bytes(b'{')
        items=menu()
        self.assertEqual(list(items),[A])
        actual={x['build']:(x['label'],x['channel']) for x in items[A]}
        self.assertEqual(actual,{'24B801c':('27.2 beta 3','beta'),'25A104':('28.0','local'),'24B111':('27.1','local')})
        self.assertEqual(len(self.hello()[B]),1)
        self.assertTrue(any(x['build']=='24B123' for x in self.hello()[A]))

    def test_history_retry_labels_keep_apple_server_errors_separate(self):
        from carrier_cdn import discovery,download_retry as retry
        from carrier_cdn.errors import NetworkError,source_problem
        from urllib.error import HTTPError
        def busy():
            return HTTPError('https://raw.githubusercontent.com/',503,'private',{},None)
        for cause in (busy,TimeoutError,ConnectionResetError):
            for cached in (True,False):
                with self.subTest(kind=cause,cached=cached):
                    d=Discovery(self.meta)
                    events=[]
                    if cached:
                        self.write(self.rows)
                        previous=d.index_path.read_bytes()
                    else:d.index_path.unlink(missing_ok=True)
                    with retry.firmware_download(lambda:False,events.append),patch.object(retry,'_pause'),patch.object(
                            discovery,'request_json',side_effect=[cause(),cause(),cause()]) as get:
                        if cached:
                            self.assertEqual(d.load(),self.rows)
                            self.assertEqual(d.index_path.read_bytes(),previous)
                            failure=d.fallback
                        else:
                            with self.assertRaises(NetworkError) as caught:d.load()
                            failure=caught.exception
                    self.assertFalse(d.checked)
                    self.assertEqual(get.call_count,3)
                    self.assertEqual(len(events),2)
                    for text in [str(failure),*events]:
                        self.assertIn('AppleDB',text)
                        self.assertNotIn('private',text)
                    self.assertIn('raw.githubusercontent.com',source_problem(failure))
                    self.assertNotIn('updates.cdn-apple.com',source_problem(failure))
        events=[]
        with retry.firmware_download(lambda:False,events.append),patch.object(retry,'_pause'):
            self.assertEqual(retry.read_firmware(Mock(side_effect=[TimeoutError(),'done'])),'done')
        self.assertIn('Apple ',events[0])
        self.assertNotIn('AppleDB',events[0])

    def test_directory_error_is_not_a_missing_ipsw(self):
        from carrier_cdn import discovery,download_retry as retry
        from carrier_cdn.errors import NetworkError,source_problem
        from urllib.error import HTTPError
        for code in (403,404,410,429,503):
            with self.subTest(code=code):
                headers={'Retry-After':'3600'}
                failure=HTTPError('https://raw.githubusercontent.com/',code,'private',headers,None)
                d=Discovery(self.meta)
                with retry.firmware_download(lambda:False,self.fail),patch.object(retry,'_pause',reject),patch.object(
                        discovery,'request_json',side_effect=failure) as get:
                    with self.assertRaises(NetworkError) as caught:d.load()
                self.assertEqual(get.call_count,1)
                self.assertIn('AppleDB',str(caught.exception))
                self.assertNotIn('private',str(caught.exception))
                self.assertIn('raw.githubusercontent.com',source_problem(caught.exception))
                self.assertTrue(failure.closed)

    def test_bad_cache_after_not_modified_retries_only_once_without_validators(self):
        from carrier_cdn import discovery
        from urllib.error import HTTPError
        d=Discovery(self.meta)
        state=dict(url=discovery.APPLE_DB_URL,etag='"abc"',last_modified='yesterday')
        for raw in ('{bad', '[{}]', '[]'):
            with self.subTest(raw=raw):
                d.index_path.write_text(raw,'utf-8')
                d.state_path.write_text(json.dumps(state),'utf-8')
                calls=[]
                def load(url,*,headers,**kwargs):
                    calls.append(dict(headers))
                    if headers:raise HTTPError(url,304,'Unchanged',{},None)
                    return self.rows,{'ETag':'"new"'}
                with patch.object(discovery,'request_json',side_effect=load):
                    self.assertEqual(d.load(),self.rows)
                self.assertEqual(len(calls),2)
                self.assertEqual(calls[-1],{})
                self.assertTrue(d.checked)
                self.assertEqual(json.loads(d.state_path.read_text('utf-8'))['etag'],'"new"')
                self.assertEqual(d.load(offline=True),self.rows)

    def test_valid_cache_reuses_304_and_invalid_state_does_not_skip_refresh(self):
        from carrier_cdn import discovery
        from urllib.error import HTTPError
        d=Discovery(self.meta)
        with patch.object(discovery,'request_json',return_value=(self.rows,{"ETag":'"valid"'})):
            self.assertEqual(d.load(),self.rows)
        with patch.object(discovery,'request_json',side_effect=HTTPError('test',304,'same',{},None)) as fetch:
            self.assertEqual(d.load(),self.rows)
            self.assertTrue(d.checked)
            self.assertEqual(fetch.call_count,1)
        d.state_path.write_bytes(b' '*(1+(1<<20)))
        with patch.object(discovery,'request_json',return_value=(self.rows,{})) as fetch:
            self.assertEqual(d.load(),self.rows)
            self.assertEqual(fetch.call_args.kwargs['headers'],{})

    def test_slow_directory_reply_cannot_relabel_another_processes_copy(self):
        from carrier_cdn import discovery
        from urllib.error import HTTPError
        d=Discovery(self.meta)
        for stale_code in (200,304):
            with patch.object(discovery,'request_json',return_value=(self.rows,{"ETag":'"initial"'})):
                d.load()
            newer=self.rows+[build(A,'27.4','24D101')]
            saved=[]
            def slow(url,**kwargs):
                with patch.object(discovery,'request_json',return_value=(newer,{"ETag":'"later"'})):
                    Discovery(self.meta).load()
                saved.extend(p.read_bytes() for p in (d.index_path,d.state_path))
                if stale_code==304:raise HTTPError(url,304,'same',{},None)
                return self.rows,{'ETag':'"late"'}
            with patch.object(discovery,'request_json',side_effect=slow):
                self.assertEqual(d.load(),newer)
                self.assertFalse(d.checked)
            self.assertEqual([p.read_bytes() for p in (d.index_path,d.state_path)],saved[:2])

    def test_same_size_and_time_cannot_reuse_wrong_etag(self):
        from carrier_cdn import discovery
        from urllib.error import HTTPError
        d=Discovery(self.meta)
        with patch.object(discovery,'request_json',return_value=(self.rows,{"ETag":'"initial"'})):
            d.load()
        observed=d.index_path.stat()
        d.index_path.write_bytes(d.index_path.read_bytes().replace(b"24B123",b"24B125"))
        os.utime(d.index_path,ns=(observed.st_atime_ns,observed.st_mtime_ns))
        def guarded(url,*,headers,**kwargs):
            if headers:raise HTTPError(url,304,'same',{},None)
            return self.rows,{'ETag':'"refreshed"'}
        with patch.object(discovery,'request_json',side_effect=guarded):
            self.assertEqual(d.load(),self.rows)
        self.assertTrue(d.checked)
        self.assertEqual(json.loads(d.state_path.read_bytes())['etag'],'"refreshed"')

    def test_release_date_and_archive_identity_must_agree(self):
        genuine=build(A,'27.4 beta 1','24D5036h')
        source=genuine['sources'][0]['links'][0]['url']
        for variant in (dict(genuine,released='2026-02-29'),dict(genuine,released='2025-11-31'),
                        dict(genuine,version='28.0 beta 1'),build(A,'27.4','24D5036h',url=source.replace(A,'wrong'+A)),
                        build(A,'27.4','24D5036h',url=source.replace(A,A+'0'))):
            with self.subTest(version=variant['version'],date=variant['released']):
                self.assertEqual(Discovery.records([variant],A),[])
        for date in ('2024-02-29','2026-01-31'):
            self.assertEqual(len(Discovery.records([dict(genuine,released=date)],A)),1)

    def test_recent_directory_reissue_outranks_offline_apple_copy(self):
        old=build(A,'27.3','24C78')
        new=dict(build(A,'27.3','24C90'),released='2021-08-08')
        d=Discovery(self.meta)
        with patch('carrier_cdn.discovery.request_json',return_value=([old,new],{})):
            d.load()
        with (patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch.object(apple_feed,'lookup',return_value=({A:official(A,'27.3','24C78')},None,'offline'))):
            reply=self.ws.execute('news',dict(product=A,allModels=True,preview=False),req())
        self.assertEqual(reply['archive'],'recent')
        self.assertEqual(reply['latest']['build'],'24C90')
        self.assertEqual(reply['versionLists'][A][0]['build'],'24C90')
        self.assertFalse(reply['official'])

    def test_only_public_device_releases_are_treated_as_stable(self):
        sample=build(A,'28.1','25B197')
        for value in ('28.1 SDK','28.1 Simulator','28.1 (a)','28.1 beta broken','28.1 RC beta',
                      '28.1unknown','28.1 TEST','28.1 Project 4','28.1\t','28.1 beta 8 SDK'):
            with self.subTest(value=value):
                row=dict(sample,version=value)
                self.assertEqual(Discovery.records([row],A),[])
                self.assertFalse(Discovery._usable([row]))
        for values in (dict(beta='false'),dict(rc=1),dict(rc=True,beta=True),dict(version='28.1 beta 2',rc=True)):
            self.assertEqual(Discovery.records([dict(sample,**values)],A),[])
        for version,flags,expected in [('28.1',{},'stable'),('28.1',{'beta':True},'beta'),
                                       ('28.1 beta 12',{},'beta'),('28.1 RC 2',{},'rc'),
                                       ('28.1 Release Candidate',{},'rc')]:
            with self.subTest(value=version):
                row=dict(sample,version=version,**flags)
                self.assertEqual(Discovery.records([row],A)[0]['channel'],expected)

    def test_reissue_survives_restart_and_a_recent_apple_copy(self):
        newer=dict(build(A,'27.2.1','24B96'),released='2021-08-08')
        older=build(A,'27.2.1','24B156')
        self.write([older,newer]); self.put_apple()
        self.assertEqual([x['build'] for x in self.hello()[A]],['24B96','24B156'])
        for state in ('offline','recent','live'):
            with (self.subTest(state=state),
                  patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=True)),
                  patch.object(apple_feed,'lookup',return_value=({A:official(A,'27.2.1','24B156')},None,state))):
                data=self.ws.execute('news',dict(product=A,allModels=True),req())
                self.assertEqual(data['versions'],data['versionLists'][A])
                self.assertEqual(data['latest']['build'],'24B156' if state=='live' else '24B96')
                self.assertFalse(data['newer'])

    def test_directory_refresh_keeps_the_official_build_when_other_source_is_partial(self):
        other=build(A,'27.2.1','24B152')
        apple={A:official(A,'27.2.1','24B156')}
        rows=nw.version_lists(MODELS,[other],apple,stale_apple=True)
        self.assertEqual({r['build'] for r in rows[A]}, {'24B152','24B156'})
        self.assertEqual(len(rows[A]),2)
        self.assertNotIn(B,rows)

    def test_empty_install_resists_a_truncated_but_valid_first_history(self):
        from carrier_cdn import discovery
        # A first response can have a valid address, a recent date and a
        # large row count but still contain only one build for the model.
        short=[build(A,'28.1 beta 2','25B5104e')]*80
        valid=[build(B,'27.4','24D101'),build(B,'27.3','24C104')]
        recent={A:official(A,'27.3.1','24C101'),B:official(B,'27.4','24D101')}
        args=dict(product=A,force=True,betas=True,allModels=True,historySizes={A:76,B:4})
        with (patch.object(discovery,'request_json',return_value=(short+valid,{})),
              patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch.object(apple_feed,'_fetch',return_value=recent)):
            self.assertFalse(Discovery(self.meta).index_path.exists())
            reply=self.ws.execute('news',args,req())
            self.assertFalse(reply['fresh'])
            self.assertFalse(reply['newer'])
            self.assertEqual(reply['archive'],'offline')
            self.assertEqual(reply['incompleteModels'],[A])
            self.assertIn('неполный',reply['warning'])
            self.assertEqual(reply['latest']['build'],'25B5104e')
            self.assertEqual(len(reply['versionLists'][A]),2)
            # A caution for an incomplete history must not block Apple's own
            # stable release, or mislabel the history of the other model.
            stable=self.ws.execute('news',args|{'betas':False},req())
            self.assertTrue(stable['fresh'] and stable['official'])
            self.assertEqual(stable['latest']['build'],'24C101')
            other=self.ws.execute('news',args|{'product':B,'force':False},req())
            self.assertTrue(other['fresh'])
            self.assertEqual(other['archive'],'recent')
            self.assertEqual(other['incompleteModels'],[A])
            # A response cached minutes ago is no more complete than at login.
            again=self.ws.execute('news',args|{'force':False},req())
            self.assertFalse(again['fresh'])
            self.assertEqual(again['archive'],'offline')
            self.assertEqual(again['incompleteModels'],[A])
            self.assertNotIn('https',json.dumps(again))

    def test_partial_history_cannot_overwrite_the_last_useful_release_index(self):
        from carrier_cdn import discovery
        d=Discovery(self.meta)
        saved=self.rows+[build(A,'27.1','24A177'),build(B,'27.0','24A164')]
        with patch.object(discovery,'request_json',return_value=(saved,{'ETag':'"one"'})):
            d.load()
        before=[p.read_bytes() for p in (d.index_path,d.state_path)]
        extra=build(B,'27.5 beta','24E5007n')
        broken=[extra,self.rows[-1]]*18+[dict(build(A,'27.4','24D155'),sources=[])]
        with patch.object(discovery,'request_json',return_value=(broken,{'ETag':'"two"'})):
            self.assertEqual(d.load(),saved)
            self.assertFalse(d.checked)
            self.assertEqual([p.read_bytes() for p in (d.index_path,d.state_path)],before)
            self.assertEqual(d.find(B,'24E5007n','27.5')["build"],"24E5007n")
        # A normal delisting does not lock the archive forever.
        with patch.object(discovery,'request_json',return_value=(saved[1:]+[extra],{})):
            self.assertEqual(d.load(),saved[1:]+[extra])
            self.assertTrue(d.checked)
            self.assertEqual(d.load(offline=True),saved[1:]+[extra])

    def test_partial_refresh_preserves_cache_but_can_show_a_new_release(self):
        from carrier_cdn import discovery
        self.write(self.rows)
        new=build(B,'27.5 beta','24E5007n')
        with patch.object(discovery,'request_json',return_value=([new],{})), \
                patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)), \
                patch.object(apple_feed,'lookup',return_value=({},None,'offline')):
            result=self.ws.execute('news',dict(product=B,force=True,betas=True,allModels=True),req())
            self.assertFalse(result['fresh'])
            self.assertEqual(result['archive'],'offline')
            self.assertEqual(result['latest']['build'],'24E5007n')
            self.assertEqual(len(result['versionLists'][B]),2)
            self.assertEqual(len(result['versionLists'][A]),3)
            self.assertIn('неполный',result['warning'])
            self.assertEqual(Discovery(self.meta).load(offline=True),self.rows)

    def test_conflicting_archives_need_the_matching_apple_record(self):
        from carrier_cdn.errors import DynamicError
        primary=build(A,'28.1','25B197')
        alt=build(A,'28.1','25B197',url=official(A,'28.1','25B197')['url'].replace('/test/','/other/'))
        rows=[primary,alt,self.rows[0]]
        self.write(rows)
        reader=Discovery(self.meta)
        records=reader.records(rows,A)
        self.assertEqual(len(records),3)
        with self.assertRaises(DynamicError):
            reader.find(A,'25B197','28.1',offline=True)
        self.assertEqual([x['build'] for x in self.hello()[A]],['24B123'])
        self.assertEqual(nw._merged(records,None),nw._merged(list(reversed(records)),None))
        exact=official(A,'28.1','25B197')
        trusted=apple_feed.record(exact,A)
        self.assertEqual([x['build'] for x in nw._merged(records,trusted)],['25B197','24B123'])
        with patch.object(reader,'load',return_value=rows),patch.object(apple_feed,'lookup',return_value=({A:exact},None,'live')):
            self.assertEqual(reader.find(A,'25B197','28.1'),trusted)
        for item in ({B:exact},{A:official(A,'28.1','25B199')}):
            with (patch.object(reader,'load',return_value=rows),
                  patch.object(apple_feed,'lookup',return_value=(item,None,'live')),
                  self.assertRaises(DynamicError)):
                reader.find(A,'25B197','28.1')
        self.assertEqual(len(reader.records([primary,primary],A)),1)
        with (patch.object(nw.integration,'provider',return_value=SimpleNamespace(offline=False)),
              patch.object(Discovery,'load',return_value=rows),patch.object(Discovery,'checked_at',return_value=datetime.now(timezone.utc)),
              patch.object(apple_feed,'lookup',return_value=({A:exact},None,'offline'))):
            cached=self.ws.execute('news',dict(product=A,allModels=True),req())
            self.assertEqual(cached['latest']['build'],'25B197')
            self.assertFalse(cached['fresh'])

    def test_stable_and_rc_cannot_move_backwards_to_an_earlier_channel(self):
        beta=dict(version='27.4',build='24D5998a',channel='beta',released='2021-11-08')
        rc=dict(version='27.4',build='24D99',channel='rc',released='2021-11-07')
        final=dict(version='27.4',build='24D101',channel='stable',released='2021-11-06')
        rows=[beta,rc,final]
        for candidate,installed in ((beta,rc),(rc,final),(beta,final)):
            self.assertFalse(nw._is_new(candidate,installed,rows))
        self.assertTrue(nw._is_new(final,rc,rows))
        self.assertTrue(nw._is_new(dict(beta,version='27.5',build='24E5000h'),final,rows))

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
