"""Offline checks for authenticated Apple reads and immutable catalog references."""
from pathlib import Path
from unittest.mock import patch
from types import SimpleNamespace
import hashlib
import json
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
        self.enterContext(patch.object(origin,'_expected',origin._SessionReferences()))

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

    def test_reissued_beta_has_its_own_scope_even_when_package_hashes_match(self):
        copies = {}
        for key, (url, product, board, code, version) in roster():
            if code not in ("24D5036h", "24D5036l"):
                continue
            self.assertEqual(version, "27.4")
            group = copies.setdefault((product, board), {})
            self.assertNotIn(code, group)
            group[code] = (url, snapshot.catalog(product, code, board))
        self.assertEqual(len(copies), 57)
        self.assertEqual(sum(p.startswith("iPad") for p, _ in copies), 26)
        count = 0
        for identity, pair in copies.items():
            with self.subTest(identity=identity):
                old_url, old = pair["24D5036h"]
                revised_url, revised = pair["24D5036l"]
                self.assertNotEqual(old_url, revised_url)
                self.assertTrue(revised)
                self.assertEqual(old, revised)
                count += len(revised)
        self.assertEqual(count, 29163)
        self.assertEqual(len(copies["iPhone18,4", "d23"]["24D5036l"][1]), 680)
        self.assertIsNone(snapshot.catalog("iPhone18,4", "24D5036I", "D23AP"))

    def test_surveyed_addresses_require_a_matching_device_board_version_and_ipsw(self):
        for _,(url,device,board,code,version) in roster():
            with self.subTest(model=device,build=code):
                expected=url if url.endswith('.ipsw') else None
                self.assertEqual(snapshot.package_source(device,code,board.upper()+'AP',version),expected)
                for product,build,hw,os in ((device,code,'ZZ9AP',version),
                        (device,code,board,'99.1'),(device,'88X1',board,version),
                        ('iPhone199,90',code,board,version)):
                    self.assertIsNone(snapshot.package_source(product,build,hw,os))

    @patch('carrier_cdn.discovery.network_disabled',new=lambda:False)
    def test_package_address_never_labels_a_build_fresh_or_replaces_a_directory(self):
        from carrier_cdn import discovery,apple_feed,build_card
        with tempfile.TemporaryDirectory() as temp:
            d=discovery.Discovery(Path(temp))
            key='iPhone18,1_v53_24B156'
            url,device,board,code,version=dict(roster())[key]
            official=dict(build=code,version=version,urls=[url.replace('FallFCS','2026History')])
            with (patch.object(apple_feed,'lookup',side_effect=AssertionError('unexpected release request')),
                  patch.object(build_card,'lookup',return_value=None),
                  patch.object(d,'load',side_effect=AssertionError('unexpected full directory request'))):
                before=list(d.index_path.parent.iterdir())
                self.assertEqual(d.find(device,code,version,package_hardware=board),dict(urls=[url],surveyed=True))
                self.assertFalse(d.checked)
                self.assertEqual(before,list(d.index_path.parent.iterdir()))
                for extra in ({},dict(package_hardware='ZZ9AP'),dict(package_hardware=board,offline=True)):
                    with self.assertRaises(AssertionError):
                        d.find(device,code,version,**extra)
                with patch.object(apple_feed,'record',return_value=official):
                    self.assertIs(d.find(device,code,version,package_hardware=board),official)

    def test_checked_subset_in_actual_distribution(self):
        from partial_survey import TARGET, denied_for, REJECTED
        url,device,board,code,version=dict(roster())[TARGET]
        self.assertEqual((device,board,code,version),('iPad13,2','j308','22C5125e','18.2'))
        items=snapshot.catalog(device,code,board)
        self.assertEqual(len(items),304)
        self.assertEqual(items['MTS_ru.bundle'].hex(),
                         '0993ad2c718252270404736cf29297dae9e2bd8d29b14bb172b46c7b965739b2')
        self.assertFalse(denied_for(TARGET).intersection(items))
        self.assertFalse(snapshot.contains(bytes.fromhex(REJECTED['fingerprint'])))
        self.assertFalse(snapshot.covers(dict(device=device,build=code,hardware=board,
                                              profiles={**items,'MySIM.bundle':{}})))

    def test_survey_rejects_ambiguous_evidence_and_preserves_order_independence(self):
        from compile_catalogs import sha,APPLE_PRODUCTION_P384,compile_rows
        import contextlib,io
        with tempfile.TemporaryDirectory() as tmp,contextlib.redirect_stdout(io.StringIO()):
            root=Path(tmp)
            path=root/'target.json'
            url,product,board,code,version=next(iter(dict(roster()).values()))
            record=dict(device=product,build=code,version=version,urls=[url])
            rows={f'File{i}.bundle':dict(version='70.0',hash=sha(bytes([i])),groups=1,
                      signer=sha(APPLE_PRODUCTION_P384)) for i in range(3)}
            data=dict(board=board,count=3,errors={},record=record,packages=rows)
            path.write_text(json.dumps(data))
            before=compile_rows([root])
            path.write_text(json.dumps(dict(data,packages=dict(reversed(rows.items())))))
            self.assertEqual(compile_rows([root]),before)
            for key,invalid in [('groups',True),('groups',1.0),('groups',-1),('groups',1000000),
                                ('version','invalid'),('hash','f'*31),('signer','a'*64)]:
                one=dict(rows['File0.bundle'],**{key:invalid})
                path.write_text(json.dumps(dict(data,packages={**rows,'File0.bundle':one})))
                with self.subTest(key=key,value=invalid),self.assertRaises(ValueError):
                    compile_rows([root])
            for change in (dict(count=3.0),dict(errors=[]),dict(board='letters'),
                           dict(record=dict(record,version=version+'not valid')),
                           dict(packages={'FILE1.bundle':rows['File0.bundle'],
                                          'File1.bundle':rows['File1.bundle'],'File2.bundle':rows['File2.bundle']})):
                path.write_text(json.dumps(dict(data,**change)))
                with self.subTest(kind=next(iter(change))),self.assertRaises(ValueError):
                    compile_rows([root])
            path.write_text('{"count": 77,'+json.dumps(data)[1:])
            with self.assertRaises(ValueError):
                compile_rows([root])

    def test_one_survey_cannot_replace_the_catalog_resource(self):
        import compile_catalogs as cc
        import shutil
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp)
            table=root/'engine/AppleCatalogs.zip'
            pin=root/'engine/lib/carrier_cdn/snapshot_id.py'
            pin.parent.mkdir(parents=True)
            shutil.copyfile(ROOT/table.relative_to(root),table)
            shutil.copyfile(ROOT/pin.relative_to(root),pin)
            originals=(cc.sha(table.read_bytes()),pin.read_bytes())
            directory=root/'survey'
            directory.mkdir()
            name,doc=self._survey_input()
            (directory/name).write_text(json.dumps(doc))
            with patch.object(cc,'ROOT',root),self.assertRaises(ValueError):
                cc.save([directory])
            self.assertEqual((cc.sha(table.read_bytes()),pin.read_bytes()),originals)

    @staticmethod
    def _survey_input():
        from compile_catalogs import sha, APPLE_PRODUCTION_P384
        from carrier_cdn.tablets import catalog_models
        from carrier_cdn.util import board_component
        models=dict(catalog_models())
        name,(url,product,board,code,version)=next(
            (n,row) for n,row in roster() if row[1] in models and board_component(models[row[1]])==row[2])
        record=dict(device=product,build=code,version=version,urls=[url])
        packages={f'File{i}.bundle':dict(version='70.0',hash=sha(bytes([i])),groups=1,
                      signer=sha(APPLE_PRODUCTION_P384)) for i in range(3)}
        return name+'.json',dict(board=board,count=3,errors={},record=record,packages=packages)

    def _two_runs(self):
        import compile_catalogs as cc
        import shutil
        import io,contextlib
        base=Path(self.enterContext(tempfile.TemporaryDirectory()))
        versions=Path('app/Assets/Builds.json')
        (base/versions).parent.mkdir(parents=True)
        shutil.copyfile(ROOT/versions,base/versions)
        name,doc=self._survey_input()
        a,b,out=(base/'tmp'/v for v in ('one','two','next'))
        for folder in (a,b):
            folder.mkdir(parents=True)
            (folder/name).write_text(json.dumps(doc))
        self.enterContext(patch.object(cc,'ROOT',base))
        self.enterContext(contextlib.redirect_stdout(io.StringIO()))
        return cc,a,b,out,name,doc

    def test_new_references_need_distinct_matching_reports_including_signer_and_groups(self):
        cc,a,b,out,name,doc=self._two_runs()
        with self.assertRaisesRegex(ValueError,'Reused'):
            cc.save([a],repeat=[a],out=out)
        with self.assertRaisesRegex(ValueError,'Duplicate'):
            cc.save([a,a],repeat=[b],out=out)
        for key,value in [('groups',2),('signer',cc.sha(cc.APPLE_24D_P384)),('version','71.0')]:
            changed=json.loads(json.dumps(doc))
            changed['packages']['File1.bundle'][key]=value
            (b/name).write_text(json.dumps(changed))
            self.assertEqual(cc.compile_rows([a]),cc.compile_rows([b]))
            with self.subTest(key=key),self.assertRaisesRegex(ValueError,'surveys differ'):
                cc.save([a],repeat=[b],out=out)
        (b/name).rename(b/'different.json')
        with self.assertRaisesRegex(ValueError,'mislabeled'):
            cc.save([a],repeat=[b],out=out)
        self.assertFalse(out.exists())

    def test_lost_build_wrong_board_and_conflicting_replacements_are_refused(self):
        cc,a,b,out,name,doc=self._two_runs()
        with self.assertRaisesRegex(ValueError,'Conflict'):
            cc.save([a],repeat=[b],out=out)
        builds=cc.ROOT/'app/Assets/Builds.json'
        original=builds.read_bytes()
        builds.write_bytes(b'{}')
        with self.assertRaisesRegex(ValueError,'Unknown board'):
            cc.save([a],repeat=[b],out=out)
        builds.write_bytes(original)
        for folder in [a,b]:
            (folder/name).unlink()
            (folder/name.replace('_'+doc['board']+'_','_q000_')).write_text(json.dumps(dict(doc,board='q000')))
        with self.assertRaisesRegex(ValueError,'Unknown board'):
            cc.save([a],repeat=[b],out=out)
        self.assertFalse(out.exists())

    def test_candidate_extends_history_atomically_and_never_replaces_a_previous_run(self):
        import zipfile
        cc,a,b,out,name,doc=self._two_runs()
        old={'other':('retained',{'prior.bundle':'a'*64})}
        self.enterContext(patch.object(cc,'_existing',side_effect=lambda:dict(old)))
        (b/name).write_text(json.dumps(doc,sort_keys=True,indent=2))
        with self.assertRaisesRegex(ValueError,'under tmp'):
            cc.save([a],repeat=[b],out=cc.ROOT/'outside')
        real=Path.open
        def faulty(path,*args,**kwargs):
            if path.name=='snapshot_id.py' and args==('xb',):
                raise OSError('Simulated disk fault')
            return real(path,*args,**kwargs)
        with patch.object(Path,'open',faulty),self.assertRaisesRegex(OSError,'disk fault'):
            cc.save([a],repeat=[b],out=out)
        self.assertEqual(set(out.parent.iterdir()),{a,b})
        cc.save([a],repeat=[b],out=out)
        raw=(out/'AppleCatalogs.zip').read_bytes()
        self.assertIn(cc.sha(raw),(out/'snapshot_id.py').read_text())
        with zipfile.ZipFile(out/'AppleCatalogs.zip') as archive:
            self.assertEqual(set(json.loads(archive.read('sources.json'))),{'other',name[:-5]})
        with self.assertRaises(FileExistsError):
            cc.save([a],repeat=[b],out=out)
        cc.save([b],repeat=[a],out=out.parent/'reverse')
        self.assertEqual(raw,(out.parent/'reverse/AppleCatalogs.zip').read_bytes())

    def test_historical_rejection_does_not_authorize_other_subsets(self):
        from partial_survey import TARGET, REJECTED, check_survey, denied_for
        from compile_catalogs import sha
        self.assertEqual(denied_for(TARGET), {'MySIM.bundle'})
        self.assertFalse(denied_for(TARGET+'a'))
        rows={f'File{i}.bundle':dict(hash=sha(str(i).encode())) for i in range(304)}
        data=dict(count=305,errors={'MySIM.bundle':dict(REJECTED)},packages=rows)
        for change in ({}, dict(count=304,errors={}),
                       dict(errors={},packages={**rows,'MySIM.bundle':{}}),
                       dict(errors={'MySIM.bundle':dict(REJECTED,fingerprint='0'*64)})):
            with self.subTest(change=list(change)), self.assertRaises(ValueError):
                check_survey(dict(data,**change),TARGET)
        with self.assertRaises(ValueError):
            check_survey(data,TARGET+'a')
        check_survey(dict(data,count=304,errors={}),TARGET+'a')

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

    def test_online_comparison_does_not_duplicate_the_read_only_database(self):
        key=('iPhone18,1','24B156','V53AP','MTS_ru.bundle')
        expected=snapshot.lookup(*key)
        self.assertTrue(expected)
        with patch.object(reference,'fingerprint',return_value=expected):
            self.assertEqual(origin.witness(*key,{}),expected)
            self.assertTrue(origin.whole_original({}))
        with self.assertRaises(IntegrityError):
            origin.witness(*key,{'changed':b'no'})
        self.assertEqual(origin.expected(*key),expected)
        self.assertFalse(origin._expected)

    def test_conflicting_session_result_leaves_the_first_read_intact(self):
        key=('iPad13,2','99Z100','j308','Example.bundle')
        prior=hashlib.sha256(b'parallel read').digest()
        def finish_other(*k):
            origin._expected.setdefault(k,prior)
            return None
        with patch.object(origin,'expected',side_effect=finish_other), self.assertRaises(IntegrityError):
            origin.witness(*key,{'Info.plist':b'another'})
        self.assertEqual(origin.expected(*key),prior)

    def test_independent_lookup_never_leaves_a_stale_cross_device_result(self):
        from concurrent.futures import ThreadPoolExecutor
        store=origin._SessionReferences()
        key=('iPhone18,1','99Z100','v53','Test.bundle')
        other=('iPad13,2','99Z100','j308','Test.bundle')
        digests=[hashlib.sha256(str(n).encode()).digest() for n in range(256)]
        with ThreadPoolExecutor(8) as pool:
            results=list(pool.map(lambda value:store.setdefault(key,value),digests))
        accepted=results[0]
        self.assertEqual(set(results),{accepted})
        self.assertEqual(len(store),1)
        self.assertEqual([x for x in digests if store.contains(x)],[accepted])
        self.assertIsNone(store.get(other))
        self.assertEqual(store.setdefault(other,accepted),accepted)
        self.assertEqual(len(store),2)
        self.assertIsNone(store.get((*key[:-1],'test.bundle')))
        store.clear()
        self.assertFalse(store.contains(accepted))
        self.assertIsNone(store.get(other))
        self.assertFalse(store)

    def test_source_badge_needs_an_unambiguous_description(self):
        cdn=dict(device='iPhone18,1',build='25A123',hardware='v53',bundle='Test.bundle',
                 version='75.0',index_ios='28.0')
        row=dict(cdn=cdn,path='cdn/iPhone18,1/25A123/v53/75.0/Test.bundle',identifier='com.apple.Test',
                 version='75.0',build='25A123',ios='28.0')
        origin.witness('iPhone18,1','25A123','v53','Test.bundle',{'example':b'raw'})
        self.assertTrue(origin.confirmed(row))
        for change in (dict(path=row['path'].replace('v53','v54')),dict(path=''),
                       dict(path=row['path']+'/unexpected'),dict(version='74.0'),dict(ios='27.4'),
                       dict(build='24C69'),dict(cdn=dict(cdn,version='72.0')),
                       dict(cdn={}),dict(cdn=dict(cdn,hardware=[])),dict(cdn=dict(cdn,device={})),
                       dict(cdn=dict(cdn,bundle=None)),dict(cdn=dict(cdn,hardware=None))):
            with self.subTest(change=change):
                self.assertFalse(origin.confirmed(dict(row,**change)))
        self.assertFalse(origin.confirmed(None))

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
        with (tls.reference_session() as state,patch.object(tls,'_ReferenceConnection') as conn,
              patch('socket.create_connection',side_effect=AssertionError('No network')),
              patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'0'})):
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
