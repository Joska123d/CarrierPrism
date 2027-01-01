"""Independent checks for Windows source archives on all CI hosts."""
from hashlib import sha256
from pathlib import Path
import tempfile
import unittest
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'dev'))
import verify_tree
import module_sources


class ProductConsistency(unittest.TestCase):
    def test_inactive_marker_cannot_replace_the_actual_version(self):
        import release_info as info
        from unittest.mock import patch
        from contextlib import redirect_stdout
        import io
        version=info.ET.parse(info.ROOT/'app/CarrierSelector.csproj').findtext('./PropertyGroup/Version')
        original=info.text
        for path,marker in (('engine/lib/carrier_app.py',f'APP_VERSION = "{version}"'),
                            ('engine/lib/carrier_cdn/http.py',f'USER_AGENT = "CarrierPrism/{version}"'),
                            ('dev/portable82.py',f"NAME='CarrierPrism-{version}-Portable-Windows-x64.zip'"),
                            ('dev/preview82.py',f"zipname='CarrierPrism-{version}-Portable-Windows-x64.zip'")):
            data=original(path)
            wrong=marker.replace(version,'0.0.0')
            for stale in ('# '+marker+'\n'+wrong,marker+'\n'+wrong,marker+'\n'+marker):
                changed=data.replace(marker,stale,1)
                self.assertNotEqual(data,changed)
                with self.subTest(path=path,case=stale):
                    with patch.object(info,'text',side_effect=lambda p:changed if p==path else original(p)):
                        with redirect_stdout(io.StringIO()),self.assertRaises((ValueError,AssertionError)):
                            info.check()

    def test_every_download_link_in_announcement_must_use_the_correct_asset(self):
        import release_info as info
        from unittest.mock import patch
        from contextlib import redirect_stdout
        import io
        path='dev/details82.txt'
        original=info.text
        version=info.ET.parse(info.ROOT/'app/CarrierSelector.csproj').findtext('./PropertyGroup/Version')
        for part,wrong in [('StartCheck-x64.zip','StartChek-x64.zip'),
                           (f'-{version}-Guide.html','-0.1.0-Guide.html'),
                           ('github.com/Joska123d/CarrierPrism/releases/download','invalid.example/CarrierPrism/releases/download')]:
            changed=original(path).replace(part,wrong,1)
            self.assertNotEqual(original(path),changed)
            with self.subTest(part=part):
                with patch.object(info,'text',side_effect=lambda p:changed if p==path else original(p)):
                    with redirect_stdout(io.StringIO()),self.assertRaises((ValueError,AssertionError)):
                        info.check()


class AdapterSources(unittest.TestCase):
    def setUp(self):
        home = Path(self.enterContext(tempfile.TemporaryDirectory())).resolve()
        self.src = home / 'engine'
        self.src.mkdir()
        self.rows = {'pure': [], 'scripts': []}
        for name, file in (('adapter_start', 'adapter_start.py'), ('worker', 'worker.py'),
                           ('store', 'lib/store/__init__.py'), ('store.open', 'lib/store/open.py')):
            path = self.src / file
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text('pass')
            boot = name == 'adapter_start'
            section = 'scripts' if boot else 'pure'
            self.rows[section].append([name, str(path), 'PYSOURCE' if boot else 'PYMODULE'])
        self.third = home / 'third.py'
        self.third.write_text('pass')

    def test_package_boundary(self):
        self.rows['pure'].extend([['outside', str(self.third), 'PYMODULE'],
                                  ['namespace', '-', 'PYMODULE']])
        self.assertEqual(module_sources.check_sources(self.src, self.rows), {'store', 'store.open'})
        (self.src / 'lib/store.py').write_text('pass')
        with self.assertRaisesRegex(ValueError, 'duplicate'):
            module_sources.check_sources(self.src, self.rows)

    def test_module_identity(self):
        from copy import deepcopy
        worker, package, leaf = self.rows['pure']
        for case in (['store.open', worker[1], 'PYMODULE'],
                     ['store.open', str(self.third), 'PYMODULE'],
                     ['store.open', '-', 'PYMODULE'],
                     ['store.open', leaf[1], 'PYSOURCE'],
                     ['store.missing', str(self.third), 'PYMODULE'],
                     ['foreign', package[1], 'PYMODULE'],
                     ['STORE.open', leaf[1], 'PYMODULE'], worker):
            with self.subTest(case=case[0]), self.assertRaisesRegex(ValueError, 'origin'):
                data = deepcopy(self.rows)
                data['pure'][-1] = case
                module_sources.check_sources(self.src, data)
        for field in ('pure', 'scripts'):
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, 'Missing'):
                module_sources.check_sources(self.src, self.rows | {field: []})

    def test_extra_sources_require_new_inventory(self):
        (self.src / 'lib/store/extra.py').write_text('pass')
        with self.assertRaisesRegex(ValueError, r'Missing.*store\.extra'):
            module_sources.check_sources(self.src, self.rows)


