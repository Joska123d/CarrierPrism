"""Network boundary checks. No request in this suite may leave the test process."""
import os
from pathlib import Path
import sys
import tempfile
import unittest
import urllib.request
from unittest.mock import patch

root=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(root/'engine'),str(root/'engine/lib')]
from carrier_cdn import http,apple_feed,pinned_transport,probe,discovery,build_card,ipsw
from carrier_cdn.errors import DynamicError,OfflineCacheMiss


class NoNetwork(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'1'}))
        self.open=self.enterContext(patch.object(urllib.request.OpenerDirector,'open',
                                                 side_effect=AssertionError('unexpected request')))
        self.connect=self.enterContext(patch.object(pinned_transport,'_ReferenceConnection',
                                                   side_effect=AssertionError('unexpected range connection')))

    def tearDown(self):
        self.open.assert_not_called()
        self.connect.assert_not_called()

    def test_metadata(self):
        with self.assertRaises(OfflineCacheMiss):
            http.request_json('https://raw.githubusercontent.com/fixture.json')

    def test_cancel_before_connect_does_not_open_a_socket(self):
        from carrier_cdn.download_retry import ReadStopped,firmware_download
        with patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'0'}),firmware_download(lambda:True,self.fail):
            for operation in (apple_feed._fetch,probe.check_app_release,
                    lambda:http.request_json('https://raw.githubusercontent.com/fixture.json'),
                    lambda:http.apple_open('https://updates.cdn-apple.com/fixture')):
                with self.subTest(operation=operation),self.assertRaises(ReadStopped):
                    operation()

    def test_releases(self):
        with self.assertRaises(OfflineCacheMiss):
            apple_feed._fetch()

    def test_worker_policy_takes_precedence_over_forced_metadata_refresh(self):
        directory=discovery.Discovery(Path(self.enterContext(tempfile.TemporaryDirectory())))
        directory.index_path.write_text('[{"build":"24B156"}]',encoding='utf-8')
        fail=AssertionError('online work during an offline request')
        with patch.object(discovery,'_history_request',side_effect=fail),patch.object(
                apple_feed,'_fetch',side_effect=fail),patch.object(build_card,'_documents',side_effect=fail):
            self.assertEqual(directory.load(),[{'build':'24B156'}])
            self.assertFalse(directory.checked)
            self.assertEqual(apple_feed.lookup(directory,force=True),({},None,'offline'))
            self.assertIsNone(build_card.lookup(directory,'iPhone18,1','24B156','27.2.1'))

    def test_saved_urls_are_not_an_offline_firmware_image(self):
        target=dict(device='iPhone18,1',hardware='V53AP',build='24B156',version='27.2.1')
        for flag,explicit in (('1',False),('1',True),('0',True)):
            with self.subTest(flag=flag,explicit=explicit),patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':flag}),patch.object(
                    ipsw,'Discovery',side_effect=AssertionError('unexpected image lookup')):
                with self.assertRaises(OfflineCacheMiss):
                    ipsw.fetch_index(**target,offline=explicit)
                with self.assertRaises(OfflineCacheMiss):
                    ipsw.fetch_bundle(**target,offline=explicit,bundle='Test.bundle',identifier='com.apple.Test')

    def test_apple_files(self):
        for host in http.APPLE_HOSTS:
            with self.subTest(host=host),self.assertRaises(OfflineCacheMiss):
                http.apple_open('https://'+host+'/fixture')

    def test_ranges(self):
        with pinned_transport.reference_session() as state:
            read=urllib.request.Request('https://updates.cdn-apple.com/fixture',headers={'Range':'bytes=0-9'})
            for system_proxy in (True,False):
                state['client'].proxy=system_proxy
                with self.subTest(system_proxy=system_proxy),self.assertRaises(OfflineCacheMiss):
                    with state['client'].open(read,timeout=1):
                        self.fail('unexpected response')
            self.assertEqual(state['connections'],0)

    def test_version(self):
        with patch.object(probe,'_last_update',(probe.time.monotonic(),dict(state='ready',version='10.1.1'))):
            for fresh in (True,False):
                self.assertEqual(probe.check_app_release(fresh=fresh),dict(state='offline',version=''))

    def test_invalid_url_rejected_first(self):
        with self.assertRaises(DynamicError) as err:
            http.apple_open('https://example.invalid/fixture')
        self.assertNotIsInstance(err.exception,OfflineCacheMiss)


if __name__=='__main__':unittest.main()
