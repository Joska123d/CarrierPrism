"""Regression coverage for reading a profile without relying on a Windows path spelling."""
import contextlib
import os
from pathlib import Path
import stat
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT / 'engine'), str(ROOT / 'engine/lib')]
os.environ['USBMUXD_SOCKET_ADDRESS'] = '127.0.0.1:0'

from temp_alias import short_name
from carrier_cdn import ipsw
from carrier_cdn.errors import DynamicError

BUNDLE = 'Example.bundle'


class Node:
    """Small APFS fixture. No network, cache, device, or package signature is required."""

    def __init__(self, name, data=None, children=()):
        self.name, self.data, self.children = name, data, children

    def get_file_mode(self):
        return stat.S_IFDIR if self.data is None else stat.S_IFREG

    def get_number_of_sub_file_entries(self):
        return len(self.children)

    def get_sub_file_entry(self, n):
        return self.children[n]

    def get_name(self):
        return self.name

    def get_size(self):
        return len(self.data)

    def read_buffer(self, size):
        return self.data[:size]


def image(*entries):
    reader = object.__new__(ipsw.AEAImage)
    reader.carrier_directory = lambda status: (None, None)
    reader.manifest = {'device': 'iPhone17,2'}
    reader._volume = Mock()
    reader._volume.get_file_entry_by_path.return_value = Node(BUNDLE, children=entries)
    return reader


class BundlePaths(unittest.TestCase):
    def setUp(self):
        self.temp = self.enterContext(tempfile.TemporaryDirectory())
        self.folder = Path(self.temp).resolve() / 'Временные файлы Windows'
        self.folder.mkdir()
        self.reader = image(Node('Info.plist', b'example'), Node('_CodeSignature', children=[
            Node('CodeResources', b'\x00\xffverified bytes'), Node('empty', b'')]),
            Node('ru.lproj', children=[Node('Профиль.strings', 'Сеть'.encode())]))

    def check_copy(self, destination):
        reference = self.reader.reference_files(BUNDLE)
        actual = self.reader._read_bundle(BUNDLE, destination)
        self.assertEqual(actual, reference)
        self.assertEqual(actual['_CodeSignature/CodeResources'], b'\x00\xffverified bytes')
        disk = {p.relative_to(destination).as_posix(): p.read_bytes()
                for p in destination.rglob('*') if p.is_file()}
        self.assertEqual(disk, reference)
        self.assertEqual(len(disk), 4)

    def test_normal_unicode_destination(self):
        self.check_copy(self.folder / BUNDLE)

    def test_relative_root_and_nested_filenames(self):
        with contextlib.chdir(self.folder.parent):
            self.check_copy(Path(self.folder.name) / BUNDLE)

    def test_windows_short_name_and_full_name_are_equivalent(self):
        alias = short_name(self.folder)
        if alias is None:
            self.skipTest('No independent NTFS 8.3 alias on this volume')
        self.check_copy(alias / BUNDLE)
        self.assertTrue((self.folder / BUNDLE / 'Info.plist').is_file())

    def test_invalid_names_cannot_escape(self):
        for n in ('', '.', '..', 'a/b', 'a\\b', 'a:b', 'a\x00b'):
            with self.subTest(name=n), self.assertRaises(DynamicError):
                image(Node(n, b'a')).reference_files(BUNDLE)
        with self.assertRaises(DynamicError):
            image(Node('..', b'oops'))._read_bundle(BUNDLE, self.folder / BUNDLE)
        self.assertEqual(list((self.folder / BUNDLE).iterdir()), [])

    def test_duplicate_and_existing_files_not_replaced(self):
        target = self.folder / BUNDLE
        with self.assertRaises(DynamicError):
            image(Node('Info', b'one'), Node('Info', b'two'))._read_bundle(BUNDLE, target)
        with self.assertRaises(DynamicError):
            self.reader._read_bundle(BUNDLE, target)
        self.assertEqual((target / 'Info').read_bytes(), b'one')

    def test_redirected_destination_is_rejected_before_writing(self):
        target = self.folder / BUNDLE
        with patch('storage_safety.redirected', side_effect=lambda p: p == self.folder):
            with self.assertRaises(DynamicError):
                self.reader._read_bundle(BUNDLE, target)
        self.assertFalse(target.exists())

    def test_depth_size_and_incomplete_reads_are_rejected(self):
        deep = Node('File', b'a')
        for _ in range(16):
            deep = Node('dir', children=[deep])
        for bad in (deep, Node('large', b''), Node('partial', b'a'), Node('link', b'')):
            if bad.name == 'large':
                bad.get_size = lambda: (8 << 20) + 1
            if bad.name == 'partial':
                bad.get_size = lambda: 5
            if bad.name == 'link':
                bad.get_file_mode = lambda: stat.S_IFLNK
            with self.subTest(name=bad.name), self.assertRaises(DynamicError):
                image(bad).reference_files(BUNDLE)


