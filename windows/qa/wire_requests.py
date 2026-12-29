"""The worker accepts one bounded UTF-8 envelope per command."""
from pathlib import Path
import sys,os,io,unittest,json,subprocess
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ.update(CARRIER_CDN_OFFLINE='1',USBMUXD_SOCKET_ADDRESS='127.0.0.1:0')
from cs_service import requests,REQUEST_LIMIT


def line(key=1,name="hello",args=None,**extra):
    return json.dumps(dict(id=key,method=name,args=args or {},**extra),ensure_ascii=False).encode()+b'\n'


class StartupCost(unittest.TestCase):
    def test_local_greeting_defers_firmware_reader(self):
        # A separate interpreter avoids test-order dependence in sys.modules.
        code="""import sys, tempfile
from pathlib import Path
sys.path[:0]=['engine','engine/lib']
with tempfile.TemporaryDirectory() as tmp:
    sys._carrier_home=str(Path(tmp)/'Data')
    import cs_service, cs_operations
    from cs_packages import observe_ranges
    from types import SimpleNamespace
    models=SimpleNamespace(device_models=lambda:[('iPhone18,1','V53AP')])
    view=cs_operations.Workspace(files_only=True,engine=models).intro(True,True)
    assert view['models'] and isinstance(view['versionLists'],dict)
    assert 'carrier_cdn.ipsw' not in sys.modules, 'firmware reader initialized in local view'
    assert 'pyfsapfs' not in sys.modules
    with observe_ranges(lambda *args:None):
        assert 'carrier_cdn.ipsw' in sys.modules
    import carrier_cdn.ipsw as reader
    assert callable(reader.fetch_bundle)
"""
        subprocess.run([sys.executable,'-I','-B','-c',code],check=True,cwd=ROOT,timeout=60)


class FileRoutes(unittest.TestCase):
    def test_file_requests_use_current_handlers_in_both_sessions(self):
        from unittest.mock import patch,Mock,sentinel
        import cs_operations as op
        for offline in (False,True):
            with (
                self.subTest(files_only=offline),
                patch.object(op,'target',return_value=sentinel.firmware) as choose,
                patch.object(op,'catalog',return_value=sentinel.rows) as catalog,
                patch.object(op,'bulletin',return_value={'versions':sentinel.versions}) as bulletin,
                patch.object(op,'download',return_value=sentinel.checked) as transfer,
            ):
                engine=Mock(spec_set=['cache_inventory'])
                session=op.Workspace(files_only=offline,engine=engine)
                self.assertIs(session.execute('inventory',{},None),engine.cache_inventory.return_value)
                engine.cache_inventory.assert_called_once_with()
                versions={'product':'iPhone18,1'}
                self.assertIs(session.execute('versions',versions,None),sentinel.versions)
                bulletin.assert_called_once_with(engine,dict(versions,force=True),None)
                for method,local in [('disk',True),('catalog',False)]:
                    args={'target':{},'previewRows':True,'loadDetails':True}
                    self.assertIs(session.execute(method,args,None),sentinel.rows)
                    choose.assert_called_with(engine,args,local=local)
                    catalog.assert_called_with(engine,sentinel.firmware,None,local,preview=True,details=not local)
                session.pending=sentinel.pending
                args={'target':{},'mode':'selection','keys':['a'*32]}
                self.assertIs(session.execute('download',args,sentinel.request),sentinel.checked)
                choose.assert_called_with(engine,args)
                transfer.assert_called_once_with(engine,sentinel.firmware,args,sentinel.request)
                self.assertIsNone(session.pending)

    def test_no_second_catalog_or_transfer_on_usb_engine(self):
        from gui_backend import Engine
        self.assertFalse({'cached_target_summary','firmware_list','download'} & vars(Engine).keys())


