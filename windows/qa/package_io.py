"""Defensive local package I/O tests. No device, borrowed data or web calls."""
import json
import io
import plistlib
import zipfile
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ.update(USBMUXD_SOCKET_ADDRESS='127.0.0.1:0',CARRIER_CDN_OFFLINE='1')

from tools import install_prepared_pair as pair
import carrier_app as app


class Packages(unittest.TestCase):
    def setUp(self):
        self.home=Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.path=self.home/'manifest.json'
        self.one=dict(file='test.ipcc',role='forward',bundle_identifier='com.apple.TEST',
                      bundle_version='74.0',sha256='a'*64)
        self.current=dict(format=2,method='selector-ipcc',selector_fields=['IMSI','ICCID'],
                          selector_sha256='b'*64,packages=[self.one])
        self.old=dict(self.current,format=1,method='paired-ipcc-outer-selector',
                      packages=[dict(self.one,role='revert',file='old.ipcc'),self.one])

    def load(self,data):
        self.path.write_text(data if isinstance(data,str) else json.dumps(data),encoding='utf-8')
        return pair.load_manifest(self.home)

    def try_build(self,digest='b'*64):
        output=self.home/'packages'/'demo-001122334455'/('a'*16)
        output.parent.mkdir(exist_ok=True,parents=True)
        entry=dict(path=str(self.home),identifier='com.apple.TEST',version='74.0')
        with patch.object(app,'state_root',return_value=self.home), \
             patch.object(app,'build_selection',side_effect=lambda args:args.output.mkdir() or 0):
            return app._prepare_package_at(output,entry,{},'demo','a'*64,donor_override=self.home,
                                           expected_digest=digest)

    def test_digest_write_preserves_unrelated_data(self):
        path=self.home/'packages'/'demo-001122334455'/('a'*16+'.digest')
        path.parent.mkdir(parents=True)
        origin=self.home/'keep'
        origin.write_bytes(b'Not a digest')
        os.link(origin,path)
        with self.assertRaises((OSError,app.BuildError)):
            self.try_build()
        self.assertEqual(origin.read_bytes(),b'Not a digest')
        self.assertFalse(path.with_suffix('').exists())
        path.unlink()
        for raw in [b'x'*401,b'Notes',b'\xff']:
            path.write_bytes(raw)
            with self.assertRaises((OSError,app.BuildError)):
                self.try_build()
            self.assertEqual(path.read_bytes(),raw)
            self.assertFalse(path.with_suffix('').exists())

    def test_digest_commit_is_atomic(self):
        path=self.home/'packages'/'demo-001122334455'/('a'*16+'.digest')
        path.parent.mkdir(parents=True)
        path.write_bytes(b'e'*64+b'\r\n')
        with patch.object(os,'replace',side_effect=PermissionError()):
            with self.assertRaises(PermissionError):self.try_build()
        self.assertEqual(path.read_bytes(),b'e'*64+b'\r\n')
        self.assertFalse(list(path.parent.glob('*.tmp')))

    def test_digest_format_and_valid_replacement(self):
        with self.assertRaises((OSError,app.BuildError)):
            self.try_build('incorrect')
        output=self.try_build()
        self.assertEqual(output.with_suffix('.digest').read_bytes(),b'b'*64+b'\n')

    def test_locked_or_unknown_contents_stay_in_place_and_fallback_works(self):
        state={}
        entry=dict(key='demo',path=str(self.home),identifier='com.apple.TEST',version='74.0')
        made=[]
        def create(args):
            args.output.mkdir(parents=True)
            made.append(args.output)
            return 0
        with patch.object(app,'log'),patch.object(app,'selector_digest',return_value='a'*64),\
             patch.object(app,'state_root',return_value=self.home),patch.object(app,'build_selection',side_effect=create):
            first=app._prepare_approved(entry,state,None,self.home,'')
            self.assertTrue(first.is_dir())
            unknown=first/'personal.txt'
            unknown.write_bytes(b'keep')
            (first/'manifest.json').write_bytes(b'{')
            replacement=app._prepare_approved(entry,state,None,self.home,'')
            self.assertNotEqual(first,replacement)
            self.assertEqual(unknown.read_bytes(),b'keep')
            self.assertTrue(replacement.is_relative_to(self.home/'packages-2'))
            for name in app.CACHE_NAMES[2:]:
                (self.home/name).write_bytes(b'occupied')
            with self.assertRaises((PermissionError,app.BuildError)):
                app._prepare_approved(entry,state,None,self.home,'')
            self.assertEqual(len(made),2)

    def test_build_failure_never_commits_partial_package(self):
        root=self.home/'packages'/'demo-001122334455'
        final=root/('a'*16)
        def interrupted(args):
            args.output.mkdir()
            (args.output/'demo.ipcc').write_bytes(b'incomplete')
            self.assertFalse(final.exists())
            raise OSError('Interrupted')
        root.mkdir(parents=True)
        with patch.object(app,'state_root',return_value=self.home),patch.object(app,'build_selection',side_effect=interrupted):
            with self.assertRaisesRegex(OSError,'Interrupted'):
                app._prepare_package_at(final,dict(identifier='com.apple.TEST',version='74.0'),{},
                                        'demo','a'*64,donor_override=self.home)
        self.assertEqual(list(root.iterdir()),[])

    def examine(self, items, root='Payload/test.bundle/'):
        stream=io.BytesIO()
        with zipfile.ZipFile(stream,'w',compression=zipfile.ZIP_DEFLATED) as z:
            z.writestr(root,b'')
            for name,value in items:
                if '\\' in name:
                    # Preserve the literal name. ZipInfo normalizes it on Windows.
                    item=zipfile.ZipInfo(root+name)
                    item.filename=root+name
                    z.writestr(item,value)
                else:
                    z.writestr(root+name,value)
        raw=stream.getvalue()
        (self.home/self.one['file']).write_bytes(raw)
        self.one['sha256']=pair.sha256(raw)
        self.current['selector_sha256']=pair.sha256(root[8:-1].encode())
        return pair.inspect_package(self.home,'forward',self.current)

    def test_preflight_happens_before_plist_and_signature(self):
        for data in [[('Foo',b'x'),('foo',b'y')],[('con.txt',b'x')],[('A/',b'x')],
                     [('A',b''),('a/x',b'x')],[('file.. ',b'')],[('x\\y',b'')],
                     [('sub/'*16+'deep',b'')],[('x',b'x'*(8*1024*1024+1))],
                     [('many/'+str(k),b'x') for k in range(4097)]]:
            with self.subTest(data=data[0][0]), self.assertRaisesRegex(pair.BuildError,'ZIP'):
                self.examine(data)
        with self.assertRaisesRegex(pair.BuildError,'ZIP'):
            self.examine([],root='Payload/extra/test.bundle/')
        with self.assertRaisesRegex(pair.BuildError,'ZIP'):
            self.examine([('size'+str(n),b'x'*(6<<20)) for n in range(3)])

    def test_plist_requires_dict(self):
        for what in [b'hello',plistlib.dumps(['x'])]:
            with self.assertRaisesRegex(pair.BuildError,'Info.plist'):
                self.examine([('Info.plist',what),('carrier.plist',b''),('signatures/common.plist',b'')])

    def test_legacy_roles_and_round_trip(self):
        self.assertEqual(self.load(self.current),self.current)
        self.assertEqual(pair.package_entry_for(self.load(self.old),'forward'),self.one)
        old=dict(self.old)
        old.pop('format')
        old['packages']=[dict(self.one,file=file) for file in ('mts-ru-revert.ipcc','vodafone-ro-forward.ipcc')]
        for item in old['packages']:item.pop('role')
        data=self.load(old)
        self.assertEqual(pair.package_entry_for(data,'revert')['file'],'mts-ru-revert.ipcc')

    def test_invalid_shapes_are_explicit_failures(self):
        body=json.dumps(self.current)
        for value in ([],None,False,True,'null','[', '{"method":"x",'+body[1:],
                      body.replace('"forward"','"x","role":"forward"'),
                      dict(self.current,format=True),dict(self.current,format=1),
                      dict(self.current,selector_sha256='bad'),dict(self.current,packages=[]),
                      dict(self.current,packages=[None]),dict(self.current,packages=[self.one,self.one]),
                      dict(self.old,packages=[self.one,dict(self.one,file='other.ipcc')]),
                      dict(self.old,packages=[self.one,dict(self.one,role='revert',file='TEST.IPCC')]),
                      dict(self.current,extension='x'*(1<<20))):
            with self.subTest(kind=type(value).__name__),self.assertRaises(pair.BuildError):
                self.load(value)

    def test_each_payload_reference_is_local_unique_and_typed(self):
        for proposal in (dict(file='other/data.ipcc'),dict(file='test.txt'),dict(file='c:report.ipcc'),
                         dict(file=None),dict(file='CON.ipcc'),dict(file='test.ipcc '),dict(role='unexpected'),
                         dict(sha256=None),dict(bundle_identifier='unreadable'),dict(bundle_version=True)):
            with self.subTest(proposal=proposal),self.assertRaises(pair.BuildError):
                self.load(dict(self.current,packages=[self.one|proposal]))
        self.load(self.current)
        os.link(self.path,self.home/'alias')
        with self.assertRaises(pair.BuildError):pair.load_manifest(self.home)


if __name__=='__main__':
    unittest.main()
