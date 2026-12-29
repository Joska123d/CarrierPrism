"""Metadata must have one interpretation, on disk and over HTTPS."""
from contextlib import nullcontext
import io
import gzip
from email.message import Message
from http.client import HTTPResponse
import json
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch, Mock

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
from carrier_cdn import http, index, util, provider
from carrier_cdn.errors import DynamicError


class Directory(unittest.TestCase):
    def setUp(self):
        area=self.enterContext(tempfile.TemporaryDirectory())
        self.file=Path(area)/'private-sample.json'
        self.enterContext(patch('socket.create_connection',side_effect=AssertionError('No network')))

    def received(self,raw):
        stream=io.BytesIO(raw)
        stream.headers={'Content-Length':str(len(raw))}
        with (patch.object(http,'opener_for',return_value=Mock(open=Mock(return_value=stream))),
              patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'0'})):
            return http.request_json('https://raw.githubusercontent.com/survey.json')[0]

    def fetch_listing(self,raw,coding,limit,extra=()):
        stream=io.BytesIO(raw)
        stream.headers=Message()
        stream.headers['Content-Length']=str(len(raw))
        if coding is not None:stream.headers['Content-Encoding']=coding
        for key,value in extra:stream.headers[key]=value
        def response(request,timeout):
            self.assertIn('gzip',request.get_header('Accept-encoding'))
            return stream
        with (patch.object(http,'opener_for',return_value=Mock(open=response)),
              patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'0'})):
            return http.request_json('https://raw.githubusercontent.com/survey.json',max_bytes=limit)[0]

    def test_compressed_release_list_exact_size_both_encodings(self):
        body=json.dumps([{'name':'Ёж 📡','v':'28.4'}]*72,ensure_ascii=False).encode()
        for encoding in ('gzip','GZip','identity',None):
            with self.subTest(encoding=encoding):
                wire=gzip.compress(body) if encoding and encoding.lower()=='gzip' else body
                self.assertEqual(self.fetch_listing(wire,encoding,len(body)),json.loads(body))
                with self.assertRaises(DynamicError):self.fetch_listing(wire,encoding,len(body)-1)

    def test_ambiguous_cut_or_oversized_compressed_list_is_never_used(self):
        value=gzip.compress(b'["27.3"]')
        wrong=value[:-6]+bytes([value[-6]^32])+value[-5:]
        for label,stream in [('crc',wrong),('trailer',value[:-1]),('header',value[:5]),
                             ('suffix',value+b' '),('extra',value+gzip.compress(b' ')),
                             ('large',gzip.compress(b'['+b' '*210000+b']')),
                             ('not-gzip',b'[]')]:
            with self.subTest(label=label),self.assertRaises(DynamicError):
                self.fetch_listing(stream,'gzip',512)
        for encoding in ('br','gzip, gzip','deflate',''):
            with self.subTest(encoding=encoding),self.assertRaises(DynamicError):
                self.fetch_listing(b'[]',encoding,512)
        for key,val in (('Content-Length','24'),('Content-Encoding','identity')):
            with self.subTest(key=key),self.assertRaises(DynamicError):
                self.fetch_listing(value,'gzip',512,[(key,val)])
        with self.assertRaises(DynamicError):
            self.fetch_listing(gzip.compress(b'{"x":0,"x":1}'),'gzip',512)

    def test_official_plist_uses_the_same_compressed_transport(self):
        from carrier_cdn import apple_feed
        body=b'<plist>test response</plist>'
        stream=io.BytesIO(gzip.compress(body))
        stream.status=200
        stream.headers={'Content-Encoding':'gzip'}
        def response(request,timeout):
            self.assertEqual(request.get_header('Accept-encoding'),'gzip')
            self.assertEqual(request.full_url,apple_feed.RESOLVED)
            return stream
        with (patch.object(apple_feed,'parse',side_effect=lambda raw:raw),
              patch.object(apple_feed.urllib.request,'build_opener',return_value=Mock(open=response)),
              patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'0'})):
            self.assertEqual(apple_feed._fetch(),body)

    def test_interrupt_directory_after_one_network_read(self):
        from carrier_cdn.download_retry import firmware_download,ReadStopped
        class ShortRead(io.BytesIO):
            def read1(self,limit):
                return super().read(min(limit,3))
        for encoded in (False,True):
            raw=b'[{"release":"27.3"}]'
            stream=ShortRead(gzip.compress(raw) if encoded else raw)
            stream.headers={'Content-Encoding':'gzip' if encoded else 'identity'}
            with self.subTest(gzip=encoded),firmware_download(lambda:stream.tell()>=3,
                    self.fail),self.assertRaises(ReadStopped):
                http._bounded_response(stream,100,'Metadata',allow_gzip=True)
            self.assertEqual(stream.tell(),3)
        stream.seek(0)
        with firmware_download(lambda:True,self.fail) as policy:
            with self.assertRaises(ReadStopped):
                http._bounded_response(stream,100,'Metadata',allow_gzip=True)
            self.assertEqual(stream.tell(),0)
            policy.index=False
            self.assertEqual(http._bounded_response(stream,100,'Metadata',allow_gzip=True),raw)

    def test_directory_stream_progress_throttled_and_no_extra_read(self):
        from carrier_cdn.download_retry import firmware_download
        class Chunks:
            def __init__(self,length):
                self.headers={} if not length else {'Content-Length':'65536'}
                self.requests=[]
                self.raw=io.BytesIO(b' '*65536)
            def read(self,limit):
                self.requests.append(limit)
                return self.raw.read(min(limit,1024))
        for length,source,caption in ((False,'Metadata','AppleDB'),(True,'Apple catalog','Apple')):
            with self.subTest(source=source):
                stream=Chunks(length)
                events=[]
                with patch('time.monotonic',side_effect=lambda:stream.raw.tell()/1024),firmware_download(
                        lambda:False,events.append):
                    self.assertEqual(http._bounded_response(stream,65536,source,allow_gzip=True),b' '*65536)
                self.assertLessEqual(max(stream.requests),65536)
                self.assertEqual(stream.requests[-1],1)
                self.assertTrue(3<=len(events)<=8,events)
                self.assertTrue(all(caption in x and (' из ' in x)==length for x in events))
                self.assertEqual(len(set(events)),len(events))
        stream=Chunks(False)
        with self.assertRaises(DynamicError):
            http._bounded_response(stream,8192,'Metadata',allow_gzip=True)
        self.assertEqual(stream.raw.tell(),8193)
        from carrier_cdn.download_retry import ReadStopped
        stream=Chunks(True)
        events=[]
        with patch('time.monotonic',side_effect=lambda:stream.raw.tell()/1024),firmware_download(
                lambda:bool(events),events.append),self.assertRaises(ReadStopped):
            http._bounded_response(stream,65536,'Metadata',allow_gzip=True)
        self.assertEqual(stream.raw.tell(),6144)

    def test_listing_trickle_has_a_deadline_without_cutting_normal_slow_links(self):
        from carrier_cdn import discovery,download_retry as retry
        from carrier_cdn.download_retry import firmware_download,ReadStopped,FirmwareUnavailable
        class Trickling(io.BytesIO):
            def __init__(self,length,burst=0):
                super().__init__(b'['+b' '*65536+b']')
                self.headers={'Content-Length':'65538'} if length else {}
                self.calls=0
                self.burst=burst
            def read1(self,limit):
                self.calls+=1
                if self.calls>80:raise ValueError("socket still active after 80 reads")
                return super().read(min(limit,self.burst if self.calls==1 and self.burst else 1))
        for length,burst in ((True,0),(False,0),(True,32768),(False,32768)):
            with self.subTest(length=length,burst=burst):
                stream=Trickling(length,burst)
                with patch('time.monotonic',side_effect=lambda:stream.calls*10),self.assertRaises(TimeoutError):
                    http._bounded_response(stream,100000,'Apple catalog',allow_gzip=True)
                self.assertLessEqual(stream.calls,12)
        for length in (True,False):
            stream=Trickling(length)
            with patch('time.monotonic',side_effect=lambda:stream.calls*10),firmware_download(
                    lambda:stream.calls>=4,lambda _:None),self.assertRaises(ReadStopped):
                http._bounded_response(stream,100000,'Metadata',allow_gzip=True)
            self.assertEqual(stream.calls,4)
        for recovery in (True,False):
            calls=[]
            def open_listing(request,timeout):
                stream=Trickling(True)
                if recovery and calls:
                    stream.burst=65536
                calls.append(stream)
                return stream
            env={'CARRIER_CDN_OFFLINE':'0'}
            def clock():return (sum(s.calls for s in calls)*9)
            with (patch.dict(os.environ,env),patch.object(http,'opener_for',return_value=Mock(open=open_listing)),
                   patch.object(retry,'_pause'),patch('time.monotonic',side_effect=clock),
                   firmware_download(lambda:False,lambda _:None)):
                if recovery:
                    self.assertEqual(discovery._history_request({})[0],[])
                    self.assertEqual(len(calls),2)
                else:
                    with self.assertRaises(FirmwareUnavailable):discovery._history_request({})
                    self.assertEqual(len(calls),3)
            self.assertTrue(all(s.closed for s in calls))
            self.assertTrue(all(s.calls<=12 for s in calls))

    def test_real_http_chunked_stream_including_crc_and_bad_terminator(self):
        from http.client import IncompleteRead
        from carrier_cdn.errors import IntegrityError
        def transfer(raw,ending=b'0\r\n\r\n'):
            wire=b'HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nContent-Encoding: gzip\r\n\r\n'
            wire+=b''.join(b'1\r\n'+bytes([b])+b'\r\n' for b in raw)+ending
            with HTTPResponse(Mock(makefile=lambda *_:io.BytesIO(wire))) as result:
                result.begin()
                return http._bounded_response(result,128,'Metadata',allow_gzip=True)
        body=b'[{"release":"27.3"}]'
        raw=gzip.compress(body)
        self.assertEqual(transfer(raw),body)
        with self.assertRaises(IncompleteRead):transfer(raw,b'')
        with self.assertRaises(IntegrityError):transfer(raw[:-6]+bytes([raw[-6]^32])+raw[-5:])

    def test_short_directory_eof_reopens_only_the_whole_listing(self):
        from carrier_cdn.download_retry import firmware_download,ReadStopped,FirmwareUnavailable
        from carrier_cdn import discovery,download_retry as retry
        for fail in ('once','always','cancel'):
            for encoding in ('identity','gzip'):
                with self.subTest(fail=fail,encoding=encoding):
                    opened=[]
                    events=[]
                    def network(request,timeout):
                        full=b'[{"release":"27.3"}]'
                        raw=gzip.compress(full) if encoding=='gzip' else full
                        content=raw if opened and fail=='once' else (raw[:-1] if encoding=='gzip' else b'[]')
                        block=io.BytesIO(content)
                        block.headers={'Content-Length':str(len(raw)),'Content-Encoding':encoding}
                        self.assertFalse(any(not b.closed for b in opened))
                        opened.append(block)
                        return block
                    opener=Mock(open=network)
                    with firmware_download(lambda:fail=='cancel' and bool(events),events.append),patch.object(
                            http,'opener_for',return_value=opener),patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'0'}),patch.object(
                            retry,'_pause') as delay:
                        if fail=='once':
                            selected,headers=discovery._history_request({})
                            self.assertEqual(selected,[{'release':'27.3'}])
                        else:
                            error=ReadStopped if fail=='cancel' else FirmwareUnavailable
                            with self.assertRaises(error):discovery._history_request({})
                    self.assertTrue(all(b.closed for b in opened))
                    self.assertEqual(len(opened),{'once':2,'always':3,'cancel':1}[fail])
                    self.assertLessEqual(delay.call_count,2)
                    self.assertTrue(events and 'AppleDB' in events[0])

    def test_no_retry_of_ambiguous_framing_or_partial_http(self):
        from carrier_cdn.download_retry import firmware_download
        from carrier_cdn import discovery,download_retry as retry
        from carrier_cdn.errors import IntegrityError
        for status,fields in ((206,{}),(200,{'Content-Range':'bytes 0-1/99'}),
                (200,{'Transfer-Encoding':'chunked'}),(200,{'Transfer-Encoding':'gzip'}),
                (200,{'Content-Length':'1'}),(200,{'Content-Encoding':'gzip'})):
            with self.subTest(status=status,fields=fields):
                stream=io.BytesIO(b'[]')
                stream.status=status
                stream.headers={'Content-Length':'2',**fields}
                opener=Mock(open=Mock(return_value=stream))
                with firmware_download(lambda:False,self.fail),patch.object(http,'opener_for',return_value=opener),patch.dict(
                        os.environ,{'CARRIER_CDN_OFFLINE':'0'}),patch.object(retry,'_pause',self.fail):
                    with self.assertRaises(IntegrityError):discovery._history_request({})
                self.assertEqual(opener.open.call_count,1)
                self.assertTrue(stream.closed)

    def test_equal_rules_in_cache_and_network(self):
        raw='[{"id":"📡", "label":"Ёж"}]'.encode()
        self.file.write_bytes(raw)
        self.assertEqual(self.received(raw),util.read_json(self.file,max_bytes=len(raw)))
        self.assertEqual(self.received(br'[{"id":"\ud83d\udce1"}]'),[dict(id='📡')])
        for bad in (b'{"n":1,"n":2}',br'[{"a":{"b":1,"\u0062":2}}]',
                    br'[{"n":"\ud800"}]',b'{"n":1e777}',b'[NaN]',b'[-Infinity]',
                    b'[null,',b'\xff',b'['*2000+b']'*2000):
            self.file.write_bytes(bad)
            for source in ('file','response'):
                with self.subTest(bad=bad[:38],source=source):
                    with self.assertRaises(DynamicError) as err:
                        if source=='file':
                            util.read_json(self.file)
                        else:
                            self.received(bad)
                    self.assertNotIn(self.file.name,str(err.exception))

    def test_bounded_file_keeps_old_bytes_on_interrupted_write(self):
        initial=b'{"version":"27.3"}'
        self.file.write_bytes(initial)
        with self.assertRaises(DynamicError):
            util.read_json(self.file,max_bytes=len(initial)-1)
        for value in (float('nan'),float('inf')):
            with self.subTest(value=value), self.assertRaises(ValueError):
                util.atomic_write_json(self.file,{'data':value})
        self.assertEqual(self.file.read_bytes(),initial)
        self.assertFalse(list(self.file.parent.glob('.tmp-*')))

    def example(self):
        return dict(format=1,device='iPhone18,1',hardware='v53',build='24B156',ios='27.2.1',
                    profiles={'Test.bundle':dict(identifier='com.apple.Test',version='74.1')})

    def load(self,data):
        self.file.write_text(json.dumps(data),encoding='utf-8')
        return index.load_index(self.file)

    def test_reject_ambiguous_target_before_catalog_publication(self):
        data=self.example()
        self.assertEqual(self.load(data),data)
        for key,value in [('format',True),('format',1.0),('build','2'*5000+'A0'),('build','２４B156'),
                          ('ios',True),('ios','27.2.1...'),('hardware',None),('hardware','AP'),
                          ('hardware','v53ap'),('channel',[]),('catalogReview',True),('recheck',1)]:
            with self.subTest(key=key,value=str(value)[:10]),self.assertRaises(DynamicError):
                self.load({**data,key:value})

    def test_check_row_identity_without_coercing_bad_types(self):
        data=self.example()
        clean=data['profiles']['Test.bundle']
        for update in (dict(identifier='com.apple.'),dict(identifier='com.apple.Test\n'),
                       dict(identifier='com.apple.123456789'),dict(version='9'*4500),
                       dict(version='５.１'),dict(version=74.1),dict(version='0.0'),
                       dict(bundle='Different.bundle'),dict(bundle=None),dict(public_name=[])):
            with self.subTest(field=str(update)[:35]),self.assertRaises(DynamicError):
                self.load(dict(data,profiles={'Test.bundle':dict(clean,**update)}))
        for name in ('../Test.bundle','Test.bundle/Other.bundle','._Test.bundle',
                     'x'*300+'.bundle','test.bundle','CON.bundle'):
            with self.subTest(name=name),self.assertRaises(DynamicError):
                self.load(dict(data,profiles={'Test.bundle':clean,name:dict(clean,identifier='com.apple.test')}))
        for version in ('9'*5000,'０.１',1.0,True,None):
            self.assertEqual(index._as_version(version),())

    def test_native_version_requires_unambiguous_identity(self):
        data=self.example()
        identity='com.apple.Test'
        profiles=data['profiles']
        self.assertIsNone(index.native_version(self.load(data),'com.apple.Other'))
        profiles['Another.bundle']=dict(identifier=identity,version='74.1')
        self.assertEqual(index.native_version(self.load(data),identity),'74.1')
        for version in ('74.0','74.2','74.1.0'):
            profiles['Another.bundle']['version']=version
            for keys in (list(profiles),list(reversed(profiles))):
                copy=self.load(dict(data,profiles={k:profiles[k] for k in keys}))
                with self.subTest(v=version,first=keys[0]),self.assertRaises(DynamicError):
                    index.native_version(copy,identity)

    def broken_index(self):
        root=self.file.parent
        self.store=provider.DynamicProvider(index_root=root/'indexes',cache_root=root/'packages',offline=False)
        self.store.index_root.mkdir()
        self.index=self.store.index_root/'iPhone18,1_24B156_v53.json'
        self.index.write_bytes(b'{"truncated"')
        self.args=('iPhone18,1','24B156','V53AP','27.2.1')
        self.fresh=self.enterContext(patch('carrier_cdn.ipsw.fetch_index',return_value=self.example()))
        self.audit=self.enterContext(patch('carrier_cdn.probe.report',
            return_value=dict(state='ready',total=1,verified=1)))

    def test_explicit_repair_keeps_original_and_reuses_result(self):
        import cs_packages
        self.broken_index()
        request=Mock()
        request.stopped.return_value=False
        old=self.index.read_bytes()
        marker=self.store.cache.root/'keep'
        marker.write_bytes(b'old package')
        t=dict(zip(('product','build','hardware','version'),self.args))
        with patch.object(cs_packages.integration,'provider',return_value=self.store), \
             patch.object(cs_packages.core,'device_operation_lock',return_value=nullcontext()), \
             patch.object(cs_packages,'enumerate_rows',return_value={'ready':True}):
            with self.assertRaises(DynamicError):
                cs_packages.catalog(None,t,request,True)
            self.fresh.assert_not_called()
            self.assertTrue(cs_packages.catalog(None,t,request,False)['ready'])
        self.assertEqual(self.store.index_for(*self.args[:3]),self.example())
        self.fresh.assert_called_once()
        backup,=self.index.parent.glob('*.damaged')
        self.assertEqual(backup.read_bytes(),old)
        self.assertEqual(list(self.store.cache.root.iterdir()),[marker])
        self.assertEqual(marker.read_bytes(),b'old package')

    def test_interrupted_repair_and_insufficient_space(self):
        from carrier_cdn.download_retry import firmware_download, ReadStopped
        self.broken_index()
        old=self.index.read_bytes()
        with firmware_download(lambda:True,lambda line:None),self.assertRaises(ReadStopped):
            self.store.repair_index(*self.args)
        self.fresh.assert_not_called()
        with patch.object(util.os,'replace',side_effect=OSError(28,'No space')),self.assertRaises(OSError):
            self.store.repair_index(*self.args)
        self.assertEqual(self.index.read_bytes(),old)
        backup,=self.index.parent.glob('*.damaged')
        backup.write_bytes(b'truncated backup')
        self.store.repair_index(*self.args)
        self.assertEqual(backup.read_bytes(),b'truncated backup')
        self.assertIn(old,[f.read_bytes() for f in self.index.parent.glob('*.damaged')])
        self.assertFalse(list(self.index.parent.glob('.tmp-*')))

    def test_failed_or_racing_repair_never_publishes(self):
        self.broken_index()
        for state in ('invalid','format','pending','unconfirmed'):
            self.audit.return_value=dict(state=state,total=1,verified=0)
            with self.subTest(state=state),self.assertRaises(DynamicError):
                self.store.repair_index(*self.args)
            self.assertEqual(self.index.read_bytes(),b'{"truncated"')
        self.audit.return_value=dict(state='ready',total=1,verified=1)
        def competing_writer(**kwargs):
            self.index.write_bytes(b'other writer')
            return self.example()
        self.fresh.side_effect=competing_writer
        with self.assertRaises(DynamicError):
            self.store.repair_index(*self.args)
        self.assertEqual(self.index.read_bytes(),b'other writer')

    def test_only_damaged_known_format_can_be_repaired(self):
        self.broken_index()
        for data in (self.example(),dict(self.example(),format=2),
                     dict(self.example(),device='iPhone14,2'),dict(self.example(),hardware='v54')):
            util.atomic_write_json(self.index,data)
            prior=self.index.read_bytes()
            with self.assertRaises(DynamicError):
                self.store.repair_index(*self.args)
            self.assertEqual(self.index.read_bytes(),prior)
        self.store.offline=True
        self.index.write_bytes(b'')
        with self.assertRaises(DynamicError):
            self.store.repair_index(*self.args)
        self.fresh.assert_not_called()

    def single_request(self,*,offline=True):
        import gui_backend,carrier_app as core
        from carrier_cdn import integration
        self.broken_index()
        util.atomic_write_json(self.index,self.example())
        self.store.offline=offline
        self.enterContext(patch.object(integration,'_PROVIDER',self.store))
        self.enterContext(patch.object(integration,'_LAST_ERROR',None))
        self.enterContext(patch.object(integration,'enabled',return_value=True))
        self.enterContext(patch.object(core,'load_catalog',return_value={'families':[]}))
        self.enterContext(patch.object(core,'log'))
        self.enterContext(patch.object(core,'_all_profile_sources',return_value=[]))
        engine=gui_backend.Engine(core)
        t=dict(zip(('product','build','hardware','version'),self.args))
        return engine,t

    def test_queued_refresh_uses_disk_only_after_offline_switch(self):
        import cs_packages
        engine,t=self.single_request()
        req=Mock(amount=0)
        req.stopped.return_value=False
        deny=AssertionError('unexpected network in local mode')
        with patch.object(cs_packages.core,'device_operation_lock',return_value=nullcontext()),patch.object(
                cs_packages,'online_check',side_effect=deny),patch.object(self.store,'fetcher',side_effect=deny):
            reply=cs_packages.catalog(engine,t,req,False,details=True)
            self.assertTrue(reply['ready'])
            self.assertEqual(len(reply['rows']),1)
            query=dict(mode='all',keys=[])
            with self.assertRaisesRegex(cs_packages.core.BuildError,'автозагрузка'):
                cs_packages.download(engine,t,dict(query,automatic=True),req)
            with self.assertRaisesRegex(cs_packages.core.BuildError,'сверка с Apple'):
                cs_packages.compare_original(engine,t,dict(key=reply['rows'][0]['key']),req)
            download=cs_packages.download(engine,t,query,req)
            self.assertEqual((download['status'],download['fetched']),('interrupted',0))
            self.assertEqual([i['kind'] for i in download['issues']],['source'])
            self.assertIn('интернет',download['interruption'])
            self.index.unlink()
            self.assertFalse(cs_packages.catalog(engine,t,req,False)['ready'])
            engine._refresh_catalog(t)
            self.assertIn('Автономный режим',engine._catalog_warning)

    def test_phone_view_and_file_inventory_expose_same_signature_restrictions(self):
        import cs_packages
        from carrier_cdn import probe
        engine,t=self.single_request()
        engine.dynamic_rows=self.store.profiles(t)
        view=dict(catalog_ready=True,device=t,lines={},rows=[],
                  cache_summary=dict(total=1,missing=1,cached=0,errors=0),
                  download_only=[(engine.dynamic_rows[0],'Не загружен')])
        request=Mock()
        request.stopped.return_value=False
        for state,names in [('ready',[]),('ready',['Test']),('format',[]),('unconfirmed',[]),('invalid',[])]:
            with self.subTest(state=state,failed=names):
                result=dict(state=state,checked=1,groups=1,matched=0,unverified=names)
                with patch.object(probe,'report',return_value=result),patch.object(
                        self.store,'assess_release',side_effect=AssertionError('unexpected network')):
                    from_phone=cs_packages.device_view(engine,view)
                    files=cs_packages.enumerate_rows(engine,t,request)
                self.assertEqual(from_phone.get('sigcheck'),files['sigcheck'])
                self.assertEqual(files['sigcheck'],result)
                self.assertFalse(from_phone['rows'] or from_phone['downloadOnly'][0]['eligible'])
        with patch.object(self.store,'index_for',return_value={**self.example(),'ios':'27.2'}):
            with self.assertRaises(DynamicError):cs_packages.device_view(engine,view)
        with patch.object(self.store,'index_for',side_effect=AssertionError('no active catalog')):
            passive=cs_packages.device_view(engine,{**view,'catalog_ready':False})
            self.assertFalse(passive.get('sigcheck') or passive.get('downloadOnly'))

    def test_one_directory_per_download_screen(self):
        import cs_packages
        engine,t=self.single_request()
        req=Mock()
        req.stopped.return_value=False
        with patch.object(self.store,'profiles',wraps=self.store.profiles) as visits:
            response=cs_packages.enumerate_rows(engine,t,req,preview=True)
            self.assertEqual(len(response['rows']),1)
            self.assertEqual(response['rows'][0]['state'],'cloud')
            self.assertEqual(visits.call_count,1)
            self.assertFalse(engine.rows or engine.dynamic_rows)
        from carrier_cdn.download_retry import ReadStopped
        with patch.object(self.store,'profiles',side_effect=ReadStopped('cancel')):
            with self.assertRaises(ReadStopped):
                cs_packages.enumerate_rows(engine,t,req)

    def test_current_catalog_cannot_silently_change_selected_bundle(self):
        _,target=self.single_request()
        newer=self.example()
        newer['profiles']['Extra.bundle']=dict(identifier='com.apple.Extra',version='74.1')
        util.atomic_write_json(self.index,newer)
        first,second=self.store.profiles(target)
        self.store.cache=Mock()
        cache=self.store.cache.get
        cache.return_value=self.file
        self.assertEqual(self.store.materialize(first),self.file)
        self.assertEqual(self.store.materialize_virtual(second['path']),self.file)
        cache.reset_mock()
        for field in ('path','key','version','ios','build','origin','marker'):
            copy=dict(first,cdn=dict(first['cdn']))
            if field=='origin':
                copy.update(identifier=second['identifier'],cdn=second['cdn'])
            elif field=='marker':
                del copy['cdn']['index_path']
                copy['identifier']='com.apple.Unknown'
            else:
                copy[field]=second[field] if field in ('path','key') else '1'
            with self.subTest(field=field),self.assertRaises(DynamicError):
                self.store.materialize(copy)
        # A caller holding an obsolete reference still has the old key.
        original=first['path']
        first.update(second)
        with self.assertRaises(DynamicError):
            self.store.materialize_virtual(original)
        self.assertIsNone(self.store.cached_bundle(original))
        cache.assert_not_called()

    def test_device_review_updates_fields_even_without_count_change(self):
        engine,t=self.single_request(offline=False)
        def recheck(catalog):
            newer=self.example()
            newer['catalogReview']=1
            newer['profiles']['Test.bundle']['public_name']='Новое имя'
            util.atomic_write_json(self.index,newer)
            catalog.update(newer)
            self.store.index_for(t['product'],t['build'],t['hardware'])
        with patch.object(self.store,'needs_review',return_value=True), \
             patch.object(self.store,'assess_release',side_effect=recheck), \
             patch.object(engine,'view',return_value={}), \
             patch.object(self.store,'profiles',wraps=self.store.profiles) as paths:
            engine._refresh_catalog(t)
            self.assertEqual(len(engine.rows),1)
            self.assertIn('Новое имя',engine.rows[0]['label'])
            self.assertIs(engine.rows[0],engine.dynamic_rows[0])
            self.assertEqual(paths.call_count,2)
            self.store.offline=True
            engine._refresh_catalog(t)
            self.assertEqual(paths.call_count,3)

    def test_catalog_failure_does_not_retain_a_request_or_private_server_text(self):
        import gc,weakref
        from carrier_cdn import integration
        from carrier_cdn.errors import NetworkError
        engine,t=self.single_request()
        refs=[]
        class BigResponse:
            pass
        def broken(_):
            payload=BigResponse()
            payload.data=bytearray(4<<20)
            refs.append(weakref.ref(payload))
            raise NetworkError('HTTP 429 private-user-name?phone=+70000000123')
        with patch.object(self.store,'profiles',side_effect=broken):
            self.assertEqual(integration.dynamic_profiles({},t),[])
        gc.collect()
        self.assertIsNone(refs[0]())
        failure=integration.last_error()
        self.assertIsNone(failure.__traceback__)
        self.assertIsNone(failure.__context__)
        self.assertNotIn('private',str(failure))
        self.assertNotIn('70000',str(failure))
        self.assertIn('запросов',str(failure))
        integration.reset_provider()
        self.assertIsNone(integration.last_error())

    def test_warning_is_owned_by_the_device_view(self):
        from carrier_cdn import integration
        from carrier_cdn.errors import NetworkError, IntegrityError
        engine,t=self.single_request()
        with patch.object(self.store,'profiles',side_effect=NetworkError('bad zip: private-url')):
            result=engine._refresh_catalog(t)
        self.assertIn('архива',result['warning'])
        self.assertNotIn('private',result['warning'])
        integration.dynamic_profiles({},t)
        self.assertIsNone(integration.last_error())
        self.assertEqual(engine.view()['warning'],result['warning'])
        self.assertEqual(engine._refresh_catalog(t)['warning'],'')
        with patch.object(self.store,'profiles',side_effect=IntegrityError('local-secret')):
            with self.assertRaises(IntegrityError):
                integration.dynamic_profiles({},t)
            self.assertNotIn('secret',str(integration.last_error()))
            self.assertFalse(integration.dynamic_profiles({},None))
            self.assertIsNone(integration.last_error())
        self.assertEqual(engine.view()['warning'],'')

    def test_device_cancel_is_not_a_broken_directory_or_embedded_fallback(self):
        from carrier_cdn.download_retry import ReadStopped
        from carrier_cdn import integration
        engine,t=self.single_request()
        with patch.object(engine.core,'device_operation_lock',return_value=nullcontext()), \
             patch.object(engine.core,'log_overview'), \
             patch.object(engine,'read',return_value=dict(t,udid='SIMULATED')), \
             patch.object(self.store,'profiles',side_effect=ReadStopped('cancel')):
            with self.assertRaises(ReadStopped):
                engine.refresh()
        self.assertIsNone(integration.last_error())
        self.assertFalse(engine.snapshot or engine.rows or engine.dynamic_rows)

    def test_cancel_during_inventory_drops_current_selection_and_workers(self):
        import threading
        from carrier_cdn.download_retry import ReadStopped,firmware_download
        engine,t=self.single_request()
        data=self.example()
        data['profiles']={f'Test{i}.bundle':dict(identifier=f'com.apple.Test{i}',version='74.1')
                          for i in range(150)}
        util.atomic_write_json(self.index,data)
        stop=threading.Event()
        inventory=[]
        normal=engine.cache_status
        def partial(row):
            inventory.append(row)
            if len(inventory)==5:stop.set()
            return normal(row)
        with patch.object(engine,'cache_status',side_effect=partial), \
             firmware_download(stop.is_set,lambda text:None):
            with self.assertRaises(ReadStopped):
                engine._refresh_catalog(t)
        self.assertEqual(len(inventory),5)
        self.assertFalse(engine.snapshot or engine.rows or engine.dynamic_rows)
        self.assertFalse(any(t.name.startswith('CatalogRead') for t in threading.enumerate()))
        # A stopped context cannot cancel the next read.
        self.assertEqual(len(engine._refresh_catalog(t)['rows']),150)

    def legacy_tablet(self):
        area=self.file.parent
        data=self.example()
        data.update(device='iPad17,2',build='24C69',hardware='j818',ios='27.3',
                    catalogReview=1,source_url='https://updates.cdn-apple.com/fixture')
        data['profiles']['Test.bundle']['files']=['carrier.plist','supported_devices.plist']
        path=area/'iPad17,2_24C69_j818.json'
        util.atomic_write_json(path,data)
        store=provider.DynamicProvider(index_root=area,cache_root=area/'files',offline=True)
        target=dict(product='iPad17,2',hardware='J818AP',build='24C69',version='27.3')
        return store,target,path,data

    def test_local_tablet_legacy_catalog_rechecks_only_verified_files(self):
        import plistlib
        store,t,path,data=self.legacy_tablet()
        original=path.read_bytes()
        self.assertFalse(store.needs_review(data,verify_files=True))
        def score():
            return store.profiles(t)[0]['compatibility_score']
        self.assertEqual(score(),index.OTHER_BOARD)
        for hw,expected in [('J818AP',index.COMMON),('J820AP',index.ADVISORY_MISS)]:
            def found(*args,display=None,**kw):
                display['supported_devices.plist']=plistlib.dumps({'SupportedDevicesExactMatch':[hw]})
                return path.parent
            with patch.object(store,'_cached_bundle',side_effect=found):
                self.assertEqual(score(),expected)
        self.assertEqual(score(),index.OTHER_BOARD)
        self.assertEqual(path.read_bytes(),original)
        self.assertNotIn('supported_devices',store.index_for('iPad17,2','24C69','j818')['profiles']['Test.bundle'])

    def test_old_reviewed_catalog_can_receive_hardware_lists_once(self):
        store,t,path,data=self.legacy_tablet()
        store.offline=False
        old=store.index_for('iPad17,2','24C69','j818')
        self.assertTrue(store.needs_review(old,verify_files=True))
        data['profiles']['Test.bundle'].update(supported_devices=['J818AP'])
        def populate(*args,publish=None,**kw):
            self.assertIsNotNone(publish)
            publish(data)
            return {'state':'ready'}
        with patch('carrier_cdn.probe.refresh',side_effect=populate):
            store.assess_release(old)
        self.assertEqual(json.loads(path.read_bytes()),data)
        with patch('carrier_cdn.snapshot.covers',return_value=True):
            self.assertFalse(store.needs_review(old,verify_files=True))
        self.assertEqual(store.profiles(t)[0]['compatibility_score'],index.COMMON)

    def warmed(self):
        area=self.file.parent
        engine=provider.DynamicProvider(index_root=area,cache_root=area/'files',offline=True)
        first=self.example()
        def display(n):
            build='24C'+str(10+n)
            path=area/f'iPhone18,1_{build}_v53.json'
            if not path.exists():
                util.atomic_write_json(path,dict(first,build=build))
            return engine.profiles(dict(product=first['device'],hardware='V53AP',version=first['ios'],
                                        build=build))[0]
        rows=[display(i) for i in range(13)]
        return engine,display,rows

    def test_catalog_memory_bound_and_recent_hits(self):
        engine,show,rows=self.warmed()
        self.assertLessEqual(len(engine._indexes),4)
        self.assertEqual(engine._indexes.keys(),engine._index_stats.keys())
        self.assertLessEqual(len(engine._rows),4)
        self.assertNotIn(rows[0]['path'],engine._rows)
        hot=engine.index_for('iPhone18,1','24C19','v53')
        show(13)
        self.assertIs(hot,engine.index_for('iPhone18,1','24C19','V53AP'))
        self.assertEqual(show(0),rows[0])

    def test_evicted_row_can_be_read_offline_without_losing_provenance(self):
        engine,show,rows=self.warmed()
        relative=rows[0]['path']
        engine.cache=Mock()
        with patch.object(engine.cache,'get',return_value=self.file) as cache:
            with engine.display_snapshot():
                self.assertEqual(engine.cached_bundle(relative),self.file)
                self.assertEqual(engine.cached_bundle(relative),self.file)
            self.assertEqual(cache.call_count,1)
            self.assertEqual(cache.call_args.args,
                             ('iPhone18,1','24C10','74.1','Test.bundle','com.apple.Test'))
        for i in range(5,12):
            show(i)
        with patch.object(engine,'materialize',side_effect=lambda r:r):
            self.assertEqual(engine.materialize_virtual(relative)['cdn'],rows[0]['cdn'])
        for i in range(5,12):
            show(i)
        (self.file.parent/'iPhone18,1_24C10_v53.json').unlink()
        with patch.object(engine.cache,'get',side_effect=AssertionError):
            self.assertIsNone(engine.cached_bundle(relative))
            with self.assertRaises(DynamicError):
                engine.materialize_virtual(relative)
            for name in ('not-cdn','cdn/../../x/y/Test.bundle','cdn/'+'a/'*64):
                self.assertIsNone(engine.cached_bundle(name))

    def test_warm_index_rechecks_even_preserved_timestamps(self):
        engine,show,rows=self.warmed()
        args=('iPhone18,1','24C22','v53')
        path=self.file.parent/'iPhone18,1_24C22_v53.json'
        row=rows[-1]['path']
        self.assertIn(row,engine._rows)
        stat=path.stat()
        raw=path.read_bytes()
        self.assertEqual(raw.count(b'74.1'),1)
        path.write_bytes(raw.replace(b'74.1',b'74.9'))
        os.utime(path,ns=(stat.st_atime_ns,stat.st_mtime_ns))
        recovered=engine.index_for(*args)
        self.assertEqual(recovered['profiles']['Test.bundle']['version'],'74.9')
        self.assertNotIn(row,engine._rows)
        with self.assertRaises(DynamicError):
            engine.materialize_virtual(row)
        self.assertIs(recovered, engine.index_for(*args))

    def test_warm_index_expires_on_unsafe_path(self):
        engine,show,rows=self.warmed()
        path=self.file.parent/'iPhone18,1_24C22_v53.json'
        try:
            os.link(path,path.with_suffix('.copy'))
        except OSError:
            self.skipTest('Filesystem has no hard link support')
        with self.assertRaises(DynamicError):
            engine.index_for('iPhone18,1','24C22','V53AP')
        self.assertNotIn(rows[-1]['path'],engine._rows)
        self.assertNotIn(('iPhone18,1','24C22','v53'),engine._indexes)

    def test_metadata_alias_is_not_a_private_cache_file(self):
        self.file.write_bytes(b'{}')
        try:
            os.link(self.file,self.file.with_suffix('.copy'))
        except OSError:
            self.skipTest('Filesystem has no hard link support')
        with self.assertRaises(DynamicError):
            util.read_json(self.file)


if __name__=='__main__':
    unittest.main()
