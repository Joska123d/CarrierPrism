"""Isolated test network for *unlisted* future builds. No Apple or device writes.

Fixtures use transient test-only signing identities and artificial payloads.
Neither trust changes nor QA code are shipped in the portable application.
"""
from pathlib import Path
from unittest.mock import patch, Mock
from types import SimpleNamespace
import contextlib
import hashlib
import json
import os
import plistlib
import re
import sys
import tempfile
import unittest
import uuid
import zipfile

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
from cryptography.hazmat.primitives import hashes,serialization
from cryptography.hazmat.primitives.asymmetric import ec,utils
from carrier_cdn import (apple_feed, discovery, origin, originals, probe, reference, catalog_facts,
                         signing_formats as formats, integration, ipsw)
from carrier_cdn.download_retry import ReadStopped
from carrier_cdn.errors import DynamicError, IntegrityError, SignatureError
from carrier_cdn.provider import DynamicProvider
from carrier_cdn.cache import validate_bundle
from carrier_cdn.util import atomic_write_json,board_component
from tools import build_selector_ipcc as checks
import cs_packages
import cs_releases
import cs_operations

PHONES={'iPhone18,1':'V53AP','iPad13,2':'J308AP','iPhone17,2':'D94AP'}
TEST_BUILD='25A123'
PUBLIC='28.0'
TARGETS=tuple(PHONES)[:2]


def url(device,build=TEST_BUILD,version=PUBLIC):
    # The fixture URLs are never opened. No network access is permitted.
    return (f'https://updates.cdn-apple.com/2027FallFCS/{uuid.uuid5(uuid.NAMESPACE_DNS,device)}/'
            f'{device}_{version}_{build}_Restore.ipsw')


def directory(device,version=PUBLIC,build=TEST_BUILD):
    return dict(osStr='iPadOS' if device.startswith('iPad') else 'iOS',build=build,
                version=version,released='2021-08-03',
                sources=[dict(type='ipsw',deviceMap=[device],links=[dict(url=url(device,build,version))])])


def _deny(*a,**kw):
    raise AssertionError('The future release lab may not open USB or network')


def request():
    return SimpleNamespace(stopped=lambda:False,log=Mock(),meter=Mock(),received=Mock(),
                           amount=0,item=Mock(),send=Mock())