class Presentation(unittest.TestCase):
    def test_text_or_numeric_success_cannot_assert_a_device_outcome(self):
        from gui_backend import operation_outcome
        transcripts=(['После перезагрузки подтверждены:\nГотово.\n'],
                     ['  SIM 1: журнал iPhone сообщил об удалении привязки; \nГотово.\n'],
                     ['Отменено; телефон не изменён.\n'],
                     ['Возврат не требуется; телефон не изменён.\n'])
        for action in ('INSTALL','UPDATE','ROLLBACK','RESTORE','RESET'):
            for code in (False,0,0.0,2,None,3):
                for lines in transcripts:
                    with self.subTest(action=action,code=code,text=lines):
                        self.assertEqual('unconfirmed',operation_outcome(action,code,lines).status)

    def test_only_the_display_copy_is_translated(self):
        from gui_polish import display_text
        from gui_backend import operation_outcome
        raw=['  Отменить можно на следующем шаге: не вводите INSTALL.\n',
             'Отменено; телефон не изменён.\n']
        pretty=display_text(''.join(raw))
        self.assertNotIn('INSTALL',pretty)
        self.assertIn('Устройство не изменено',pretty)
        from operation_result import WriteResult as Result
        for log in (raw,[pretty],[]):
            for op in ('INSTALL','UPDATE','RESTORE','ROLLBACK','RESET'):
                good = Result.RESET_REPORTED if op=='RESET' else Result.PROFILE_REPORTED
                other = Result.PROFILE_REPORTED if op=='RESET' else Result.RESET_REPORTED
                for code,expected in ((Result.CANCELLED,'cancelled'),(Result.UNCHANGED,'unchanged'),
                                      (Result.REJECTED,'failed'),(Result.UNCERTAIN,'unconfirmed'),
                                      (good,'reported'),(other,'unconfirmed')):
                    self.assertEqual(expected,operation_outcome(op,code,log).status)
        self.assertEqual('unconfirmed',operation_outcome('INSTALL',0,raw).status)
        self.assertEqual(pretty,display_text(pretty))

    def test_meaningful_warnings_and_labels_stay_intact(self):
        from gui_polish import display_text
        protected=['iPhone 17 Pro · iOS 27.3 (24C69)', 'Голосовые услуги iPhone на планшет не переносятся.',
                   '⚠ Другая SIM может потерять данные.',
                   'SIM 1 → Vodafone_ro 74.0 · старая версия',
                   'Не удалось сохранить копию. Сохраните папку Data.']
        for line in protected:
            with self.subTest(line=line):self.assertEqual(line,display_text(line))

    def test_receipt_is_not_installation(self):
        from gui_polish import display_text
        for line in ('SIM 1','SIM 2'):
            shown=display_text(line+': передача пакета завершена, iPhone ответил «Complete».')
            self.assertTrue(shown.startswith(line+' · '))
            self.assertIn('проверим',shown)
            self.assertNotIn('установлен',shown)
            self.assertNotIn('Complete',shown)


class Framing(unittest.TestCase):
    def test_exact_limit_is_in_bytes(self):
        base=line(args={'name':'Ё'})
        rows=io.BytesIO(base[:-1]+b' '*(REQUEST_LIMIT-len(base))+b'\n')
        self.assertEqual(list(requests(rows)),[(1,'hello',{'name':'Ё'},None)])
        rows=io.BytesIO(base[:-1]+b' '*(REQUEST_LIMIT*2)+b'\n')
        with self.assertRaises(ValueError):list(requests(rows))
        self.assertEqual(rows.tell(),REQUEST_LIMIT+1)

    def test_rejects_bad_envelopes(self):
        for example in (b'{}',b'[]',line()[:-1],b'\xff\n',line(True),line(-1),line('100'),line(0),
                        line(2**63),line(1,name=True),line(args=[7]),
                        line().replace(b'{',b'{"id": 2, ',1),
                        line().replace(b'{}',b'{"key":"1","key":"2"}'),
                        line().replace(b'{}',b'{"n":1e9999}'),
                        line(args={'x':float("nan")}),line(args={'x':-float("inf")}),
                        line().replace(b'{',b'{"oops": 2, ',1)):
            with self.subTest(case=example[:100]), self.assertRaises(ValueError):
                list(requests(io.BytesIO(example)))

    def test_no_implicit_last_command(self):
        channel=io.BytesIO(line(21)+line(22,'settings',dict(theme='dark'))[:-1])
        values=requests(channel)
        self.assertEqual(next(values)[0],21)
        with self.assertRaises(ValueError):next(values)

    def test_network_policy_is_a_separate_strict_switch(self):
        for value in (True,False):
            frame=line(1,'settings',dict(forceOffline=not value),offline=value)
            self.assertEqual(list(requests(io.BytesIO(frame))),
                             [(1,'settings',{'forceOffline':not value},value)])
        for bad in (None,1,0,'true','1',[],{}):
            with self.subTest(value=bad), self.assertRaises(ValueError):
                list(requests(io.BytesIO(line(offline=bad))))
        with self.assertRaises(ValueError):
            list(requests(io.BytesIO(line(offline=True).replace(b'{',b'{"offline":false,',1))))

    def test_out_of_order_stops_dispatch(self):
        for current in (9,10):
            values=requests(io.BytesIO(line(10)+line(current)+line(11)))
            self.assertEqual(next(values)[0],10)
            with self.assertRaises(ValueError):next(values)

    def test_answers_do_not_consume_request_ids(self):
        data=line(9,'read')+line(9,'answer',dict(nonce='f'*36,approved=False))+line(9,'stop')+line(10,'hello')+line(9,'stop')+line(11,'journal')
        self.assertEqual([x[0] for x in requests(io.BytesIO(data))],[9,9,9,10,9,11])

    def test_control_frames_cannot_include_conflicting_instructions(self):
        approval=dict(nonce='a'*36,approved=True)
        normal=line(1,'hello')+line(1,'answer',approval)
        self.assertEqual(list(requests(io.BytesIO(normal)))[-1],(1,'answer',approval,None))
        for value in (dict(approval,approved=1),dict(approval,approved=None),
                      dict(approval,decision='stop'),dict(approval,Approved=False),
                      dict(approved=True),dict(nonce='b'*36),
                      *(dict(approval,nonce=v) for v in (1,[],None,'F'*36,'f'*35,'f'*37,'Ж'*36))):
            with self.subTest(value=value), self.assertRaises(ValueError):
                list(requests(io.BytesIO(line(1,'answer',value))))
        with self.assertRaises(ValueError):list(requests(io.BytesIO(line(1,'stop',approval))))

    def test_scalar_values_and_max_depth_agree_with_writer(self):
        def nest(depth):
            item=0
            for _ in range(depth):item=[item]
            return line(args={'x':item})
        valid=r'{"key":["\ud83d\udcf1","ёж"]}'.encode()
        self.assertEqual(list(requests(io.BytesIO(line().replace(b'{}',valid))))[0][2],{'key':['📱','ёж']})
        self.assertEqual(len(list(requests(io.BytesIO(nest(38))))),1)
        for row in (nest(39),line(name=''),line(name='answer\n'),line(name='Read'),*(line().replace(b'{}',x) for x in (
                br'{"x":[["\ud800"]]}',br'{"\udc01":1}',br'{"s":"a\u0000b"}'))):
            with self.subTest(row=row), self.assertRaises(ValueError):
                list(requests(io.BytesIO(row)))


