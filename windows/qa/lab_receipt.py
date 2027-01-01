"""Never accept a desktop test that only exited without an assertion error."""
import tempfile
from pathlib import Path
import unittest

from desktop import require_result
import desktop
import hashlib
import desktop_matrix as matrix


class DesktopResult(unittest.TestCase):
    def setUp(self):
        self.home = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.file = self.home / 'lab.log'

    def test_completed(self):
        for newline in ('\n', '\r\n'):
            self.file.write_bytes(newline.join(
                ('START filtertoggle', 'OK press', 'PASS filtertoggle', '')).encode('utf-8-sig'))
            require_result(self.home, 'filtertoggle')

    def test_confirmwire_uses_the_selected_corpus(self):
        body=b'{"type":"confirm"}\n{"type":"confirm"}\n'
        (self.home/'capture.ndjson').write_bytes(body)
        raw,count=desktop.prompt_fixture(self.home,'capture.ndjson','2')
        self.assertEqual(len(body),len(raw))
        self.assertEqual(hashlib.sha256(body).digest(),hashlib.sha256(raw).digest())
        self.assertEqual(count,2)
        for count in ('0','-1','1','3','2.0','', ' 2'):
            with self.subTest(count=count), self.assertRaises(ValueError):
                desktop.prompt_fixture(self.home,'capture.ndjson',count)

    def test_refuse_an_unrelated_return_fixture(self):
        body=b'{"lines":{"kOne":{}}}\n{"lines":{"kTwo":{}}}\n'
        path=self.home/'check.ndjson'
        path.write_bytes(body)
        self.assertEqual(desktop.return_fixture(self.home,path.name,'2'),(body,2))
        with self.assertRaises(FileNotFoundError):
            desktop.return_fixture(self.home,'missing.ndjson')
        for name,count in (('../check.ndjson',None),(str(path),None),(path.name,'3'),(path.name,'0')):
            with self.subTest(name=name,count=count),self.assertRaises(ValueError):
                desktop.return_fixture(self.home,name,count)
        for invalid in (b'',b' ',b'{"lines":{}}',b'{"lines":{"other":{}}}',b'{"type":"confirm"}',
                        b'{"lines":{"kOne":"value"}}',b'{"lines":{"kOne":{}},"other":0}',
                        b'{"lines":null}',b'null',b'[]',body+b'\n',body+b'\xff'):
            path.write_bytes(invalid)
            with self.subTest(size=len(invalid)),self.assertRaises(ValueError):
                desktop.return_fixture(self.home,path.name)

    def test_published_archive_set_requires_each_revision(self):
        from archive_history import history,prism,validate_set
        rows=history()
        self.assertEqual(len(prism()),18)
        self.assertEqual(len(rows),22)
        self.assertEqual([x["sha256"] for x in rows if x["version"]=="8.14.1"],
                         ["9ba2606ddacb53f900c531fc9671c3413770b1769611cf2e072c536491cde353"])
        self.assertEqual([x["sha256"] for x in rows if x["version"]=="8.14.0"],
                         ["8b73924ef968c6c5c9cbd9e301ea630f80f1e902240a58415914ca063410c41c"])
        self.assertEqual([x["sha256"] for x in rows if x["version"]=="8.13.1"],
                         ["f045bf260d56c26cb8a905f7bb3ba604134e7743c67518cba0ad958ef50db888"])
        for bad in ([],rows[:-1],rows+[rows[0]],rows[1:]+[rows[-1]]):
            with self.assertRaises(ValueError):
                history(bad)
        for key,value in [('sha256','x'*64),('revision',True),('size',False),
                          ('version','8.6.1'),('url',rows[1]['url']),('state','pending')]:
            with self.subTest(key=key),self.assertRaises(ValueError):
                history([{**rows[0],key:value},*rows[1:]])
        for key in ('8.6.1','8.10.0','8.11.0','8.12.0','8.13.0','8.13.1','8.14.0','8.14.1'):
            set_=[row for row in rows if row['version']==key]
            with self.assertRaises(FileNotFoundError):
                validate_set(self.home,set_)
        sample=rows[0]
        archive=self.home/sample['url'].rsplit('/',1)[1]
        archive.write_bytes(b'wrong')
        with self.assertRaises(ValueError):
            validate_set(self.home,[sample])
        with self.assertRaises(ValueError):
            validate_set(self.home,[dict(sample,size=5)])
        with self.assertRaises(ValueError):
            validate_set(self.home,[])
        plan={'router':'0'*64,'groups':{'screen':['projectcheck']}}
        data=b'START projectcheck\nOK renamed local ZIP can match\nPASS projectcheck\n'
        self.file.write_bytes(data)
        row=dict(mode='projectcheck',router='0'*64,build='a'*64,trace=str(self.file),
                 status='PASS',exit=0,sha256=hashlib.sha256(data).hexdigest())
        with self.assertRaisesRegex(ValueError,'published archive'):
            matrix.verify(plan,[row],'a'*64,['screen'])

    def test_inventory_and_transport(self):
        batches=matrix.inventory()
        names=matrix.required(batches)
        self.assertGreaterEqual(len(names),354)
        self.assertTrue({'returnwire','returnparser','returnshift'}<=set(names))
        self.assertEqual(len(names),len(set(names)))
        self.assertEqual(set(batches['groups']['network']),matrix.NETWORK)
        self.assertEqual(set(batches['groups']['simulator']),matrix.USB_SIMULATOR)
        self.assertTrue({'actualprojectweb','actualoffline','actualstop','actualreleaseweb'}<=matrix.NETWORK)
        self.assertTrue({'actualreleaseoffline','actualprojectoffline'}<=set(batches['groups']['offline']))
        self.assertEqual('0',matrix.settings('cpulegacy')['DOTNET_EnableAVX2'])
        self.assertEqual({},matrix.settings('cpucontrol'))
        self.assertEqual('1',matrix.settings('projectcheck')['CS_QA_ARCHIVES'])
        for bad in [[],['network','network'],['network','typo']]:
            with self.assertRaises(ValueError):
                matrix.required(batches,bad)
        sample='public static int Run(string dir)\n// if(mode=="removed")\n'
        sample+='if(mode=="single"){}\nif(mode is "double" \n or "tablet"){}\n'
        sample+='/* mode=="disabled" */ if(mode is not ("render")) {}'
        self.assertEqual(matrix.declared(sample),{'single','double','tablet'})
        with self.assertRaises(ValueError):
            matrix.declared(sample+' if(mode=="unsupported-mode"){}')

    def test_matrix_requires_one_build_and_complete_receipts(self):
        names=['first','second']
        plan={'router':'0'*64,'groups':{'screen':names}}
        build='1'*64
        rows=[]
        for mode in names:
            path=self.home/(mode+'.log')
            raw=('START '+mode+'\nPASS '+mode+'\n').encode()
            path.write_bytes(raw)
            rows.append(dict(mode=mode,router=plan['router'],build=build,status='PASS',
                             exit=0,trace=str(path),sha256=hashlib.sha256(raw).hexdigest()))
        check=lambda items:matrix.verify(plan,items,build,['screen'])
        self.assertEqual(check(rows),2)
        for altered in (rows[:1],rows*2,[rows[0],rows[0]],rows+[dict(rows[0],mode='extra')]):
            with self.assertRaises(ValueError):
                check(altered)
        for field,value in [('router','4'*64),('build','2'*64),('exit',3),('exit',False),
                            ('sha256','3'*64),('status','RUNNING'),('trace',rows[0]['trace'])]:
            with self.subTest(field=field), self.assertRaises(ValueError):
                check([rows[0],{**rows[1],field:value}])
        Path(rows[0]['trace']).write_bytes(b'START first\n')
        with self.assertRaises(ValueError):
            check(rows)
        rows[0]['sha256']=hashlib.sha256(b'START first\n').hexdigest()
        with self.assertRaises(RuntimeError):
            check(rows)

    def test_confirmwire_refuses_missing_or_wrong_inputs(self):
        with self.assertRaises(FileNotFoundError):
            desktop.prompt_fixture(self.home,'absent.ndjson')
        for name in ('','..','../bad.ndjson','wrong.txt','a/b.ndjson','x:bad.ndjson',
                     str(self.home/'capture.ndjson')):
            with self.subTest(name=name), self.assertRaises(ValueError):
                desktop.prompt_fixture(self.home,name)
        for body in (b'',b' ',b'{}',b'{"type":"end"}',b'null',b'[]',b'{"type":"confirm"}\n\n',
                     b'{"type":"confirm"}\n{"type":',b'\xff',b'0'*(8*1024*1024+1)):
            (self.home/'capture.ndjson').write_bytes(body)
            with self.subTest(size=len(body)), self.assertRaises(ValueError):
                desktop.prompt_fixture(self.home,'capture.ndjson')

    def test_no_result(self):
        with self.assertRaises(FileNotFoundError):
            require_result(self.home, 'screens')
        start, end = 'START screens', 'PASS screens'
        for rows in ([], [start], [end], [end, start], [start, start, end], [start, end, end],
                     [start, end, 'Unhandled failure'], [start, 'Dispatcher error X', end],
                     [start, 'PASS keyboard'], [start, 'PASS screens extra'], [start, end, 'late']):
            self.file.write_bytes(('\n'.join(rows)+'\n').encode())
            with self.subTest(rows=rows), self.assertRaises(RuntimeError):
                require_result(self.home, 'screens')


if __name__ == '__main__':
    unittest.main()