class FailureHandling(unittest.TestCase):
    @patch.object(ipsw,'network_disabled',new=lambda:False)
    def test_interrupted_private_extract_never_becomes_a_receipt(self):
        from carrier_cdn import origin,ota,download_retry as retry
        from gui_backend import BatchBundleFetcher
        import shutil
        target=dict(product='iPhone17,2',build='24D5036h',version='27.4',hardware='D94AP')
        metadata=dict(device=target['product'],build=target['build'],hardware='d94')
        args=dict(metadata,version='27.4',hardware=target['hardware'],identifier='com.apple.Example',bundle=BUNDLE)
        for kind in ('ota','restore'):
            for batch in (False,True):
                for count,allow in ((1,True),(5,True),(5,False)):
                    with (self.subTest(kind=kind,batch=batch,count=count,allow=allow),
                          tempfile.TemporaryDirectory(dir=ROOT/'tmp')as parent):
                        saved=Path(parent)/'unrelated'
                        saved.write_bytes(b'owner')
                        files={f'part{i}':b'data' for i in range(count)}
                        if kind=='ota':
                            reader=ota.OTAImage(metadata,{BUNDLE:files})
                        else:
                            reader=image(*(Node(k,v)for k,v in files.items()))
                            reader.manifest=metadata
                        fetch=BatchBundleFetcher(target) if batch else ipsw.fetch_bundle
                        stopped=lambda:any(Path(parent).glob('cs-cdn-*/*/part0'))
                        with (patch.object(ipsw.tempfile,'gettempdir',return_value=parent),
                              patch.object(ipsw.Discovery,'find',return_value={'urls':['a','b']}),
                              patch.object(origin,'apple_image',side_effect=lambda *_:contextlib.nullcontext((reader,None)))as opened,
                              patch.object(origin,'witness')as received,
                              retry.firmware_download(stopped,self.fail)as policy):
                            policy.index=False
                            policy.interrupt_network=allow
                            if allow:
                                with self.assertRaises(retry.ReadStopped):fetch(**args)
                                received.assert_not_called()
                                if batch:self.assertIsNone(fetch.image)
                            else:
                                result=fetch(**args)
                                received.assert_called_once()
                                self.assertEqual(len(list(result.path.iterdir())),count)
                                self.assertEqual(Path(parent)/result.path.parent.name,result.path.parent)
                                shutil.rmtree(result.path.parent)
                            self.assertEqual(opened.call_count,1)
                        if batch:fetch.close()
                        self.assertEqual(list(Path(parent).iterdir()),[saved])
                        self.assertEqual(saved.read_bytes(),b'owner')
        reader=ota.OTAImage(metadata,{BUNDLE:files})
        with tempfile.TemporaryDirectory(dir=ROOT/'tmp')as temp:
            dest=Path(temp)/BUNDLE
            with patch('storage_safety.redirected',side_effect=lambda p:p==dest.parent),self.assertRaises(DynamicError):
                reader.extract_bundle(BUNDLE,dest)
            self.assertFalse(dest.exists())


    def test_local_errors_are_actionable_and_private(self):
        from carrier_cdn.errors import storage_problem
        from urllib.error import URLError
        import errno
        secret = r'C:\Users\Private\Temp\profile.bundle'
        for e, kind in ((OSError(errno.ENOSPC, 'full', secret), 'space'),
                        (PermissionError(secret), 'access'),
                        (OSError(errno.ENAMETOOLONG, 'long', secret), 'path'),
                        (FileNotFoundError(secret), 'folder'),
                        (OSError(errno.EIO, 'io', secret), 'disk'),
                        (DynamicError('Redirected extraction directory'), 'redirect')):
            with self.subTest(kind=kind):
                reason = storage_problem(e)
                self.assertEqual(reason.kind, kind)
                self.assertNotIn('Private', str(reason))
        for exc in (TimeoutError(), ConnectionResetError(), URLError('offline'), ValueError('bad')):
            self.assertIsNone(storage_problem(exc))

    @patch.object(ipsw,'network_disabled',new=lambda:False)
    def test_both_readers_clean_up_and_keep_failure_type(self):
        from carrier_cdn import origin
        from carrier_cdn.errors import PackageReadError, PackageStorageError, SignatureError
        from gui_backend import BatchBundleFetcher
        target = dict(product='iPhone17,2', build='24D5036h', version='27.4', hardware='D94AP')
        options = dict(device=target['product'], build=target['build'], version=target['version'],
                       hardware=target['hardware'], identifier='com.apple.Example', bundle=BUNDLE)
        for batched in (True, False):
            for cause, expected, tries in (
                    (PermissionError('private path'), PackageStorageError, 1),
                    (ipsw.ReadStopped('stop'), ipsw.ReadStopped, 1),
                    (SignatureError(), SignatureError, 1),
                    (ipsw.IntegrityError('do not retry'), ipsw.IntegrityError, 1),
                    (ValueError('private path'), PackageReadError, 2)):
                with self.subTest(batch=batched, cause=type(cause).__name__), tempfile.TemporaryDirectory() as temp:
                    reader = Mock()
                    reader.extract_bundle.side_effect = cause
                    fetcher = BatchBundleFetcher(target) if batched else ipsw.fetch_bundle
                    with (patch.object(ipsw.Discovery, 'find', return_value={'urls': ['a', 'b']}),
                          patch.object(ipsw.tempfile, 'gettempdir', return_value=temp),
                          patch.object(origin, 'apple_image', side_effect=lambda *_: contextlib.nullcontext((reader, None))),
                          self.assertRaises(expected) as raised):
                        fetcher(**options)
                    self.assertNotIn('private path', str(raised.exception))
                    self.assertEqual(tries, reader.extract_bundle.call_count)
                    self.assertEqual(list(Path(temp).iterdir()), [])
                    if batched:
                        self.assertIsNone(fetcher.image)

    def test_bad_storage_stops_a_large_queue_without_losing_progress(self):
        import cs_packages as packs
        provider = Mock()
        provider.profiles.return_value = [dict(label=str(i)) for i in range(682)]
        provider.display_snapshot.side_effect = contextlib.nullcontext
        provider.materialize.side_effect = [None, PermissionError('private path')]
        request = Mock(amount=0)
        request.stopped.return_value = False
        engine = Mock()
        engine.cache_status.return_value = 'Проверен'
        with (patch.object(packs.integration, 'provider', return_value=provider),
              patch.object(packs.core, 'device_operation_lock', contextlib.nullcontext),
              patch.object(packs, 'batch_bundle_fetcher', return_value=contextlib.nullcontext()),
              patch.object(packs, 'public_id', side_effect=lambda r: r['label']),
              patch.object(packs, 'single_status', return_value={'key': '0', 'state': 'saved'})):
            result = packs.download(engine, {}, dict(mode='all', keys=[]), request)
        self.assertEqual((result['status'], result['total'], result['saved']), ('interrupted', 682, 1))
        self.assertEqual(provider.materialize.call_count, 2)
        self.assertEqual(result['items'], [{'key': '0', 'state': 'saved'}])
        self.assertEqual(result['issues'][0]['kind'], 'access')
        self.assertNotIn('private path', str(result))
        self.assertNotIn('модель', result['interruption'])


if __name__ == '__main__':
    unittest.main(verbosity=2)
