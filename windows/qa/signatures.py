"""Read-only Apple verifier regressions. Offline, no phone or IPSW needed."""
from pathlib import Path
import contextlib
import hashlib
import json
import os
import plistlib
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / 'engine'), str(ROOT / 'engine/lib')]
os.environ.update(USBMUXD_SOCKET_ADDRESS='127.0.0.1:0', CARRIER_CDN_OFFLINE='1')
from tools import build_selector_ipcc as verify
from carrier_cdn.cache import BundleCache, validate_bundle
from carrier_cdn.provider import DynamicProvider
from carrier_cdn.errors import IntegrityError, SignatureError
import cs_packages as packs
import carrier_app as core


class SignatureTests(unittest.TestCase):
    def test_os_titles(self):
        from carrier_cdn.os_labels import os_title,remember
        self.assertEqual(os_title('iPhone18,1','24D5036h','27.4'),'iOS 27.4 beta 1 (24D5036h)')
        self.assertEqual(os_title('iPad13,2','24D5036h'),'iPadOS 27.4 beta 1 (24D5036h)')
        self.assertEqual(os_title('iPhone18,1','24C65'),'iOS 27.3 RC (24C65)')
        self.assertEqual(os_title('iPad13,2','24C69'),'iPadOS 27.3 (24C69)')
        self.assertEqual(os_title('iPad13,2','24D5036h','27.3'),'iPadOS 27.3 (24D5036h)')
        for build in ('24C5049d','24C5049f'):
            self.assertEqual(os_title('iPhone18,1',build),f'iOS 27.3 beta 2 ({build})')
        remember('iPad99,9',[dict(version='29.2',build='26B5050a',channel='beta',label='29.2 beta 5 · OTA')])
        remember('iPad99,9',[dict(version='29.2',build='26B5050a',channel='local',label='29.2')])
        self.assertEqual(os_title('iPad99,9','26B5050a'),'iPadOS 29.2 beta 5 (26B5050a)')
        self.assertEqual(os_title('iPhone99,1','26B5050a'),'iOS · версия неизвестна (26B5050a)')

    def test_published_vectors(self):
        """Actual public SHA-384 digests and CBSignature3 values from Apple CDN."""
        old, new = verify.APPLE_PRODUCTION_P384, verify.APPLE_24D_P384
        self.assertEqual(hashlib.sha256(new).hexdigest(),
                         'cabad8c29d33a260b175daf1472652e93674bdfdbe2ec24e2278cf35044cf485')
        vectors = json.loads(Path(__file__).with_suffix('.json').read_bytes())
        self.assertEqual([x['version'] for x in vectors], ['74.0', '74.5.1', '74.5'])
        for record, expected in zip(vectors, [old, new, new], strict=True):
            self.assertTrue(record['origin'].startswith('https://updates.cdn-apple.com/'))
            self.assertEqual(len(record['groups']), 2)
            for group in record['groups']:
                with self.subTest(bundle=record['bundle'], version=record['version'], group=group['group']):
                    sig = bytes.fromhex(group['signature'])
                    digest = bytes.fromhex(group['sha384'])
                    self.assertEqual(verify._verify_group((old, new), sig, digest), expected)
                    for keys, raw, dg in [
                        ((old if expected == new else new,), sig, digest),
                        ((old, new), sig, bytes([digest[0] ^ 1]) + digest[1:]),
                        ((old, new), sig[:-2], digest),
                        ((), sig, digest)
                    ]:
                        with self.assertRaises(verify.BundleSignatureError):
                            verify._verify_group(keys, raw, dg)

    def setUp(self):
        sig = plistlib.dumps(dict(CBSignature3=b'not a signature'))
        self.files = {
            'Info.plist': plistlib.dumps(dict(CFBundleVersion='74.5.1', CFBundleIdentifier='com.apple.Test_xy')),
            'carrier.plist': plistlib.dumps(dict(CarrierName='Example')),
            'overrides_X1.plist': plistlib.dumps({}),
            'overrides_X1.der.pri': b'binary',
            'signatures/common.plist': sig,
            'signatures/overrides_X1.plist': sig,
        }

    def test_older_versions_do_not_gain_the_new_pin(self):
        for version in ('73.0', '74.0.2', '74.4', '74.5beta', '999', b'75.0'):
            self.files['Info.plist'] = plistlib.dumps(dict(CFBundleVersion=version))
            self.assertEqual(verify._trusted_signers(self.files), (verify.APPLE_PRODUCTION_P384,))

    def test_same_signer_for_whole_package(self):
        for key in verify.APPLE_24D_P384, verify.APPLE_PRODUCTION_P384:
            # Exercise the grouping policy separately from the real vectors above.
            with patch.object(verify, '_verify_group', side_effect=[key, verify.BundleSignatureError()]) as check:
                with self.assertRaises(verify.BundleSignatureError):
                    verify.verify_apple_signatures(self.files)
                self.assertEqual(check.call_count, 2)
                self.assertEqual(check.call_args_list[1].args[0], (key,))

    def test_invalid_missing_unsigned_unknown(self):
        with self.assertRaises(verify.BundleSignatureError):
            verify.verify_apple_signatures(self.files)
        for sig in (b'', b'broken', plistlib.dumps({}), plistlib.dumps([]),
                    plistlib.dumps(dict(CBSignature3='text')), plistlib.dumps(dict(CBSignature3=b''))):
            files = {**self.files, 'signatures/common.plist': sig}
            with self.assertRaises(verify.BundleSignatureError):
                verify.verify_apple_signatures(files)
        for missing in ('Info.plist', 'carrier.plist', 'signatures/common.plist', 'signatures/overrides_X1.plist'):
            with self.assertRaises(verify.BuildError):
                verify.verify_apple_signatures({k:v for k,v in self.files.items() if k != missing})
        for name in ('signatures/overrides_Extra.plist', 'overrides_X2.der.pri', 'key.pem',
                     'signatures/new_key.plist', 'nested/extra.plist'):
            with self.assertRaises(verify.BuildError):
                verify.verify_apple_signatures({**self.files, name:b'junk'})

    def test_broken_download_and_offline_read_keep_original(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            packet = root / 'source' / 'Test_xy.bundle'
            for name, value in self.files.items():
                target = packet / name
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(value)
            with self.assertRaises(SignatureError) as invalid:
                validate_bundle(packet, 'com.apple.Test_xy', '74.5.1')
            message = core.explain_error(invalid.exception)
            self.assertIn('подписи Apple', message)
            self.assertNotIn(str(root), message)
            cdn = dict(device='iPhone17,2', hardware='d94', build='24D5036h',
                       version='74.5.1', bundle=packet.name, index_ios='27.4')
            row = dict(cdn=cdn, identifier='com.apple.Test_xy')
            provider = DynamicProvider(cache_root=root / 'test', index_root=root / 'index',
                                       fetcher=Mock(return_value=packet))
            previous = provider.cache.entry_dir(cdn['device'], cdn['build'], cdn['version'],
                                                packet.name, hardware=cdn['hardware'])
            previous.mkdir(parents=True)
            data = previous / 'existing'
            data.write_bytes(b'preserve me')
            with self.assertRaises(IntegrityError):
                provider.materialize(row, offline=True)
            # A stale caller cannot re-enable repairs after the provider
            # switched offline. Re-enable the simulated provider explicitly.
            with self.assertRaises(IntegrityError):
                provider.materialize(row, offline=False)
            provider.fetcher.assert_not_called()
            self.assertEqual(data.read_bytes(), b'preserve me')
            provider.offline=False
            with self.assertRaises(SignatureError):
                provider.materialize(row, offline=False)
            self.assertEqual(data.read_bytes(), b'preserve me')

    def test_repair_restores_previous_directory_on_commit_error(self):
        with tempfile.TemporaryDirectory() as temp:
            cache = BundleCache(Path(temp) / 'data')
            source = Path(temp) / 'example'
            source.mkdir()
            (source / 'test').write_bytes(b'test')
            ident = ('iPhone17,2', '24D5036h', '74.5.1', 'Test_xy.bundle')
            dest = cache.entry_dir(*ident, hardware='d94')
            dest.mkdir(parents=True)
            (dest/'existing').write_bytes(b'previous')
            original = Path.rename
            def simulate(path, target):
                if path.name == dest.name and path.parent.name.startswith('.stage-'):
                    raise OSError('disk error while publishing')
                return original(path, target)
            with patch('carrier_cdn.cache.validate_bundle', return_value={'common':'test'}), \
                 patch.object(Path, 'rename', simulate), self.assertRaises(OSError):
                cache.put(source, *ident, 'com.apple.Test_xy', '', hardware='d94')
            self.assertEqual((dest/'existing').read_bytes(), b'previous')
            self.assertEqual(list(dest.parent.iterdir()), [dest])

    def test_stop_after_three_consecutive_failures(self):
        request = Mock(amount=0)
        request.stopped.return_value = False
        provider = Mock()
        provider.materialize.side_effect = SignatureError()
        provider.profiles.return_value = [dict(label=f'Test {i}', key=str(i)) for i in range(10)]
        target = dict(product='iPhone17,2', hardware='D94AP', build='24D5036h', version='27.4')
        with patch.object(packs.integration, 'provider', return_value=provider), \
             patch.object(packs.core, 'device_operation_lock', contextlib.nullcontext), \
             patch.object(packs, 'batch_bundle_fetcher', return_value=contextlib.nullcontext()), \
             patch.object(packs, 'public_id', side_effect=lambda r:r['key']):
            report = packs.download(Mock(), target, dict(mode='all', keys=[]), request)
        self.assertEqual((report['status'],report['saved'],len(report['issues'])), ('failed',0,3))
        self.assertIn('iOS 27.4 beta 1 (24D5036h)', report['issues'][0]['reason'])
        self.assertIn('без проверки 7', report['issues'][-1]['reason'])
        self.assertEqual(provider.materialize.call_count, 3)


if __name__ == '__main__':
    unittest.main()