def isolated_fixture():
    """Deliberately fail a result formatter, never open an actual device."""
    import cs_service as service
    from unittest.mock import patch
    def fake(req,args):
        if args.get('result')=='format':return dict(success=True,data=float('nan'))
        if args.get('result')=='fail':raise OSError('PRIVATE_PATH')
        return dict(success=True,data=dict(ok=True))
    with patch.object(service,'Workspace'),patch.object(service.Request,'execute',fake):
        # Test-only handshake. The production protocol has no extra line.
        sys.stdout.buffer.write(b"fixture-ready\n")
        sys.stdout.buffer.flush()
        service.run()


class SessionWorker(unittest.TestCase):
    def run_session(self, *, device=False, disconnect=False,locked=True):
        """Real pipe loop with deterministic, in-memory request/receipt barriers."""
        import cs_service as service
        import contextvars, threading, queue
        from types import SimpleNamespace
        from unittest.mock import patch
        from carrier_cdn import http,integration
        from carrier_cdn.errors import OfflineCacheMiss
        context=contextvars.ContextVar('per_request_probe',default='clean')
        output=queue.Queue()
        observed=[]
        threads=[]
        policies=[]
        def capture(req):
            provider=integration.provider()
            try:
                http.require_network()
            except OfflineCacheMiss:
                blocked=True
            else:
                blocked=False
            policies.append((req.id,req.ws,provider,provider.offline,blocked))
        def fake(req,args):
            threads.append(threading.current_thread())
            observed.append((req.id,context.get(),req.stop.is_set()))
            capture(req)
            context.set(req.id)  # intentionally leave a value behind
            if req.id==1:
                req.send('ready')
                stopped=req.stop.wait(5)
                capture(req)
                return dict(success=True,data={'stopped':stopped})
            if req.id==3:
                raise ValueError('test exception')
            return dict(success=True,data={'id':req.id})

        def exchange():
            yield line(1,'disk',offline=True)
            self.assertEqual(output.get(timeout=4),dict(type='ready',id=1))
            if disconnect:return
            yield line(2,'health',offline=False)
            self.assertEqual(output.get(timeout=4)['code'],'busy')
            yield line(1,'answer',dict(nonce='f'*36,approved=False),offline=False)
            yield line(1,'stop',offline=False)
            self.assertTrue(output.get(timeout=4)['data']['stopped'])
            yield line(3,'disk')
            self.assertFalse(output.get(timeout=4)['success'])
            for key in range(4,23):
                yield line(key,'disk',offline=key%2==1)
                self.assertEqual(output.get(timeout=4)['data']['id'],key)

        src=exchange()
        stdin=SimpleNamespace(buffer=SimpleNamespace(readline=lambda n:next(src,b'')))
        stdout=SimpleNamespace(reconfigure=lambda **kw:None,write=lambda text:output.put(json.loads(text)),
                               flush=lambda:None)
        fake_sys=SimpleNamespace(stdin=stdin,stdout=stdout,stderr=None,argv=['test','device' if device else 'files'])
        with (patch.object(service,'sys',fake_sys),patch.object(service,'Workspace',SimpleNamespace),
              patch.object(service.Request,'execute',fake),patch.object(service.core,'log'),
              patch.dict(os.environ,{'CARRIER_CDN_OFFLINE':'1' if locked else '0'}),
              patch.object(integration,'_PROVIDER',None)):
            # Create the singleton *before* the first request. The mode must
            # reach both it and the HTTP layer without replacing the session.
            original=integration.provider()
            self.assertIs(original.offline,locked)
            service.run()
        self.assertTrue(threads)
        self.assertEqual(len(policies),len(observed)+1)
        for key,workspace,provider,offline,blocked in policies:
            self.assertIs(workspace,policies[0][1])
            self.assertIs(provider,original)
            self.assertIs(offline,locked or key%2==1)
            self.assertIs(blocked,offline)
        for thread in set(threads):
            thread.join(2)
            self.assertFalse(thread.is_alive())
        if disconnect:
            self.assertTrue(output.get_nowait()['data']['stopped'])
        else:
            self.assertEqual(observed,[(key,'clean',False)for key in [1,*range(3,23)]])
        self.assertTrue(output.empty())
        return threads

    def test_idle_file_process_reuses_execution_without_leaking_context(self):
        self.assertEqual(len(set(self.run_session())),1)

    def test_device_worker_stays_per_command(self):
        calls=self.run_session(device=True)
        self.assertEqual(len(set(calls)),len(calls))

    def test_device_and_file_workers_switch_only_between_accepted_requests(self):
        for device in (True,False):
            with self.subTest(device=device):
                self.run_session(device=device,locked=False)

    def test_disconnect_completes_the_active_request_before_shutdown(self):
        self.assertEqual(len(self.run_session(disconnect=True)),1)
        self.assertEqual(len(self.run_session(device=True,disconnect=True)),1)