class Sample:
    """A closed test fixture. It accepts no input files."""
    def __init__(self,product,token,layout):
        self.product=product
        self.board=board_component(PHONES[product])
        self.data={}
        self.remote=SimpleNamespace(url=url(product))
        self.manifest=dict(device=product,hardware=self.board)
        for num,bundle in enumerate(reference._CONTROLS):
            group=self.board.upper()
            info=dict(CFBundleIdentifier='com.apple.'+bundle[:-7],CFBundleVersion='85.1')
            fake=plistlib.dumps({layout.field:b'\x01'*(96 if layout.bits==384 else 132)})
            if layout.encoding=='DER' and layout!=formats.STANDARD:
                n=2**(layout.bits-3)
                fake=plistlib.dumps({layout.field:utils.encode_dss_signature(n,n)})
            files={
                'Info.plist':plistlib.dumps(info),
                'carrier.plist':plistlib.dumps({'SyntheticOnly':str(num)}),
                'carrier.loctable':b'Test display resource',
                f'overrides_{group}.plist':plistlib.dumps({'TEST PLAN':product}),
                'signatures/common.plist':fake,
                f'signatures/overrides_{group}.plist':fake
            }
            algo=hashes.SHA384() if layout.bits==384 else hashes.SHA512()
            for field,sig,d in checks.signature_material(files,layout=layout):
                signed=token.sign(d,ec.ECDSA(utils.Prehashed(algo)))
                if layout.encoding=='P1363':
                    signed=b''.join(n.to_bytes((layout.bits+7)//8,'big') for n in utils.decode_dss_signature(signed))
                key='common' if field=='common' else 'overrides_'+field
                files['signatures/'+key+'.plist']=plistlib.dumps({layout.field:signed})
            self.data[bundle]=files

    def index(self):
        return dict(format=1,device=self.product,hardware=self.board,build=TEST_BUILD,ios=PUBLIC,
                    source_url=self.remote.url,profiles={name:dict(identifier='com.apple.'+name[:-7],
                      version='85.1',name=name[:-7],bundle=name,files=list(files))
                      for name,files in self.data.items()})

    def reference_files(self,name):
        return dict(self.data[name])

    def extract_bundle(self,name,destination):
        files=self.data[name]
        for path,body in files.items():
            dest=destination/path
            dest.parent.mkdir(parents=True,exist_ok=True)
            dest.write_bytes(body)
        origin.witness(self.product,TEST_BUILD,self.board,name,files)
        return destination


class Future(unittest.TestCase):
    def setUp(self):
        area=tempfile.TemporaryDirectory()
        self.addCleanup(area.cleanup)
        self.root=Path(area.name)
        self.enterContext(patch.object(sys,'_carrier_home',str(self.root),create=True))
        self.enterContext(patch.dict(os.environ,{
            'CARRIER_CDN_OFFLINE':'0','CARRIER_CDN_METADATA_ROOT':str(self.root/'meta'),
            'CARRIER_CDN_INDEX_ROOT':str(self.root/'indexes'),'CARRIER_CDN_CACHE_ROOT':str(self.root/'cache')}))
        self.enterContext(patch('urllib.request.OpenerDirector.open',side_effect=_deny))
        self.enterContext(patch('socket.create_connection',side_effect=_deny))
        self.enterContext(patch.object(cs_operations,'read_usb_ids',_deny))
        self.enterContext(patch.object(probe,'_version_hint',return_value=''))
        self.enterContext(patch.object(reference,'_sessions',{}))
        self.enterContext(patch.object(reference,'_witnesses',{}))
        self.enterContext(patch.object(origin,'_expected',origin._SessionReferences()))
        from collections import OrderedDict
        self.enterContext(patch.object(catalog_facts,'_views',OrderedDict()))
        self.enterContext(patch.object(probe,'_reports',{}))
        self.p=DynamicProvider()
        self.enterContext(patch.object(integration,'_PROVIDER',self.p))
        self.rows=list(map(directory,PHONES))
        self.discovery=discovery.Discovery()
        atomic_write_json(self.discovery.index_path,self.rows)
        self.enterContext(patch.object(cs_operations.core,'load_catalog',return_value={'families':[], 'profiles':[]}))
        self.enterContext(patch.object(cs_operations.core,'_all_profile_sources',return_value=[]))
        self.engine=cs_operations.Engine()
        self.engine.device_models=lambda:list(PHONES.items())
        self.workspace=cs_operations.Workspace(True,self.engine)
        self.req=request()

    def fixture(self,layout=formats.STANDARD):
        curve=ec.SECP384R1() if layout.bits==384 else ec.SECP521R1()
        ephemeral=ec.generate_private_key(curve)
        self.public=ephemeral.public_key().public_bytes(serialization.Encoding.X962,
                                                      serialization.PublicFormat.UncompressedPoint)
        self.images={m:Sample(m,ephemeral,layout) for m in PHONES}
        self.calls=[]
        @contextlib.contextmanager
        def image(path,device,hw,build,version):
            self.assertEqual((path,hw.upper().removesuffix('AP'),build,version),
                             (url(device),PHONES[device][:-2],TEST_BUILD,PUBLIC))
            self.calls.append(device)
            sample=self.images[device]
            yield sample,sample.remote
        self.enterContext(patch.object(ipsw,'open_image',image))
        # Isolate only the network boundary. Production still validates the
        # exact product, URL, peer independence, signature groups and bytes.
        @contextlib.contextmanager
        def tls():
            yield dict(connections=1)
        self.enterContext(patch.object(reference,'reference_session',tls))

    def target(self,device):
        return dict(product=device,hardware=PHONES[device],version=PUBLIC,build=TEST_BUILD)

    def workflow(self,layout,expected):
        self.fixture(layout)
        engine=self.engine
        live={m:dict(version=PUBLIC,build=TEST_BUILD,url=url(m)) for m in PHONES}
        self.enterContext(patch.object(apple_feed,'_fetch',return_value=live))
        self.enterContext(patch.object(discovery,'request_json',return_value=(self.rows,{})))
        built=json.loads((ROOT/'app/Assets/Builds.json').read_bytes())
        for dev in TARGETS:
            with self.subTest(model=dev):
                self.assertNotIn(TEST_BUILD,[v['build'] for v in built[dev]])
                old=dict(product=dev,hardware=PHONES[dev],build='24C69',version='27.3')
                news=self.workspace.execute('news',dict(product=dev,baseline=old,force=True,allModels=True),self.req)
                self.assertTrue(news['fresh'] and news['newer'])
                self.assertEqual(news['latest']['build'],TEST_BUILD)
                self.assertTrue(all(any(v['build']==TEST_BUILD for v in news['versionLists'][m]) for m in PHONES))
                t=self.target(dev)
                diff=self.workspace.execute('changes',dict(target=t,baseline=old,autoPackages=True,
                              favorites=['ATT_US','not-a-carrier','ATT_US']),self.req)
                report=diff['sigcheck']
                self.assertEqual(report['state'],expected,report)
                self.assertEqual((report['checked'],report['groups'],report['matched']),(3,6,3))
                self.assertEqual((report['total'],report['verified'],report['allGroups']),(3,3,6))
                self.assertFalse(diff['archiveKeys'])
                self.assertEqual(report['analysis']['key'],hashlib.sha256(self.public).hexdigest())
                self.assertEqual(report['analysis']['layout'],layout.label)
                self.assertIn('Ключ изменился',report['analysis']['comparison'])
                self.assertEqual(len(diff['autoKeys']),1)
                preview_row=next(r for r in self.p.profiles(t) if r['identifier']=='com.apple.ATT_US')
                preview=cs_packages.display(preview_row,'Не загружен')
                self.assertTrue(preview['previewFacts'])
                self.assertEqual(preview['state'],'cloud')
                self.assertFalse(preview['original'])
                self.assertEqual(len(preview['features']),31)
                self.assertEqual(preview['deviceEvidence'],dict(list='none',scope='board',conditions=False,exact=False))
                self.assertIsNone(cs_packages.display(preview_row,'Ошибка проверки')['deviceEvidence'])
                self.assertIsNone(cs_packages.display(dict(preview_row,version='0.1'),'Не загружен')['deviceEvidence'])
                self.assertIsNone(self.p.cached_bundle(preview_row['path']))
                self.assertFalse(cs_packages.display(preview_row,'Ошибка проверки')['previewFacts'])
                self.assertIsNone(catalog_facts.get(dict(preview_row,version='0.1')))
                self.assertIsNone(catalog_facts.get(dict(preview_row,cdn=dict(preview_row['cdn'],hardware='X9AP'))))
                result=self.workspace.execute('download',dict(target=t,mode='selection',keys=diff['autoKeys']),self.req)
                self.assertEqual(result['status'],'verified',result.get('issues'))
                self.assertEqual(result['fetched'],1)
                self.assertTrue(result['items'][0]['original'])
                self.assertFalse(result['items'][0]['previewFacts'])
                self.assertEqual(preview['features'],result['items'][0]['features'])
                self.assertEqual(preview['deviceEvidence'],result['items'][0]['deviceEvidence'])
                self.assertEqual(result['items'][0]['name'],'ATT_US')
                check=self.workspace.execute('compare_original',dict(target=t,key=diff['autoKeys'][0]),self.req)
                self.assertTrue(check['same'] and check['signed'])
                self.assertEqual(check['count'],6)
                self.assertEqual(check['target'],{k:t[k] for k in ('product','hardware','version','build')})
                self.assertEqual(check['key'],diff['autoKeys'][0])
                self.assertRegex(check['fingerprint'],r'\A[0-9a-f]{64}\Z')
                row=next(r for r in self.p.profiles(t) if r['identifier']=='com.apple.ATT_US')
                path=self.p.materialize(row,offline=True)
                # Identical files are insufficient if the cache record was
                # truncated after download. A comparison must never repair it.
                state=path.parent/'metadata.json'
                saved=state.read_bytes()
                state.write_bytes(saved[:len(saved)//2])
                partial=self.workspace.execute('compare_original',dict(target=t,key=diff['autoKeys'][0]),self.req)
                self.assertTrue(partial['same'] and partial['signed'])
                self.assertEqual(state.read_bytes(),saved[:len(saved)//2])
                self.assertIn('item',partial)
                self.assertIsNone(partial['item'])
                state.write_bytes(saved)
                repaired=self.workspace.execute('compare_original',dict(target=t,key=diff['autoKeys'][0]),self.req)
                self.assertEqual(repaired['item'],check['item'])
                self.assertEqual(repaired['item']['features'],result['items'][0]['features'])
                self.assertEqual(repaired['item']['key'],diff['autoKeys'][0])
                self.assertTrue(repaired['item']['original'])
                self.assertEqual(repaired['item']['state'],'saved')
                self.assertEqual(state.read_bytes(),saved)
                info=path/'carrier.loctable'
                from cs_releases import _suggest
                latest=self.p.index_for(t['product'],t['build'],t['hardware'])
                self.assertEqual(_suggest(self.p,None,latest,['ATT_US']),([],False))
                info.write_bytes(b'changed unsigned content')
                # A nonempty .entry directory is not evidence that the cached
                # package still passes validation. A repair must use the full
                # normal download path and must never mutate at suggestion time.
                self.assertEqual(_suggest(self.p,None,latest,['ATT_US']),(diff['autoKeys'],False))
                self.assertEqual(info.read_bytes(),b'changed unsigned content')
                check=self.workspace.execute('compare_original',dict(target=t,key=diff['autoKeys'][0]),self.req)
                self.assertFalse(check['same'])
                self.assertEqual(check['changed'],1)
                self.assertIsNone(check['item'])
                self.assertEqual(check['target']['build'],t['build'])
                self.assertEqual(check['key'],diff['autoKeys'][0])
                # Rewriting a local entry's file hashes cannot restore trust.
                meta=path.parent/'metadata.json'
                record=json.loads(meta.read_bytes())
                record['files'][info.name]=hashlib.sha256(info.read_bytes()).hexdigest()
                atomic_write_json(meta,record)
                with self.assertRaises(IntegrityError):
                    self.p.materialize(row,offline=True)
                self.assertEqual(info.read_bytes(),b'changed unsigned content')
                self.assertEqual(set(self.calls),set(PHONES))
                self.assertEqual(len(self.workspace.devices),0)
                self.calls.clear()

    def _old_index(self,device,*,wrong=False):
        data=self.images[device].index()
        data['profiles'].pop('Verizon_LTE_US.bundle')
        if wrong:
            # Syntactically valid but does not match the Apple response.
            data['profiles']['ATT_US.bundle']['version']='85.0'
        target=self.p.index_root/f'{device}_{TEST_BUILD}_{data["hardware"]}.json'
        target.parent.mkdir(exist_ok=True,parents=True)
        atomic_write_json(target,data)
        return self.p.index_for(device,TEST_BUILD,PHONES[device]),target

    def test_pair_of_releases_is_directional_and_never_queues_packages(self):
        self.fixture()
        for dev in TARGETS:
            now=self.target(dev)
            before=dict(now,version='27.3',build='24C69')
            earlier=dict(self.images[dev].index(),build=before['build'],ios=before['version'],
                         source_url=url(dev,before['build'],before['version']))
            earlier['profiles'].pop('Verizon_LTE_US.bundle')
            earlier['profiles']['ATT_US.bundle']['version']='85.0'
            path=self.p.index_root/f'{dev}_24C69_{earlier["hardware"]}.json'
            with patch.object(ipsw,'fetch_index',return_value=earlier) as fetch, \
                    patch.object(self.p,'assess_release',side_effect=_deny),patch.object(cs_releases,'_suggest',side_effect=_deny):
                atomic_write_json(path.with_name(path.name.replace('24C69',TEST_BUILD)),self.images[dev].index())
                result=self.workspace.execute('changes',dict(target=now,baseline=before,history=True,autoPackages=True),self.req)
                self.assertEqual(fetch.call_count,1)
                self.assertEqual((result['previous'],result['total']),(2,3))
                self.assertEqual([x['state'] for x in result['items']],['newer','added'])
                self.assertFalse(result.get('autoKeys') or result.get('archiveKeys') or result.get('sigcheck'))
                reverse=self.workspace.execute('changes',dict(target=before,baseline=now,history=True),self.req)
                self.assertEqual([x['state'] for x in reverse['items']],['changed','absent'])
                self.assertEqual(fetch.call_count,1)
                self.assertFalse(self.workspace.devices)
                self.assertTrue(path.is_file())

    def test_offline_changes_never_queue_a_profile_or_an_archive(self):
        self.fixture()
        dev=TARGETS[0]
        data,_=self._old_index(dev)
        query=dict(target=self.target(dev),force=True,autoPackages=True,favorites=['ATT_US'])
        for state in ('ready','format'):
            evidence=dict(state=state,total=len(data['profiles']))
            with self.subTest(state=state),patch.object(self.p,'offline',True),patch.object(
                    self.p,'assess_release',return_value=evidence),patch.object(cs_releases,'_suggest',side_effect=_deny),patch.object(
                    ipsw,'fetch_index',side_effect=_deny):
                result=self.workspace.execute('changes',query,self.req)
                self.assertEqual(result['total'],len(data['profiles']))
                self.assertFalse(result['autoKeys'] or result['archiveKeys'])

    def test_history_does_not_degrade_to_an_incomplete_or_unrelated_comparison(self):
        dev=TARGETS[0]
        self.fixture()
        now=self.target(dev)
        old=dict(now,version='27.3',build='24C69')
        with patch.object(self.p,'assess_release',side_effect=_deny),patch.object(ipsw,'fetch_index',side_effect=_deny):
            for other in (None,now,self.target(TARGETS[1])):
                with self.assertRaises(cs_packages.core.BuildError):
                    self.workspace.execute('changes',dict(target=now,baseline=other,history=True),self.req)
            self._old_index(dev)
            with patch.object(self.p,'offline',True),self.assertRaisesRegex(cs_packages.core.BuildError,"27.3"):
                self.workspace.execute('changes',dict(target=now,baseline=old,history=True),self.req)
            path=self.p.index_root/f'{dev}_24C69_{self.images[dev].board}.json'
            earlier=dict(self.images[dev].index(),build=old['build'],ios=old['version'])
            atomic_write_json(path,earlier)
            compare=cs_releases.compare
            def replace(*a):
                result=compare(*a)
                atomic_write_json(path,earlier)
                return result
            with patch.object(cs_releases,'compare',replace),self.assertRaisesRegex(cs_packages.core.BuildError,"изменился"):
                self.workspace.execute('changes',dict(target=now,baseline=old,history=True),self.req)
            self.req.stopped=lambda:True
            with self.assertRaises(ReadStopped):
                self.workspace.execute('changes',dict(target=now,baseline=old,history=True),self.req)

    def test_auto_favorites_use_unique_case_insensitive_names_on_both_platforms(self):
        import storage_safety as st
        self.fixture()
        for dev in (TARGETS[0],next(p for p in TARGETS if p.startswith('iPad'))):
            with self.subTest(model=dev):
                latest=self.images[dev].index()
                def choose(*names):
                    return cs_releases._suggest(self.p,None,latest,list(names))
                expected=choose('ATT_US')
                self.assertEqual(len(expected[0]),1)
                self.assertEqual(choose('att_us','Att_us'),expected)
                self.assertEqual(choose(' ATT_US','АТТ_US'),([],False))
                other=choose('Verizon_LTE_US')
                clone=dict(latest['profiles']['ATT_US.bundle'],identifier='com.apple.att_US',
                           name='Alias',bundle='Alias.bundle')
                latest['profiles']['Alias.bundle']=clone
                self.assertEqual(choose('ATT_US','Verizon_lte_US'),other)
                del latest['profiles']['Alias.bundle']
                st.remember_manual(self.p.cache.root,[self.p.cache.root/dev/TEST_BUILD/
                    self.images[dev].board/'85.1'/'ATT_US.bundle.entry'])
                self.assertEqual(choose('att_us','ATT_US'),([],False))

    def test_cancel_during_autoselection_never_becomes_a_download(self):
        from carrier_cdn.download_retry import firmware_download
        self.fixture()
        for dev in TARGETS:
            latest=self.images[dev].index()
            for code in (TEST_BUILD,"24C69"):
                row=self.p.cache.root/dev/code/self.images[dev].board/'85.1'/'ATT_US.bundle.entry'
                row.mkdir(parents=True,exist_ok=True)
            older=dict(latest,build="24C69")
            for previous,stars in ((older,[]),(None,["ATT_US"])):
                with self.subTest(model=dev,cache="prior" if previous else "current"):
                    with patch.object(self.p.cache,"get",side_effect=ReadStopped("stopped")) as read:
                        with self.assertRaises(ReadStopped):
                            cs_releases._suggest(self.p,previous,latest,stars)
                        self.assertEqual(read.call_count,1)
                    stopped=[]
                    def finish(*args,**kw):
                        stopped.append(True)
                        raise ValueError("unfinished")
                    with firmware_download(lambda:bool(stopped),lambda text:None),\
                         patch.object(self.p.cache,"get",side_effect=finish):
                        with self.assertRaises(ReadStopped):
                            cs_releases._suggest(self.p,previous,latest,stars)
            with firmware_download(lambda:True,lambda text:None),patch.object(Path,"is_dir") as touched:
                with self.assertRaises(ReadStopped):
                    cs_releases._suggest(self.p,older,latest,[])
                touched.assert_not_called()
            with patch.object(self.p.cache,"get",side_effect=ValueError("unfinished")):
                self.assertEqual(len(cs_releases._suggest(self.p,None,latest,["ATT_US"])[0]),1)

    def test_automatic_routes_never_fall_back_to_manual_or_entire_catalog(self):
        requests=cs_operations.Workspace(False,self.engine)
        target=self.target(TARGETS[0])
        key="0"*32
        for op in ("download","originals"):
            with patch.object(cs_operations if op=="download" else cs_packages,op,return_value=None) as save:
                base=dict(target=target,keys=[key])
                if op=="download":
                    base["mode"]="selection"
                for bad in [dict(base,automatic=value) for value in (0,1,"true",None,{},[])] + [
                    dict(base,autoPackages=True),dict(base,automatic=True,mode="all",keys=[]),
                    dict(base,automatic=True,keys=[f"{n:032x}" for n in range(13)]),
                    dict(base,automatic=True,keys=[key,key])]:
                    with self.subTest(operation=op,arguments=bad):
                        with self.assertRaises(cs_packages.core.BuildError):
                            self.workspace.execute(op,bad,self.req)
                with self.assertRaises(cs_packages.core.BuildError):
                    requests.execute(op,dict(base,automatic=True),self.req)
                save.assert_not_called()
                for w,params in ((requests,base),(self.workspace,dict(base,automatic=True)),
                                 (self.workspace,dict(base,automatic=False))):
                    w.execute(op,params,self.req)
                self.assertEqual(save.call_count,3)

    def test_removed_favorite_stays_manual_across_sessions(self):
        import storage_safety as st
        self.fixture()
        dev=TARGETS[0]
        t=self.target(dev)
        latest=self.images[dev].index()
        keys,_=cs_releases._suggest(self.p,None,latest,['ATT_US'])
        self.assertEqual(len(keys),1)
        target=self.p.cache.root/dev/TEST_BUILD/self.images[dev].board/'85.1'/'ATT_US.bundle.entry'
        st.remember_manual(self.p.cache.root,[target])
        second=DynamicProvider()
        self.assertEqual(cs_releases._suggest(second,None,latest,['ATT_US']),([],False))
        self.assertEqual(len(cs_releases._suggest(second,None,latest,['ATT_US','Verizon_LTE_US'])[0]),1)
        self.assertEqual(len(cs_releases._suggest(second,None,dict(latest,build='25A124'),['ATT_US'])[0]),1)
        other=self.images[TARGETS[1]].index()
        self.assertEqual(len(cs_releases._suggest(second,None,other,['ATT_US'])[0]),1)
        self._old_index(dev)
        with patch.object(cs_packages,'online_check'),self.assertRaisesRegex(cs_packages.core.BuildError,'автозагрузки'):
            self.workspace.execute('download',dict(target=t,keys=keys,mode='selection',automatic=True),self.req)
        path=self.p.cache.root/'metadata'/'manual-only.json'
        path.write_bytes(b'owner')
        with patch.object(self.p,'assess_release',return_value=dict(state='ready')):
            d=self.workspace.execute('changes',dict(target=t,autoPackages=True,favorites=['ATT_US']),self.req)
            self.assertTrue(d['manualOnly'])
            self.assertFalse(d['archiveKeys'] or d['autoKeys'])
            self.assertGreater(d['total'],0)
        cs_packages._confirm_automatic(second,{},[])
        self.assertEqual(path.read_bytes(),b'owner')

    def test_session_report_does_not_alias_the_callers_outcome_or_another_view(self):
        image=object()
        data=dict(device='iPhone18,1',hardware='v53',build='99Z100',ios='99.0',profiles={})
        value=dict(state='invalid',unverified=['Example'],unverifiedBundles=['Example.bundle'],
                   analysis=dict(fields='original'))
        with patch.object(probe,'_probe',return_value=value):
            status=probe.assess(image,data)
        status['unverifiedBundles'].clear()
        first=probe.report(data)
        first['analysis']['fields']='changed by UI'
        first['unverified'].append('other')
        self.assertEqual(probe.refresh(data,offline=True),dict(state='invalid',unverified=['Example'],
            unverifiedBundles=['Example.bundle'],analysis=dict(fields='original')))

    def test_many_partial_reviews_remain_bounded_and_keep_the_recent_selection(self):
        def book(num):
            return dict(device='iPhone18,1',hardware='v53',build=f'99Z{num}',ios='99.0',profiles={})
        with patch.object(probe,'_probe',return_value=dict(state='invalid',unverified=['Sample']*681)):
            probe.assess(object(),book(100))
            for idx in range(101,301):
                probe.assess(object(),book(idx))
                self.assertEqual(probe.report(book(100))['state'],'invalid')
        self.assertLessEqual(len(probe._reports),16)
        self.assertEqual(probe.report(book(101))['state'],'pending')
        self.assertEqual(probe.report(book(300))['state'],'invalid')

    def test_redisplayed_preview_is_owned_and_keeps_popular_board_across_model_changes(self):
        wanted='Example.bundle'
        sample=dict(list='listed',scope='board',exact=True,conditions=False,
                    voiceModes=[dict(rate='13.2',receive='3',band='nb-swb')])
        def place(i):
            proof=bytes([i])*32
            data=dict(device='iPhone18,1',hardware='v53',build=f'99Z{100+i}')
            cdn=dict(data,bundle=wanted,version='1.0')
            facts={wanted:('com.apple.Example','1.0',proof,((('EVS','Есть'),),False,sample))}
            catalog_facts.publish(data,facts)
            return dict(cdn=cdn,path=f"cdn/iPhone18,1/{data['build']}/v53/1.0/{wanted}",
                        identifier='com.apple.Example',version='1.0')
        with patch.object(origin,'expected',side_effect=lambda dev,bld,hw,name:bytes([int(bld[-3:])-100])*32):
            focus=place(1)
            rendered=cs_packages.display(focus,'Не загружен')
            rendered['voiceModes'][0]['receive']='-1'
            view=catalog_facts.get(focus)
            view[2]['list']='unknown'
            self.assertEqual(cs_packages.display(focus,'Не загружен')['voiceModes'][0]['receive'],'3')
            self.assertEqual(catalog_facts.get(focus)[2]['list'],'listed')
            first=place(2)
            for idx in range(3,14):
                place(idx)
                self.assertIsNotNone(catalog_facts.get(focus))
            self.assertIsNone(catalog_facts.get(first))
            self.assertEqual(len(catalog_facts._views),4)
            with patch.object(origin,'expected',return_value=b'X'*32):
                self.assertIsNone(catalog_facts.get(focus))
            def replace(*_):
                catalog_facts.publish(focus['cdn'],{})
                return bytes([1])*32
            with patch.object(origin,'expected',side_effect=replace):
                self.assertIsNone(catalog_facts.get(focus))
            self.assertIsNone(catalog_facts.get(focus))

    def test_optional_details_after_preview_eviction_both_platforms(self):
        self.fixture()
        for device in TARGETS:
            data,path=self._old_index(device)
            self.assertEqual(self.p.assess_release(data)['state'],'rotated')
            key=probe._report_key(data)
            t=probe._reports[key]
            probe._reports[key]=(t[0]-30,t[1])
            catalog_facts._views.clear()
            previous=path.read_bytes()
            self.calls.clear()
            args=dict(target=self.target(device),loadDetails=True)
            local=self.workspace.execute('disk',args,self.req)
            self.assertEqual(self.calls,[])
            self.assertFalse(any(row['previewFacts'] for row in local['rows']))
            self.workspace.execute('catalog',dict(args,loadDetails=False),self.req)
            self.assertEqual(self.calls,[])
            fresh=self.workspace.execute('catalog',args,self.req)
            self.assertGreater(len(self.calls),0)
            self.assertEqual(sum(r['previewFacts'] for r in fresh['rows']),3)
            self.assertTrue(all(r['state']=='cloud' for r in fresh['rows']))
            self.assertEqual(path.read_bytes(),previous)
            self.calls.clear()
            probe._reports[key]=(t[0]-30,t[1])
            self.workspace.execute('catalog',args,self.req)
            self.assertEqual(self.calls,[])

    def test_disk_command_cannot_go_online_or_mix_an_index_replaced_mid_read(self):
        self.fixture()
        for device in TARGETS:
            data,path=self._old_index(device)
            args=dict(target=self.target(device),loadDetails=True)
            current=path.read_bytes()
            get_index=self.p.index_for
            seen=[]
            def drop(*keys):
                result=get_index(*keys)
                seen.append(keys)
                if len(seen)==1:
                    path.unlink()
                return result
            with self.subTest(model=device,phase='missing'),patch.object(self.p,'index_for',drop),\
                 patch.object(ipsw,'fetch_index',side_effect=AssertionError('unexpected network')) as http:
                with self.assertRaisesRegex(DynamicError,'Каталог изменился'):
                    self.workspace.execute('disk',args,self.req)
                http.assert_not_called()
            path.write_bytes(current)
            status=self.engine.cache_status
            called=[]
            def replace_index(row):
                if not called:
                    atomic_write_json(path,self.images[device].index())
                called.append(1)
                return status(row)
            with self.subTest(model=device,phase='replaced'),patch.object(self.engine,'cache_status',replace_index):
                with self.assertRaisesRegex(DynamicError,'Каталог изменился'):
                    self.workspace.execute('disk',args,self.req)
            self.assertTrue(called)
            self.assertFalse(self.p.offline)
            self.assertEqual(len(self.workspace.execute('disk',args,self.req)['rows']),3)

    def test_existing_directory_updated_atomically_both_platforms(self):
        self.fixture()
        for device in TARGETS:
            with self.subTest(model=device):
                data,path=self._old_index(device)
                self.assertTrue(self.p.needs_review(data))
                previous=path.read_bytes()
                off=DynamicProvider(offline=True)
                self.assertFalse(off.needs_review(data))
                self.assertEqual(off.assess_release(data)['state'],'pending')
                self.assertEqual(path.read_bytes(),previous)
                report=self.p.assess_release(data)
                self.assertEqual(report['state'],'rotated',report)
                self.assertEqual(report['verified'],3)
                after=json.loads(path.read_bytes())
                self.assertEqual(after,data)
                self.assertEqual(after['catalogReview'],1)
                self.assertEqual(len(after['profiles']),3)
                self.assertEqual(probe.report(data),report)
                # Replacing a directory with a smaller one cannot inherit its report.
                after['profiles'].pop('Verizon_LTE_US.bundle')
                self.assertEqual(probe.report(after)['state'],'pending')

    def test_legacy_recheck_never_overwrites_conflicting_or_replaced_directories(self):
        self.fixture()
        device=TARGETS[0]
        data,path=self._old_index(device,wrong=True)
        previous=path.read_bytes()
        self.assertEqual(self.p.assess_release(data)['state'],'pending')
        self.assertEqual(path.read_bytes(),previous)
        self.assertFalse(reference._witnesses)
        # Another process changed the catalog while the online check was in flight.
        data,path=self._old_index(device)
        atomic_write_json(path,dict(data,other_version=True))
        previous=path.read_bytes()
        self.assertEqual(self.p.assess_release(data)['state'],'pending')
        self.assertEqual(path.read_bytes(),previous)

    def test_invalid_legacy_version_rejected_before_reconciliation(self):
        self.fixture()
        device=TARGETS[0]
        data,path=self._old_index(device)
        data['profiles']['ATT_US.bundle']['version']='0.0'
        atomic_write_json(path,data)
        previous=path.read_bytes()
        with self.assertRaises(ValueError):
            self.p.index_for(device,TEST_BUILD,PHONES[device])
        self.assertEqual(path.read_bytes(),previous)
        self.assertFalse(reference._witnesses)

    def test_migration_with_network_loss_keeps_existing_files(self):
        self.fixture()
        data,path=self._old_index(TARGETS[0])
        previous=path.read_bytes()
        with patch.object(reference,'_archive',side_effect=TimeoutError()):
            self.assertEqual(self.p.assess_release(data)['state'],'pending')
        self.assertEqual(path.read_bytes(),previous)
        self.assertFalse(reference._witnesses)

    def test_ios_and_ipados_28_new_key(self):
        self.workflow(formats.STANDARD,'rotated')

    def test_new_field_and_encoding(self):
        self.workflow(formats.Layout('CBSignature4','P1363',384),'adapted')

    def test_different_algorithm_and_field(self):
        self.workflow(formats.Layout('CBSignature8','DER',521),'adapted')

    def test_preview_picks_only_the_matching_board(self):
        files={'carrier.plist':plistlib.dumps({'Show5GSwitch':False,'GlobalMVNO':True}),
               'overrides_V53_V54.plist':plistlib.dumps({'Show5GSwitch':True})}
        settings,flag=catalog_facts.summarize(files,'V53AP')
        self.assertEqual(dict(settings)['Выбор 5G в меню'],'Включено')
        self.assertIs(flag,True)
        settings,_=catalog_facts.summarize(files,'D94AP')
        self.assertEqual(dict(settings)['Выбор 5G в меню'],'Выключено')

    def test_denies_ambiguous_envelopes(self):
        for d in ({'CBSignature4':b'x'*96,'CBSignature5':b'y'*96},
                  {'CBSignature6':b'plain text'}, {'unknown-key':bytes(96)},{}):
            self.assertIsNone(formats.detect(d))
        self.assertEqual(formats.detect({'CBSignature3':b'bad','CBSignature4':b'x'*96}),formats.STANDARD)

    def test_missing_peer_or_mixed_controls_no_authorization(self):
        self.fixture()
        dev=TARGETS[0];data=self.images[dev].index()
        third=self.images['iPhone17,2']
        third.data[reference._CONTROLS[0]]['carrier.plist']=plistlib.dumps({'SyntheticOnly':'Changed'})
        result=probe.assess(self.images[dev],data)
        self.assertFalse(reference._witnesses)
        self.assertEqual(result['state'],'unconfirmed')
        probe._reports.clear()
        with patch.object(reference,'_PEERS',((TARGETS[1],PHONES[TARGETS[1]]),)):
            self.assertEqual(probe.assess(self.images[dev],data)['state'],'unconfirmed')
        self.assertFalse(reference._witnesses)
        self.assertFalse(reference._sessions)

    def test_tampering_with_override_cannot_publish_partial_witnesses(self):
        self.fixture()
        dev=TARGETS[1]
        entry=self.images[dev].data[reference._CONTROLS[-1]]
        entry['overrides_J308.plist']=plistlib.dumps({'TEST PLAN':'different'})
        result=probe.assess(self.images[dev],self.images[dev].index())
        self.assertFalse(reference._witnesses)
        self.assertFalse(reference._sessions)
        self.assertNotIn(result['state'],('ready','rotated','adapted'))

    def test_disk_report_never_grants_trust(self):
        self.fixture()
        dev=TARGETS[0]
        data=self.images[dev].index()
        self.assertEqual(probe.assess(self.images[dev],data)['state'],'rotated')
        f=self.images[dev].reference_files(reference._CONTROLS[0])
        self.assertTrue(checks.verify_apple_signatures(f))
        reference._sessions.clear()
        reference._witnesses.clear()
        probe._reports.clear()
        data['key']=self.public.hex()
        data['sigcheck']=dict(state='rotated',key=self.public.hex())
        self.assertEqual(probe.refresh(data,offline=True)['state'],'pending')
        with self.assertRaises(checks.UnrecognizedSigner):
            checks.verify_apple_signatures(f)

    def test_new_unknown_protocol_kept_only_as_inert_archive(self):
        self.fixture()
        dev=TARGETS[1]
        image=self.images[dev]
        names=list(image.data)
        for f in image.data.values():
            for n in list(f):
                if n.startswith('signatures/'):
                    f[n]=plistlib.dumps({'CBSignature17':b'Unknown Algorithm '*40})
        data=image.index()
        summary=probe.assess(image,data)
        self.assertEqual(summary['state'],'format')
        self.assertFalse(reference._witnesses)
        self.assertEqual(summary['analysis']['fields'],'CBSignature17')
        self.assertEqual(summary['analysis']['key'],'')
        self.assertFalse(self.calls)
        report=originals.save(data,names,Mock())
        self.assertEqual(self.calls,[dev,dev])
        with zipfile.ZipFile(self.root/'Originals'/report['filename']) as archive:
            status=json.loads(archive.read('Verification.json'))
            self.assertFalse(status['signatureVerified'] or status['installable'])
            self.assertEqual(len(status['contents']),18)
            self.assertFalse(any(n.startswith('Payload/') for n in archive.namelist()))
        self.assertFalse(list(self.root.rglob('*.entry')))
        with self.assertRaises(checks.SignatureFormatError):
            checks.verify_apple_signatures(image.data[names[0]])
        # A second inconsistent read must leave no extra ZIP or temporary file.
        original=image.reference_files
        def swapped(name):
            files=original(name)
            if len(self.calls)>=4:
                files['carrier.loctable']=b'not original'
            return files
        with patch.object(image,'reference_files',side_effect=swapped):
            with self.assertRaises(IntegrityError):
                originals.save(data,names,Mock())
        self.assertEqual(len(list((self.root/'Originals').iterdir())),1)
        self.assertFalse(reference._witnesses)

    def test_malformed_directory_cannot_replace_cache(self):
        before=self.discovery.index_path.read_bytes()
        for bad in ([{}],None,[dict(directory(TARGETS[0]),sources=[])],
                    [directory(TARGETS[1],version='27.4',build='not-a-build')]):
            with patch.object(discovery,'request_json',return_value=(bad,{})):
                self.assertEqual(self.discovery.load(),self.rows)
                self.assertFalse(self.discovery.checked)
                self.assertEqual(self.discovery.index_path.read_bytes(),before)
        dev=TARGETS[0]
        bad=directory(dev)
        bad['sources'][0]['links']=[dict(url='https://updates.cdn-apple.com:bad/test.ipsw')]
        bad2=directory(dev)
        bad2['sources'][0]['deviceMap']=7
        self.assertEqual(len(discovery.Discovery.records([bad,bad2,*self.rows],dev)),1)

    def test_no_unknown_redirect_or_device_mismatch(self):
        dev=TARGETS[0]
        legitimate=url(dev)
        for address in (legitimate+'#x',legitimate+'?test',legitimate.replace('https','http'),
                        legitimate.replace('apple.com','apple.com.invalid'),legitimate.replace('2027','..'),
                        legitimate.replace('https://','https://user@'),url(TARGETS[1]),
                        legitimate.replace('_28.0_','_28.1_'),legitimate.replace(TEST_BUILD,'24C69')):
            self.assertFalse(reference._official(address,dev,TEST_BUILD,PUBLIC))
        self.assertTrue(reference._official(legitimate,dev,TEST_BUILD,PUBLIC))

    def test_auto_archive_and_later_comparison_after_restart(self):
        # Both operating systems, no build record or key in the executable.
        # Throw away every signature envelope in the fixture. The app MUST
        # NOT treat source equality as cryptographic verification.
        self.fixture()
        self.enterContext(patch.object(discovery,'request_json',return_value=(self.rows,{})))
        for dev in TARGETS:
            t=self.target(dev)
            for raw in self.images[dev].data.values():
                for path in list(raw):
                    if path.startswith('signatures/'):
                        raw[path]=plistlib.dumps({'CBSignature480':b'Unknown Protocol '*49})
            diff=self.workspace.execute('changes',dict(target=t,autoPackages=True,
                              favorites=['ATT_US','Verizon_LTE_US']),self.req)
            self.assertEqual(diff['sigcheck']['state'],'format')
            self.assertEqual((diff['sigcheck']['total'],diff['sigcheck']['verified']),(3,0))
            self.assertFalse(diff['autoKeys'])
            self.assertEqual(len(diff['archiveKeys']),2)
            args=dict(target=t,keys=diff['archiveKeys'],automatic=True)
            result=self.workspace.execute('originals',args,self.req)
            self.assertEqual(result['count'],2)
            self.assertEqual((result['target'],result['keys']),(t,args['keys']))
            again=self.workspace.execute('originals',args,self.req)
            self.assertEqual((again['target'],again['keys'],again['reused'],again['filename']),
                             (t,args['keys'],True,result['filename']))
            original=self.root/'Originals'/result['filename']
            self.assertTrue(original.is_file())
            self.assertFalse(list(self.root.rglob('*.entry')))
            probe._reports.clear()
            origin._expected.clear()
            reference._sessions.clear()
            reference._witnesses.clear()
            audit=self.workspace.execute('archive_check',dict(filename=original.name),self.req)
            self.assertEqual((audit['count'],audit['files'],audit['signed']),(2,12,0))
            self.assertEqual(len(set(audit['excluded'])),2)
            self.assertEqual((audit['stamp'],audit['approved']),('',[]))
            with self.assertRaises(DynamicError):
                self.workspace.execute('archive_import',dict(filename=original.name,stamp='f'*64),self.req)
            self.assertEqual(audit['target'],t)
            self.assertFalse(list(self.root.rglob('*.entry')))
            self.assertFalse(reference._witnesses)
            with zipfile.ZipFile(original) as a:
                blobs={n:a.read(n) for n in a.namelist()}
            # A local tamperer can regenerate the receipt, never Apple's bytes.
            doc=json.loads(blobs['Verification.json'])
            changed=next(k for k in blobs if k.endswith('carrier.loctable'))
            blobs[changed]=b'changed content'
            doc['contents'][changed]=hashlib.sha256(blobs[changed]).hexdigest()
            blobs['Verification.json']=json.dumps(doc,sort_keys=True,indent=2).encode()
            with zipfile.ZipFile(original,'w') as a:
                for k,v in blobs.items():
                    a.writestr(k,v)
            digest=hashlib.sha256(original.read_bytes()).digest()
            with self.assertRaises(ValueError):
                self.workspace.execute('archive_check',dict(filename=original.name),self.req)
            with self.assertRaises(ValueError):
                self.workspace.execute('originals',args,self.req)
            self.assertEqual(digest,hashlib.sha256(original.read_bytes()).digest())
            with self.assertRaises(ValueError):
                self.workspace.execute('archive_check',dict(filename='../'+original.name),self.req)

    def _delayed_reference(self,dev):
        # The same bytes must survive an outage and reboot. No device action.
        t=self.target(dev)
        with patch.object(reference,'compare_originals',side_effect=IntegrityError('missing references')):
            diff=self.workspace.execute('changes',dict(target=t,autoPackages=True,
                              favorites=['ATT_US','Verizon_LTE_US']),self.req)
            self.assertEqual(diff['sigcheck']['state'],'unconfirmed')
            saved=self.workspace.execute('originals',dict(target=t,keys=diff['archiveKeys'],automatic=True),self.req)
            name=saved['filename']
            pending=self.workspace.execute('archive_check',dict(filename=name),self.req)
            self.assertEqual((pending['approved'],pending['stamp']),([],''))
            with self.assertRaises(DynamicError):
                self.workspace.execute('archive_import',dict(filename=name,stamp='1'*64),self.req)
        probe._reports.clear()
        origin._expected.clear()
        reference._sessions.clear()
        reference._witnesses.clear()
        path=self.root/'Originals'/name
        digest=hashlib.sha256(path.read_bytes()).digest()
        audit=self.workspace.execute('archive_check',dict(filename=name),self.req)
        self.assertEqual((audit['count'],audit['signed'],audit['state']),(2,2,'rotated'))
        self.assertEqual(audit['approved'],['ATT_US 85.1','Verizon_LTE_US 85.1'])
        self.assertRegex(audit['stamp'],'^[0-9a-f]{64}$')
        self.assertFalse(list(self.p.cache.root.rglob(dev+'/**'+'/*.entry')))
        return path,audit,digest

    def test_older_images_stay_out_of_apple_requests_but_not_local_maintenance(self):
        for dev,board,os_name in [('iPhone13,2','D53gAP','iOS'),('iPad13,2','J308AP','iPadOS')]:
            t=dict(product=dev,hardware=board,build='21H16',version='17.7')
            current=dict(t,build='22A3354',version='18.0')
            future=dict(t,build='25A123',version='28.0')
            with patch.object(self.engine,'device_models',return_value=[(dev,board)]):
                with self.subTest(dev=dev,mode='legacy'):
                    self.assertFalse(cs_operations.core.ios_capabilities(t['version'])['fetch'])
                    self.assertEqual(cs_packages.target(self.engine,dict(target=current)),current)
                    self.assertEqual(cs_packages.target(self.engine,dict(target=future)),future)
                    self.assertFalse(self.workspace.execute('disk',dict(target=t),self.req)['ready'])
                    with patch.object(cs_packages,'delete_profiles',return_value='local') as erase:
                        self.assertEqual(self.workspace.execute('delete_profiles',dict(target=t),self.req),'local')
                        erase.assert_called_once_with(self.engine,t,dict(target=t),self.req)
                methods=[('catalog',cs_operations,'catalog'),('download',cs_operations,'download'),
                         ('originals',cs_packages,'originals'),('compare_original',cs_packages,'compare_original')]
                for method,module,name in methods:
                    with self.subTest(dev=dev,method=method),patch.object(module,name,return_value=None) as request:
                        with self.assertRaisesRegex(cs_operations.core.BuildError,os_name+' 18'):
                            self.workspace.execute(method,dict(target=t),self.req)
                        request.assert_not_called()
                for old,new in ((t,current),(current,t)):
                    with self.subTest(dev=dev,old=old['version']),patch.object(cs_releases,'_history') as history:
                        with self.assertRaisesRegex(cs_operations.core.BuildError,os_name+' 18'):
                            self.workspace.execute('changes',dict(target=new,baseline=old,history=True),self.req)
                        history.assert_not_called()
            self.req.received.assert_not_called()

    def test_stored_directory_has_only_supported_firmware_images(self):
        for dev in ('iPhone13,2','iPad13,2'):
            with self.subTest(dev=dev):
                records=[directory(dev,v,c) for v,c in [('17.7','21H16'),('18.0','22A3354'),('28.0','25A123')]]
                if dev.startswith('iPad'):
                    for r in records:
                        link=r['sources'][0]['links'][0]
                        link['url']=link['url'].replace('/'+dev+'_','/iPad_Fall_2020_')
                atomic_write_json(self.discovery.index_path,records)
                self.assertEqual([x['build'] for x in self.discovery.records(records,dev)],['25A123','22A3354'])
                self.assertEqual(self.discovery.find(dev,'22A3354','18.0',offline=True)['version'],'18.0')
                with self.assertRaises(DynamicError):
                    self.discovery.find(dev,'21H16','17.7',offline=True)

    def test_unknown_image_is_not_a_package_or_transport_diagnosis(self):
        from carrier_cdn.errors import source_problem
        from io import BytesIO
        for header in (bytes(12),b'NEXT'+bytes(8)):
            remote=BytesIO(bytes([80,75,3,4])+bytes(26)+header)
            with self.assertRaises(DynamicError) as caught:
                ipsw.AEAImage(remote,SimpleNamespace(header_offset=0,file_size=12),{})
            with self.subTest(header=header[:4]):
                friendly=source_problem(caught.exception)
                self.assertIn('формат',friendly.lower())
                self.assertNotIn('соединение',friendly)
                self.assertNotIn('подписи',friendly)
                self.assertEqual(source_problem(integration.catalog_notice(caught.exception)),friendly)
                self.assertEqual(source_problem('All firmware URLs failed: Not an AEA image'),friendly)
                self.assertIn('подписи',source_problem(SignatureError()))
                self.assertIn('подлинности',source_problem(IntegrityError('digest mismatch')))
                self.assertNotIn('формат',source_problem('certificate verify failed'))

    def test_source_messages_are_actionable_and_do_not_leak_internal_details(self):
        from carrier_app import explain_error
        from cs_status import source_problem
        from carrier_cdn.errors import OfflineCacheMiss
        msg='Архив отличается от оригинала Apple. Не используйте эту копию.'
        self.assertEqual(explain_error(DynamicError(msg)),msg)
        for error in (DynamicError('Bad path'),IntegrityError('Checksum: internal'),
                      OfflineCacheMiss('Bundle is not cached'),
                      DynamicError('Ошибка https://sample.invalid/private-path')):
            text=explain_error(error)
            self.assertRegex(text,'[А-ЯЁ]')
            self.assertNotRegex(text,'internal|invalid|Error:|Bad path|Bundle|private-path')
        self.assertIn('не отдаёт',source_problem(Exception('HTTP Error 403: Forbidden')))
        self.assertIn('ограничил',source_problem(Exception('HTTP Error 429: Too Many Requests')))

    def test_archive_import_retries_missing_proof_both_platforms(self):
        self.fixture()
        self.enterContext(patch.object(discovery,'request_json',return_value=(self.rows,{})))
        for dev in TARGETS:
            path,audit,digest=self._delayed_reference(dev)
            with self.assertRaises(DynamicError):
                self.workspace.execute('archive_import',dict(filename=path.name,stamp='1'*64),self.req)
            self.assertFalse(list(self.p.cache.root.rglob(dev+'/**'+'/*.entry')))
            for retry in range(2):
                result=self.workspace.execute('archive_import',dict(filename=path.name,stamp=audit['stamp']),self.req)
                self.assertEqual(result['target'],self.target(dev))
                self.assertEqual({q['name'] for q in result['rows'] if q['state']=='saved' and q['original']},
                                 {'ATT_US','Verizon_LTE_US'})
                self.assertEqual(hashlib.sha256(path.read_bytes()).digest(),digest)
                self.assertFalse(self.workspace.devices)
                self.assertIsNone(self.workspace.pending)
                self.assertEqual(len(list(self.p.cache.root.rglob('*.entry'))),2*(TARGETS.index(dev)+1))

    def test_archive_import_denies_edit_between_review_and_confirmation(self):
        self.fixture()
        self.enterContext(patch.object(discovery,'request_json',return_value=(self.rows,{})))
        path,audit,digest=self._delayed_reference(TARGETS[0])
        with zipfile.ZipFile(path) as a:
            blobs={n:a.read(n) for n in a.namelist()}
        doc=json.loads(blobs['Verification.json'])
        changed=next(k for k in blobs if k.endswith('carrier.loctable') and 'Verizon' in k)
        blobs[changed]=b'changed'
        doc['contents'][changed]=hashlib.sha256(blobs[changed]).hexdigest()
        blobs['Verification.json']=json.dumps(doc,sort_keys=True,indent=2).encode()
        with zipfile.ZipFile(path,'w') as a:
            for k,v in blobs.items():
                a.writestr(k,v)
        with self.assertRaises(DynamicError):
            self.workspace.execute('archive_import',dict(filename=path.name,stamp=audit['stamp']),self.req)
        self.assertFalse(list(self.root.rglob('*.entry')))
        self.assertFalse(self.workspace.devices)

    def test_replacement_protocol_without_original_folder(self):
        self.fixture()
        for dev in TARGETS:
            t=self.target(dev)
            for raw in self.images[dev].data.values():
                for path in list(raw):
                    if path.startswith('signatures/'):
                        del raw[path]
                raw['integrity/manifest.bin']=b"ENTIRELY NEW AND UNSUPPORTED"
            args=dict(target=t,autoPackages=True,favorites=['ATT_US'])
            report=self.workspace.execute('changes',args,self.req)
            self.assertEqual(report['sigcheck']['state'],'format')
            self.assertEqual(report['sigcheck']['verified'],0)
            self.assertFalse(report['autoKeys'] or reference._witnesses)
            self.assertEqual(len(report['archiveKeys']),1)
            result=self.workspace.execute('originals',dict(target=t,keys=report['archiveKeys'],automatic=True),self.req)
            self.assertTrue((self.root/'Originals'/result['filename']).exists())
            self.assertFalse(list(self.root.rglob('*.entry')))
            with self.assertRaises((ValueError,TypeError)):
                checks.verify_apple_signatures(self.images[dev].data['ATT_US.bundle'])

    def test_replacement_protocol_keeps_slot_but_changes_shape(self):
        self.fixture()
        for dev in TARGETS:
            t=self.target(dev)
            for raw in self.images[dev].data.values():
                for path in list(raw):
                    if path.startswith('signatures/'):
                        raw[path]=plistlib.dumps({'CBSignature3':b'UNSUPPORTED'*240})
            args=dict(target=t,autoPackages=True,favorites=['ATT_US'])
            report=self.workspace.execute('changes',args,self.req)
            self.assertEqual(report['sigcheck']['state'],'format')
            self.assertEqual(report['sigcheck']['verified'],0)
            self.assertFalse(report['autoKeys'] or reference._witnesses)
            self.assertEqual(len(report['archiveKeys']),1)
            result=self.workspace.execute('originals',dict(target=t,keys=report['archiveKeys'],automatic=True),self.req)
            self.assertTrue((self.root/'Originals'/result['filename']).exists())
            self.assertFalse(list(self.root.rglob('*.entry')))
            row=self.p.profiles(t)[0]
            self.assertFalse(cs_packages.display(row,'Не загружен')['previewFacts'])
            with self.assertRaises((ValueError,TypeError)):
                checks.verify_apple_signatures(self.images[dev].data['ATT_US.bundle'])

    def test_new_forward_selection_needs_exact_bytes_for_this_board(self):
        self.fixture()
        for dev in TARGETS:
            target=self.target(dev)
            self.workspace.execute('changes',dict(target=target),self.req)
            row=next(r for r in self.p.profiles(target) if r['identifier']=='com.apple.ATT_US')
            value=origin.for_preparation(row)
            self.assertEqual(value,reference.fingerprint(self.images[dev].data['ATT_US.bundle']))
            with self.assertRaises(ValueError):
                origin.for_preparation(dict(row,version='1.0'))
            with self.assertRaises(ValueError):
                origin.for_preparation(dict(row,cdn=dict(row['cdn'],bundle='TMobile_US.bundle')))
            with self.assertRaises(ValueError):
                origin.for_preparation(dict(row,cdn=dict(row['cdn'],hardware='X999')))
            # Recreating local hashes is not enough on a new, offline session.
            reference._sessions.clear()
            reference._witnesses.clear()
            probe._reports.clear()
            origin._expected.clear()
            with patch.object(self.p,'offline',True),self.assertRaises(ValueError):
                origin.for_preparation(row)
            self.assertEqual(origin.for_preparation(row),value)

    def test_partial_or_mixed_signature_not_accepted_as_algorithm_change(self):
        self.fixture()
        dev=TARGETS[0]
        self.images[dev].data['ATT_US.bundle']['signatures/common.plist']=plistlib.dumps({'CBSignature19':b'X'*100})
        result=self.workspace.execute('changes',dict(target=self.target(dev),
                autoPackages=True,favorites=['ATT_US']),self.req)
        self.assertEqual(result['sigcheck']['state'],'invalid')
        self.assertFalse(result['autoKeys'] or result['archiveKeys'] or reference._witnesses)

    def test_known_bad_signature_never_uses_an_alternate_field(self):
        self.fixture()
        dev=TARGETS[0]
        for files in self.images[dev].data.values():
            doc=plistlib.loads(files['signatures/common.plist'])
            files['signatures/common.plist']=plistlib.dumps({'CBSignature3':b'broken',
                                                             'CBSignature4':doc['CBSignature3']})
        result=self.workspace.execute('changes',dict(target=self.target(dev),autoPackages=True,
                                                      favorites=['ATT_US']),self.req)
        self.assertEqual(result['sigcheck']['state'],'invalid')
        self.assertFalse(result['autoKeys'] or result['archiveKeys'] or reference._witnesses)

    def test_abort_does_not_publish_or_create_trust(self):
        self.fixture()
        with patch.object(reference,'check_read',side_effect=ReadStopped('stop')):
            with self.assertRaises(ReadStopped):
                image=self.images[TARGETS[0]]
                probe.assess(image,image.index())
        self.assertFalse(reference._witnesses)
        self.assertFalse(reference._sessions)
        self.assertFalse(probe._reports)

if __name__=='__main__':
    unittest.main(verbosity=2)
