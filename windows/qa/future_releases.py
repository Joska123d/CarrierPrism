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
        self.enterContext(patch.object(origin,'_expected',{}))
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
                self.assertEqual(result['items'][0]['name'],'ATT_US')
                check=self.workspace.execute('compare_original',dict(target=t,key=diff['autoKeys'][0]),self.req)
                self.assertTrue(check['same'] and check['signed'])
                self.assertEqual(check['count'],6)
                row=next(r for r in self.p.profiles(t) if r['identifier']=='com.apple.ATT_US')
                path=self.p.materialize(row,offline=True)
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
            data['profiles']['ATT_US.bundle']['version']='0.0'
        target=self.p.index_root/f'{device}_{TEST_BUILD}_{data["hardware"]}.json'
        target.parent.mkdir(exist_ok=True,parents=True)
        atomic_write_json(target,data)
        return self.p.index_for(device,TEST_BUILD,PHONES[device]),target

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
            self.assertTrue(self.workspace.execute('originals',args,self.req)['reused'])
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
