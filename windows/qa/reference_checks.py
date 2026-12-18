"""Offline checks for authenticated Apple reads and immutable catalog references."""
from pathlib import Path
from unittest.mock import patch
from types import SimpleNamespace
import hashlib
import os
import ssl
import sys
import tempfile
import unittest
import urllib.request
import urllib.error

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS']='127.0.0.1:0'
from carrier_cdn import snapshot,reference,origin,pinned_transport as tls
from carrier_cdn.errors import IntegrityError
from carrier_cdn.discovery import valid_ota_url
from resurvey import roster

class References(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch('socket.create_connection',side_effect=AssertionError('No network in QA')))
        self.enterContext(patch.object(origin,'_expected',{}))

    def test_all_shipped_targets_are_unique_and_reproducible(self):
        refs=dict(roster())
        raw,paths,table,names=snapshot._load()
        self.assertEqual(hashlib.sha256(raw).hexdigest(),snapshot.SHA256)
        self.assertEqual(paths,{'names.json','hashes.bin','sources.json'}|
                         {f'targets/{k}.bin' for k in refs})
        self.assertEqual(list(names),sorted(set(names)))
        binary=[table[n:n+32] for n in range(0,len(table),32)]
        self.assertEqual(binary,sorted(set(binary)))
        self.assertTrue(snapshot.contains(binary[0]) and snapshot.contains(binary[-1]))
        self.assertFalse(snapshot.contains(bytes(32)))
        self.assertFalse(snapshot.contains(b'\xff'*32))
        self.assertFalse(snapshot.contains(binary[0][1:]))
        values=set()
        for target,(url,device,board,code,version) in refs.items():
            self.assertTrue(reference._official(url,device,code,version) or valid_ota_url(url))
            items=snapshot.catalog(device,code,board)
            self.assertTrue(3<=len(items)<=2500)
            values.update(items.values())
        self.assertEqual(values,set(binary))

    def test_full_source_identity_includes_ancillary_files_and_names(self):
        original={'Info.plist':b'A','carrier.plist':b'B','English.lproj/carrier.strings':b'copy'}
        key=('iPhone18,1','25A123','V53AP','Synthetic.bundle')
        expected=reference.fingerprint(original)
        self.assertIsNone(origin.expected(*key))
        self.assertEqual(origin.witness(*key,original),expected)
        hashes={n:hashlib.sha256(v).hexdigest() for n,v in original.items()}
        self.assertTrue(origin.check(*key,hashes))
        self.assertIsNone(origin.expected(key[0],key[1],'V54AP',key[3]))
        self.assertIsNone(origin.expected(key[0],'25A124',key[2],key[3]))
        self.assertIsNone(origin.expected(key[0],key[1],key[2],'Other.bundle'))
        changes=[dict(original,extra=b'X'),{'Info.plist':b'A','carrier.plist':b'B'},
                 {**original,'English.lproj/carrier.strings':b'new'}]
        for altered in changes:
            with self.assertRaises(IntegrityError):
                origin.witness(*key,altered)
            with self.assertRaises(IntegrityError):
                origin.check(*key,{n:hashlib.sha256(v).hexdigest() for n,v in altered.items()})
            self.assertEqual(origin.expected(*key),expected)

    def test_modified_snapshot_rejected_before_zip_parsing(self):
        with tempfile.TemporaryDirectory() as root,patch.object(sys,'_MEIPASS',root,create=True):
            with self.assertRaises(IntegrityError):
                snapshot._load.__wrapped__()
            (Path(root)/snapshot.FILE).write_bytes(b'Not the signed-off survey')
            with self.assertRaises(IntegrityError):
                snapshot._load.__wrapped__()

    def test_tls_refuses_bad_chain_and_unknown_issuer(self):
        sock=SimpleNamespace(context=ssl.create_default_context(),server_hostname=tls._HOST,
                             get_verified_chain=lambda:[])
        with self.assertRaises(IntegrityError):
            tls._check_peer(sock)
        sock.server_hostname='example.org'
        with self.assertRaises(IntegrityError):
            tls._check_peer(sock)
        sock.server_hostname=tls._HOST
        sock.context.check_hostname=False
        with self.assertRaises(IntegrityError):
            tls._check_peer(sock)
        sock.context.check_hostname=True
        sock.get_verified_chain=lambda:[b'leaf',b'issuer']
        with patch('cryptography.x509.load_der_x509_certificate') as parse:
            parse.return_value.public_key.return_value.public_bytes.return_value=b'unknown CA'
            with self.assertRaises(IntegrityError):
                tls._check_peer(sock)
            parse.assert_called_once_with(b'issuer')

    def test_bad_requests_cannot_start_a_reference_read(self):
        host='https://'+tls._HOST
        with tls.reference_session() as state:
            client=state['client']
            self.assertIsNone(tls.reference_client('https://example.org/a'))
            self.assertIs(client,tls.reference_client(host+'/a'))
            with patch.object(tls,'_ReferenceConnection') as connect,patch.object(client.standard,'open') as proxy:
                for u,data in [(host+'/a?a=1',None),(host+'/a#fragment',None),
                               (host.replace('https','http'),None),(host+':1234/a',None),
                               (host+'.example.org/a',None),(host+'/a',b'payload')]:
                    with self.assertRaises(IntegrityError),client.open(urllib.request.Request(u,data=data),timeout=1):
                        self.fail('accepted invalid request')
                connect.assert_not_called()
                proxy.assert_not_called()
        self.assertIsNone(tls.reference_client(host+'/a'))

    def test_range_connection_not_reused_after_http_failure(self):
        url='https://'+tls._HOST+'/fixture'
        request=urllib.request.Request(url,headers={'Range':'bytes=0-0'})
        with tls.reference_session() as state,patch.object(tls,'_ReferenceConnection') as conn:
            client=state['client']
            client.proxy=None
            response=conn.return_value.getresponse.return_value.__enter__.return_value
            response.status=302
            with self.assertRaises(urllib.error.HTTPError) as error,client.open(request,timeout=1):
                self.fail('unexpected redirect')
            error.exception.close()
            conn.return_value.close.assert_called_once()
            self.assertIsNone(client.current)
            response.status=206
            response.headers={'Content-Encoding':'br'}
            with self.assertRaises(IntegrityError),client.open(request,timeout=1):
                self.fail('encoded range')
            self.assertIsNone(client.current)
            response.headers={}
            response.isclosed.return_value=False
            response.read.return_value=b''
            with self.assertRaises(IntegrityError),client.open(request,timeout=1):
                pass
            self.assertIsNone(client.current)
            self.assertEqual(conn.call_count,3)


if __name__=='__main__':
    unittest.main(verbosity=2)
