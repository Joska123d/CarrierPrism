"""The worker accepts one bounded UTF-8 envelope per command."""
from pathlib import Path
import sys,os,io,unittest,json,subprocess
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'engine'),str(ROOT/'engine/lib')]
os.environ.update(CARRIER_CDN_OFFLINE='1',USBMUXD_SOCKET_ADDRESS='127.0.0.1:0')
from cs_service import requests,REQUEST_LIMIT


def line(key=1,name="hello",args=None):
    return json.dumps(dict(id=key,method=name,args=args or {}),ensure_ascii=False).encode()+b'\n'


class Presentation(unittest.TestCase):
    def test_only_the_display_copy_is_translated(self):
        from gui_polish import display_text
        from gui_backend import operation_outcome
        raw=['  Отменить можно на следующем шаге: не вводите INSTALL.\n',
             'Отменено; телефон не изменён.\n']
        pretty=display_text(''.join(raw))
        self.assertNotIn('INSTALL',pretty)
        self.assertIn('Устройство не изменено',pretty)
        self.assertEqual('cancelled',operation_outcome('INSTALL',0,raw).status)
        self.assertEqual('unconfirmed',operation_outcome('INSTALL',0,[pretty]).status)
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
        self.assertEqual(list(requests(rows)),[(1,'hello',{'name':'Ё'})])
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

    def test_out_of_order_stops_dispatch(self):
        for current in (9,10):
            values=requests(io.BytesIO(line(10)+line(current)+line(11)))
            self.assertEqual(next(values)[0],10)
            with self.assertRaises(ValueError):next(values)

    def test_answers_do_not_consume_request_ids(self):
        data=line(9,'read')+line(9,'answer',dict(approved=False))+line(9,'stop')+line(10,'hello')+line(9,'stop')+line(11,'journal')
        self.assertEqual([x[0] for x in requests(io.BytesIO(data))],[9,9,9,10,9,11])


def isolated_fixture():
    """Deliberately fail a result formatter, never open an actual device."""
    import cs_service as service
    from unittest.mock import patch
    def fake(req,args):
        if args.get('result')=='format':return dict(success=True,data=float('nan'))
        if args.get('result')=='fail':raise OSError('PRIVATE_PATH')
        return dict(success=True,data=dict(ok=True))
    with patch.object(service,'Workspace'),patch.object(service.Request,'execute',fake):
        service.run()


class SessionWorker(unittest.TestCase):
    def run_session(self, *, device=False, disconnect=False):
        """Real pipe loop with deterministic, in-memory request/receipt barriers."""
        import cs_service as service
        import contextvars, threading, queue
        from types import SimpleNamespace
        from unittest.mock import patch
        context=contextvars.ContextVar('per_request_probe',default='clean')
        output=queue.Queue()
        observed=[]
        threads=[]
        def fake(req,args):
            threads.append(threading.current_thread())
            observed.append((req.id,context.get(),req.stop.is_set()))
            context.set(req.id)  # intentionally leave a value behind
            if req.id==1:
                req.send('ready')
                return dict(success=True,data={'stopped':req.stop.wait(5)})
            if req.id==3:
                raise ValueError('test exception')
            return dict(success=True,data={'id':req.id})

        def exchange():
            yield line(1,'disk')
            self.assertEqual(output.get(timeout=4),dict(type='ready',id=1))
            if disconnect:return
            yield line(2,'health')
            self.assertEqual(output.get(timeout=4)['code'],'busy')
            yield line(1,'stop')
            self.assertTrue(output.get(timeout=4)['data']['stopped'])
            yield line(3,'disk')
            self.assertFalse(output.get(timeout=4)['success'])
            for key in range(4,23):
                yield line(key,'disk')
                self.assertEqual(output.get(timeout=4)['data']['id'],key)

        src=exchange()
        stdin=SimpleNamespace(buffer=SimpleNamespace(readline=lambda n:next(src,b'')))
        stdout=SimpleNamespace(reconfigure=lambda **kw:None,write=lambda text:output.put(json.loads(text)),
                               flush=lambda:None)
        fake_sys=SimpleNamespace(stdin=stdin,stdout=stdout,stderr=None,argv=['test','device' if device else 'files'])
        with (patch.object(service,'sys',fake_sys),patch.object(service,'Workspace',SimpleNamespace),
              patch.object(service.Request,'execute',fake),patch.object(service.core,'log')):
            service.run()
        self.assertTrue(threads)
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

    def test_disconnect_completes_the_active_request_before_shutdown(self):
        self.assertEqual(len(self.run_session(disconnect=True)),1)
        self.assertEqual(len(self.run_session(device=True,disconnect=True)),1)


class FinalResponse(unittest.TestCase):
    def test_failed_result_must_not_stick(self):
        with subprocess.Popen([sys.executable,'-B',__file__,'--fixture'],stdin=subprocess.PIPE,
                 stdout=subprocess.PIPE,stderr=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW) as child:
            answer,errors=child.communicate(line(2,'read',dict(result='fail')),timeout=10)
            self.assertEqual(child.returncode,0)
            self.assertNotIn(b'PRIVATE_PATH',answer+errors)
            self.assertEqual(len(answer.splitlines()),1)
            self.assertFalse(json.loads(answer)['success'])

    def test_lost_receipt_must_be_unknown(self):
        for result in ('fail','format'):
            with self.subTest(result=result), subprocess.Popen(
                    [sys.executable,'-B',__file__,'--fixture'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,creationflags=subprocess.CREATE_NO_WINDOW) as child:
                answer,errors=child.communicate(line(1,'apply',dict(result=result)),timeout=10)
                self.assertEqual(child.returncode,0)
                self.assertNotIn(b'PRIVATE_PATH',answer+errors)
                self.assertEqual(len(answer.splitlines()),1)
                obj=json.loads(answer)
                self.assertEqual(obj['code'],'unknown')
                self.assertTrue(obj['renew'])
                self.assertFalse(obj['success'])


if __name__=='__main__':
    if sys.argv[1:]==['--fixture']:isolated_fixture()
    else:unittest.main(verbosity=2)
