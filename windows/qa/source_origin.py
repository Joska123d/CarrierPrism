"""Verify address attribution with signed test bundles, no external traffic."""
import contextlib
import json
import os
from pathlib import Path
import shutil
import sys
import tempfile
import unittest
from unittest.mock import patch

from client import ROOT,t
sys.path[:0]=[str(ROOT/"engine"),str(ROOT/"engine/lib")]
os.environ.update(CARRIER_CDN_OFFLINE="1",USBMUXD_SOCKET_ADDRESS="127.0.0.1:0")
from carrier_cdn import ipsw,origin
from carrier_cdn.errors import IntegrityError
from carrier_cdn.provider import DynamicProvider
from gui_backend import batch_bundle_fetcher
from cs_packages import observe_fetches


class Sources(unittest.TestCase):
    def setUp(self):
        self.home=Path(self.enterContext(tempfile.TemporaryDirectory(dir=ROOT/'tmp')))
        self.fixture=ROOT/'tmp/removal-fixture/Data/cdn'
        index,=(self.fixture/'indexes').glob('*.json')
        self.url=json.loads(index.read_bytes())['source_url']
        self.assertTrue(ipsw.valid_ipsw_url(self.url,t['product'],t['build'],t['version']))
        self.enterContext(patch('socket.create_connection',side_effect=AssertionError('unexpected network')))
        self.enterContext(patch.object(ipsw.tempfile,'gettempdir',return_value=str(self.home)))
        self.providers=[]
        self.packets={p.name:p for p in self.fixture.rglob('*.bundle') if p.is_dir()}
        self.assertEqual(len(self.packets),4)

    def serve(self,*,batch,urls,expected,damage=False,manual=False):
        root=self.home/str(len(self.providers))
        def fallback(**kw):
            return self.packets[kw['bundle']]
        p=DynamicProvider(cache_root=root/'cache',index_root=root/'index',offline=False,
                          fetcher=fallback if manual else None)
        self.providers.append(p)
        calls=[]
        @contextlib.contextmanager
        def image(url,*args):
            calls.append(url)
            if url==urls[0] and len(urls)>1:raise TimeoutError('outage')
            class Image:
                def extract_bundle(_,bundle,dest):
                    shutil.copytree(self.packets[bundle],dest)
                    if damage:(dest/'carrier.plist').write_bytes(b'changed')
                    return dest
            yield Image(),None
        # Simulate a connected worker only while both transports are fakes.
        # Socket access remains forbidden, including DNS.
        with (patch.dict(os.environ, {'CARRIER_CDN_OFFLINE':'0'}),
              patch('socket.getaddrinfo',side_effect=AssertionError('unexpected DNS')),
              patch('socket.socket.connect',side_effect=AssertionError('unexpected socket')),
              patch.object(ipsw.Discovery,'find',return_value={'urls':urls}),
              patch.object(origin,'apple_image',image),
              batch_bundle_fetcher(p,t) if batch else contextlib.nullcontext(),
              observe_fetches(p) as count):
            for name in sorted(self.packets):
                row=dict(identifier='com.apple.'+name.removesuffix('.bundle'),cdn=dict(
                        device=t['product'],build=t['build'],hardware=t['hardware'],version='73.0',
                        index_ios=t['version'],bundle=name,source_url='https://invalid.example/private'))
                if damage:
                    with self.assertRaises((IntegrityError,ValueError)):p.materialize(row)
                    self.assertFalse(list(root.rglob('metadata.json')))
                    break
                path=p.materialize(row)
                meta=path.parent/'metadata.json'
                self.assertEqual(json.loads(meta.read_bytes())['source_url'],expected)
                before=meta.read_bytes()
                self.assertEqual(p.materialize(row,offline=True),path)
                self.assertEqual(meta.read_bytes(),before)
            if not damage:
                self.assertEqual(count[0],4)
                self.assertEqual(calls,[] if manual else urls*(1 if batch else 4))
        self.assertFalse(list(self.home.glob('cs-cdn-*')))

    def test_worker_offline_precedes_even_simulated_discovery(self):
        from carrier_cdn.errors import OfflineCacheMiss
        with (patch.dict(os.environ, {'CARRIER_CDN_OFFLINE':'1'}),
              patch.object(ipsw.Discovery,'find') as discovery,
              patch.object(origin,'apple_image') as image):
            with self.assertRaises(OfflineCacheMiss):
                ipsw.fetch_bundle(device=t['product'],build=t['build'],version=t['version'],
                                  bundle='MTN_cy.bundle',identifier='com.apple.MTN_cy',
                                  hardware=t['hardware'],offline=False)
            discovery.assert_not_called()
            image.assert_not_called()

    def test_relocated_surveyed_archive_uses_only_a_different_current_address(self):
        from urllib.error import HTTPError
        from gui_backend import BatchBundleFetcher,BatchSourceProblem
        from carrier_cdn.errors import FirmwareUnavailable
        from carrier_cdn.download_retry import ReadStopped
        alternate=self.url.replace('FallFCS','SummerFCS')
        values=dict(device=t['product'],build=t['build'],version=t['version'],hardware=t['hardware'],
                    identifier='com.apple.MTN_cy',bundle='MTN_cy.bundle')
        for action in ('moved','gone','server','invalid','cancel','range'):
            called=[];responses=[]
            @contextlib.contextmanager
            def load(url,*args):
                called.append(url)
                if url==self.url:
                    if action=='invalid':raise IntegrityError('verification')
                    if action=='cancel':raise ReadStopped('cancel')
                    if action=='range':raise FirmwareUnavailable('changed')
                    status={'gone':410,'server':503}.get(action,404)
                    responses.append(HTTPError(url,status,'test',{},None))
                    raise responses[-1]
                class Source:
                    def extract_bundle(_,key,dest):shutil.copytree(self.packets[key],dest)
                yield Source(),None
            with (self.subTest(action=action),contextlib.closing(BatchBundleFetcher(t)) as batch,
                  patch.object(origin,'apple_image',load),
                  patch.object(ipsw.Discovery,'find',side_effect=[
                      dict(urls=[self.url],surveyed=True),dict(urls=[self.url]+([alternate] if action=='moved' else []))]) as find):
                if action=='moved':
                    record=batch(**values)
                    self.assertEqual(record.url,alternate)
                    self.assertEqual(called,[self.url,alternate])
                else:
                    error={'cancel':ReadStopped,'invalid':IntegrityError,'range':FirmwareUnavailable}.get(action,BatchSourceProblem)
                    with self.assertRaises(error):batch(**values)
                    self.assertEqual(called,[self.url])
                self.assertEqual(find.call_count,2 if action in ('moved','gone') else 1)
                self.assertTrue(all(exc.closed for exc in responses))

    def test_only_successful_mirror_recorded_in_both_modes(self):
        first=self.url.replace('FallFCS','First')
        self.assertNotEqual(first,self.url)
        for batch in (False,True):
            with self.subTest(batch=batch):
                self.serve(batch=batch,urls=[first,self.url],expected=self.url)

    def test_apple_ota_receipt(self):
        address=('https://updates.cdn-apple.com/2026FallFCS/patches/123-43210/'
                 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa/com_apple_MobileAsset_SoftwareUpdate/'+('e'*40)+'.zip')
        self.assertTrue(ipsw.valid_ota_url(address))
        self.serve(batch=True,urls=[address],expected=address)

    def test_no_copy_from_row_or_nonstandard_address(self):
        for url in (self.url+'?token=redacted',self.url.replace('24B156','24C69'),
                    self.url.replace('2026FallFCS','private-identifier'),
                    'https://example.invalid/a'):
            with self.subTest(url=url):
                self.serve(batch=False,urls=[url],expected='')
        self.serve(batch=True,urls=[self.url],expected='',manual=True)

    def test_failed_validation_never_publishes_a_source_receipt(self):
        self.serve(batch=True,urls=[self.url],expected='',damage=True)


if __name__=='__main__':unittest.main()