class FinalResponse(unittest.TestCase):
    def exchange(self, request):
        # A cold import under load once exhausted the entire operation
        # deadline. Bound boot and service independently, and reap a stalled
        # worker explicitly instead of waiting for Popen.__exit__ forever.
        import threading
        with subprocess.Popen([sys.executable, "-B", __file__, "--fixture"],
                              stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                              creationflags=subprocess.CREATE_NO_WINDOW) as child:
            ready = []
            def receive_banner():
                ready.append(child.stdout.readline(32) == b"fixture-ready\n")
            reader = threading.Thread(target=receive_banner, daemon=True)
            reader.start()
            try:
                reader.join(40)
                self.assertFalse(reader.is_alive(), "fixture startup timed out")
                self.assertEqual(ready, [True], "fixture failed before serving")
                try:
                    answer, errors = child.communicate(request, timeout=10)
                except subprocess.TimeoutExpired:
                    self.fail("worker did not finish in 10 s after startup")
            finally:
                if child.poll() is None:
                    child.kill()
                    reader.join(5)
                    child.communicate(timeout=5)
            self.assertEqual(child.returncode, 0)
            self.assertNotIn(b'PRIVATE_PATH', answer + errors)
            self.assertEqual(len(answer.splitlines()), 1)
            return json.loads(answer)

    def test_failed_result_must_not_stick(self):
        self.assertFalse(self.exchange(line(2, 'read', dict(result='fail')))['success'])

    def test_lost_receipt_must_be_unknown(self):
        for result in ('fail','format'):
            with self.subTest(result=result):
                obj=self.exchange(line(1, 'apply', dict(result=result)))
                self.assertEqual(obj['code'],'unknown')
                self.assertTrue(obj['renew'])
                self.assertFalse(obj['success'])


if __name__=='__main__':
    if sys.argv[1:]==['--fixture']:isolated_fixture()
    else:unittest.main(verbosity=2)