class Files(unittest.TestCase):
    def setUp(self):
        self.home = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.file = self.home / 'app' / 'Сведения.txt'
        self.file.parent.mkdir()
        self.second = self.home / 'NuGet.Config'
        (self.home / 'Source.sha256').write_bytes(b'')
        self.manifest = self.home / 'Source.sha256'
        self.first = self.create(self.file, b'line 1\nline 2\n')
        self.last = self.create(self.second, b'native input')
        self.save(self.first + self.last)

    def save(self, body):
        self.manifest.write_bytes(body.encode('utf-8-sig'))

    def create(self, path, body):
        path.write_bytes(body)
        return f'{sha256(body).hexdigest()}  {path.relative_to(self.home).as_posix()}\n'

    def reject(self):
        with self.assertRaises(ValueError):
            verify_tree.verify(self.home)

    def test_exact(self):
        self.assertEqual(verify_tree.verify(self.home), 2)
        self.file.write_bytes(b'line 1\r\nline 2\r\n')
        self.reject()

    def test_compare_release_archive_without_extracting(self):
        import warnings
        import zipfile
        import stat
        from io import BytesIO
        items=[(p.relative_to(self.home).as_posix(),p.read_bytes())
               for p in (self.file,self.second,self.manifest)]
        key,data=items[0]
        def pack(rows, symlink=False, description=b''):
            buf=BytesIO()
            with warnings.catch_warnings(), zipfile.ZipFile(buf,'w',zipfile.ZIP_DEFLATED) as z:
                warnings.simplefilter('ignore',UserWarning)
                z.comment=description
                for name,raw in rows:
                    if symlink and name==key:
                        name=zipfile.ZipInfo(name)
                        name.create_system=3
                        name.external_attr=(stat.S_IFLNK|0o777)<<16
                    z.writestr(name,raw)
            buf.seek(0)
            return buf
        self.assertEqual(verify_tree.verify(self.home,pack(items[::-1])),2)
        # ZipInfo normalizes backslashes on Windows when writing. Set both
        # on-disk filenames explicitly so this fixture also tests Windows.
        original_zip=pack(items).getvalue()
        self.assertEqual(original_zip.count(key.encode()),2)
        wrong_slash=BytesIO(original_zip.replace(key.encode(),key.replace('/','\\').encode()))
        same_length=b'line 2\nline 1\n'
        altered=items[2][1].decode().replace(sha256(data).hexdigest(),sha256(same_length).hexdigest()).encode()
        for label,archive in (
                ('missing',pack(items[:-1])),
                ('password-free but unlisted',pack(items+[('Data/settings.json',b'{}')])),
                ('duplicate',pack(items+[items[0]])),
                ('directory',pack(items+[('app/',b'')])),
                ('changed case',pack([(key.upper(),data),*items[1:]])),
                ('non-canonical',pack([('app/../'+key,data),*items[1:]])),
                ('separator',wrong_slash),
                ('extra bytes',pack([(key,data+b'x'),*items[1:]])),
                ('same length',pack([(key,same_length),*items[1:]])),
                ('altered manifest and file',pack([(key,same_length),items[1],(items[2][0],altered)])),
                ('alias',pack(items,True)),
                ('unexpected comment',pack(items,description=b'private'))):
            with self.subTest(case=label),self.assertRaises(ValueError):
                verify_tree.verify(self.home,archive)
        self.assertEqual(verify_tree.verify(self.home),2)

    def test_incomplete_or_extra(self):
        self.file.rename(self.home / 'extras')
        self.reject()
        (self.home / 'extras').rename(self.file)
        self.assertEqual(verify_tree.verify(self.home), 2)
        self.create(self.home / 'extra', b'')
        self.reject()

    def test_bad_rows(self):
        for row in ('', self.last, self.first.upper(), self.first[1:],
                    self.first.replace('app/', '../'), self.first.replace('app/', 'App/'),
                    self.first.replace('app/', 'C:/'), self.first + self.first):
            with self.subTest(row=row):
                self.save(row + self.last)
                self.reject()

    def test_local_data_even_if_listed(self):
        for name in ('DaTa', 'tmp', 'artifacts', 'obj', '.git', '__pycache__'):
            with self.subTest(name=name), tempfile.TemporaryDirectory(dir=self.home) as local:
                path = Path(local) / name / 'file'
                path.parent.mkdir()
                self.save(self.first + self.last + self.create(path, b'example'))
                self.reject()

    def test_posix_names_cannot_break_windows_checkout(self):
        if sys.platform == 'win32':
            # These paths cannot be created via the Windows API.
            self.assertTrue(all(verify_tree.DEVICE.fullmatch(x) for x in ('CoM1', 'nul', 'lPt²')))
            return
        for name in ('con', 'foo:bar', 'a.', 'lpt1.css', 'x\\y', 'Nuget.config', 'a\x0fb'):
            with self.subTest(name=name):
                other = self.home / name
                if other.exists():
                    continue
                try:
                    self.save(self.first + self.last + self.create(other, b'example'))
                    self.reject()
                finally:
                    other.unlink(missing_ok=True)
        link = self.home / 'link'
        link.symlink_to(self.file)
        self.save(self.first + self.last + self.first.replace('app/Сведения.txt', 'link'))
        self.reject()


if __name__ == '__main__':
    unittest.main()
