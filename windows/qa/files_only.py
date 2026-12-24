"""Network boundary checks. No request in this suite may leave the test process."""
import os
from pathlib import Path
import sys
import unittest
import urllib.request
from unittest.mock import patch

root=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(root/'engine'),str(root/'engine/lib')]
from carrier_cdn import http,apple_feed,pinned_transport,probe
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

    def test_releases(self):
        with self.assertRaises(OfflineCacheMiss):
            apple_feed._fetch()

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
